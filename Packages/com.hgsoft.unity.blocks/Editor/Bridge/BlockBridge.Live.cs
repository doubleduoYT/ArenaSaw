using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using UniBlocks.Input;
using UniBlocks.Live;
using UnityEditor;
using UnityEngine;

namespace UniBlocks.Bridge
{
    /// <summary>
    /// Watching and driving the running game from the app:
    ///   GET  /api/frame?w=960&amp;h=540&amp;q=60&amp;after=N   newest Game view frame as JPEG (header X-Frame-Seq); 409 when not playing
    ///   GET  /api/logs?after=N                    console messages after number N
    ///   POST /api/pause?on=1|0                    pause / resume Play mode
    ///   POST /api/input                           touch controls (JSON InputDto) → UniBlocks.Input.RemoteInput
    /// </summary>
    public static partial class BlockBridge
    {
        const int MaxLogs = 600;

        [Serializable] public class LogDto { public int seq; public string type, message, stack; public float time; }
        [Serializable] class LogsDto { public int last; public List<LogDto> entries = new List<LogDto>(); }
        [Serializable] class InputDto { public float mx, my, lx, ly; public string held, pressed; }

        static readonly object logLock = new object();
        static readonly LinkedList<LogDto> logs = new LinkedList<LogDto>();
        static int logSeq;
        static readonly System.Diagnostics.Stopwatch logClock = System.Diagnostics.Stopwatch.StartNew();

        static void InitLive()
        {
            Application.logMessageReceivedThreaded -= OnLog;
            Application.logMessageReceivedThreaded += OnLog;
            EditorApplication.playModeStateChanged += s =>
            {
                if (s == PlayModeStateChange.EnteredPlayMode) StartGrabber();
                if (s == PlayModeStateChange.ExitingPlayMode) FrameGrabber.Clear();
            };
            // a script reload while playing (domain reload on save) loses the grabber object
            if (EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.delayCall += () => { if (EditorApplication.isPlaying) StartGrabber(); };
        }

        static void StartGrabber()
        {
            if (UnityEngine.Object.FindObjectOfType<FrameGrabber>() != null) return;
            var go = new GameObject("UniBlocks Frame Grabber") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<FrameGrabber>();
        }

        static void OnLog(string message, string stack, LogType type)
        {
            // the bridge's own chatter would flood the app
            if (message != null && message.StartsWith("[UniBlocks]")) return;
            lock (logLock)
            {
                logs.AddLast(new LogDto
                {
                    seq = ++logSeq,
                    type = type switch { LogType.Error => "error", LogType.Exception => "error", LogType.Assert => "error", LogType.Warning => "warning", _ => "log" },
                    message = message?.Length > 4000 ? message.Substring(0, 4000) + "…" : message,
                    stack = stack?.Length > 4000 ? stack.Substring(0, 4000) : stack,
                    time = (float)logClock.Elapsed.TotalSeconds
                });
                while (logs.Count > MaxLogs) logs.RemoveFirst();
            }
        }

        // ================================================================== touch controls of the run screen

        /// <summary>Kept with the project (and its version control), so everyone working on it gets the same buttons.</summary>
        public const string ControlsPath = "ProjectSettings/UniBlocksControls.json";

        public static ControlLayout LoadControls()
        {
            try
            {
                if (File.Exists(ControlsPath))
                {
                    var c = JsonUtility.FromJson<ControlLayout>(File.ReadAllText(ControlsPath));
                    if (c != null) return c.Clean();
                }
            }
            catch (Exception e) { Debug.LogWarning("[UniBlocks] " + ControlsPath + ": " + e.Message); }
            return ControlLayout.Default();
        }

        public static void SaveControls(ControlLayout c)
        {
            File.WriteAllText(ControlsPath, JsonUtility.ToJson(c.Clean(), true));
            Changed?.Invoke();
        }

        static int QueryInt(Request r, string key, int fallback) =>
            r.Query.TryGetValue(key, out var v) && int.TryParse(v, out var n) ? n : fallback;

        static Response RouteLive(Request r)
        {
            switch (r.Method + " " + r.Path)
            {
                case "GET /api/controls":
                    return Response.Json(LoadControls());

                case "GET /api/frame":
                {
                    if (!playing) return Response.Fail(409, "실행 중이 아니에요");
                    FrameGrabber.Want(QueryInt(r, "w", 960), QueryInt(r, "h", 540), QueryInt(r, "q", 60));
                    int after = QueryInt(r, "after", -1);
                    byte[] jpg = null;
                    int seq = 0;
                    // wait a little for a frame newer than the one the app already has
                    for (int i = 0; i < 60; i++)
                    {
                        jpg = FrameGrabber.Latest(out seq);
                        if (jpg != null && seq != after) break;
                        Thread.Sleep(10);
                    }
                    if (jpg == null) return Response.Fail(503, "화면을 준비하는 중이에요");
                    var res = new Response { Type = "image/jpeg", Body = jpg };
                    res.Headers["X-Frame-Seq"] = seq.ToString();
                    return res;
                }

                case "GET /api/logs":
                {
                    int after = QueryInt(r, "after", 0);
                    var dto = new LogsDto();
                    lock (logLock)
                    {
                        dto.last = logSeq;
                        foreach (var e in logs)
                            if (e.seq > after)
                            {
                                dto.entries.Add(e);
                                if (dto.entries.Count >= 150) break;
                            }
                    }
                    return Response.Json(dto);
                }

                case "POST /api/pause":
                {
                    r.Query.TryGetValue("on", out var on);
                    bool want = on == "1" || on == "true";
                    OnMain(() => { EditorApplication.isPaused = want; return true; });
                    return Response.Json(new MessageDto());
                }

                case "POST /api/input":
                {
                    InputDto d;
                    try { d = JsonUtility.FromJson<InputDto>(System.Text.Encoding.UTF8.GetString(r.Body)); }
                    catch { return Response.Fail(400, "입력 형식이 틀렸어요"); }
                    if (d == null) return Response.Fail(400, "입력 형식이 틀렸어요");
                    RemoteInput.Apply(new Vector2(d.mx, d.my), new Vector2(d.lx, d.ly), Split(d.held), Split(d.pressed));
                    return Response.Json(new MessageDto());
                }
            }
            return null;
        }

        static string[] Split(string s) => string.IsNullOrEmpty(s) ? Array.Empty<string>() : s.Split(',');
    }
}
