using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UIElements;

namespace UniBlocks.UI
{
    public class SlotRef
    {
        public BlockView Owner;
        public int Arg;
        public VisualElement Elem;
    }

    /// <summary>A vertical run of statement blocks (a script, or the inside of a C block).</summary>
    public class StackView : VisualElement
    {
        public readonly List<Block> List;
        public readonly List<BlockView> Views = new List<BlockView>();
        public Script Script;
        public BlockView OwnerBlock;

        public StackView(List<Block> list, BlockEditorView app, bool readOnly)
        {
            List = list;
            AddToClassList("stack");
            style.flexDirection = FlexDirection.Column;
            style.alignItems = Align.FlexStart;
            foreach (var b in list)
            {
                var v = new BlockView(b, app, readOnly) { ParentStack = this };
                Views.Add(v);
                Add(v);
            }
        }
    }

    /// <summary>Draws one block (and its nested blocks) with Painter2D, Entry style.</summary>
    public class BlockView : VisualElement
    {
        public const float NX = 14, NW = 18, NH = 4, ARM = 18, FOOT = 16, MOUTH_MIN = 22;

        public readonly Block Block;
        public readonly BlockEditorView App;
        public readonly bool ReadOnly;
        public bool InPalette;
        public StackView ParentStack;
        public BlockView ParentBlock;
        public int ParentArg;

        public readonly VisualElement Header;
        readonly List<VisualElement> mouths = new List<VisualElement>();
        readonly List<VisualElement> bars = new List<VisualElement>();
        public readonly List<SlotRef> Slots = new List<SlotRef>();

        readonly Color fill, stroke;
        static readonly Regex argRx = new Regex(@"%(\d)");

        public BlockView(Block b, BlockEditorView app, bool readOnly)
        {
            Block = b; App = app; ReadOnly = readOnly;
            b.SyncArgs();
            var def = b.Def;
            fill = def.Cat.Color;
            stroke = def.Cat.Dark;

            AddToClassList("block");
            AddToClassList("shape-" + def.Shape.ToString().ToLowerInvariant());
            if (def == UnityBlocks.RawStatement || def == UnityBlocks.RawExpression || def == UnityBlocks.RawMember)
                AddToClassList("raw");
            style.flexDirection = FlexDirection.Column;
            style.alignSelf = Align.FlexStart;
            style.alignItems = Align.FlexStart;

            Header = Row(TemplateText(def));
            Header.AddToClassList("header");
            Add(Header);

            for (int m = 0; m < def.MouthCount; m++)
            {
                var mouth = new VisualElement { pickingMode = PickingMode.Ignore };
                mouth.AddToClassList("mouth");
                mouth.style.marginLeft = ARM;
                mouth.style.minHeight = MOUTH_MIN;
                mouth.Add(new StackView(b.Stacks[m], app, readOnly) { OwnerBlock = this });
                Add(mouth);
                mouths.Add(mouth);

                VisualElement bar;
                if (m == 0 && def.Shape == BlockShape.CElse)
                {
                    bar = Row(L.T(def.ElseLabel ?? "아니면"));
                    bar.AddToClassList("else-row");
                }
                else
                {
                    bar = new VisualElement();
                    bar.AddToClassList("foot");
                    bar.style.height = FOOT;
                }
                Add(bar);
                bars.Add(bar);
            }

            generateVisualContent += Draw;
            RegisterCallback<GeometryChangedEvent>(_ => MarkDirtyRepaint());
            RegisterCallback<PointerDownEvent>(e => App.Drag.OnPointerDown(this, e));
        }

        VisualElement Row(string template)
        {
            var row = new VisualElement();
            row.AddToClassList("row");
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.alignSelf = Align.FlexStart;
            int last = 0;
            foreach (Match mt in argRx.Matches(template))
            {
                AddText(row, template.Substring(last, mt.Index - last));
                int i = int.Parse(mt.Groups[1].Value) - 1;
                if (i >= 0 && i < Block.Args.Length) row.Add(MakeArg(i));
                last = mt.Index + mt.Length;
            }
            AddText(row, template.Substring(last));
            return row;
        }

        void AddText(VisualElement row, string s)
        {
            s = s.Trim();
            if (s.Length == 0) return;
            var l = new Label(s) { pickingMode = PickingMode.Ignore };
            l.AddToClassList("block-label");
            row.Add(l);
        }

