using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UniBlocks.Bridge
{
    /// <summary>Window ▸ UniBlocks 원격 연결: turn the bridge on/off and show the address and token for the app.</summary>
    public class BlockBridgeWindow : EditorWindow
    {
        [MenuItem("Window/UniBlocks Remote")]
        public static void Open()
        {
            var w = GetWindow<BlockBridgeWindow>();
            w.titleContent = new GUIContent(L.T("UniBlocks 원격 연결"));
            w.minSize = new Vector2(420, 300);
        }

        void OnEnable() => BlockBridge.Changed += Rebuild;
        void OnDisable() => BlockBridge.Changed -= Rebuild;
        void CreateGUI() => Rebuild();

        void Rebuild()
        {
            if (rootVisualElement == null) return;
            rootVisualElement.Clear();
            var scroll = new ScrollView(ScrollViewMode.Vertical) { style = { flexGrow = 1 } };
            rootVisualElement.Add(scroll);
            var root = scroll.contentContainer;
            root.style.paddingLeft = root.style.paddingRight = root.style.paddingTop = 12;
            root.style.paddingBottom = 12;
            var cfg = BlockBridge.Config;
            root.Add(Text(UniBlocksInfo.Name + " " + UniBlocksInfo.DisplayVersion, false));

            root.Add(Text(L.T("휴대폰 등 다른 기기의 UniBlocks 앱이 Tailscale이나 같은 Wi-Fi를 통해 이 프로젝트의 스크립트를 열고 저장할 수 있게 합니다. ") +
                          L.T("Assets/ 안의 .cs 파일만 읽고 쓸 수 있고, 토큰을 아는 기기만 접속할 수 있어요."), true));

            var on = new Toggle(L.T("원격 연결 켜기")) { value = cfg.enabled };
            on.RegisterValueChangedCallback(e =>
            {
                cfg.enabled = e.newValue;
                BlockBridge.SaveConfig();
                if (e.newValue) BlockBridge.Start(); else BlockBridge.Stop();
            });
            root.Add(on);

            // how the phone reaches this PC
            var modes = new System.Collections.Generic.List<string> { "tailscale", "lan", "localhost" };
            string ModeName(string m) => m == "lan" ? L.T("같은 Wi-Fi / LAN") : m == "localhost" ? L.T("이 PC에서만 (127.0.0.1, 시험용)") : L.T("Tailscale (어디서나, 암호화)");
            var network = new PopupField<string>(L.T("연결 방식"), modes, cfg.Network, ModeName, ModeName);
            network.RegisterValueChangedCallback(e =>
            {
                cfg.network = e.newValue;
                cfg.localhostOnly = false;
                BlockBridge.SaveConfig();
                if (cfg.enabled) BlockBridge.Start();
            });
            root.Add(network);
            if (cfg.Network == "lan")
                root.Add(Text(L.T("같은 Wi-Fi에서는 내용이 암호화되지 않아요. 집처럼 믿을 수 있는 네트워크에서만 쓰고, 카페 같은 공용 Wi-Fi에서는 Tailscale을 쓰세요."), true, new Color(0.85f, 0.55f, 0.1f)));

            var port = new IntegerField(L.T("포트")) { value = cfg.port, isDelayed = true };
            port.RegisterValueChangedCallback(e =>
            {
                if (e.newValue < 1024 || e.newValue > 65535) { port.SetValueWithoutNotify(cfg.port); return; }
                cfg.port = e.newValue;
                BlockBridge.SaveConfig();
                if (cfg.enabled) BlockBridge.Start();
            });
            root.Add(port);

            root.Add(Space());
            if (BlockBridge.Running)
            {
                root.Add(Text(L.T("● 켜져 있음"), false, new Color(0.2f, 0.65f, 0.3f)));
                root.Add(Copyable(L.T("앱에 넣을 주소"), BlockBridge.Address));
            }
            else if (cfg.enabled && !string.IsNullOrEmpty(BlockBridge.LastError))
                root.Add(Text("● " + BlockBridge.LastError, true, new Color(0.85f, 0.3f, 0.25f)));
            else
                root.Add(Text(L.T("● 꺼져 있음"), false, Color.gray));

            root.Add(Copyable(L.T("토큰"), cfg.token));
            var row = new VisualElement { style = { flexDirection = FlexDirection.Row, marginTop = 6 } };
            row.Add(new Button(() =>
            {
                if (!EditorUtility.DisplayDialog(L.T("UniBlocks 원격 연결"), L.T("토큰을 새로 만들면 지금 연결된 앱은 새 토큰을 다시 넣어야 해요."), L.T("새로 만들기"), L.T("취소"))) return;
                bool wasDefault = BlockBridge.DefaultToken == cfg.token;
                cfg.token = BlockBridge.NewToken();
                if (wasDefault) BlockBridge.DefaultToken = cfg.token;
                BlockBridge.SaveConfig();
            }) { text = L.T("토큰 새로 만들기") });
            if (cfg.enabled && !BlockBridge.Running) row.Add(new Button(BlockBridge.Start) { text = L.T("다시 시도") });
            root.Add(row);

            // a token of your own: easy to type once, and the same on every project if you like
            root.Add(Space());
            var mine = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            var custom = new TextField(L.T("토큰 직접 정하기")) { value = "" };
            custom.style.flexGrow = 1;
            mine.Add(custom);
            var customError = Text("", true, new Color(0.85f, 0.3f, 0.25f));
            mine.Add(new Button(() =>
            {
                var t = custom.value.Trim();
                var err = BlockBridge.CheckToken(t);
                if (err != null) { customError.text = err; return; }
                if (t == cfg.token) { customError.text = ""; return; }
                if (!EditorUtility.DisplayDialog(L.T("UniBlocks 원격 연결"), L.T("토큰을 바꾸면 지금 연결된 앱은 새 토큰을 다시 넣어야 해요."), L.T("바꾸기"), L.T("취소"))) return;
                bool wasDefault = BlockBridge.DefaultToken == cfg.token;
                cfg.token = t;
                if (wasDefault) BlockBridge.DefaultToken = t;
                BlockBridge.SaveConfig();
            }) { text = L.T("적용") });
            root.Add(mine);
            root.Add(customError);
            root.Add(Text(L.T("영문, 숫자, - _ . 로 8글자 이상. 짧거나 뻔한 토큰은 Tailscale 안의 다른 기기가 맞힐 수도 있으니 조심하세요."), true, Color.gray));

            var useEverywhere = new Toggle(L.T("이 PC의 새 프로젝트에도 이 토큰 쓰기")) { value = BlockBridge.DefaultToken == cfg.token };
            useEverywhere.RegisterValueChangedCallback(e => BlockBridge.DefaultToken = e.newValue ? cfg.token : "");
            root.Add(useEverywhere);

            ControlsSection(root);

            root.Add(Space());
            root.Add(Text(L.T("앱에서 연결이 안 되면: Windows 방화벽이 Unity의 들어오는 연결을 막고 있을 수 있어요. ") +
                          L.T("처음 켤 때 나오는 방화벽 창에서 허용하거나, Tailscale 인터페이스에 대해 이 포트를 열어 주세요."), true, Color.gray));
        }

        // the touch buttons the app shows over the running game, for this project
        void ControlsSection(VisualElement root)
        {
            root.Add(Space());
            root.Add(Text(L.T("실행 화면 조작 버튼 (이 프로젝트)"), false));
            root.Add(Text(L.T("앱의 실행 화면에 나오는 버튼이에요. 게임 코드에서는 UniBlocks.Input.RemoteInput.GetButton(id)로 읽고, 왼쪽 스틱은 RemoteInput.Move, 오른쪽 끌기는 RemoteInput.LookDelta예요. ") +
                          L.T("ProjectSettings 폴더에 저장돼서 같은 프로젝트를 쓰는 사람과 함께 쓰여요."), true, Color.gray));
            var layout = BlockBridge.LoadControls();
            void Save() => BlockBridge.SaveControls(layout);

            var flags = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            var stick = new Toggle(L.T("이동 스틱")) { value = layout.stick };
            stick.RegisterValueChangedCallback(e => { layout.stick = e.newValue; Save(); });
            var look = new Toggle(L.T("끌어서 둘러보기")) { value = layout.look };
            look.style.marginLeft = 16;
            look.RegisterValueChangedCallback(e => { layout.look = e.newValue; Save(); });
            flags.Add(stick);
            flags.Add(look);
            root.Add(flags);

            foreach (var b in layout.buttons)
            {
                var button = b;
                var row = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, marginTop = 2 } };
                var id = new TextField { value = button.id, isDelayed = true, tooltip = L.T("게임에서 읽을 이름 (영문)") };
                id.style.width = 110;
                id.RegisterValueChangedCallback(e => { button.id = e.newValue.Trim(); Save(); });
                var label = new TextField { value = button.label, isDelayed = true, tooltip = L.T("버튼에 쓸 글자 (비우면 기본 이름)") };
                label.style.flexGrow = 1;
                label.RegisterValueChangedCallback(e => { button.label = e.newValue; Save(); });
                var toggle = new Toggle(L.T("켜고 끄기")) { value = button.toggle, tooltip = L.T("끄면 누르고 있는 동안만 눌린 것으로 쳐요") };
                toggle.style.marginLeft = 8;
                toggle.RegisterValueChangedCallback(e => { button.toggle = e.newValue; Save(); });
                row.Add(id);
                row.Add(label);
                row.Add(toggle);
                row.Add(new Button(() => { layout.buttons.Remove(button); Save(); }) { text = "✕" });
                root.Add(row);
            }
            var actions = new VisualElement { style = { flexDirection = FlexDirection.Row, marginTop = 4 } };
            if (layout.buttons.Count < 8)
                actions.Add(new Button(() =>
                {
                    int n = 1;
                    while (layout.buttons.Exists(x => x.id == "button" + n)) n++;
                    layout.buttons.Add(new ControlLayout.Button { id = "button" + n });
                    Save();
                }) { text = L.T("버튼 추가") });
            actions.Add(new Button(() => BlockBridge.SaveControls(ControlLayout.Default())) { text = L.T("기본값으로") });
            root.Add(actions);
        }

        static Label Text(string t, bool wrap, Color? color = null)
        {
            var l = new Label(t);
            if (wrap) l.style.whiteSpace = WhiteSpace.Normal;
            l.style.marginBottom = 6;
            if (color.HasValue) l.style.color = color.Value;
            return l;
        }

        static VisualElement Space() => new VisualElement { style = { height = 10 } };

        static VisualElement Copyable(string label, string value)
        {
            var row = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            var f = new TextField(label) { value = value, isReadOnly = true };
            f.style.flexGrow = 1;
            row.Add(f);
            row.Add(new Button(() => EditorGUIUtility.systemCopyBuffer = value) { text = L.T("복사") });
            return row;
        }
    }
}
