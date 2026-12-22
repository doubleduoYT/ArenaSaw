using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UIElements;

namespace UniBlocks.UI
{
    /// <summary>
    /// What the block editor needs from the place it runs in: the Unity editor window (files on this PC)
    /// or the remote app (files on a server reached through the bridge).
    /// </summary>
    public interface IBlockHost
    {
        /// <summary>"열기": pick another script. The host calls <see cref="BlockEditorView.LoadText"/> when one is chosen.</summary>
        void Browse(BlockEditorView view);

        /// <summary>Asks where a new script goes. Calls back with a project path like "Assets/Scripts/Foo.cs", or null.</summary>
        void ChooseSavePath(BlockEditorView view, string className, Action<string> chosen);

        /// <summary>Writes the file. Calls back with (true, message) or (false, error); may finish later (remote).</summary>
        void Write(BlockEditorView view, string path, string text, Action<bool, string> done);

        /// <summary>Adds the saved script to the selected objects; false hides the button.</summary>
        bool CanAttach { get; }
        void Attach(BlockEditorView view);

        void TitleChanged(string title);
    }

    /// <summary>Editor state that must survive a script reload (the window keeps it serialized).</summary>
    [Serializable]
    public class BlockEditorState
    {
        public string docJson;
        public string filePath;
        public List<string> history = new List<string>();
        public int histIndex = -1;
        public bool dirty;
        public bool showCode = true;
    }

    /// <summary>
    /// The whole block editor (toolbar, side panel, palette, board, C# preview) as one element.
    /// Runs in the Unity editor and in a player build (the Android remote app).
    /// </summary>
    public class BlockEditorView : VisualElement
    {
        public readonly IBlockHost Host;
        public readonly BlockEditorState State;

        public BlockDocument Doc { get; private set; }
        public VisualElement Root => this;
        public DragController Drag { get; private set; }
        public Popups Popups { get; private set; }
        public BoardView Board { get; private set; }
        public PaletteView Palette { get; private set; }

        /// <summary>Extra buttons a host puts at the right end of the toolbar.</summary>
        public VisualElement ToolbarExtras { get; private set; }

        VisualElement side, codePane, infoBar, paletteHolder;
        Label fileLabel, infoText;
        TextField codeView;
        Button undoButton, redoButton, codeToggle, sideToggle;
        IVisualElementScheduledItem previewJob;
        bool restoring;

        public string FilePath => State.filePath;
        public bool Dirty => State.dirty;

        public BlockEditorView(IBlockHost host, BlockEditorState state, StyleSheet sheet, Font codeFont = null, bool compact = false)
        {
            Host = host;
            State = state ?? new BlockEditorState();
            if (sheet != null) styleSheets.Add(sheet);
            AddToClassList("bc-app");
            if (compact) AddToClassList("compact");
            style.flexGrow = 1;
            UniTheme.Track(this);
            this.codeFont = codeFont;
            this.compact = compact;
            // the language changed: draw everything again (the document stays as it is)
            void Relabel() { BuildLayout(this.codeFont, this.compact); Refresh(false); }
            RegisterCallback<AttachToPanelEvent>(_ => L.Changed += Relabel);
            RegisterCallback<DetachFromPanelEvent>(_ => L.Changed -= Relabel);

            BuildLayout(codeFont, compact);

            if (!string.IsNullOrEmpty(State.docJson))
            {
                try { Doc = DocumentIO.FromJson(State.docJson); }
                catch (Exception e) { Debug.LogException(e); }
            }
            if (Doc == null) NewDocument(false);
            else Refresh(false);

            RegisterCallback<KeyDownEvent>(OnKey, TrickleDown.TrickleDown);
        }

        // ================================================================== layout

        Font codeFont;
        bool compact;

