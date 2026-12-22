using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace UniBlocks.UI
{
    /// <summary>Picks blocks up from the palette or board, shows where they will snap, and drops them.</summary>
    public class DragController
    {
        readonly BlockEditorView app;
        readonly VisualElement layer;
        readonly VisualElement indicator;

        BlockView pending;
        Vector2 downPos;
        int pointerId = -1;
        IVisualElementScheduledItem longPress;

        List<Block> dragged;
        StackView floating;
        Vector2 grab;
        bool active;

        StackView snapStack; int snapIndex; bool snapTop;
        SlotRef snapSlot;

        const float StartDistance = 5, SnapDistance = 28;

        public DragController(BlockEditorView app, VisualElement layer)
        {
            this.app = app;
            this.layer = layer;
            indicator = new VisualElement { pickingMode = PickingMode.Ignore };
            indicator.AddToClassList("snap-indicator");
            indicator.style.position = Position.Absolute;
            indicator.style.display = DisplayStyle.None;
            layer.Add(indicator);
        }

        static bool InField(VisualElement t, VisualElement stop)
        {
            for (var e = t; e != null && e != stop; e = e.parent)
                if (e.ClassListContains("field")) return true;
            return false;
        }

        public void OnPointerDown(BlockView v, PointerDownEvent e)
        {
            if (active || pending != null) return;
            if (InField(e.target as VisualElement, v)) return;
            e.StopPropagation();
            if (e.button == 1)
            {
                if (!v.InPalette) app.BlockContextMenu(v, e.position);
                return;
            }
            if (e.button != 0) return;

            pending = v;
            downPos = e.position;
            pointerId = e.pointerId;
            var root = app.Root;
            root.CapturePointer(pointerId);
            root.RegisterCallback<PointerMoveEvent>(OnMove);
            root.RegisterCallback<PointerUpEvent>(OnUp);

            longPress?.Pause();
            if (!v.InPalette)
            {
                var pos = (Vector2)e.position;
                longPress = root.schedule.Execute(() =>
                {
                    if (active || pending != v) return;
                    Release();
                    app.BlockContextMenu(v, pos);
                });
                longPress.ExecuteLater(650);
            }
        }

        void OnMove(PointerMoveEvent e)
        {
            if (e.pointerId != pointerId) return;
            Vector2 pos = e.position;
            if (!active)
            {
                if (pending == null || Vector2.Distance(pos, downPos) < StartDistance) return;
                Begin(pending, pos);
            }
            floating.style.left = pos.x - grab.x;
            floating.style.top = pos.y - grab.y;
            FindSnap(pos - grab);
        }

        void OnUp(PointerUpEvent e)
        {
            if (e.pointerId != pointerId) return;
            bool wasActive = active;
            Release();
            if (wasActive) Drop((Vector2)e.position - grab, e.position);
        }

        void Release()
        {
            longPress?.Pause();
            var root = app.Root;
            if (pointerId >= 0 && root.HasPointerCapture(pointerId)) root.ReleasePointer(pointerId);
            root.UnregisterCallback<PointerMoveEvent>(OnMove);
            root.UnregisterCallback<PointerUpEvent>(OnUp);
            pending = null;
            active = false;
            pointerId = -1;
        }

        void Begin(BlockView v, Vector2 pos)
        {
            active = true;
            longPress?.Pause();
            grab = downPos - v.worldBound.position;

            if (v.InPalette) dragged = new List<Block> { app.NewBlock(v.Block) };
            else if (v.ParentBlock != null)
            {
                v.ParentBlock.Block.ResetArg(v.ParentArg);
                dragged = new List<Block> { v.Block };
            }
            else
            {
                var l = v.ParentStack.List;
                int i = l.IndexOf(v.Block);
                dragged = l.GetRange(i, l.Count - i);
                l.RemoveRange(i, l.Count - i);
                var s = v.ParentStack.Script;
                if (s != null && l.Count == 0) app.Doc.Scripts.Remove(s);
            }
            app.Board.Rebuild();

            floating = new StackView(dragged, app, false) { pickingMode = PickingMode.Ignore };
            floating.AddToClassList("floating");
            floating.style.position = Position.Absolute;
            var local = layer.WorldToLocal(pos - grab);
            floating.style.left = local.x;
            floating.style.top = local.y;
            layer.Add(floating);
            indicator.BringToFront();
        }

        void ClearSnap()
        {
            snapStack = null; snapSlot = null; snapTop = false;
            indicator.style.display = DisplayStyle.None;
        }

        bool Accepts(BlockView owner, int arg, Block value)
        {
            if (owner.Block.Args[arg] is Block) return false;
            var kind = owner.Block.Def.Args[arg].Kind;
            if (kind == ArgKind.Dropdown || kind == ArgKind.Ident) return false;
            if (kind == ArgKind.Boolean)
            {
                if (value.Def.Shape == BlockShape.Boolean) return true;
                var t = CSharpGenerator.TypeOf(value, app.Doc);
                return t == CType.Bool || t == CType.Any;
            }
            return true;
        }

        void FindSnap(Vector2 topLeftPanel)
        {
            ClearSnap();
            float best = SnapDistance;
            var canvas = app.Board.Canvas;
            float dragH = floating.layout.height;
            if (float.IsNaN(dragH)) dragH = 0;

            if (dragged[0].Def.IsValue)
            {
                var leftMid = new Vector2(topLeftPanel.x, topLeftPanel.y + dragH / 2);
                foreach (var bv in canvas.Query<BlockView>().ToList())
                    foreach (var s in bv.Slots)
                    {
                        if (!Accepts(bv, s.Arg, dragged[0])) continue;
                        var r = s.Elem.worldBound;
                        float d = Vector2.Distance(leftMid, new Vector2(r.x, r.center.y));
                        if (d < best) { best = d; snapSlot = s; }
                    }
                if (snapSlot != null) ShowIndicator(snapSlot.Elem.worldBound, true);
                return;
            }

            if (dragged[0].Def.Shape == BlockShape.Hat || dragged[0].Def == UnityBlocks.RawMember) return;
            bool lastTerminal = dragged[dragged.Count - 1].Def.Terminal;

            foreach (var sv in canvas.Query<StackView>().ToList())
            {
                var L = sv.List;
                bool memberScript = L.Count > 0 && L[0].Def == UnityBlocks.RawMember;
                if (memberScript) continue;
                for (int i = 0; i <= L.Count; i++)
                {
                    Vector2 pt;
                    bool top = false;
                    if (i == 0)
                    {
                        if (sv.Script != null)
                        {
                            if (L.Count == 0 || L[0].Def.Shape == BlockShape.Hat || L[0].Def.IsValue || lastTerminal) continue;
                            pt = sv.worldBound.position - new Vector2(0, dragH);
                            top = true;
                        }
                        else
                        {
                            if (lastTerminal && L.Count > 0) continue;
                            pt = sv.worldBound.position;
                        }
                    }
                    else
                    {
                        var prev = sv.Views[i - 1];
                        if (prev.Block.Def.Terminal || prev.Block.Def.IsValue) continue;
                        if (lastTerminal && i < L.Count) continue;
                        pt = new Vector2(prev.worldBound.x, prev.worldBound.yMax);
                    }
                    float d = Vector2.Distance(pt, topLeftPanel);
                    if (d < best) { best = d; snapStack = sv; snapIndex = i; snapTop = top; }
                }
            }

            if (snapStack != null)
            {
                Vector2 at = snapTop || snapIndex == 0 ? snapStack.worldBound.position
                    : new Vector2(snapStack.Views[snapIndex - 1].worldBound.x, snapStack.Views[snapIndex - 1].worldBound.yMax);
                ShowIndicator(new Rect(at.x, at.y - 3, 90, 6), false);
            }
        }

        void ShowIndicator(Rect panelRect, bool slot)
        {
            var local = layer.WorldToLocal(panelRect.position);
            indicator.style.left = local.x;
            indicator.style.top = local.y;
            indicator.style.width = panelRect.width;
            indicator.style.height = panelRect.height;
            indicator.EnableInClassList("slot", slot);
            indicator.style.display = DisplayStyle.Flex;
        }

        void Drop(Vector2 topLeftPanel, Vector2 pointer)
        {
            floating.RemoveFromHierarchy();
            floating = null;
            indicator.style.display = DisplayStyle.None;

            if (!app.Board.worldBound.Contains(pointer))
            {
                // thrown back onto the palette: delete (a function's definition deletes the function)
                ClearSnap();
                var def = dragged[0];
                if (FunctionDefs.IsDefinition(def.Def)) app.DeleteFunction(def.Meta, false);
                dragged = null;
                app.Board.Rebuild();
                app.ModelChanged();
                return;
            }

            var canvas = app.Board.Canvas;
            if (snapSlot != null) snapSlot.Owner.Block.Args[snapSlot.Arg] = dragged[0];
            else if (snapStack != null)
            {
                snapStack.List.InsertRange(snapIndex, dragged);
                if (snapTop && snapStack.Script != null) snapStack.Script.Pos = canvas.WorldToLocal(topLeftPanel);
            }
            else app.Doc.Scripts.Add(new Script { Pos = canvas.WorldToLocal(topLeftPanel), Blocks = dragged });
            ClearSnap();
            dragged = null;
            app.Board.Rebuild();
            app.ModelChanged();
        }
    }
}
