using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace UniBlocks.UI
{
    /// <summary>Dropdown menus, colour picker, text prompt and toast, drawn in an overlay layer.</summary>
    public class Popups
    {
        readonly VisualElement layer;
        VisualElement current;
        Label toast;
        IVisualElementScheduledItem toastHide;


        public Popups(VisualElement layer) { this.layer = layer; }

        public bool IsOpen => current != null;

        public void Close()
        {
            current?.RemoveFromHierarchy();
            current = null;
        }

        VisualElement Shade()
        {
            Close();
            var shade = new VisualElement();
            shade.AddToClassList("popup-shade");
            shade.style.position = Position.Absolute;
            shade.style.left = 0; shade.style.top = 0; shade.style.right = 0; shade.style.bottom = 0;
            shade.RegisterCallback<PointerDownEvent>(e => { if (e.target == shade) Close(); });
            layer.Add(shade);
            current = shade;
            return shade;
        }

        VisualElement Box(VisualElement shade, Vector2 panelPos)
        {
            var box = new VisualElement();
            box.AddToClassList("popup");
            box.style.position = Position.Absolute;
            var local = layer.WorldToLocal(panelPos);
            box.style.left = local.x;
            box.style.top = local.y;
            shade.Add(box);
            // keep on screen once measured
            box.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                var r = box.layout;
                var lr = layer.layout;
                if (r.xMax > lr.width) box.style.left = Mathf.Max(0, lr.width - r.width - 4);
                if (r.yMax > lr.height) box.style.top = Mathf.Max(0, lr.height - r.height - 4);
            });
            return box;
        }

        public void Menu(VisualElement anchor, List<Opt> options, Action<string> pick)
        {
            var shade = Shade();
            var b = anchor.worldBound;
            var box = Box(shade, new Vector2(b.x, b.yMax + 2));
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.maxHeight = 320;
            box.Add(scroll);
            if (options.Count == 0)
            {
                var empty = new Label(L.T("항목이 없어요"));
                empty.AddToClassList("popup-empty");
                scroll.Add(empty);
            }
            foreach (var o in options)
            {
                var item = new Label(L.T(o.Label));
                item.AddToClassList("popup-item");
                var val = o.Value;
                item.RegisterCallback<PointerUpEvent>(e => { Close(); pick(val); });
                scroll.Add(item);
            }
        }

        public void Actions(Vector2 panelPos, List<(string label, Action act)> items)
        {
            var shade = Shade();
            var box = Box(shade, panelPos);
            foreach (var (label, act) in items)
            {
                var item = new Label(label);
                item.AddToClassList("popup-item");
                item.RegisterCallback<PointerUpEvent>(e => { Close(); act(); });
                box.Add(item);
            }
        }


        public void Prompt(string title, string initial, Action<string> ok)
        {
            var shade = Shade();
            shade.AddToClassList("modal");
            var box = new VisualElement();
            box.AddToClassList("dialog");
            var t = new Label(title);
            t.AddToClassList("dialog-title");
            var field = new TextField { value = initial ?? "" };
            field.AddToClassList("dialog-field");
            var row = new VisualElement();
            row.AddToClassList("dialog-buttons");
            void Submit()
            {
                var v = field.value.Trim();
                Close();
                if (v.Length > 0) ok(v);
            }
            var cancel = new Button(Close) { text = L.T("취소") };
            cancel.AddToClassList("btn");
            var okb = new Button(Submit) { text = L.T("확인") };
            okb.AddToClassList("btn");
            okb.AddToClassList("primary");
            field.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) Submit();
                else if (e.keyCode == KeyCode.Escape) Close();
            }, TrickleDown.TrickleDown);
            row.Add(cancel); row.Add(okb);
            box.Add(t); box.Add(field); box.Add(row);
            shade.Add(box);
            field.schedule.Execute(() => field.Focus()).ExecuteLater(30);
        }

        /// <summary>A yes/cancel dialog; <paramref name="yes"/> runs only on the first button.</summary>
        public void Confirm(string text, string yesLabel, Action yes) => Dialog(text, yesLabel, L.T("취소"), yes);

        /// <summary>A message with one OK button.</summary>
        public void Alert(string text) => Dialog(text, L.T("확인"), null, null);

        void Dialog(string text, string okLabel, string cancelLabel, Action ok)
        {
            var shade = Shade();
            shade.AddToClassList("modal");
            var box = new VisualElement();
            box.AddToClassList("dialog");
            var t = new Label(text);
            t.AddToClassList("dialog-title");
            t.style.whiteSpace = WhiteSpace.Normal;
            var row = new VisualElement();
            row.AddToClassList("dialog-buttons");
            if (cancelLabel != null)
            {
                var cancel = new Button(Close) { text = cancelLabel };
                cancel.AddToClassList("btn");
                row.Add(cancel);
            }
            var okb = new Button(() => { Close(); ok?.Invoke(); }) { text = okLabel };
            okb.AddToClassList("btn");
            okb.AddToClassList("primary");
            row.Add(okb);
            box.Add(t); box.Add(row);
            shade.Add(box);
        }

        public void Toast(string msg)
        {
            if (toast == null)
            {
                toast = new Label { pickingMode = PickingMode.Ignore };
                toast.AddToClassList("toast");
                layer.Add(toast);
            }
            toast.text = msg;
            toast.style.display = DisplayStyle.Flex;
            toast.BringToFront();
            toastHide?.Pause();
            toastHide = toast.schedule.Execute(() => toast.style.display = DisplayStyle.None);
            toastHide.ExecuteLater(1800);
        }
    }
}