        void BuildLayout(Font codeFont, bool compact)
        {
            Clear();

            var bar = Div("toolbar");
            bar.Add(Btn(L.T("새 스크립트"), () => ConfirmDiscard(() => NewDocument(true))));
            bar.Add(Btn(L.T("열기"), () => ConfirmDiscard(() => Host.Browse(this))));
            var save = Btn(L.T("저장"), () => Save());
            save.AddToClassList("primary");
            bar.Add(save);
            bar.Add(Gap(10));
            undoButton = Btn(L.T("되돌리기"), Undo);
            redoButton = Btn(L.T("다시하기"), Redo);
            bar.Add(undoButton);
            bar.Add(redoButton);
            bar.Add(Gap(10));
            fileLabel = new Label();
            fileLabel.AddToClassList("file-label");
            bar.Add(fileLabel);
            bar.Add(Flex());
            ToolbarExtras ??= Div("toolbar-extras");   // kept across rebuilds: the host put its buttons in it
            bar.Add(ToolbarExtras);
            if (Host.CanAttach) bar.Add(Btn(L.T("선택한 오브젝트에 붙이기"), () => Host.Attach(this)));
            sideToggle = Btn(L.T("변수·함수"), () => SetSideVisible(side.style.display == DisplayStyle.None));
            bar.Add(sideToggle);
            codeToggle = Btn(L.T("C# 코드 보기"), () => { State.showCode = !State.showCode; UpdateCodePane(); if (State.showCode) codePane.BringToFront(); });
            bar.Add(codeToggle);
            var themeButton = Btn(L.T("테마: ") + UniTheme.Label(UniTheme.Current), UniTheme.Cycle);
            themeButton.tooltip = L.T("자동 → 라이트 → 다크");
            void ThemeChanged()
            {
                themeButton.text = L.T("테마: ") + UniTheme.Label(UniTheme.Current);
                Board?.MarkDirtyRepaint();
            }
            themeButton.RegisterCallback<AttachToPanelEvent>(_ => UniTheme.Changed += ThemeChanged);
            themeButton.RegisterCallback<DetachFromPanelEvent>(_ => UniTheme.Changed -= ThemeChanged);
            bar.Add(themeButton);
            bar.Add(Btn(L.SwitchLabel, L.Toggle));
            Add(bar);

            var body = Div("body");
            Add(body);

            side = new ScrollView(ScrollViewMode.Vertical);
            side.AddToClassList("side");
            body.Add(side);
            if (compact) side.style.display = DisplayStyle.None;

            Palette = null;   // created after Doc exists (in Refresh)
            paletteHolder = Div("palette-holder");
            body.Add(paletteHolder);

            var boardWrap = Div("board-wrap");
            Board = new BoardView(this);
            boardWrap.Add(Board);
            infoBar = Div("info-bar");
            infoText = new Label();
            infoText.AddToClassList("info-text");
            infoBar.Add(infoText);
            infoBar.Add(Flex());
            infoBar.Add(Btn(L.T("닫기"), () => infoBar.style.display = DisplayStyle.None));
            infoBar.style.display = DisplayStyle.None;
            boardWrap.Add(infoBar);
            body.Add(boardWrap);

            codePane = Div("code-pane");
            var codeHead = new Label(L.T("C# 코드 (저장하면 이 내용이 .cs 파일이 돼요)"));
            codeHead.AddToClassList("code-head");
            codePane.Add(codeHead);
            codeView = new TextField { multiline = true, isReadOnly = true };
            codeView.AddToClassList("code-view");
            if (codeFont != null) codeView.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromFont(codeFont));
            var codeScroll = new ScrollView(ScrollViewMode.VerticalAndHorizontal);
            codeScroll.AddToClassList("code-scroll");
            codeScroll.Add(codeView);
            codePane.Add(codeScroll);
            body.Add(codePane);

            var dragLayer = Div("drag-layer");
            dragLayer.pickingMode = PickingMode.Ignore;
            Add(dragLayer);
            var popupLayer = Div("popup-layer");
            popupLayer.pickingMode = PickingMode.Ignore;
            Add(popupLayer);
            Popups = new Popups(popupLayer);
            Drag = new DragController(this, dragLayer);
        }

        void SetSideVisible(bool on)
        {
            side.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (on) side.BringToFront();   // compact layout: the panel floats over the palette
        }

        static VisualElement Div(string cls)
        {
            var v = new VisualElement();
            v.AddToClassList(cls);
            return v;
        }

