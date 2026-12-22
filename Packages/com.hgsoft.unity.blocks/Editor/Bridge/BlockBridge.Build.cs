using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace UniBlocks.Bridge
{
    /// <summary>
    /// Building the project from the app:
    ///   POST /api/build?target=android|windows   start a build (the editor is busy until it ends)
    ///   GET  /api/build                          state of the current/last build
    ///   GET  /api/build/download                 the finished APK, or the Windows build as a zip
    /// Builds go to Builds/UniBlocks/&lt;target&gt;/ and only the latest one per target is kept.
    /// </summary>
    public static partial class BlockBridge
    {
        // free disk a build needs: IL2CPP + Gradle for Android take far more than a Windows (Mono) build
        static long MinFreeBytes(string target) => target == "android" ? 3L * 1024 * 1024 * 1024 : 1536L * 1024 * 1024;
        const string BuildRoot = "Builds/UniBlocks";

        [Serializable]
        public class BuildDto
        {
            public string state = "idle";   // idle, queued, running, succeeded, failed
            public string target, message, file;
            public long size;
            public int logFrom;             // first log number of this build, for following its log
            public float seconds;
            public int pv = 1;              // 1 = the fields below are filled (servers before v0.9.0 send 0)
            public float progress;          // 0..1, from the build's own steps (see BuildProgress)
            public float eta = -1f;         // seconds left, -1 = not known yet
            public string stage;            // what the build is doing now
            public bool guess;              // true on the first build of a target: shares are a default guess
        }

        static readonly object buildLock = new object();
        static L.Lang buildLang;   // build messages are written in the language of the app that started it
        static BuildDto build = new BuildDto();
        static DateTime buildStarted;

        static Response RouteBuild(Request r)
        {
            switch (r.Method + " " + r.Path)
            {
                case "POST /api/build":
                {
                    r.Query.TryGetValue("target", out var target);
                    target = (target ?? "").ToLowerInvariant();
                    if (target != "android" && target != "windows") return Response.Fail(400, "target은 android 또는 windows예요");
                    if (playing) return Response.Fail(409, "실행을 멈춘 뒤에 빌드할 수 있어요");
                    if (compiling || updating) return Response.Fail(409, "컴파일이 끝난 뒤에 빌드할 수 있어요");
                    lock (buildLock)
                    {
                        if (build.state == "queued" || build.state == "running") return Response.Fail(409, "이미 빌드하고 있어요");
                        int from;
                        lock (logLock) from = logSeq + 1;
                        buildLang = ReqLang;
                        build = new BuildDto { state = "queued", target = target, message = L.T("빌드를 시작하는 중…", buildLang), logFrom = from };
                        buildStarted = DateTime.UtcNow;
                    }
                    mainQueue.Enqueue(() => RunBuild(target));
                    return Response.Json(Snapshot());
                }

                case "GET /api/build":
                    return Response.Json(Snapshot());

                case "GET /api/build/download":
                {
                    BuildDto b = Snapshot();
                    if (b.state != "succeeded" || string.IsNullOrEmpty(b.file) || !File.Exists(b.file))
                        return Response.Fail(404, "받을 수 있는 빌드가 없어요");
                    var res = new Response
                    {
                        Type = b.file.EndsWith(".apk") ? "application/vnd.android.package-archive" : "application/zip",
                        Body = File.ReadAllBytes(b.file)
                    };
                    res.Headers["Content-Disposition"] = "attachment; filename=\"" + Path.GetFileName(b.file) + "\"";
                    return res;
                }
            }
            return null;
        }

        static BuildDto Snapshot()
        {
            lock (buildLock)
            {
                var copy = JsonUtility.FromJson<BuildDto>(JsonUtility.ToJson(build));
                if (copy.state == "queued" || copy.state == "running")
                {
                    copy.seconds = (float)(DateTime.UtcNow - buildStarted).TotalSeconds;
                    if (copy.state == "running")
                    {
                        BuildProgress.Estimate(out copy.progress, out copy.eta, out int step, out copy.guess);
                        copy.stage = StageName(step, copy.target == "android");
                    }
                }
                else if (copy.state == "succeeded") copy.progress = 1f;
                return copy;
            }
        }

        static void SetBuild(Action<BuildDto> change)
        {
            lock (buildLock) change(build);
        }

        static void RunBuild(string target)
        {
            try
            {
                var scenes = EditorBuildSettings.scenes.Where(s => s.enabled && File.Exists(s.path)).Select(s => s.path).ToArray();
                if (scenes.Length == 0) throw new Exception(L.T("빌드할 장면이 없어요. File ▸ Build Settings에 장면을 넣어 주세요.", buildLang));

                var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(".")));
                long need = MinFreeBytes(target);
                if (drive.AvailableFreeSpace < need)
                    throw new Exception(L.F(buildLang, "디스크 공간이 부족해요 (남은 공간 {0:0.0} GB, {1:0.0} GB 필요)", drive.AvailableFreeSpace / (1024 * 1024 * 1024.0), need / (1024 * 1024 * 1024.0)));

                bool android = target == "android";
                string dir = Path.Combine(BuildRoot, target);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);   // keep only the latest build
                Directory.CreateDirectory(dir);
                string product = SafeName(PlayerSettings.productName).Replace(" ", "");
                string version = VersionNumber.Tag(string.IsNullOrWhiteSpace(PlayerSettings.bundleVersion) ? "0.1.0" : PlayerSettings.bundleVersion);
                // e.g. MyGameMobile-ARM64-v1.2.3.apk / MyGame-Windows-x64-v1.2.3.zip
                string apkName = (product.EndsWith("Mobile") ? product : product + "Mobile") + "-" + AndroidArch() + "-" + version + ".apk";
                string output = android ? Path.Combine(dir, apkName) : Path.Combine(dir, "Windows", product + ".exe");

                SetBuild(b => { b.state = "running"; b.message = L.T(android ? "Android 빌드 중…" : "Windows 빌드 중…", buildLang); });
                Debug.Log($"UniBlocks build: {target} → {output}");

                string[] savedTools = android ? SwapAndroidTools() : null;
                BuildProgress.Begin(target, scenes.Length);
                BuildReport report;
                try
                {
                    report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                    {
                        scenes = scenes,
                        locationPathName = output,
                        target = android ? BuildTarget.Android : BuildTarget.StandaloneWindows64,
                        options = BuildOptions.None
                    });
                }
                finally { if (android) RestoreAndroidTools(savedTools); }

                var sum = report.summary;
                if (sum.result != BuildResult.Succeeded)
                {
                    BuildProgress.End(false);
                    throw new Exception(L.F(buildLang, "빌드 실패 ({0}, 오류 {1}개). 로그를 확인하세요.", sum.result, sum.totalErrors));
                }

                string file = output;
                if (!android)
                {
                    BuildProgress.Mark(7);
                    file = Path.Combine(dir, product + "-Windows-x64-" + version + ".zip");
                    ZipFile.CreateFromDirectory(Path.GetDirectoryName(output), file, System.IO.Compression.CompressionLevel.Fastest, false);
                }
                long size = new FileInfo(file).Length;
                BuildProgress.End(true);
                SetBuild(b => { b.state = "succeeded"; b.file = file.Replace('\\', '/'); b.size = size; b.message = L.F(buildLang, "빌드 완료 ({0:0.0} MB)", size / (1024 * 1024.0)); b.seconds = (float)(DateTime.UtcNow - buildStarted).TotalSeconds; });
            }
            catch (Exception e)
            {
                BuildProgress.End(false);
                Debug.LogError("UniBlocks build failed: " + e.Message);
                SetBuild(b => { b.state = "failed"; b.message = e.Message; b.seconds = (float)(DateTime.UtcNow - buildStarted).TotalSeconds; });
            }
        }

        static string StageName(int step, bool android) => step switch
        {
            0 => L.T("준비하는 중", buildLang),
            1 => L.T("스크립트 컴파일", buildLang),
            2 => L.T("장면 처리", buildLang),
            3 => L.T("셰이더 컴파일", buildLang),
            4 => android ? L.T("IL2CPP · 네이티브 코드 만들기", buildLang) : L.T("플레이어 파일 만들기", buildLang),
            5 => L.T("Gradle로 APK 묶기", buildLang),
            6 => L.T("마무리", buildLang),
            _ => L.T("zip으로 묶는 중", buildLang),
        };

        static string AndroidArch()
        {
            var a = PlayerSettings.Android.targetArchitectures;
            var parts = new System.Collections.Generic.List<string>();
            if ((a & AndroidArchitecture.ARM64) != 0) parts.Add("ARM64");
            if ((a & AndroidArchitecture.ARMv7) != 0) parts.Add("ARMv7");
            // x86-64 only exists in newer Unity versions
            if (Enum.TryParse("X86_64", out AndroidArchitecture x64) && (a & x64) != 0) parts.Add("x86_64");
            return parts.Count == 0 ? "Android" : string.Join("-", parts);
        }

        static string SafeName(string s)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return string.IsNullOrWhiteSpace(s) ? "Game" : s.Trim();
        }

        // Android SDK/NDK/JDK paths are machine-wide preferences shared with other projects: use this editor's
        // bundled tools only while building, then put the old values back.
        static readonly string[] toolProps = { "sdkRootPath", "ndkRootPath", "jdkRootPath", "gradlePath" };

        static Type ToolsType => Type.GetType("UnityEditor.Android.AndroidExternalToolsSettings, UnityEditor.Android.Extensions");

        static string[] SwapAndroidTools()
        {
            var t = ToolsType;
            if (t == null) throw new Exception(L.T("이 Unity에 Android 빌드 모듈이 없어요", buildLang));
            string root = Path.Combine(EditorApplication.applicationContentsPath, "PlaybackEngines", "AndroidPlayer");
            string[] wanted = { Path.Combine(root, "SDK"), Path.Combine(root, "NDK"), Path.Combine(root, "OpenJDK"), Path.Combine(root, "Tools", "gradle") };
            var old = new string[toolProps.Length];
            for (int i = 0; i < toolProps.Length; i++)
            {
                var p = t.GetProperty(toolProps[i]);
                if (p == null) continue;
                old[i] = p.GetValue(null) as string;
                if (Directory.Exists(wanted[i])) p.SetValue(null, wanted[i]);
            }
            return old;
        }

        static void RestoreAndroidTools(string[] old)
        {
            var t = ToolsType;
            if (t == null || old == null) return;
            for (int i = 0; i < toolProps.Length; i++)
                t.GetProperty(toolProps[i])?.SetValue(null, old[i] ?? "");
        }
    }
}
