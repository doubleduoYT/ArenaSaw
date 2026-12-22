using System;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UIElements;

namespace UniBlocks.Remote
{
    /// <summary>
    /// The "빌드" screen: asks the server's Unity to build the game for Android or Windows, follows the build log,
    /// downloads the result and (on Android) opens the system installer for the APK.
    /// </summary>
    public class BuildView : VisualElement
    {
        readonly BridgeClient client;
        readonly Label stateLabel, detailLabel, progressLabel;
        readonly Button androidButton, windowsButton, downloadButton;
        readonly ScrollView logList;
        readonly VisualElement progressBar, progressFill;
        BridgeClient.BuildState state;
        int logAfter;
        bool polling, downloading;
        float nextPoll;
        float barTarget = -1f, barShown;   // the bar glides toward the last reported progress between polls
        float lastEta = -1f, etaAt;
        UnityWebRequest download;

        public BuildView(BridgeClient client, Action back)
        {
            this.client = client;
            AddToClassList("r-page");
            style.flexGrow = 1;

            var head = Div("r-head", this);
            head.Add(Btn(L.T("← 뒤로"), () => back()));
            Text(L.T("빌드"), "r-title", head);
            head.Add(new VisualElement { style = { flexGrow = 1 } });
            androidButton = Btn(L.T("Android 빌드 (APK)"), () => Start("android"), "primary");
            windowsButton = Btn(L.T("Windows 빌드 (zip)"), () => Start("windows"));
            head.Add(androidButton);
            head.Add(windowsButton);

            var card = Div("build-card", this);
            stateLabel = Text(L.T("빌드 상태를 읽는 중…"), "build-state", card);
            detailLabel = Text("", "r-help", card);
            progressBar = Div("build-progress", card);
            progressFill = Div("build-progress-fill", progressBar);
            progressBar.style.display = DisplayStyle.None;
            progressLabel = Text("", "build-progress-text", card);
            progressLabel.style.display = DisplayStyle.None;
            downloadButton = Btn(L.T("받기"), Download, "primary");
            downloadButton.style.display = DisplayStyle.None;
            card.Add(downloadButton);
            Text(L.T("빌드하는 동안 서버의 Unity는 다른 일을 못 해요. 실행 중이면 먼저 멈춰 주세요. ") +
                 L.T("빌드 설정(장면 목록, 아이콘, 패키지 이름)은 서버 Unity의 Build Settings / Player Settings를 그대로 써요."), "r-help", card);

            Text(L.T("빌드 로그"), "build-log-title", this);
            logList = new ScrollView(ScrollViewMode.Vertical);
            logList.AddToClassList("build-log");
            Add(logList);

            schedule.Execute(Tick).Every(100);
        }

        void Tick()
        {
            if (panel == null) return;
            if (download != null && !download.isDone)
            {
                float p = download.downloadProgress;
                progressBar.style.display = DisplayStyle.Flex;
                progressFill.style.width = Length.Percent(p * 100f);
                detailLabel.text = L.F("받는 중… {0:0}%", p * 100f);
            }
            else if (barTarget >= 0f)
            {
                barShown = Mathf.Lerp(barShown, barTarget, 0.25f);
                if (Mathf.Abs(barShown - barTarget) < 0.001f) barShown = barTarget;
                progressFill.style.width = Length.Percent(barShown * 100f);
                if (state != null && state.pv > 0) progressLabel.text = ProgressText(state);
            }
            if (!polling && Time.unscaledTime >= nextPoll) Poll();
        }

        void Poll()
        {
            polling = true;
            client.GetBuild((b, err) =>
            {
                polling = false;
                bool busy = b != null && (b.state == "queued" || b.state == "running");
                nextPoll = Time.unscaledTime + (busy ? 1f : 3f);
                if (err != null)
                {
                    // the editor is blocked while it builds and may not answer for a while
                    stateLabel.text = state != null && (state.state == "running" || state.state == "queued") ? L.T("빌드 중… (서버가 바빠요)") : L.T("서버에 닿지 않아요");
                    return;
                }
                Show(b);
                if (busy || b.state == "failed") FollowLog(b.logFrom);
            });
        }

