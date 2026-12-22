using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace UniBlocks.UI
{
    /// <summary>The block assembly area: a pannable canvas holding the document's scripts.</summary>
    public class BoardView : VisualElement
    {
        readonly BlockEditorView app;
        public readonly VisualElement Canvas;
        Vector2 pan = new Vector2(30, 30);

        bool panning;
        Vector2 panStart, panOrigin;
        int panPointer = -1;
        IVisualElementScheduledItem longPress;

        public BoardView(BlockEditorView app)
        {
            this.app = app;
            AddToClassList("board");
            style.overflow = Overflow.Hidden;
            generateVisualContent += DrawGrid;

            Canvas = new VisualElement { pickingMode = PickingMode.Ignore };
            Canvas.AddToClassList("board-canvas");
            Canvas.style.position = Position.Absolute;
            Add(Canvas);
            ApplyPan();

            RegisterCallback<PointerDownEvent>(OnDown);
            RegisterCallback<PointerMoveEvent>(OnMove);
            RegisterCallback<PointerUpEvent>(OnUp);
            RegisterCallback<WheelEvent>(e =>
            {
                Vector2 d = e.delta;
                if (e.shiftKey) d = new Vector2(d.y, d.x);
                pan -= d * 20f;
                ApplyPan();
                e.StopPropagation();
            });
        }

        void ApplyPan()
        {
            Canvas.style.left = pan.x;
            Canvas.style.top = pan.y;
            MarkDirtyRepaint();
        }

        void DrawGrid(MeshGenerationContext mgc)
        {
            var r = contentRect;
            if (r.width <= 0) return;
            var p = mgc.painter2D;
            p.fillColor = UniTheme.IsDark ? new Color(1, 1, 1, 0.07f) : new Color(0, 0, 0, 0.09f);
            const float step = 24f;
            float ox = Mathf.Repeat(pan.x, step), oy = Mathf.Repeat(pan.y, step);
            p.BeginPath();
            for (float y = oy; y < r.height; y += step)
                for (float x = ox; x < r.width; x += step)
                {
                    p.MoveTo(new Vector2(x - 1, y - 1));
                    p.LineTo(new Vector2(x + 1, y - 1));
                    p.LineTo(new Vector2(x + 1, y + 1));
                    p.LineTo(new Vector2(x - 1, y + 1));
                    p.ClosePath();
                }
            p.Fill();
        }

        public void Rebuild()
        {
            Canvas.Clear();
            if (app.Doc == null) return;
            foreach (var s in app.Doc.Scripts)
            {
                var sv = new StackView(s.Blocks, app, false) { Script = s };
                sv.style.position = Position.Absolute;
                sv.style.left = s.Pos.x;
                sv.style.top = s.Pos.y;
                Canvas.Add(sv);
            }
        }

        public void ResetView()
        {
            pan = new Vector2(30, 30);
            ApplyPan();
        }

        /// <summary>Where a new script should go so it is visible: a little inside the current view.</summary>
        public Vector2 VisibleSpot()
        {
            float maxY = -pan.y + 20;
            foreach (var child in Canvas.Children())
                if (child is StackView sv && sv.Script != null)
                {
                    float h = float.IsNaN(sv.layout.height) ? 60 : sv.layout.height;
                    if (sv.Script.Pos.x < -pan.x + 300) maxY = Mathf.Max(maxY, sv.Script.Pos.y + h + 30);
                }
            return new Vector2(-pan.x + 20, maxY);
        }

        /// <summary>Lines the scripts up in columns, using their real sizes.</summary>
        public void Tidy()
        {
            if (app.Doc == null) return;
            float x = 0, y = 0, colW = 0;
            float maxH = Mathf.Max(600, layout.height - 60);
            foreach (var child in Canvas.Children())
            {
                if (!(child is StackView s) || s.Script == null) continue;
                float h = float.IsNaN(s.layout.height) ? 60 : s.layout.height;
                float w = float.IsNaN(s.layout.width) ? 200 : s.layout.width;
                if (y > 0 && y + h > maxH) { x += colW + 40; y = 0; colW = 0; }
                s.Script.Pos = new Vector2(x, y);
                y += h + 30;
                colW = Mathf.Max(colW, w);
            }
            ResetView();
            Rebuild();
        }

        void OpenMenu(Vector2 pos)
        {
            app.Popups.Actions(pos, new List<(string, System.Action)>
            {
                (L.T("코드 정리하기"), Tidy),
                (L.T("화면 처음 위치로"), ResetView),
                (L.T("이벤트 없이 떨어진 블록 지우기"), () =>
                {
                    app.Doc.Scripts.RemoveAll(s => s.Blocks.Count == 0 || s.Blocks[0].Def.Shape != BlockShape.Hat && s.Blocks[0].Def != UnityBlocks.RawMember);
                    Rebuild();
                    app.ModelChanged();
                })
            });
        }

        void OnDown(PointerDownEvent e)
        {
            if (e.target != this) return;
            if (e.button == 1) { OpenMenu(e.position); return; }
            var menuPos = (Vector2)e.position;
            longPress?.Pause();
            longPress = schedule.Execute(() =>
            {
                if (!panning || Vector2.Distance(pan, panOrigin) > 6) return;
                panning = false;
                this.ReleasePointer(panPointer);
                OpenMenu(menuPos);
            });
            longPress.ExecuteLater(650);
            panning = true;
            panStart = e.position;
            panOrigin = pan;
            panPointer = e.pointerId;
            this.CapturePointer(panPointer);
        }

        void OnMove(PointerMoveEvent e)
        {
            if (!panning || e.pointerId != panPointer) return;
            pan = panOrigin + ((Vector2)e.position - panStart);
            ApplyPan();
        }

        void OnUp(PointerUpEvent e)
        {
            if (!panning || e.pointerId != panPointer) return;
            panning = false;
            longPress?.Pause();
            this.ReleasePointer(panPointer);
        }
    }
}