        VisualElement MakeArg(int i)
        {
            var spec = Block.Def.Args[i];
            var val = Block.Args[i];
            var slot = new VisualElement();
            slot.AddToClassList("slot");
            Slots.Add(new SlotRef { Owner = this, Arg = i, Elem = slot });

            if (val is Block nb)
            {
                slot.Add(new BlockView(nb, App, ReadOnly) { ParentBlock = this, ParentArg = i });
                return slot;
            }

            switch (spec.Kind)
            {
                case ArgKind.Number:
                case ArgKind.Text:
                case ArgKind.Code:
                case ArgKind.Ident:
                {
                    bool code = spec.Kind == ArgKind.Code || spec.Kind == ArgKind.Ident;
                    string text = val as string ?? "";
                    if (ReadOnly)
                    {
                        var l = new Label(Short(text)) { pickingMode = PickingMode.Ignore };
                        l.AddToClassList(code ? "code-pill" : "pill");
                        slot.Add(l);
                    }
                    else
                    {
                        bool multi = Block.Def == UnityBlocks.RawStatement || Block.Def == UnityBlocks.RawMember;
                        var tf = new TextField { value = text, multiline = multi };
                        tf.AddToClassList(code ? "code-field" : "pill-field");
                        tf.AddToClassList("field");
                        tf.RegisterValueChangedCallback(e => { Block.Args[i] = e.newValue; App.CodeChanged(); });
                        tf.RegisterCallback<FocusOutEvent>(_ => App.Commit());
                        slot.Add(tf);
                    }
                    break;
                }

                case ArgKind.Dropdown:
                {
                    var l = new Label(spec.LabelFor(val as string, App.Doc) + "  ▼");
                    l.AddToClassList("dropdown");
                    l.style.backgroundColor = Color.Lerp(fill, Color.black, 0.18f);
                    if (!ReadOnly)
                    {
                        l.AddToClassList("field");
                        l.RegisterCallback<PointerUpEvent>(e =>
                        {
                            if (e.button != 0) return;
                            App.Popups.Menu(l, spec.Options(App.Doc), v =>
                            {
                                Block.Args[i] = v;
                                l.text = spec.LabelFor(v, App.Doc) + "  ▼";
                                App.ModelChanged();
                            });
                        });
                    }
                    else l.pickingMode = PickingMode.Ignore;
                    slot.Add(l);
                    break;
                }

                case ArgKind.Boolean:
                    slot.Add(new BoolSlot(Color.Lerp(fill, Color.black, 0.22f)));
                    break;
            }
            return slot;
        }

        static string Short(string s)
        {
            s = (s ?? "").Replace("\n", " ");
            return s.Length > 40 ? s.Substring(0, 38) + "…" : s;
        }

        // ------------------------------------------------------------------ hit testing

        float BarWidth => Mathf.Max(Header.layout.width, ARM + NX + NW + 30);

        public override bool ContainsPoint(Vector2 p)
        {
            if (Block.Def.MouthCount == 0) return base.ContainsPoint(p);
            if (p.x < 0 || p.y < 0 || p.x > BarWidth || p.y > layout.height) return false;
            foreach (var m in mouths)
                if (p.y >= m.layout.y && p.y <= m.layout.yMax && p.x > ARM) return false;
            return true;
        }

        // ------------------------------------------------------------------ drawing

        void Draw(MeshGenerationContext mgc)
        {
            float w = layout.width, h = layout.height;
            if (float.IsNaN(w) || w <= 0) return;
            var p = mgc.painter2D;
            p.fillColor = fill;
            p.strokeColor = stroke;
            p.lineWidth = 1f;
            p.lineJoin = LineJoin.Round;
            p.BeginPath();
            switch (Block.Def.Shape)
            {
                case BlockShape.Reporter: Pill(p, w, h); break;
                case BlockShape.Boolean: Hex(p, w, h); break;
                case BlockShape.Hat: HatPath(p, w, h); break;
                case BlockShape.Command: CommandPath(p, w, h); break;
                default: CPath(p, BarWidth, h); break;
            }
            p.ClosePath();
            p.Fill();
            p.Stroke();
        }

        bool HasNext => !Block.Def.Terminal;

        static void TopEdge(Painter2D p, float x0, float y, float x1)
        {
            p.LineTo(new Vector2(x0 + NX, y));
            p.LineTo(new Vector2(x0 + NX + NH, y + NH));
            p.LineTo(new Vector2(x0 + NX + NW - NH, y + NH));
            p.LineTo(new Vector2(x0 + NX + NW, y));
            p.LineTo(new Vector2(x1, y));
        }