        static VisualElement Flex()
        {
            var v = new VisualElement { pickingMode = PickingMode.Ignore };
            v.style.flexGrow = 1;
            return v;
        }

        static VisualElement Gap(float w)
        {
            var v = new VisualElement { pickingMode = PickingMode.Ignore };
            v.style.width = w;
            return v;
        }

        public static Button Btn(string text, Action a)
        {
            var b = new Button(a) { text = text };
            b.AddToClassList("btn");
            return b;
        }

        static Label Title(string t)
        {
            var l = new Label(t);
            l.AddToClassList("section-title");
            return l;
        }

        void UpdateCodePane()
        {
            codePane.style.display = State.showCode ? DisplayStyle.Flex : DisplayStyle.None;
            codeToggle.text = State.showCode ? L.T("C# 코드 숨기기") : L.T("C# 코드 보기");
            if (State.showCode) RefreshPreview();
        }

        // ================================================================== document

        public void NewDocument(bool resetFile)
        {
            if (resetFile) State.filePath = null;
            var doc = new BlockDocument { ClassName = "NewBlockScript" };
            doc.Fields.Add(new FieldDef { Name = "speed", Type = CType.Float, Init = "5f" });
            var start = new Block(UnityBlocks.Get("ev_start"));
            var log = new Block(UnityBlocks.Get("log"));
            doc.Scripts.Add(new Script { Pos = new Vector2(0, 0), Blocks = new List<Block> { start, log } });
            var upd = new Block(UnityBlocks.Get("ev_update"));
            var move = new Block(UnityBlocks.Get("move_forward_dt"));
            var speed = new Block(UnityBlocks.VarGet);
            speed.Args[0] = "speed";
            move.Args[0] = speed;
            doc.Scripts.Add(new Script { Pos = new Vector2(0, 120), Blocks = new List<Block> { upd, move } });
            SetDocument(doc);
            State.dirty = false;
            UpdateTitle();
        }

        void SetDocument(BlockDocument doc)
        {
            Doc = doc;
            State.history.Clear();
            State.histIndex = -1;
            Board?.ResetView();
            Refresh(true);
        }

        /// <summary>Rebuilds every view from the document.</summary>
        void Refresh(bool commit)
        {
            FunctionDefs.Refresh(Doc);
            if (Palette == null)
            {
                Palette = new PaletteView(this);
                paletteHolder.Add(Palette);
            }
            Board.Rebuild();
            Palette.Rebuild();
            BuildSide();
            UpdateCodePane();
            UpdateTitle();
            if (commit) Commit();
            UpdateUndoButtons();
        }

        /// <summary>Call after any structural change to the document.</summary>
        public void ModelChanged()
        {
            if (Doc == null) return;
            State.dirty = true;
            Refresh(true);
        }

        /// <summary>A text field inside a block changed: refresh only the preview.</summary>
        public void CodeChanged()
        {
            State.dirty = true;
            UpdateTitle();
            previewJob?.Pause();
            previewJob = schedule.Execute(RefreshPreview);
            previewJob.ExecuteLater(250);
        }

        void RefreshPreview()
        {
            if (!State.showCode || Doc == null) return;
            try { codeView.SetValueWithoutNotify(CSharpGenerator.Generate(Doc)); }
            catch (Exception e) { codeView.SetValueWithoutNotify(L.T("// 코드를 만들지 못했어요: ") + e.Message); }
        }

        void UpdateTitle()
        {
            var name = Doc?.ClassName ?? "UniBlocks";
            Host.TitleChanged("UniBlocks · " + name + (State.dirty ? " *" : ""));
            if (fileLabel != null)
                fileLabel.text = (string.IsNullOrEmpty(State.filePath) ? L.T("(아직 저장 안 함)") : State.filePath) + (State.dirty ? L.T("  · 저장 안 됨") : "");
        }

        public Block NewBlock(Block template) => template.Clone();