        void Show(BridgeClient.BuildState b)
        {
            state = b;
            bool busy = b.state == "queued" || b.state == "running";
            androidButton.SetEnabled(!busy && !downloading);
            windowsButton.SetEnabled(!busy && !downloading);
            string target = b.target == "android" ? "Android" : b.target == "windows" ? "Windows" : "";
            stateLabel.text = b.state switch
            {
                "queued" or "running" => L.F("● {0} 빌드 중… {1:0}초", target, b.seconds),
                "succeeded" => L.F("● {0} 빌드 완료 ({1:0.0} MB, {2:0}초)", target, b.size / (1024 * 1024.0), b.seconds),
                "failed" => L.F("● {0} 빌드 실패", target),
                _ => L.T("아직 빌드한 적이 없어요")
            };
            stateLabel.EnableInClassList("good", b.state == "succeeded");
            stateLabel.EnableInClassList("bad", b.state == "failed");
            stateLabel.EnableInClassList("busy", busy);
            if (!downloading) detailLabel.text = b.state == "failed" ? b.message : "";
            progressBar.style.display = busy ? DisplayStyle.Flex : DisplayStyle.None;
            progressLabel.style.display = busy && b.pv > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (busy && b.pv > 0)
            {
                if (barTarget < 0f) barShown = b.progress;
                barTarget = b.progress;
                if (b.eta >= 0f) { lastEta = b.eta; etaAt = Time.unscaledTime; }
            }
            else
            {
                barTarget = -1f;
                lastEta = -1f;
                // a server before v0.9.0 sends no progress: a moving bar
                if (busy) progressFill.style.width = Length.Percent(Mathf.Repeat(b.seconds * 8f, 100f));
            }
            downloadButton.style.display = b.state == "succeeded" && !downloading ? DisplayStyle.Flex : DisplayStyle.None;
            downloadButton.text = b.target == "android" && Application.platform == RuntimePlatform.Android ? L.T("받아서 설치하기") : L.T("받기");
        }

        string ProgressText(BridgeClient.BuildState b)
        {
            string text = L.F("{0:0}% · {1}", barShown * 100f, b.stage ?? "");
            if (lastEta >= 0f)
            {
                float left = Mathf.Max(0f, lastEta - (Time.unscaledTime - etaAt));
                text += " · " + (left < 60f ? L.F("약 {0:0}초 남음", Mathf.Max(1f, left)) : L.F("약 {0}분 {1:00}초 남음", (int)(left / 60f), (int)(left % 60f)));
            }
            if (b.guess) text += L.T(" (첫 빌드라 대략이에요)");
            return text;
        }

        void Start(string target)
        {
            logList.Clear();
            client.StartBuild(target, (b, err) =>
            {
                if (err != null) { detailLabel.text = err; return; }
                logAfter = b.logFrom - 1;
                Show(b);
                nextPoll = Time.unscaledTime + 1f;
            });
        }

        void FollowLog(int from)
        {
            if (logAfter < from - 1) logAfter = from - 1;
            client.GetLogs(logAfter, (logs, err) =>
            {
                if (err != null || logs == null) return;
                foreach (var e in logs.entries)
                {
                    logAfter = Math.Max(logAfter, e.seq);
                    var first = e.message ?? "";
                    int nl = first.IndexOf('\n');
                    if (nl >= 0) first = first.Substring(0, nl);
                    var row = Text(first, "build-log-row", logList);
                    row.AddToClassList(e.type);
                }
                while (logList.contentContainer.childCount > 400) logList.contentContainer.RemoveAt(0);
                if (logs.entries.Count > 0) logList.schedule.Execute(() => logList.scrollOffset = new Vector2(0, float.MaxValue)).StartingIn(30);
            });
        }

        void Download()
        {
            if (state == null || string.IsNullOrEmpty(state.file)) return;
            string name = Path.GetFileName(state.file);
            string dir = Path.Combine(Application.persistentDataPath, "Builds");
            Directory.CreateDirectory(dir);
            foreach (var old in Directory.GetFiles(dir)) { try { File.Delete(old); } catch { } }   // keep only the newest
            string path = Path.Combine(dir, name);
            downloading = true;
            downloadButton.style.display = DisplayStyle.None;
            detailLabel.text = L.T("받는 중…");
            download = client.DownloadBuild(path, err =>
            {
                downloading = false;
                download = null;
                progressBar.style.display = DisplayStyle.None;
                if (err != null) { detailLabel.text = err; Show(state); return; }
                detailLabel.text = L.T("받았어요: ") + path;
                Show(state);
                if (path.EndsWith(".apk") && Application.platform == RuntimePlatform.Android)
                {
                    var e = ApkInstaller.Install(path);
                    detailLabel.text = e ?? L.T("설치 화면을 열었어요. '설치'를 누르세요. (처음이면 '이 출처 허용'을 켜야 해요)");
                }
                else if (Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor)
                    Application.OpenURL("file:///" + dir.Replace('\\', '/'));
            });
        }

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

    /// <summary>
    /// Opens Android's package installer for a downloaded APK. Needs the ApkProvider content provider and the
    /// REQUEST_INSTALL_PACKAGES permission, which the UniBlocks app adds (Assets/RemoteApp/Plugins/Android).
    /// </summary>
    public static class ApkInstaller
    {
        public static string Install(string path)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                using var provider = new AndroidJavaClass("com.hgsoft.unity.blocks.ApkProvider");
                provider.CallStatic("install", activity, path);
                return null;
            }
            catch (Exception e) { return L.T("설치 화면을 열지 못했어요: ") + e.Message; }
#else
            return L.T("APK 설치는 Android에서만 돼요");
#endif
        }
    }
}
