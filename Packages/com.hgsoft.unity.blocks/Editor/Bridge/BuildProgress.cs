using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using UnityEngine;

namespace UniBlocks.Bridge
{
    /// <summary>
    /// Real progress for a player build. While BuildPipeline.BuildPlayer blocks the editor, a background thread reads
    /// the new lines of the editor log and turns them into a "work done" signal:
    ///   1 scripts    the player-script Bee graph, [n/m] lines
    ///   2 scenes     "Opening scene" k of the scenes in the build
    ///   3 shaders    "Compiling shader" lines, against the count of the last build
    ///   4 player     the player Bee graph ([n/m]): data files, and on Android IL2CPP and the native code
    ///   5 package    Android: Gradle makes the APK (from "IPostGenerateGradleAndroidProject"); no counter, time only
    ///   6 finish     "Build Finished"
    ///   7 zip        packing the Windows build
    /// Each build remembers when it reached each signal (Library/UniBlocks/BuildTimes-&lt;target&gt;.json), so the next
    /// build maps its signal to a share of the whole time: slow steps get a long stretch of the bar, quick ones a short one.
    /// Between two signals the bar keeps moving with time, but never past the time the last build needed to get there.
    /// </summary>
    static class BuildProgress
    {
        [Serializable] class Sample { public float s, t; }
        [Serializable] class History { public float total; public int shaders; public List<Sample> samples = new List<Sample>(); }

        static readonly object gate = new object();
        static Thread reader;
        static volatile bool running;
        static string target, logPath;
        static DateTime started;
        static History last, current;
        static int sceneCount, scenesOpened, shaderLines, beeDone, beeTotal;
        static bool ignoreGraph;
        static int phase;               // 0..7 as above
        static float signal;            // phase + fraction
        static DateTime signalTime;
        static float shown;             // the bar never goes back

        static readonly Regex beeLine = new Regex(@"^\[\s*(\d+)/\s*(\d+)\s", RegexOptions.Compiled);
        static readonly Regex graphLine = new Regex(@"^Finished compiling graph: (\d+) nodes", RegexOptions.Compiled);

        static string HistoryPath(string t) => Path.Combine("Library", "UniBlocks", "BuildTimes2-" + t + ".json");

        public static void Begin(string buildTarget, int scenes)
        {
            Stop();
            lock (gate)
            {
                target = buildTarget;
                started = signalTime = DateTime.UtcNow;
                sceneCount = Math.Max(1, scenes);
                scenesOpened = shaderLines = beeDone = beeTotal = 0;
                phase = 0; signal = 0f; shown = 0f; ignoreGraph = false;
                current = new History();
                current.samples.Add(new Sample { s = 0f, t = 0f });
                last = null;
                try { if (File.Exists(HistoryPath(target))) last = JsonUtility.FromJson<History>(File.ReadAllText(HistoryPath(target))); }
                catch (Exception) { last = null; }
                if (last != null && (last.samples == null || last.samples.Count < 2 || last.total <= 0f)) last = null;
            }
            logPath = Application.consoleLogPath;
            if (string.IsNullOrEmpty(logPath) || !File.Exists(logPath)) return;   // no log: time-only estimate
            running = true;
            reader = new Thread(ReadLog) { IsBackground = true, Name = "UniBlocks build progress" };
            reader.Start();
        }

        /// <summary>The build reached a step the bridge itself does (zip).</summary>
        public static void Mark(int newPhase) { lock (gate) SetSignal(newPhase, 0f); }