        /// <summary>Shows lines in the bar under the board (import notes, compile errors…); empty hides it.</summary>
        public void ShowInfo(IEnumerable<string> lines)
        {
            var text = string.Join("\n", lines.Where(l => !string.IsNullOrEmpty(l)));
            infoText.text = text;
            infoBar.style.display = text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        // ================================================================== undo

        public void Commit()
        {
            if (restoring || Doc == null) return;
            var json = DocumentIO.ToJson(Doc);
            State.docJson = json;
            var h = State.history;
            if (State.histIndex >= 0 && State.histIndex < h.Count && h[State.histIndex] == json) return;
            if (State.histIndex < h.Count - 1) h.RemoveRange(State.histIndex + 1, h.Count - State.histIndex - 1);
            h.Add(json);
            if (h.Count > 100) h.RemoveAt(0);
            State.histIndex = h.Count - 1;
            UpdateUndoButtons();
        }

        public void Undo()
        {
            Commit();
            if (State.histIndex <= 0) return;
            Restore(State.history[--State.histIndex]);
        }

        public void Redo()
        {
            if (State.histIndex >= State.history.Count - 1) return;
            Restore(State.history[++State.histIndex]);
        }

        void Restore(string json)
        {
            restoring = true;
            try
            {
                Popups.Close();
                Doc = DocumentIO.FromJson(json);
                State.docJson = json;
                State.dirty = true;
                Refresh(false);
            }
            finally { restoring = false; }
        }

        void UpdateUndoButtons()
        {
            undoButton?.SetEnabled(State.histIndex > 0);
            redoButton?.SetEnabled(State.histIndex < State.history.Count - 1);
        }

        void OnKey(KeyDownEvent e)
        {
            if (!(e.ctrlKey || e.commandKey)) return;
            if (e.keyCode == KeyCode.S) { Save(); e.StopPropagation(); }
            else if (e.keyCode == KeyCode.Z && !(e.target is TextField))
            {
                if (e.shiftKey) Redo(); else Undo();
                e.StopPropagation();
            }
            else if (e.keyCode == KeyCode.Y && !(e.target is TextField)) { Redo(); e.StopPropagation(); }
        }

        // ================================================================== files

        /// <summary>Runs <paramref name="go"/> now, or after the user agrees to drop unsaved changes.</summary>
        public void ConfirmDiscard(Action go)
        {
            if (!State.dirty) { go(); return; }
            Popups.Confirm(L.T("저장하지 않은 변경이 있어요. 버릴까요?"), L.T("버리기"), go);
        }

        /// <summary>Opens script text as blocks. Returns false (and says why) when it can't.</summary>
        public bool LoadText(string path, string text)
        {
            List<string> notes;
            BlockDocument doc;
            try { doc = DocumentIO.Read(text, out notes); }
            catch (Exception e)
            {
                Popups.Alert(L.T("이 스크립트는 블록으로 열 수 없어요.\n") + e.Message);
                return false;
            }
            State.filePath = path;
            SetDocument(doc);
            State.dirty = false;
            UpdateTitle();
            ShowInfo(notes);
            if (notes.Count > 0) schedule.Execute(() => { Board.Tidy(); Commit(); }).ExecuteLater(150);
            return true;
        }

        /// <summary>Saves through the host. <paramref name="done"/> gets true once the file is written.</summary>
        public void Save(Action<bool> done = null)
        {
            if (Doc == null) { done?.Invoke(false); return; }
            if (!V.IsIdentifier(Doc.ClassName)) { Popups.Toast(L.T("클래스 이름이 C# 이름으로 쓸 수 없어요")); done?.Invoke(false); return; }
            if (string.IsNullOrEmpty(State.filePath))
            {
                Host.ChooseSavePath(this, Doc.ClassName, p =>
                {
                    if (string.IsNullOrEmpty(p)) { done?.Invoke(false); return; }
                    if (!p.EndsWith(".cs")) p += ".cs";
                    State.filePath = p;
                    Save(done);
                });
                return;
            }
            // Unity needs the MonoBehaviour class name to match the file name
            var slash = State.filePath.LastIndexOfAny(new[] { '/', '\\' });
            var fileClass = State.filePath.Substring(slash + 1);
            if (fileClass.EndsWith(".cs")) fileClass = fileClass.Substring(0, fileClass.Length - 3);
            if (fileClass != Doc.ClassName)
            {
                if (V.IsIdentifier(fileClass)) Doc.ClassName = fileClass;
                Popups.Toast(L.F("클래스 이름을 파일 이름 '{0}'에 맞췄어요", fileClass));
            }
            string text;
            try { text = DocumentIO.Compose(Doc); }
            catch (Exception e)
            {
                Debug.LogException(e);
                Popups.Toast(L.T("코드를 만들지 못했어요: ") + e.Message);
                done?.Invoke(false);
                return;
            }
            var savedJson = DocumentIO.ToJson(Doc);
            Host.Write(this, State.filePath, text, (ok, msg) =>
            {
                if (ok)
                {
                    // edits made while a remote save was on its way keep the document dirty
                    if (DocumentIO.ToJson(Doc) == savedJson) State.dirty = false;
                    Commit();
                    UpdateTitle();
                }
                if (!string.IsNullOrEmpty(msg)) Popups.Toast(msg);
                done?.Invoke(ok);
            });
        }

        // ================================================================== side panel: script, variables, functions

        void BuildSide()
        {
            side.Clear();
            side.Add(Title(L.T("스크립트")));
            side.Add(TextRow(L.T("클래스 이름"), Doc.ClassName, v =>
            {
                if (!V.IsIdentifier(v)) { Popups.Toast(L.T("영문자·숫자·_ 로만 지을 수 있어요")); return false; }
                Doc.ClassName = v;
                return true;
            }));
            side.Add(TextRow(L.T("부모 클래스"), Doc.BaseClass, v => { Doc.BaseClass = v; return true; }));

            side.Add(Title(L.T("변수 (필드)")));
            foreach (var f in Doc.Fields) side.Add(FieldRow(f));
            side.Add(Btn(L.T("+ 변수 만들기"), AddField));

            side.Add(Title(L.T("함수")));
            foreach (var f in Doc.Functions)
            {
                var fn = f;
                var row = Div("side-row");
                var l = new Label(FunctionDefs.Signature(f));
                l.AddToClassList("fn-sig");
                row.Add(l);
                row.Add(Flex());
                row.Add(Btn(L.T("고치기"), () => EditFunction(fn)));
                row.Add(Btn("×", () => DeleteFunction(fn.Id, true)));
                side.Add(row);
            }
            side.Add(Btn(L.T("+ 함수 만들기"), CreateFunction));
        }

        VisualElement TextRow(string label, string value, Func<string, bool> set)
        {
            var row = Div("side-row");
            var l = new Label(label);
            l.AddToClassList("side-label");
            row.Add(l);
            var tf = new TextField { value = value, isDelayed = true };
            tf.AddToClassList("side-field");
            tf.RegisterValueChangedCallback(e =>
            {
                var v = e.newValue.Trim();
                if (set(v)) ModelChanged();
                else tf.SetValueWithoutNotify(e.previousValue);
            });
            row.Add(tf);
            return row;
        }

        static readonly (string value, string label)[] accessLabels =
        {
            (Access.Public, L.T("public (인스펙터에 보임)")),
            (Access.Serialized, L.T("[SerializeField] private (인스펙터에 보임)")),
            (Access.Private, L.T("private (숨김)"))
        };

        VisualElement FieldRow(FieldDef f)
        {
            var box = Div("field-box");
            var row1 = Div("side-row");
            var access = new Label(f.Access == Access.Public ? "public" : f.Access == Access.Serialized ? "[SF]" : "private");
            access.AddToClassList("chip");
            access.RegisterCallback<ClickEvent>(_ => Popups.Menu(access,
                accessLabels.Select(a => new Opt(a.label, a.value)).ToList(), v => { f.Access = v; ModelChanged(); }));
            row1.Add(access);

            var type = new Label(f.Type + " ▼");
            type.AddToClassList("chip");
            type.RegisterCallback<ClickEvent>(_ =>
            {
                var opts = CType.Labels.Select(t => new Opt(t.label, t.type)).ToList();
                opts.Add(new Opt(L.T("직접 입력…"), "\u0001"));
                Popups.Menu(type, opts, v =>
                {
                    if (v == "\u0001")
                    {
                        Popups.Prompt(L.T("C# 타입 이름 (예: List<int>, MyEnemy)"), f.Type, t => { f.Type = t; ModelChanged(); });
                        return;
                    }
                    if (f.Type != v && (string.IsNullOrEmpty(f.Init) || f.Init == CType.DefaultInit(f.Type))) f.Init = CType.DefaultInit(v);
                    f.Type = v;
                    ModelChanged();
                });
            });
            row1.Add(type);

            var name = new TextField { value = f.Name, isDelayed = true };
            name.AddToClassList("side-field");
            name.RegisterValueChangedCallback(e =>
            {
                var v = e.newValue.Trim();
                if (!V.IsIdentifier(v) || Doc.Fields.Any(x => x != f && x.Name == v))
                {
                    Popups.Toast(L.T("이름을 쓸 수 없어요 (영문자·숫자·_, 겹치지 않게)"));
                    name.SetValueWithoutNotify(f.Name);
                    return;
                }
                RenameField(f.Name, v);
                f.Name = v;
                ModelChanged();
            });
            row1.Add(name);
            row1.Add(Btn("×", () =>
            {
                Doc.Fields.Remove(f);
                ModelChanged();
            }));
            box.Add(row1);

            var row2 = Div("side-row");
            var eq = new Label(L.T("처음 값 ="));
            eq.AddToClassList("side-label");
            row2.Add(eq);
            var init = new TextField { value = f.Init, isDelayed = true };
            init.AddToClassList("side-field");
            init.RegisterValueChangedCallback(e => { f.Init = e.newValue.Trim(); ModelChanged(); });
            row2.Add(init);
            box.Add(row2);
            return box;
        }

        void RenameField(string from, string to)
        {
            foreach (var s in Doc.Scripts)
                foreach (var b in s.Blocks)
                    b.Walk(x =>
                    {
                        for (int i = 0; i < x.Args.Length && i < x.Def.Args.Length; i++)
                            if (x.Def.Args[i].Kind == ArgKind.Dropdown && x.Def.Args[i].Dynamic != null && x.Args[i] as string == from)
                                x.Args[i] = to;
                    });
        }

        public void AddField()
        {
            Popups.Prompt(L.T("새 변수 이름 (영문자로)"), "value" + (Doc.Fields.Count + 1), n =>
            {
                if (!V.IsIdentifier(n) || Doc.Fields.Any(x => x.Name == n)) { Popups.Toast(L.T("쓸 수 없는 이름이에요")); return; }
                Doc.Fields.Add(new FieldDef { Name = n, Type = CType.Float, Init = "0f" });
                Palette?.Select(UnityBlocks.Vars);
                ModelChanged();
            });
        }

        // ================================================================== functions

        static readonly Regex sigRx = new Regex(@"^\s*([A-Za-z_]\w*)\s*\((.*)\)\s*$");

        static bool ParseSignature(string text, out string name, out List<ParamDef> ps)
        {
            name = null;
            ps = new List<ParamDef>();
            var m = sigRx.Match(text ?? "");
            if (!m.Success) { if (V.IsIdentifier(text?.Trim())) { name = text.Trim(); return true; } return false; }
            name = m.Groups[1].Value;
            var inner = m.Groups[2].Value.Trim();
            if (inner.Length == 0) return true;
            foreach (var part in inner.Split(','))
            {
                var bits = part.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (bits.Length != 2 || !V.IsIdentifier(bits[1])) return false;
                ps.Add(new ParamDef { Type = bits[0], Name = bits[1] });
            }
            return true;
        }

        public void CreateFunction()
        {
            Popups.Prompt(L.T("새 함수 (예: Jump  또는  Shoot(int count, float power))"), "MyFunction()", text =>
            {
                if (!ParseSignature(text, out var name, out var ps)) { Popups.Toast(L.T("함수 모양을 이해하지 못했어요")); return; }
                if (Doc.Functions.Any(x => x.Name == name)) { Popups.Toast(L.T("같은 이름의 함수가 있어요")); return; }
                var f = new FunctionDef { Name = name, Params = ps };
                Doc.Functions.Add(f);
                FunctionDefs.Refresh(Doc);
                Doc.Scripts.Add(new Script
                {
                    Pos = Board.VisibleSpot(),
                    Blocks = new List<Block> { new Block(FunctionDefs.Definition(f)) { Meta = f.Id } }
                });
                Palette?.Select(UnityBlocks.Funcs);
                ModelChanged();
            });
        }

        void EditFunction(FunctionDef f)
        {
            Popups.Prompt(L.T("함수 고치기 (이름과 매개변수)"), FunctionDefs.Signature(f), text =>
            {
                if (!ParseSignature(text, out var name, out var ps)) { Popups.Toast(L.T("함수 모양을 이해하지 못했어요")); return; }
                f.Name = name;
                // keep parameter blocks pointing at the same index
                f.Params = ps;
                ModelChanged();
            });
        }

        public void DeleteFunction(string id, bool ask)
        {
            var f = Doc.FindFunction(id);
            if (f == null) return;
            void Go()
            {
                Doc.Functions.Remove(f);
                string call = "call_" + id, prm = "param_" + id + "_";
                Doc.Scripts.RemoveAll(s => s.Blocks.Count > 0 && s.Blocks[0].Def.Id == "funcdef_" + id);
                foreach (var s in Doc.Scripts) Block.RemoveWhere(s.Blocks, b => b.Def.Id == call || b.Def.Id.StartsWith(prm));
                Doc.Scripts.RemoveAll(s => s.Blocks.Count == 0);
                ModelChanged();
            }
            if (ask) Popups.Confirm(L.F("'{0}' 함수와 이 함수를 부르는 블록을 모두 지울까요?", f.Name), L.T("지우기"), Go);
            else Go();
        }

        // ================================================================== block menu

        public void BlockContextMenu(BlockView v, Vector2 pos)
        {
            var items = new List<(string, Action)>
            {
                (L.T("복사하기"), () => DuplicateFrom(v)),
                (L.T("삭제하기"), () => DeleteFrom(v))
            };
            var def = v.Block.Def;
            if (FunctionDefs.IsDefinition(def))
            {
                var f = Doc.FindFunction(v.Block.Meta);
                if (f != null)
                {
                    items.Insert(0, (L.T("함수 고치기"), () => EditFunction(f)));
                    items.Add((L.T("함수 지우기"), () => DeleteFunction(f.Id, true)));
                }
            }
            if (def.Shape == BlockShape.Hat && def.HatParamType != null)
                items.Insert(0, (L.F("매개변수 이름 바꾸기 (지금: {0})", v.Block.Meta ?? "other"), () =>
                    Popups.Prompt(L.F("{0} 매개변수 이름", def.HatParamType), v.Block.Meta ?? "other", n =>
                    {
                        if (!V.IsIdentifier(n)) return;
                        v.Block.Meta = n;
                        ModelChanged();
                    })));
            Popups.Actions(pos, items);
        }

        void DuplicateFrom(BlockView v)
        {
            List<Block> copy;
            if (v.ParentBlock != null || v.ParentStack == null) copy = new List<Block> { v.Block.Clone() };
            else
            {
                var l = v.ParentStack.List;
                int i = l.IndexOf(v.Block);
                copy = Block.CloneList(l.GetRange(i, l.Count - i));
            }
            copy.RemoveAll(b => FunctionDefs.IsDefinition(b.Def));
            if (copy.Count == 0) return;
            var at = Board.Canvas.WorldToLocal(v.worldBound.position) + new Vector2(24, 24);
            Doc.Scripts.Add(new Script { Pos = at, Blocks = copy });
            ModelChanged();
        }

        void DeleteFrom(BlockView v)
        {
            if (v.ParentBlock != null) v.ParentBlock.Block.ResetArg(v.ParentArg);
            else if (v.ParentStack != null)
            {
                if (FunctionDefs.IsDefinition(v.Block.Def)) { DeleteFunction(v.Block.Meta, true); return; }
                var l = v.ParentStack.List;
                int i = l.IndexOf(v.Block);
                if (i >= 0) l.RemoveRange(i, l.Count - i);
                if (v.ParentStack.Script != null && l.Count == 0) Doc.Scripts.Remove(v.ParentStack.Script);
            }
            ModelChanged();
        }
    }
}
