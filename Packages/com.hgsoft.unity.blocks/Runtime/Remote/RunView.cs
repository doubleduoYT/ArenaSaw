using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UIElements;

namespace UniBlocks.Remote
{
    /// <summary>
    /// The "실행 화면" screen of the app: the server's Game view streamed live, play / pause / stop,
    /// the console log, and optional touch controls (stick, look pad, buttons) sent to UniBlocks.Input.RemoteInput.
    /// </summary>
    public class RunView : VisualElement
    {
        readonly BridgeClient client;
        readonly Action back;
        readonly Action<string, int> openScript;

        // ---- live view
        readonly Image image;
        readonly Label placeholder, fpsLabel, stateLabel;
        Texture2D frameTex;
        int frameSeq = -1;
        bool frameBusy, playing, paused, statusBusy;
        float nextFrameAt, nextStatusAt;
        int framesThisSecond;
        float fpsWindowStart;

        // ---- buttons
        readonly Button playButton, pauseButton, controlsButton, logButton;

        // ---- log
        readonly VisualElement logPanel;
        readonly ScrollView logList;
        int logAfter;
        bool logBusy;
        float nextLogAt;
        int unseenErrors;
        const int MaxLogRows = 300;
        static readonly Regex StackFile = new Regex(@"\(at (Assets/[^:]+\.cs):(\d+)\)");

        // ---- touch controls
        readonly VisualElement controls, stickZone, lookZone, buttonBox, stickBase, stickKnob;
        Vector2 move, lookAccum;
        readonly HashSet<string> held = new HashSet<string>();
        readonly List<string> pressed = new List<string>();
        readonly HashSet<string> toggled = new HashSet<string>();
        bool inputBusy;
        ControlLayout layout = ControlLayout.Default();
        float nextInputAt;
        const float StickRadius = 70f, LookSensitivity = 0.16f;

        // ---- for automated tests of the app
        public int FramesReceived { get; private set; }
        public bool IsPlaying => playing;
        public Texture2D LastFrame => frameTex;
        public void PressPlay() => TogglePlay();
        public void ShowControls(bool on) { if ((controls.style.display == DisplayStyle.Flex) != on) ToggleControls(); }
        public void ShowLog(bool on) { if ((logPanel.style.display == DisplayStyle.Flex) != on) ToggleLog(); }
        public void SimulateStick(Vector2 v) => move = v;
        public void SimulateLook(Vector2 degrees) => lookAccum += degrees;
        public void SimulateTap(string button) => pressed.Add(button);

        public RunView(BridgeClient client, Action back, Action<string, int> openScript)
        {
            this.client = client;
            this.back = back;
            this.openScript = openScript;
            AddToClassList("run");
            style.flexGrow = 1;

            // top bar
            var bar = Div("run-bar", this);
            bar.Add(Btn(L.T("← 뒤로"), () => back()));
            Text(L.T("실행 화면"), "run-title", bar);
            stateLabel = Text("", "run-state", bar);
            fpsLabel = Text("", "run-fps", bar);
            bar.Add(new VisualElement { style = { flexGrow = 1 } });
            playButton = Btn(L.T("▶ 실행"), TogglePlay, "primary");
            pauseButton = Btn(L.T("일시정지"), TogglePause);
            controlsButton = Btn(L.T("조작 켜기"), ToggleControls);
            logButton = Btn(L.T("로그"), ToggleLog);
            bar.Add(playButton);
            bar.Add(pauseButton);
            bar.Add(controlsButton);
            bar.Add(logButton);

            var body = Div("run-body", this);
            var viewport = Div("run-viewport", body);
            image = new Image { scaleMode = ScaleMode.ScaleToFit };
            image.AddToClassList("run-image");
            viewport.Add(image);
            placeholder = Text(L.T("서버에 연결하는 중…"), "run-placeholder", viewport);

            // touch controls over the picture
            controls = Div("run-controls", viewport);
            controls.style.display = DisplayStyle.None;
            stickZone = Div("run-stick-zone", controls);
            stickBase = Div("run-stick-base", stickZone);
            stickKnob = Div("run-stick-knob", stickBase);
            stickBase.style.visibility = Visibility.Hidden;
            lookZone = Div("run-look-zone", controls);
            Text(L.T("여기를 끌어서 둘러보기"), "run-look-hint", lookZone);
            buttonBox = Div("run-buttons", controls);
            ApplyLayout(layout);
            // the buttons are set per project in the server's Window ▸ UniBlocks Remote
            client.GetControls(ApplyLayout);
            SetupStick(stickZone);
            SetupLook(lookZone);

            // log panel
            logPanel = Div("run-log", body);
            logPanel.style.display = DisplayStyle.None;
            var logHead = Div("run-log-head", logPanel);
            Text(L.T("콘솔 로그"), "run-log-title", logHead);
            logHead.Add(new VisualElement { style = { flexGrow = 1 } });
            logHead.Add(Btn(L.T("지우기"), () => { logList.Clear(); unseenErrors = 0; UpdateLogButton(); }));
            logList = new ScrollView(ScrollViewMode.Vertical);
            logList.AddToClassList("run-log-list");
            logPanel.Add(logList);

            schedule.Execute(Tick).Every(16);
            RegisterCallback<DetachFromPanelEvent>(_ => ReleaseControls());
            UpdateButtons();
        }

