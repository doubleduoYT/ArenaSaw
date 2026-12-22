using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace UniBlocks.UI
{
    /// <summary>Category column plus the scrolling list of blocks for the chosen category.</summary>
    public class PaletteView : VisualElement
    {
        readonly BlockEditorView app;
        readonly ScrollView list;
        readonly Dictionary<Category, VisualElement> buttons = new Dictionary<Category, VisualElement>();
        public Category Selected { get; private set; }

        public PaletteView(BlockEditorView app)
        {
            this.app = app;
            AddToClassList("palette-pane");

            var bar = new ScrollView(ScrollViewMode.Vertical);
            bar.AddToClassList("category-bar");
            Add(bar);
            foreach (var c in UnityBlocks.Categories)
            {
                var cat = c;
                var btn = new VisualElement();
                btn.AddToClassList("category");
                var dot = new VisualElement();
                dot.AddToClassList("category-dot");
                dot.style.backgroundColor = c.Color;
                var name = new Label(L.T(c.Name));
                name.AddToClassList("category-name");
                btn.Add(dot);
                btn.Add(name);
                btn.RegisterCallback<ClickEvent>(_ => Select(cat));
                bar.Add(btn);
                buttons[c] = btn;
            }

            list = new ScrollView(ScrollViewMode.Vertical);
            list.AddToClassList("palette");
            Add(list);
            Select(UnityBlocks.Events);
        }

        public VisualElement ListArea => list;

        public void Select(Category c)
        {
            Selected = c;
            foreach (var kv in buttons)
            {
                kv.Value.EnableInClassList("selected", kv.Key == c);
                kv.Value.style.borderLeftColor = kv.Key == c ? kv.Key.Color : new StyleColor(Color.clear);
            }
            Rebuild();
        }

        public void Rebuild()
        {
            list.Clear();
            var c = Selected;
            if (c == null || app.Doc == null) return;

            if (c == UnityBlocks.Vars) { BuildVars(); return; }
            if (c == UnityBlocks.Funcs) { BuildFunctions(); return; }
            if (c == UnityBlocks.Events)
                list.Add(Note(L.T("같은 이벤트 블록이 여러 개면 한 메서드로 합쳐져요.")));
            if (c == UnityBlocks.Physics)
                list.Add(Note(L.T("'부딪힌 오브젝트' 블록은 충돌·트리거 이벤트 안에서만 쓸 수 있어요.")));
            if (c == UnityBlocks.Advanced)
                list.Add(Note(L.T("블록이 없는 코드는 C#으로 직접 쓰세요. 불러온 스크립트에서 블록으로 못 바꾼 코드도 여기 담겨요.")));

            foreach (var def in UnityBlocks.In(c)) AddBlock(new Block(def));
        }

        void BuildVars()
        {
            list.Add(ActionButton(L.T("+ 변수 만들기"), app.AddField));
            if (app.Doc.Fields.Count == 0)
            {
                list.Add(Note(L.T("변수를 만들면 인스펙터에 보이는 필드가 생기고, 여기에 변수 블록이 나와요.")));
                return;
            }
            foreach (var f in app.Doc.Fields)
            {
                var b = new Block(UnityBlocks.VarGet);
                b.Args[0] = f.Name;
                AddBlock(b);
            }
            list.Add(Note(L.T("값 바꾸기")));
            foreach (var id in new[] { "var_set", "var_add", "var_sub" })
            {
                var b = new Block(UnityBlocks.Get(id));
                b.Args[0] = app.Doc.Fields[0].Name;
                AddBlock(b);
            }
        }

        void BuildFunctions()
        {
            list.Add(ActionButton(L.T("+ 함수 만들기"), app.CreateFunction));
            if (app.Doc.Functions.Count == 0)
            {
                list.Add(Note(L.T("함수를 만들면 조립소에 '함수 정의하기' 블록이 생기고, 여기에 부르는 블록이 나와요.")));
                return;
            }
            foreach (var f in app.Doc.Functions)
            {
                list.Add(Note(FunctionDefs.Signature(f)));
                AddBlock(new Block(FunctionDefs.Call(f)));
                for (int i = 0; i < f.Params.Count; i++) AddBlock(new Block(FunctionDefs.Param(f, i)));
            }
        }

        void AddBlock(Block b)
        {
            var holder = new VisualElement();
            holder.AddToClassList("palette-item");
            holder.Add(new BlockView(b, app, true) { InPalette = true });
            list.Add(holder);
        }

        static Label Note(string t)
        {
            var l = new Label(t);
            l.AddToClassList("palette-note");
            return l;
        }

        static VisualElement ActionButton(string text, System.Action act)
        {
            var b = new Button(act) { text = text };
            b.AddToClassList("palette-button");
            return b;
        }
    }
}