        /// <summary>The build ended; a successful one becomes the timing model for the next build of this target.</summary>
        public static void End(bool succeeded)
        {
            Stop();
            if (!succeeded) return;
            lock (gate)
            {
                if (current == null) return;
                float total = (float)(DateTime.UtcNow - started).TotalSeconds;
                current.total = total;
                current.shaders = shaderLines > 0 ? shaderLines : last?.shaders ?? 0;
                current.samples.Add(new Sample { s = 8f, t = total });
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(HistoryPath(target)));
                    File.WriteAllText(HistoryPath(target), JsonUtility.ToJson(current));
                }
                catch (Exception e) { Debug.LogWarning("[UniBlocks] 빌드 시간 기록을 저장하지 못했어요: " + e.Message); }
            }
        }

        static void Stop()
        {
            running = false;
            var r = reader;
            reader = null;
            if (r != null && r != Thread.CurrentThread) r.Join(1000);
        }

        // ------------------------------------------------------------------ log reading (background thread)

        static void ReadLog()
        {
            try
            {
                using var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                fs.Seek(0, SeekOrigin.End);
                var buf = new byte[64 * 1024];
                var pending = new StringBuilder();
                while (running)
                {
                    int n = fs.Read(buf, 0, buf.Length);
                    if (n <= 0) { Thread.Sleep(200); continue; }
                    pending.Append(Encoding.UTF8.GetString(buf, 0, n));
                    string text = pending.ToString();
                    int lastNl = text.LastIndexOf('\n');
                    if (lastNl < 0) continue;
                    pending.Clear();
                    pending.Append(text, lastNl + 1, text.Length - lastNl - 1);
                    foreach (var raw in text.Substring(0, lastNl).Split('\n')) Line(raw.TrimEnd('\r'));
                }
            }
            catch (Exception) { /* the bar falls back to time */ }
        }

        static void Line(string line)
        {
            if (line.Length == 0) return;
            lock (gate)
            {
                if (line.StartsWith("Starting:", StringComparison.Ordinal) && line.Contains("bee_backend"))
                {
                    // a tiny "nothing to compile" check runs first; its [2/3] lines are not script progress
                    ignoreGraph = line.Contains("SkipCompile");
                    if (ignoreGraph) return;
                    // the second Bee graph is the player itself (Player*.dag); the first compiles the scripts
                    bool player = line.Contains("Library/Bee/Player") || phase >= 2;
                    if (player && phase < 4) SetSignal(4, 0f);
                    else if (!player && phase < 1) SetSignal(1, 0f);
                    beeDone = 0; beeTotal = 0;
                    return;
                }
                var g = graphLine.Match(line);
                if (g.Success) { if (!ignoreGraph) beeTotal = int.Parse(g.Groups[1].Value); return; }
                var b = beeLine.Match(line);
                if (b.Success)
                {
                    if (ignoreGraph) return;
                    int done = int.Parse(b.Groups[1].Value), total = int.Parse(b.Groups[2].Value);
                    beeDone = Math.Max(beeDone, done);
                    beeTotal = Math.Max(1, total);
                    if (phase == 0) SetSignal(1, 0f);
                    if (phase == 1 || phase == 4) SetSignal(phase, Mathf.Clamp01((float)beeDone / beeTotal) * 0.99f);
                    return;
                }
                if (line.StartsWith("Opening scene '", StringComparison.Ordinal))
                {
                    scenesOpened++;
                    if (phase < 2) SetSignal(2, 0f);
                    if (phase == 2) SetSignal(2, Mathf.Clamp01((scenesOpened - 1f) / sceneCount));
                    return;
                }
                if (line.StartsWith("Compiling shader ", StringComparison.Ordinal))
                {
                    shaderLines++;
                    if (phase < 3) SetSignal(3, 0f);
                    if (phase == 3)
                    {
                        int expected = last != null && last.shaders > 0 ? last.shaders : 0;
                        float f = expected > 0 ? (float)shaderLines / expected : 1f - Mathf.Exp(-shaderLines / 150f);
                        SetSignal(3, Mathf.Min(f, 0.99f));
                    }
                    return;
                }
                if (line.Contains("IPostGenerateGradleAndroidProject")) { SetSignal(5, 0f); return; }
                if (line.StartsWith("Build Finished", StringComparison.Ordinal)) SetSignal(6, 0f);
            }
        }

        // ------------------------------------------------------------------ estimate

        static void SetSignal(int newPhase, float fraction)
        {
            float s = newPhase + Mathf.Clamp01(fraction);
            if (s <= signal) return;
            phase = Math.Max(phase, newPhase);
            signal = s;
            signalTime = DateTime.UtcNow;
            float t = (float)(signalTime - started).TotalSeconds;
            // keep the history small: a sample per 0.02 of signal or per new phase
            var lastSample = current.samples[current.samples.Count - 1];
            if (s - lastSample.s >= 0.02f || (int)s != (int)lastSample.s) current.samples.Add(new Sample { s = s, t = t });
        }

        // a guess for the very first build of a target: share of the time spent before each signal
        // (from a first build of a small project: Windows ~3 min, Android with IL2CPP ~15 min)
        static readonly float[][] defaultWindows = { new[] { 0f, 0f }, new[] { 1f, 0.05f }, new[] { 2f, 0.45f }, new[] { 3f, 0.5f }, new[] { 4f, 0.72f }, new[] { 5f, 0.8f }, new[] { 6f, 0.8f }, new[] { 7f, 0.82f }, new[] { 8f, 1f } };
        static readonly float[][] defaultAndroid = { new[] { 0f, 0f }, new[] { 1f, 0.02f }, new[] { 2f, 0.08f }, new[] { 3f, 0.1f }, new[] { 4f, 0.2f }, new[] { 5f, 0.8f }, new[] { 6f, 0.99f }, new[] { 7f, 0.995f }, new[] { 8f, 1f } };
        const float DefaultWindowsSeconds = 150f, DefaultAndroidSeconds = 900f;

        /// <summary>Progress 0..1, seconds left (-1 = unknown), the current step and whether it is only a guess.</summary>
        public static void Estimate(out float progress, out float secondsLeft, out int step, out bool guess)
        {
            lock (gate)
            {
                float elapsed = (float)(DateTime.UtcNow - started).TotalSeconds;
                step = phase;
                guess = last == null;

                // the model: (signal, seconds) pairs from the last build, or the default shares
                List<Sample> model;
                float total;
                if (last != null) { model = last.samples; total = last.total; }
                else
                {
                    bool android = target == "android";
                    total = android ? DefaultAndroidSeconds : DefaultWindowsSeconds;
                    model = new List<Sample>();
                    foreach (var d in android ? defaultAndroid : defaultWindows) model.Add(new Sample { s = d[0], t = d[1] * total });
                }

                // time the last build reached the current signal, and the next point it reached after that
                float atSignal = TimeAt(model, signal);
                float nextS = 8f;
                foreach (var m in model) if (m.s > signal + 1e-4f) { nextS = m.s; break; }
                // steps with a counter (Bee's [n/m], scenes, shaders): the clock may run only a little ahead of the
                // counter, so a slower build than the last one (or the guess) waits on real work, not at 99%
                // (once the counter is full, the wait for the next step is free to move with the clock)
                if (phase >= 1 && phase <= 4 && signal - phase < 0.98f) nextS = Mathf.Min(nextS, signal + 0.06f);
                float nextT = Mathf.Max(TimeAt(model, nextS), atSignal);
                float inState = (float)(DateTime.UtcNow - signalTime).TotalSeconds;
                // between signals: move with the clock, slowing down near the next point instead of stopping dead
                float span = Mathf.Max(0.001f, nextT - atSignal);
                float advance = span * (1f - Mathf.Exp(-inState / span * 1.3f));
                float t = Mathf.Min(atSignal + advance, total * 0.995f);
                float p = Mathf.Clamp01(t / Mathf.Max(1f, total));
                shown = Mathf.Max(shown, p);
                progress = shown;

                // seconds left: the last build's remaining time, scaled by how fast this one is going
                if (elapsed < 3f || progress < 0.03f) secondsLeft = -1f;
                else
                {
                    float speed = Mathf.Clamp(elapsed / Mathf.Max(1f, t), 0.4f, 4f);
                    secondsLeft = Mathf.Max(0f, (total - t) * speed);
                }
            }
        }

        static float TimeAt(List<Sample> model, float s)
        {
            if (model.Count == 0) return 0f;
            if (s <= model[0].s) return model[0].t;
            for (int i = 1; i < model.Count; i++)
            {
                if (model[i].s >= s)
                {
                    var a = model[i - 1]; var b = model[i];
                    float k = b.s - a.s < 1e-5f ? 1f : (s - a.s) / (b.s - a.s);
                    return Mathf.Lerp(a.t, b.t, k);
                }
            }
            return model[model.Count - 1].t;
        }
    }
}