        static void BottomEdge(Painter2D p, float y, float x0, bool bump)
        {
            if (bump)
            {
                p.LineTo(new Vector2(x0 + NX + NW, y));
                p.LineTo(new Vector2(x0 + NX + NW - NH, y + NH));
                p.LineTo(new Vector2(x0 + NX + NH, y + NH));
                p.LineTo(new Vector2(x0 + NX, y));
            }
            p.LineTo(new Vector2(x0, y));
        }

        void CommandPath(Painter2D p, float w, float h)
        {
            p.MoveTo(new Vector2(0, 0));
            TopEdge(p, 0, 0, w);
            p.LineTo(new Vector2(w, h));
            BottomEdge(p, h, 0, HasNext);
        }

        void HatPath(Painter2D p, float w, float h)
        {
            p.MoveTo(new Vector2(0, 16));
            p.BezierCurveTo(new Vector2(0, 4), new Vector2(8, 0), new Vector2(26, 0));
            p.LineTo(new Vector2(w - 8, 0));
            p.BezierCurveTo(new Vector2(w - 2, 0), new Vector2(w, 2), new Vector2(w, 8));
            p.LineTo(new Vector2(w, h));
            BottomEdge(p, h, 0, true);
        }

        void CPath(Painter2D p, float w, float h)
        {
            p.MoveTo(new Vector2(0, 0));
            TopEdge(p, 0, 0, w);
            for (int i = 0; i < mouths.Count; i++)
            {
                var m = mouths[i].layout;
                p.LineTo(new Vector2(w, m.y));
                BottomEdge(p, m.y, ARM, true);
                p.LineTo(new Vector2(ARM, m.yMax));
                TopEdge(p, ARM, m.yMax, w);
                p.LineTo(new Vector2(w, bars[i].layout.yMax));
            }
            p.LineTo(new Vector2(w, h));
            BottomEdge(p, h, 0, HasNext);
        }

        const float K = 0.5523f;

        public static void Pill(Painter2D p, float w, float h)
        {
            float r = h / 2, k = r * K;
            p.MoveTo(new Vector2(r, 0));
            p.LineTo(new Vector2(w - r, 0));
            p.BezierCurveTo(new Vector2(w - r + k, 0), new Vector2(w, r - k), new Vector2(w, r));
            p.BezierCurveTo(new Vector2(w, r + k), new Vector2(w - r + k, h), new Vector2(w - r, h));
            p.LineTo(new Vector2(r, h));
            p.BezierCurveTo(new Vector2(r - k, h), new Vector2(0, r + k), new Vector2(0, r));
            p.BezierCurveTo(new Vector2(0, r - k), new Vector2(r - k, 0), new Vector2(r, 0));
        }

        public static void Hex(Painter2D p, float w, float h)
        {
            float r = h / 2;
            p.MoveTo(new Vector2(r, 0));
            p.LineTo(new Vector2(w - r, 0));
            p.LineTo(new Vector2(w, r));
            p.LineTo(new Vector2(w - r, h));
            p.LineTo(new Vector2(r, h));
            p.LineTo(new Vector2(0, r));
        }

        /// <summary>The block's label in the current language ("함수 정의하기  Jump(float)" keeps the signature).</summary>
        public static string TemplateText(BlockDef def)
        {
            var t = def.Template ?? def.Id;
            const string fnDef = "함수 정의하기";
            if (t.StartsWith(fnDef)) return L.T(fnDef) + t.Substring(fnDef.Length);
            if (t.StartsWith("새 ") && L.English) return "new " + t.Substring(2);   // "새 %1 ( %2, %3 )"
            return L.T(t);
        }
    }

    public class BoolSlot : VisualElement
    {
        readonly Color color;
        public BoolSlot(Color c)
        {
            color = c;
            AddToClassList("bool-slot");
            pickingMode = PickingMode.Ignore;
            generateVisualContent += mgc =>
            {
                float w = layout.width, h = layout.height;
                if (float.IsNaN(w) || w <= 0) return;
                var p = mgc.painter2D;
                p.fillColor = color;
                p.BeginPath();
                BlockView.Hex(p, w, h);
                p.ClosePath();
                p.Fill();
            };
        }
    }
}