        // ================================================================== loop

        void Tick()
        {
            if (panel == null) return;
            float now = Time.unscaledTime;
            if (!statusBusy && now >= nextStatusAt) PollStatus();
            if (playing && !frameBusy && now >= nextFrameAt) PollFrame();
            if (!logBusy && now >= nextLogAt) PollLogs();
            if (controls.style.display == DisplayStyle.Flex && !inputBusy && now >= nextInputAt) SendInput();
            if (now - fpsWindowStart >= 1f)
            {
                fpsLabel.text = playing && framesThisSecond > 0 ? framesThisSecond + " fps" : "";
                framesThisSecond = 0;
                fpsWindowStart = now;
            }
        }

        void PollStatus()
        {
            statusBusy = true;
            client.GetStatus((s, err) =>
            {
                statusBusy = false;
                nextStatusAt = Time.unscaledTime + 1f;
                if (err != null) { stateLabel.text = L.T("● 연결 끊김"); SetPlaceholder(err); return; }
                bool wasPlaying = playing;
                playing = s.playing;
                paused = s.paused;
                stateLabel.text = s.compiling || s.updating ? L.T("● 컴파일 중") : playing ? (paused ? L.T("● 일시정지") : L.T("● 실행 중")) : L.T("● 멈춤");
                if (!playing) SetPlaceholder(s.compiling || s.updating ? L.T("서버에서 컴파일하는 중이에요") : L.T("실행 중이 아니에요. ▶ 실행을 눌러 보세요."));
                else if (!wasPlaying) SetPlaceholder(L.T("화면을 받는 중…"));
                UpdateButtons();
            });
        }

        void PollFrame()
        {
            frameBusy = true;
            // ask for a picture shaped like the space it is shown in
            var area = image.parent.contentRect;
            float aspect = area.width > 10 && area.height > 10 ? area.width / area.height : 16f / 9f;
            int fw = 1024, fh = Mathf.Clamp(Mathf.RoundToInt(fw / aspect), 200, 1024);
            client.GetFrame(fw, fh, 60, frameSeq, (bytes, seq, err) =>
            {
                frameBusy = false;
                if (err != null || bytes == null)
                {
                    nextFrameAt = Time.unscaledTime + 0.4f;
                    if (err != null && err.Contains(L.T("실행 중이 아니에요"))) { playing = false; UpdateButtons(); }
                    return;
                }
                frameTex ??= new Texture2D(2, 2, TextureFormat.RGB24, false);
                if (frameTex.LoadImage(bytes, false))
                {
                    image.image = frameTex;
                    image.MarkDirtyRepaint();
                    placeholder.style.display = DisplayStyle.None;
                    framesThisSecond++;
                    FramesReceived++;
                }
                frameSeq = seq;
                nextFrameAt = Time.unscaledTime + 1f / 30f;
            });
        }

        void SetPlaceholder(string text)
        {
            placeholder.text = text;
            placeholder.style.display = DisplayStyle.Flex;
            if (!playing) image.image = null;
        }

        void UpdateButtons()
        {
            playButton.text = playing ? L.T("■ 정지") : L.T("▶ 실행");
            pauseButton.text = paused ? L.T("계속") : L.T("일시정지");
            pauseButton.SetEnabled(playing);
            controlsButton.text = controls.style.display == DisplayStyle.Flex ? L.T("조작 끄기") : L.T("조작 켜기");
        }

