using System;
using System.Collections.Generic;
using System.Linq;
using UniBlocks.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace UniBlocks.Remote
{
    /// <summary>
    /// The remote UniBlocks app (Android or desktop): connect to a server's Unity through BlockBridge,
    /// pick a script, edit it as blocks, save it back and see the compile result.
    /// Put on a GameObject with a UIDocument.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class RemoteApp : MonoBehaviour, IBlockHost
    {
        public StyleSheet editorStyle;    // Runtime/UI/BlockEditor.uss
        public StyleSheet appStyle;       // Runtime/Remote/RemoteApp.uss
        public Font font;                 // needs Korean glyphs
        public Font codeFont;

        VisualElement root, screen;
        BridgeClient client;
        BridgeClient.Hello hello;
        List<string> files = new List<string>();
        readonly Dictionary<string, string> baseHashes = new Dictionary<string, string>();

        BlockEditorView editor;
        readonly BlockEditorState editorState = new BlockEditorState { showCode = false };
        Label statusLabel;
        Button playButton;
        bool serverPlaying;
        int watchingSeq;
        bool watching;
        float watchUntil, nextPoll;
        bool pollBusy;

        RunView runView;
        BuildView buildView;
        VisualElement returnTo;

        public BlockEditorView Editor => editor;
        public RunView Run => runView;
        public string StatusText => statusLabel?.text ?? "";
        public bool Connected => client != null;
        public IReadOnlyList<string> Files => files;

        void OnEnable()
        {
            root = GetComponent<UIDocument>().rootVisualElement;
            root.Clear();
            root.AddToClassList("remote-root");
            UniTheme.Track(root);
            L.Changed -= Relabel;
            L.Changed += Relabel;
            if (appStyle != null) root.styleSheets.Add(appStyle);
            if (font != null) root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromFont(font));
            ApplySafeArea();
            ShowConnect(true);   // straight back to the server used last time
        }

        void OnDisable() => L.Changed -= Relabel;

        /// <summary>Language changed: draw the current screen again (the block editor redraws itself).</summary>
        void Relabel()
        {
            if (screen == null || screen == editor) return;
            if (client == null) ShowConnect(false);
            else if (runView != null && screen == runView) ShowRun();
            else if (buildView != null && screen == buildView) ShowBuild();
            else ShowFiles();
        }

        // the phone's dark mode may have changed while the app was in the background
        void OnApplicationFocus(bool focus) { if (focus) UniTheme.Refresh(); }

        void ApplySafeArea()
        {
            var sa = Screen.safeArea;
            if (Screen.width <= 0) return;
            root.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                var w = root.resolvedStyle.width;
                if (w <= 0) return;
                float scale = w / Screen.width;   // panel units per screen pixel
                root.style.paddingLeft = sa.xMin * scale;
                root.style.paddingRight = (Screen.width - sa.xMax) * scale;
                root.style.paddingTop = (Screen.height - sa.yMax) * scale;
                root.style.paddingBottom = sa.yMin * scale;
            });
        }

        void SetScreen(VisualElement v)
        {
            screen?.RemoveFromHierarchy();
            screen = v;
            v.style.flexGrow = 1;
            root.Add(v);
        }

        static VisualElement Div(string cls, VisualElement parent = null)
        {
            var v = new VisualElement();
            v.AddToClassList(cls);
            parent?.Add(v);
            return v;
        }

        static Label Text(string t, string cls, VisualElement parent)
        {
            var l = new Label(t);
            l.AddToClassList(cls);
            parent.Add(l);
            return l;
        }

        static Button Btn(string text, Action a, string cls = null)
        {
            var b = new Button(a) { text = text };
            b.AddToClassList("r-btn");
            if (cls != null) b.AddToClassList(cls);
            return b;
        }

        // ================================================================== connect

        void ShowConnect(bool autoConnect)
        {
            var page = new ScrollView(ScrollViewMode.Vertical);   // the saved-server list can be long on a phone
            page.AddToClassList("r-page");
            var card = Div("r-card", page);
            Text("UniBlocks", "r-title", card);
            var verRow = Div("r-head", card);
            Text(UniBlocksInfo.DisplayVersion, "r-sub", verRow);
            verRow.Add(new VisualElement { style = { flexGrow = 1 } });
            Button themeBtn = null;
            themeBtn = Btn(L.T("테마: ") + UniTheme.Label(UniTheme.Current), () =>
            {
                UniTheme.Cycle();
                themeBtn.text = L.T("테마: ") + UniTheme.Label(UniTheme.Current);
            });
            verRow.Add(themeBtn);
            verRow.Add(Btn(L.SwitchLabel, L.Toggle));
            Text(L.T("서버 Unity에서 Window ▸ UniBlocks Remote를 켜고, 거기 나온 주소와 토큰을 넣으세요. ") +
                 L.T("이 기기와 서버가 같은 Tailscale 네트워크에 있어야 해요."), "r-help", card);

            var last = SavedServers.Last;
            var address = new TextField(L.T("주소 (예: 100.64.1.2:7878)")) { value = last?.address ?? "" };
            address.AddToClassList("r-field");
            var token = new TextField(L.T("토큰 (예: ABCDE-FGHJK-…)")) { value = last?.token ?? "" };
            token.AddToClassList("r-field");

            var message = new Label();
            message.AddToClassList("r-error");
            var go = Btn(L.T("연결"), null, "primary");
            VisualElement serverList = null;

            void Start(string a, string t)
            {
                address.value = a;
                token.value = t;
                message.text = L.T("연결하는 중…");
                go.SetEnabled(false);
                serverList?.SetEnabled(false);
                Connect(a, t, err =>
                {
                    go.SetEnabled(true);
                    serverList?.SetEnabled(true);
                    message.text = err ?? "";
                });
            }
            go.clicked += () => Start(address.value, token.value);

            // saved servers: one tap to connect
            var saved = SavedServers.All();
            if (saved.Count > 0)
            {
                Text(L.T("저장된 서버"), "r-section", card);
                serverList = Div("r-servers", card);
                foreach (var s in saved)
                {
                    var row = Div("r-server", serverList);
                    var info = Div("r-server-info", row);
                    Text(string.IsNullOrEmpty(s.name) ? s.address : s.name, "r-file-name", info);
                    if (!string.IsNullOrEmpty(s.name)) Text(s.address, "r-file-dir", info);
                    var srv = s;
                    info.RegisterCallback<ClickEvent>(_ => Start(srv.address, srv.token));
                    row.Add(Btn(L.T("연결"), () => Start(srv.address, srv.token), "primary"));
                    row.Add(Btn(L.T("빼기"), () =>
                    {
                        SavedServers.Forget(srv.address);
                        ShowConnect(false);
                    }));
                }
                Text(L.T("새 서버"), "r-section", card);
            }

            card.Add(address);
            card.Add(token);
            card.Add(message);
            card.Add(go);
            SetScreen(page);

            // (not while the automatic test drives the app: it connects by itself)
            if (autoConnect && last != null && !Environment.GetCommandLineArgs().Contains("-bcauto")) Start(last.address, last.token);
        }

        /// <summary>Back to the connect screen (the server stays in the saved list).</summary>
        public void Disconnect() { client = null; ShowConnect(false); }

        public void Connect(string address, string token, Action<string> failed)
        {
            if (string.IsNullOrWhiteSpace(address) || string.IsNullOrWhiteSpace(token)) { failed(L.T("주소와 토큰을 모두 넣으세요")); return; }
            var c = new BridgeClient(address, token);
            c.GetHello((h, err) =>
            {
                if (err != null) { failed(err); return; }
                if (h.name != "UniBlocksBridge") { failed(L.T("UniBlocks 서버가 아니에요")); return; }
                if (h.version != UniBlocksInfo.Protocol)
                {
                    string server = string.IsNullOrEmpty(h.app) ? L.T("예전 버전") : "v" + h.app;
                    failed(L.F("서버의 UniBlocks({0})와 앱({1})이 서로 맞지 않아요. 같은 버전으로 맞춰 주세요.", server, UniBlocksInfo.DisplayVersion));
                    return;
                }
                SavedServers.Remember(h.project, address, token);
                client = c;
                hello = h;
                ShowFiles();
            });
        }

        // ================================================================== files

        void ShowFiles()
        {
            var page = Div("r-page");
            var head = Div("r-head", page);
            Text(hello.project, "r-title", head);
            Text(L.F("Unity {0} · 서버 UniBlocks v{1}", hello.unity, hello.app), "r-sub", head);
            head.Add(new VisualElement { style = { flexGrow = 1 } });
            if (editor != null) head.Add(Btn(L.T("편집 중인 스크립트로"), () => ShowEditor()));
            head.Add(Btn(L.T("실행 화면"), ShowRun));
            head.Add(Btn(L.T("빌드"), ShowBuild));
            head.Add(Btn(L.T("새 스크립트"), () =>
            {
                ShowEditor(false);
                editor.ConfirmDiscard(() => editor.NewDocument(true));
            }, "primary"));
            head.Add(Btn(L.T("연결 끊기"), Disconnect));

            var search = new TextField(L.T("찾기"));
            search.AddToClassList("r-search");
            page.Add(search);

            var shown = new List<string>();
            var list = new ListView(shown, 46, () =>
            {
                var item = Div("r-file");
                var name = Text("", "r-file-name", item);
                var dir = Text("", "r-file-dir", item);
                item.RegisterCallback<ClickEvent>(_ => { if (item.userData is string p) OpenFile(p); });
                return item;
            }, (e, i) =>
            {
                var p = shown[i];
                e.userData = p;
                int slash = p.LastIndexOf('/');
                e.Q<Label>(className: "r-file-name").text = p.Substring(slash + 1);
                e.Q<Label>(className: "r-file-dir").text = p.Substring(0, Math.Max(0, slash));
            });
            list.AddToClassList("r-list");
            list.selectionType = SelectionType.None;
            page.Add(list);
            var message = Text(L.T("목록을 받는 중…"), "r-help", page);

            void Filter()
            {
                var q = search.value.Trim();
                shown.Clear();
                shown.AddRange(q.Length == 0 ? files : files.Where(f => f.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0));
                list.Rebuild();
                message.text = files.Count == 0 ? "" : shown.Count == 0 ? L.T("찾는 스크립트가 없어요") : "";
            }
            search.RegisterValueChangedCallback(_ => Filter());
            SetScreen(page);

            client.GetFiles((fl, err) =>
            {
                if (err != null) { message.text = err; return; }
                files = fl.files;
                message.text = files.Count == 0 ? L.T("Assets 안에 .cs 파일이 없어요") : "";
                Filter();
            });
        }

        public void OpenFile(string path)
        {
            void Load()
            {
                client.GetFile(path, (text, hash, err) =>
                {
                    if (err != null) { Toast(err); return; }
                    ShowEditor(false);
                    if (editor.LoadText(path, text))
                    {
                        baseHashes[path] = hash;
                        RefreshStatus();
                    }
                });
            }
            if (editor != null && editor.Dirty) { ShowEditor(false); editor.ConfirmDiscard(Load); }
            else Load();
        }

        void Toast(string msg)
        {
            if (editor != null && editor.parent != null) editor.Popups.Toast(msg);
            else Debug.Log(msg);
        }

        // ================================================================== editor

        void ShowEditor(bool show = true)
        {
            if (editor == null)
            {
                editor = new BlockEditorView(this, editorState, editorStyle, codeFont, compact: true);
                playButton = Btn(L.T("▶ 실행"), TogglePlay);
                playButton.AddToClassList("btn");
                statusLabel = new Label();
                statusLabel.AddToClassList("r-status");
                statusLabel.RegisterCallback<ClickEvent>(_ => RefreshStatus(true));
                editor.ToolbarExtras.Add(statusLabel);
                editor.ToolbarExtras.Add(playButton);
                var view = Btn(L.T("화면"), ShowRun);
                view.AddToClassList("btn");
                editor.ToolbarExtras.Add(view);
            }
            if (editor.parent == null || screen != editor) SetScreen(editor);
        }

        // ================================================================== run view and builds

        public void ShowRun()
        {
            if (client == null) return;
            returnTo = screen == editor ? (VisualElement)editor : null;
            runView = new RunView(client, BackFromSubScreen, OpenScriptAt);
            SetScreen(runView);
        }

        public void ShowBuild()
        {
            if (client == null) return;
            returnTo = screen == editor ? (VisualElement)editor : null;
            buildView = new BuildView(client, BackFromSubScreen);
            SetScreen(buildView);
        }

        void BackFromSubScreen()
        {
            runView = null;
            buildView = null;
            if (returnTo == editor && editor != null) ShowEditor();
            else ShowFiles();
        }

        void OpenScriptAt(string file, int line)
        {
            OpenFile(file);
            // OpenFile loads asynchronously; say where the message came from once the editor is up
            StartCoroutine(After(1.2f, () =>
            {
                if (editor != null && editor.FilePath == file)
                    editor.ShowInfo(new[] { L.F("{0} {1}번째 줄에서 난 로그예요. C# 코드 보기에서 그 줄을 찾아보세요.", file, line) });
            }));
        }

        void TogglePlay()
        {
            bool want = !serverPlaying;
            client.SetPlaying(want, err =>
            {
                if (err != null) { editor.Popups.Toast(err); return; }
                editor.Popups.Toast(want ? L.T("서버에서 실행을 시작했어요") : L.T("서버에서 실행을 멈췄어요"));
                serverPlaying = want;
                UpdatePlayButton();
                nextPoll = Time.unscaledTime + 2f;
            });
        }

        void UpdatePlayButton()
        {
            if (playButton != null) playButton.text = serverPlaying ? L.T("■ 정지") : L.T("▶ 실행");
        }

        // ================================================================== IBlockHost

        public void Browse(BlockEditorView view) => ShowFiles();

        public void ChooseSavePath(BlockEditorView view, string className, Action<string> chosen) =>
            view.Popups.Prompt(L.T("서버에 저장할 경로"), "Assets/Scripts/" + className + ".cs", p =>
            {
                p = p.Replace('\\', '/').Trim();
                if (!p.StartsWith("Assets/")) { view.Popups.Toast(L.T("Assets/ 안에만 저장할 수 있어요")); chosen(null); return; }
                chosen(p);
            });

        public void Write(BlockEditorView view, string path, string text, Action<bool, string> done)
        {
            baseHashes.TryGetValue(path, out var baseHash);
            client.PutFile(path, text, baseHash, (saved, err, code) =>
            {
                if (err == null)
                {
                    baseHashes[path] = saved.hash;
                    if (!files.Contains(path)) files.Add(path);
                    done(true, L.T("저장했어요. 서버에서 컴파일하는 중…"));
                    WatchCompile(saved.seq);
                    return;
                }
                if (code == 0)
                {
                    // no answer: a big project may be compiling/reloading. The write may still have happened,
                    // so ask for the file until the server answers and compare it with what we sent
                    view.Popups.Toast(L.T("서버가 바빠요. 저장됐는지 확인하는 중…"));
                    Reconcile(path, BridgeClient.HashOf(text), Time.unscaledTime + 150f, done);
                    return;
                }
                if (code == 409 && baseHash != null)
                {
                    done(false, null);
                    view.Popups.Confirm(err + L.T("\n지금 블록으로 서버 파일을 덮어쓸까요?"), L.T("덮어쓰기"), () =>
                        client.GetFile(path, (_, hash, e2) =>
                        {
                            if (e2 != null) { view.Popups.Toast(e2); return; }
                            baseHashes[path] = hash;
                            view.Save();
                        }));
                    return;
                }
                done(false, err);
            });
        }

        void Reconcile(string path, string sentHash, float until, Action<bool, string> done)
        {
            client.GetFile(path, (_, hash, err) =>
            {
                if (err == null)
                {
                    if (hash == sentHash)
                    {
                        baseHashes[path] = hash;
                        if (!files.Contains(path)) files.Add(path);
                        done(true, L.T("저장됐어요. 서버에서 컴파일하는 중…"));
                        WatchCompile(0);
                    }
                    else done(false, L.T("서버에 저장되지 않았어요. 다시 저장해 보세요."));
                    return;
                }
                if (Time.unscaledTime > until) { done(false, L.T("서버가 답하지 않아요: ") + err); return; }
                StartCoroutine(After(3f, () => Reconcile(path, sentHash, until, done)));
            });
        }

        static System.Collections.IEnumerator After(float seconds, Action a)
        {
            yield return new WaitForSecondsRealtime(seconds);
            a();
        }

        public bool CanAttach => false;
        public void Attach(BlockEditorView view) { }
        public void TitleChanged(string title) { }

        // ================================================================== compile status

        /// <summary>Follows the server until save number <paramref name="seq"/> is compiled; 0 = until every save is.</summary>
        void WatchCompile(int seq)
        {
            watching = true;
            watchingSeq = seq <= 0 ? 0 : Math.Max(watchingSeq, seq);
            // a big project needs compile + script reload (can take over a minute)
            watchUntil = Time.unscaledTime + 300f;
            nextPoll = Time.unscaledTime + 0.8f;
            SetStatus(L.T("● 컴파일 중…"), "busy");
        }

        void RefreshStatus(bool announce = false)
        {
            if (client == null || pollBusy) return;
            pollBusy = true;
            client.GetStatus((s, err) =>
            {
                pollBusy = false;
                if (err != null)
                {
                    // the server reloads its scripts after a good compile and is briefly unreachable
                    if (watching && Time.unscaledTime < watchUntil) { nextPoll = Time.unscaledTime + 1.5f; SetStatus(L.T("● 서버 응답 기다리는 중…"), "busy"); return; }
                    SetStatus(L.T("● 연결 끊김"), "bad");
                    if (announce) editor?.Popups.Toast(err);
                    return;
                }
                serverPlaying = s.playing;
                UpdatePlayButton();
                // the counters restart when the server's editor restarts: then wait for all saves instead
                int target = watchingSeq == 0 || s.nextSeq < watchingSeq ? s.nextSeq : watchingSeq;
                bool settled = s.settledSeq >= target && !s.compiling && !s.updating;
                if (watching && !settled)
                {
                    if (Time.unscaledTime < watchUntil) { nextPoll = Time.unscaledTime + 0.8f; SetStatus(L.T("● 컴파일 중…"), "busy"); return; }
                    SetStatus(L.T("● 컴파일 결과를 모름"), "bad");
                    watching = false;
                    watchingSeq = 0;
                    return;
                }
                bool justFinished = watching;
                watching = false;
                watchingSeq = 0;
                ShowResult(s, justFinished || announce);
            });
        }

        void ShowResult(BridgeClient.Status s, bool announce)
        {
            if (!s.failed && s.errors.Count == 0)
            {
                SetStatus(L.T("● 컴파일 성공"), "good");
                if (announce) { editor.Popups.Toast(L.T("서버에서 컴파일까지 끝났어요")); editor.ShowInfo(Array.Empty<string>()); }
                return;
            }
            var mine = editor.FilePath;
            var lines = new List<string>();
            var errs = s.errors.OrderByDescending(e => e.file == mine).Take(8).ToList();
            lines.Add(errs.Count == 0
                ? L.T("서버 프로젝트에 컴파일 오류가 있어요 (자세한 내용은 서버 Unity 콘솔)")
                : L.F("서버에서 컴파일 오류 {0}개:", s.errors.Count));
            foreach (var e in errs)
            {
                var msg = e.message;
                int cut = msg.IndexOf("): ", StringComparison.Ordinal);
                if (cut >= 0) msg = msg.Substring(cut + 3);
                lines.Add(L.F("{0} {1}번째 줄: {2}", e.file, e.line, msg));
            }
            SetStatus(L.F("● 오류 {0}개", Math.Max(1, s.errors.Count)), "bad");
            if (announce) editor.ShowInfo(lines);
        }

        void SetStatus(string text, string kind)
        {
            if (statusLabel == null) return;
            statusLabel.text = text;
            statusLabel.EnableInClassList("good", kind == "good");
            statusLabel.EnableInClassList("busy", kind == "busy");
            statusLabel.EnableInClassList("bad", kind == "bad");
        }

        void Update()
        {
            if (watching && Time.unscaledTime >= nextPoll) RefreshStatus();
            if (Input.GetKeyDown(KeyCode.Escape)) Back();
        }

        void Back()
        {
            if (editor != null && editor.Popups.IsOpen) { editor.Popups.Close(); return; }
            if ((runView != null && screen == runView) || (buildView != null && screen == buildView)) { BackFromSubScreen(); return; }
            if (screen == editor && client != null) { ShowFiles(); return; }
            if (client != null) { client = null; ShowConnect(false); return; }
            Application.Quit();
        }
    }
}