        void TogglePlay()
        {
            bool want = !playing;
            playButton.SetEnabled(false);
            client.SetPlaying(want, err =>
            {
                playButton.SetEnabled(true);
                if (err != null) { SetPlaceholder(err); return; }
                playing = want;
                if (!want) { paused = false; SetPlaceholder(L.T("실행을 멈췄어요")); }
                else SetPlaceholder(L.T("실행을 시작하는 중…"));
                nextStatusAt = Time.unscaledTime + 1.5f;
                UpdateButtons();
            });
        }

        void TogglePause()
        {
            bool want = !paused;
            client.SetPaused(want, err =>
            {
                if (err != null) return;
                paused = want;
                UpdateButtons();
            });
        }

        // ================================================================== log

        void ToggleLog()
        {
            bool show = logPanel.style.display == DisplayStyle.None;
            logPanel.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (show) { unseenErrors = 0; UpdateLogButton(); }
        }

        void UpdateLogButton() => logButton.text = unseenErrors > 0 ? L.F("로그 (오류 {0})", unseenErrors) : L.T("로그");

        void PollLogs()
        {
            logBusy = true;
            client.GetLogs(logAfter, (logs, err) =>
            {
                logBusy = false;
                nextLogAt = Time.unscaledTime + 1f;
                if (err != null || logs == null) return;
                // the server's editor restarted: its numbers start again
                if (logs.last < logAfter) { logAfter = 0; return; }
                bool atBottom = logList.verticalScroller.value >= logList.verticalScroller.highValue - 5;
                foreach (var e in logs.entries)
                {
                    AddLogRow(e);
                    logAfter = Math.Max(logAfter, e.seq);
                    if (e.type == "error" && logPanel.style.display == DisplayStyle.None) unseenErrors++;
                }
                if (logs.entries.Count > 0)
                {
                    while (logList.contentContainer.childCount > MaxLogRows) logList.contentContainer.RemoveAt(0);
                    UpdateLogButton();
                    if (atBottom) logList.schedule.Execute(() => logList.scrollOffset = new Vector2(0, float.MaxValue)).StartingIn(30);
                }
                if (logs.last > logAfter) nextLogAt = Time.unscaledTime + 0.1f;   // more waiting
            });
        }

        void AddLogRow(BridgeClient.LogEntry e)
        {
            var row = Div("run-log-row", logList);
            row.AddToClassList(e.type);
            string first = e.message ?? "";
            int nl = first.IndexOf('\n');
            if (nl >= 0) first = first.Substring(0, nl);
            Text(first, "run-log-msg", row);
            Label detail = null;
            row.RegisterCallback<ClickEvent>(_ =>
            {
                if (detail != null) { detail.RemoveFromHierarchy(); detail = null; row.Q(className: "run-log-open")?.RemoveFromHierarchy(); return; }
                detail = Text((e.message ?? "") + "\n" + (e.stack ?? ""), "run-log-detail", row);
                var m = StackFile.Match(e.stack ?? "");
                if (!m.Success) m = StackFile.Match(e.message ?? "");
                if (m.Success && openScript != null)
                {
                    string file = m.Groups[1].Value;
                    int line = int.Parse(m.Groups[2].Value);
                    var open = Btn(L.F("{0} {1}번째 줄 열기", System.IO.Path.GetFileName(file), line), () => openScript(file, line));
                    open.AddToClassList("run-log-open");
                    row.Add(open);
                }
            });
        }

        // ================================================================== touch controls

        void ToggleControls()
        {
            bool show = controls.style.display == DisplayStyle.None;
            controls.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (!show) ReleaseControls();
            UpdateButtons();
        }

        void ReleaseControls()
        {
            move = Vector2.zero;
            held.Clear();
            toggled.Clear();
            controls.Query(className: "run-pad-button").ForEach(b => b.RemoveFromClassList("on"));
            stickBase.style.visibility = Visibility.Hidden;
        }

        void SetupStick(VisualElement zone)
        {
            int pointer = -1;
            Vector2 origin = default;
            zone.RegisterCallback<PointerDownEvent>(e =>
            {
                if (pointer >= 0) return;
                pointer = e.pointerId;
                zone.CapturePointer(pointer);
                origin = e.localPosition;
                stickBase.style.left = origin.x - StickRadius;
                stickBase.style.top = origin.y - StickRadius;
                stickBase.style.visibility = Visibility.Visible;
                SetKnob(Vector2.zero);
            });
            zone.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (e.pointerId != pointer) return;
                var d = Vector2.ClampMagnitude((Vector2)e.localPosition - origin, StickRadius);
                SetKnob(d);
                move = new Vector2(d.x / StickRadius, -d.y / StickRadius);
            });
            void End(int id)
            {
                if (id != pointer) return;
                zone.ReleasePointer(pointer);
                pointer = -1;
                move = Vector2.zero;
                stickBase.style.visibility = Visibility.Hidden;
            }
            zone.RegisterCallback<PointerUpEvent>(e => End(e.pointerId));
            zone.RegisterCallback<PointerCancelEvent>(e => End(e.pointerId));
        }

        void SetKnob(Vector2 d)
        {
            stickKnob.style.left = StickRadius + d.x - 28;
            stickKnob.style.top = StickRadius + d.y - 28;
        }

        void SetupLook(VisualElement zone)
        {
            int pointer = -1;
            Vector2 last = default;
            zone.RegisterCallback<PointerDownEvent>(e =>
            {
                if (pointer >= 0) return;
                pointer = e.pointerId;
                zone.CapturePointer(pointer);
                last = e.position;
            });
            zone.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (e.pointerId != pointer) return;
                Vector2 p = e.position;
                lookAccum += (p - last) * LookSensitivity;
                last = p;
            });
            void End(int id)
            {
                if (id != pointer) return;
                zone.ReleasePointer(pointer);
                pointer = -1;
            }
            zone.RegisterCallback<PointerUpEvent>(e => End(e.pointerId));
            zone.RegisterCallback<PointerCancelEvent>(e => End(e.pointerId));
        }

        /// <summary>Shows the stick, look area and buttons the project asked for.</summary>
        public void ApplyLayout(ControlLayout l)
        {
            ReleaseControls();
            layout = l ?? ControlLayout.Default();
            stickZone.style.display = layout.stick ? DisplayStyle.Flex : DisplayStyle.None;
            lookZone.style.visibility = layout.look ? Visibility.Visible : Visibility.Hidden;
            buttonBox.Clear();
            foreach (var b in layout.buttons)
            {
                if (b.toggle) ToggleButton(buttonBox, ControlLayout.LabelFor(b), b.id);
                else HoldButton(buttonBox, ControlLayout.LabelFor(b), b.id);
            }
        }

        public IReadOnlyList<ControlLayout.Button> Buttons => layout.buttons;

        void ToggleButton(VisualElement parent, string label, string name)
        {
            var b = Div("run-pad-button", parent);
            Text(label, "run-pad-label", b);
            b.RegisterCallback<PointerDownEvent>(e =>
            {
                bool on = toggled.Add(name);
                if (!on) toggled.Remove(name);
                b.EnableInClassList("on", on);
                if (on) { held.Add(name); pressed.Add(name); } else held.Remove(name);
                e.StopPropagation();
            });
        }

        void HoldButton(VisualElement parent, string label, string name)
        {
            var b = Div("run-pad-button", parent);
            Text(label, "run-pad-label", b);
            int pointer = -1;
            b.RegisterCallback<PointerDownEvent>(e =>
            {
                if (pointer >= 0) return;
                pointer = e.pointerId;
                b.CapturePointer(pointer);
                held.Add(name);
                pressed.Add(name);
                b.AddToClassList("on");
                e.StopPropagation();
            });
            void End(int id)
            {
                if (id != pointer) return;
                b.ReleasePointer(pointer);
                pointer = -1;
                held.Remove(name);
                b.RemoveFromClassList("on");
            }
            b.RegisterCallback<PointerUpEvent>(e => End(e.pointerId));
            b.RegisterCallback<PointerCancelEvent>(e => End(e.pointerId));
        }

        void SendInput()
        {
            inputBusy = true;
            var state = new BridgeClient.InputState
            {
                mx = move.x, my = move.y, lx = lookAccum.x, ly = lookAccum.y,
                held = string.Join(",", held), pressed = string.Join(",", pressed)
            };
            lookAccum = Vector2.zero;
            pressed.Clear();
            client.SendInput(state, _ => { inputBusy = false; nextInputAt = Time.unscaledTime + 0.04f; });
        }

        // ================================================================== helpers

        static VisualElement Div(string cls, VisualElement parent)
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
    }
}
