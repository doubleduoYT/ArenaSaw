using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace UniBlocks.Bridge
{
    /// <summary>
    /// Lets the UniBlocks remote app (e.g. on a phone, through Tailscale) read and write this project's
    /// scripts and see compile results. Off until turned on in Window ▸ UniBlocks Remote.
    ///
    /// Plain HTTP/1.1 on a TcpListener (no admin rights or URL ACL needed), bound to the Tailscale address
    /// only (or 127.0.0.1 for testing). Every request needs the token. Only .cs files under Assets/ are reachable.
    ///
    ///   GET  /api/hello                      project name, Unity version
    ///   GET  /api/files                      every .cs file under Assets/
    ///   GET  /api/file?path=Assets/x.cs      file text; header X-File-Hash
    ///   PUT  /api/file?path=…&amp;base=hash  write (409 if the file changed since "base"); answers {seq}
    ///   GET  /api/status                     compiling / errors; "settledSeq" ≥ seq means that save is compiled
    ///   POST /api/play?on=1|0                enter / leave Play mode
    ///   (live view, logs, pause, input: BlockBridge.Live.cs; builds: BlockBridge.Build.cs)
    /// </summary>
    [InitializeOnLoad]
    public static partial class BlockBridge
    {
        public const int ProtocolVersion = UniBlocksInfo.Protocol;
        const string SettingsPath = "UserSettings/UniBlocksBridge.json";
        // survives script reloads (Temp/ is cleared when the editor closes, like the counters should be)
        const string StatePath = "Temp/UniBlocksBridgeState.json";
        const int MaxBody = 8 * 1024 * 1024;

        [Serializable]
        public class Settings
        {
            public bool enabled;
            public int port = 7878;
            public bool localhostOnly;     // before v0.9.0; now network = "localhost"
            public string network;         // "tailscale" (default), "lan" (same Wi-Fi/LAN) or "localhost" (this PC only)
            public string token;

            public string Network => network == "lan" || network == "localhost" ? network : localhostOnly && string.IsNullOrEmpty(network) ? "localhost" : "tailscale";
        }

        public static Settings Config { get; private set; }
        public static string Address { get; private set; }   // "100.x.y.z:7878" while running
        public static string LastError { get; private set; }
        public static event Action Changed;

        static TcpListener listener;
        static Thread acceptThread;
        static readonly ConcurrentQueue<Action> mainQueue = new ConcurrentQueue<Action>();
        static readonly string projectRoot = Path.GetFullPath(".").Replace('\\', '/').TrimEnd('/') + "/";
        static readonly string projectName = Path.GetFileName(Path.GetFullPath(".").TrimEnd('\\', '/'));
        static string unityVersion;

        // status, written on the main thread and read by request threads
        static volatile bool compiling, updating, failed, playing, paused;
        static volatile int importedSeq, settledSeq, quietTicks;
        static int nextSeq;
        static readonly object seqLock = new object();
        static bool recoverPending;

        [Serializable] class SeqState { public int nextSeq, importedSeq; }
        static readonly object errorLock = new object();
        static List<ErrorDto> errors = new List<ErrorDto>();

        static BlockBridge()
        {
            unityVersion = Application.unityVersion;
            Config = LoadSettings();
            LoadState();
            EditorApplication.update += Tick;
            CompilationPipeline.compilationStarted += _ => { lock (errorLock) errors = new List<ErrorDto>(); };
            CompilationPipeline.assemblyCompilationFinished += OnAssemblyCompiled;
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.quitting += Stop;
            InitLive();
            if (Config.enabled) Start();
        }

        // ================================================================== save counters

        static void LoadState()
        {
            SeqState st = null;
            try { if (File.Exists(StatePath)) st = JsonUtility.FromJson<SeqState>(File.ReadAllText(StatePath)); }
            catch { }
            st ??= new SeqState();
            nextSeq = st.nextSeq;
            importedSeq = settledSeq = st.importedSeq;
            // saves written to disk whose import was queued when the scripts reloaded: import them now
            recoverPending = st.nextSeq > st.importedSeq;
        }

        static void SaveState()
        {
            lock (seqLock)
            {
                try
                {
                    Directory.CreateDirectory("Temp");
                    File.WriteAllText(StatePath, JsonUtility.ToJson(new SeqState { nextSeq = nextSeq, importedSeq = importedSeq }));
                }
                catch (Exception e) { Debug.LogWarning("[UniBlocks] 원격 연결 상태를 저장하지 못했어요: " + e.Message); }
            }
        }

        // ================================================================== settings

        static Settings LoadSettings()
        {
            Settings s = null;
            // settings saved before v0.2.0 (Block Coding)
            const string oldPath = "UserSettings/BlockCodingBridge.json";
            try
            {
                if (!File.Exists(SettingsPath) && File.Exists(oldPath))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
                    File.Move(oldPath, SettingsPath);
                }
            }
            catch (Exception e) { Debug.LogWarning("[UniBlocks] 예전 설정을 옮기지 못했어요: " + e.Message); }
            try { if (File.Exists(SettingsPath)) s = JsonUtility.FromJson<Settings>(File.ReadAllText(SettingsPath)); }
            catch (Exception e) { Debug.LogWarning("[UniBlocks] 원격 연결 설정을 읽지 못했어요: " + e.Message); }
            s ??= new Settings();
            if (string.IsNullOrEmpty(s.token))
            {
                // a project seen for the first time takes the token chosen for all projects, if there is one
                var shared = DefaultToken;
                s.token = CheckToken(shared) == null ? shared : NewToken();
                Save(s);
            }
            return s;
        }

        const string DefaultTokenPref = "uniblocks.defaultToken";

        /// <summary>Token that new projects on this PC start with (empty = make a random one).</summary>
        public static string DefaultToken
        {
            get => EditorPrefs.GetString(DefaultTokenPref, "");
            set { if (string.IsNullOrEmpty(value)) EditorPrefs.DeleteKey(DefaultTokenPref); else EditorPrefs.SetString(DefaultTokenPref, value); }
        }

        /// <summary>Null when the token can be used; otherwise why not. It goes in an HTTP header, so plain ASCII only.</summary>
        public static string CheckToken(string t)
        {
            if (string.IsNullOrEmpty(t) || t.Length < 8) return L.T("토큰은 8글자 이상이어야 해요");
            if (t.Length > 64) return L.T("토큰은 64글자까지 쓸 수 있어요");
            foreach (var c in t)
                if (!((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_' || c == '.'))
                    return L.T("토큰에는 영문, 숫자, - _ . 만 쓸 수 있어요");
            return null;
        }

        static void Save(Settings s)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
            File.WriteAllText(SettingsPath, JsonUtility.ToJson(s, true));
        }

        public static void SaveConfig() { Save(Config); Changed?.Invoke(); }

        /// <summary>20 characters from an alphabet without look-alikes (about 100 bits).</summary>
        public static string NewToken()
        {
            const string abc = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
            var bytes = new byte[20];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            var sb = new StringBuilder();
            for (int i = 0; i < bytes.Length; i++)
            {
                if (i > 0 && i % 5 == 0) sb.Append('-');
                sb.Append(abc[bytes[i] % abc.Length]);
            }
            return sb.ToString();
        }

        /// <summary>A private IPv4 address (10/8, 172.16/12, 192.168/16) of a working network adapter, preferring one with a gateway.</summary>
        public static IPAddress FindLanAddress()
        {
            IPAddress best = null;
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var props = nic.GetIPProperties();
                    bool gateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                    foreach (var a in props.UnicastAddresses)
                    {
                        if (a.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        var b = a.Address.GetAddressBytes();
                        bool isPrivate = b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
                        if (!isPrivate) continue;
                        if (gateway) return a.Address;
                        best ??= a.Address;
                    }
                }
            }
            catch (Exception) { }
            return best;
        }

        /// <summary>The first IPv4 address in Tailscale's range 100.64.0.0/10, or null.</summary>
        public static IPAddress FindTailscaleAddress()
        {
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        var b = ua.Address.GetAddressBytes();
                        if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return ua.Address;
                    }
                }
            }
            catch (Exception e) { Debug.LogWarning("[UniBlocks] 네트워크 주소를 읽지 못했어요: " + e.Message); }
            return null;
        }

        // ================================================================== start / stop

        public static bool Running => listener != null;

        public static void Start()
        {
            Stop();
            LastError = null;
            string mode = Config.Network;
            var ip = mode == "localhost" ? IPAddress.Loopback : mode == "lan" ? FindLanAddress() : FindTailscaleAddress();
            if (ip == null)
            {
                LastError = mode == "lan"
                    ? L.T("이 PC의 Wi-Fi/LAN 주소(192.168.x.x 등)를 찾지 못했어요. 네트워크에 연결되어 있는지 확인하세요.")
                    : L.T("Tailscale 주소(100.x.x.x)를 찾지 못했어요. 이 PC에서 Tailscale이 켜져 있는지 확인하세요. Tailscale을 안 쓰면 연결 방식을 '같은 Wi-Fi'로 바꾸세요.");
                Changed?.Invoke();
                return;
            }
            try
            {
                var l = new TcpListener(ip, Config.port);
                l.Start();
                listener = l;
                Address = ip + ":" + Config.port;
                acceptThread = new Thread(() => AcceptLoop(l)) { IsBackground = true, Name = "UniBlocks bridge" };
                acceptThread.Start();
                Debug.Log($"[UniBlocks] 원격 연결을 켰어요: http://{Address}");
            }
            catch (Exception e)
            {
                LastError = L.T("연결을 열지 못했어요: ") + e.Message;
                listener = null;
                Address = null;
                // Tick retries every few seconds (the port can stay busy for a moment after a script reload)
                if (LastError != lastLoggedError) Debug.LogWarning("[UniBlocks] " + LastError + " — 잠시 뒤 다시 시도해요.");
            }
            lastLoggedError = LastError;
            Changed?.Invoke();
        }

        public static void Stop()
        {
            var l = listener;
            listener = null;
            Address = null;
            if (l == null) return;
            try { l.Stop(); } catch { }
            Changed?.Invoke();
        }

        static void AcceptLoop(TcpListener l)
        {
            while (true)
            {
                TcpClient client;
                try { client = l.AcceptTcpClient(); }
                catch { return; }   // listener stopped
                new Thread(() => Serve(client)) { IsBackground = true, Name = "UniBlocks request" }.Start();
            }
        }

        // ================================================================== main thread


        static string lastLoggedError;
        static double nextRetry;

        static void Tick()
        {
            if (Config.enabled && listener == null && !EditorApplication.isCompiling && EditorApplication.timeSinceStartup >= nextRetry)
            {
                nextRetry = EditorApplication.timeSinceStartup + 3;
                Start();
            }
            if (recoverPending)
            {
                recoverPending = false;
                quietTicks = 0;
                AssetDatabase.Refresh();
                lock (seqLock) importedSeq = Math.Max(importedSeq, nextSeq);
                SaveState();
            }
            while (mainQueue.TryDequeue(out var a))
            {
                try { a(); } catch (Exception e) { Debug.LogException(e); }
            }
            compiling = EditorApplication.isCompiling;
            updating = EditorApplication.isUpdating;
            failed = EditorUtility.scriptCompilationFailed;
            playing = EditorApplication.isPlaying;
            paused = EditorApplication.isPaused;
            // a save counts as done after the import and a short quiet spell (compiles start a few frames later)
            if (compiling || updating) quietTicks = 0;
            else if (quietTicks < 1000) quietTicks++;
            if (quietTicks >= 10 && settledSeq != importedSeq) settledSeq = importedSeq;
        }

        /// <summary>Runs <paramref name="f"/> on Unity's main thread and waits for it (up to 20 s).</summary>
        static T OnMain<T>(Func<T> f)
        {
            T result = default;
            Exception error = null;
            using (var done = new ManualResetEventSlim())
            {
                mainQueue.Enqueue(() =>
                {
                    try { result = f(); }
                    catch (Exception e) { error = e; }
                    finally { done.Set(); }
                });
                if (!done.Wait(20000)) throw new TimeoutException("Unity가 응답하지 않아요 (바쁘거나 멈춰 있어요)");
            }
            if (error != null) throw error;
            return result;
        }

        static void OnAssemblyCompiled(string asm, CompilerMessage[] msgs)
        {
            var list = msgs.Where(m => m.type == CompilerMessageType.Error).Select(m => new ErrorDto
            {
                file = ToProjectRelative(m.file),
                line = m.line,
                column = m.column,
                message = m.message
            }).ToList();
            if (list.Count == 0) return;
            lock (errorLock) errors = errors.Concat(list).Take(200).ToList();
        }

        static string ToProjectRelative(string p)
        {
            if (string.IsNullOrEmpty(p)) return p;
            var full = Path.GetFullPath(p).Replace('\\', '/');
            return full.StartsWith(projectRoot, StringComparison.OrdinalIgnoreCase) ? full.Substring(projectRoot.Length) : p.Replace('\\', '/');
        }

        // ================================================================== HTTP

        [Serializable] class HelloDto { public string name = "UniBlocksBridge"; public int version = ProtocolVersion; public string app = UniBlocksInfo.Version; public string project, unity; }
        [Serializable] class FilesDto { public List<string> files = new List<string>(); }
        [Serializable] class SavedDto { public int seq; public string hash; }
        [Serializable] public class ErrorDto { public string file, message; public int line, column; }
        [Serializable] class StatusDto
        {
            public bool compiling, updating, failed, playing, paused;
            public int nextSeq, importedSeq, settledSeq;
            public List<ErrorDto> errors = new List<ErrorDto>();
        }
        [Serializable] class MessageDto { public string error; }

        class Request
        {
            public string Method, Path;
            public Dictionary<string, string> Query = new Dictionary<string, string>();
            public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public byte[] Body = Array.Empty<byte>();
        }

        class Response
        {
            public int Code = 200;
            public string Type = "application/json; charset=utf-8";
            public byte[] Body = Array.Empty<byte>();
            public Dictionary<string, string> Headers = new Dictionary<string, string>();

            public static Response Json(object o, int code = 200) =>
                new Response { Code = code, Body = Encoding.UTF8.GetBytes(JsonUtility.ToJson(o)) };
            public static Response Fail(int code, string msg) => Json(new MessageDto { error = L.T(msg, ReqLang) }, code);
        }

        /// <summary>The language of the request being served on this thread (header X-UniBlocks-Lang).</summary>
        [ThreadStatic] static L.Lang reqLang;
        static L.Lang ReqLang => reqLang;

        static void Serve(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.ReceiveTimeout = 15000;
                    client.SendTimeout = 15000;
                    var stream = client.GetStream();
                    var req = ReadRequest(stream);
                    Response res;
                    reqLang = req != null && req.Headers.TryGetValue("X-UniBlocks-Lang", out var lang) && lang == "en" ? L.Lang.En : L.Lang.Ko;
                    if (req == null) res = Response.Fail(400, "bad request");
                    else if (!Authorized(req)) { Thread.Sleep(400); res = Response.Fail(401, "토큰이 맞지 않아요"); }
                    else
                    {
                        try { res = Route(req); }
                        catch (Exception e) { res = Response.Fail(500, e.Message); }
                    }
                    WriteResponse(stream, res);
                }
                catch (Exception) { /* client went away */ }
            }
        }

        static bool Authorized(Request r)
        {
            r.Headers.TryGetValue("X-UniBlocks-Token", out var t);
            // case does not matter: the app sends tokens upper-cased, and phone keyboards like to capitalize
            var expected = (Config.token ?? "").ToUpperInvariant();
            if (t == null || t.Length != expected.Length) return false;
            t = t.ToUpperInvariant();
            int diff = 0;
            for (int i = 0; i < t.Length; i++) diff |= t[i] ^ expected[i];
            return diff == 0;
        }

        static Request ReadRequest(Stream s)
        {
            // header block up to the blank line
            var head = new MemoryStream();
            int matched = 0;
            while (matched < 4)
            {
                int b = s.ReadByte();
                if (b < 0) return null;
                head.WriteByte((byte)b);
                if (head.Length > 32 * 1024) return null;
                matched = (b == '\r' && (matched == 0 || matched == 2)) || (b == '\n' && (matched == 1 || matched == 3)) ? matched + 1 : 0;
            }
            var lines = Encoding.ASCII.GetString(head.ToArray()).Split(new[] { "\r\n" }, StringSplitOptions.None);
            var first = lines[0].Split(' ');
            if (first.Length < 2) return null;
            var r = new Request { Method = first[0].ToUpperInvariant() };
            var target = first[1];
            int q = target.IndexOf('?');
            r.Path = q < 0 ? target : target.Substring(0, q);
            if (q >= 0)
                foreach (var part in target.Substring(q + 1).Split('&'))
                {
                    int eq = part.IndexOf('=');
                    if (eq < 0) r.Query[Uri.UnescapeDataString(part)] = "";
                    else r.Query[Uri.UnescapeDataString(part.Substring(0, eq))] = Uri.UnescapeDataString(part.Substring(eq + 1).Replace('+', ' '));
                }
            for (int i = 1; i < lines.Length; i++)
            {
                int c = lines[i].IndexOf(':');
                if (c > 0) r.Headers[lines[i].Substring(0, c).Trim()] = lines[i].Substring(c + 1).Trim();
            }
            if (r.Headers.TryGetValue("Content-Length", out var lenText) && int.TryParse(lenText, out var len) && len > 0)
            {
                if (len > MaxBody) return null;
                r.Body = new byte[len];
                int got = 0;
                while (got < len)
                {
                    int n = s.Read(r.Body, got, len - got);
                    if (n <= 0) return null;
                    got += n;
                }
            }
            return r;
        }

        static void WriteResponse(Stream s, Response r)
        {
            var sb = new StringBuilder();
            sb.Append("HTTP/1.1 ").Append(r.Code).Append(' ').Append(Reason(r.Code)).Append("\r\n");
            sb.Append("Content-Type: ").Append(r.Type).Append("\r\n");
            sb.Append("Content-Length: ").Append(r.Body.Length).Append("\r\n");
            sb.Append("Cache-Control: no-store\r\nConnection: close\r\n");
            foreach (var kv in r.Headers) sb.Append(kv.Key).Append(": ").Append(kv.Value).Append("\r\n");
            sb.Append("\r\n");
            var head = Encoding.ASCII.GetBytes(sb.ToString());
            s.Write(head, 0, head.Length);
            // in pieces: the send timeout applies to each write, and a build download can be large
            for (int off = 0; off < r.Body.Length; off += 64 * 1024)
                s.Write(r.Body, off, Math.Min(64 * 1024, r.Body.Length - off));
            s.Flush();
        }

        static string Reason(int c) => c switch
        {
            200 => "OK", 400 => "Bad Request", 401 => "Unauthorized", 404 => "Not Found",
            405 => "Method Not Allowed", 409 => "Conflict", 500 => "Internal Server Error", 503 => "Service Unavailable", _ => "Status"
        };

        static Response Route(Request r)
        {
            switch (r.Method + " " + r.Path)
            {
                case "GET /api/hello":
                    return Response.Json(new HelloDto { project = projectName, unity = unityVersion });

                case "GET /api/files":
                {
                    var dto = new FilesDto();
                    foreach (var f in Directory.EnumerateFiles("Assets", "*.cs", SearchOption.AllDirectories))
                    {
                        var p = f.Replace('\\', '/');
                        // Unity ignores folders that start with '.' or end with '~'
                        if (p.Split('/').Any(x => x.StartsWith(".") || x.EndsWith("~"))) continue;
                        dto.files.Add(p);
                    }
                    dto.files.Sort(StringComparer.OrdinalIgnoreCase);
                    return Response.Json(dto);
                }

                case "GET /api/file":
                {
                    var path = SafePath(r);
                    if (path == null) return Response.Fail(400, "Assets/ 안의 .cs 파일만 열 수 있어요");
                    if (!File.Exists(path)) return Response.Fail(404, "파일이 없어요: " + path);
                    var bytes = File.ReadAllBytes(path);
                    var res = new Response { Type = "text/plain; charset=utf-8", Body = bytes };
                    res.Headers["X-File-Hash"] = HashOf(bytes);
                    return res;
                }

                case "PUT /api/file":
                {
                    var path = SafePath(r);
                    if (path == null) return Response.Fail(400, "Assets/ 안의 .cs 파일만 저장할 수 있어요");
                    // someone else changed the file since the app opened it: don't overwrite their work
                    r.Query.TryGetValue("base", out var baseHash);
                    if (File.Exists(path))
                    {
                        if (string.IsNullOrEmpty(baseHash)) return Response.Fail(409, "이미 있는 파일이에요");
                        if (baseHash != HashOf(File.ReadAllBytes(path)))
                            return Response.Fail(409, "앱에서 연 뒤에 서버에서 파일이 바뀌었어요");
                    }
                    else if (!string.IsNullOrEmpty(baseHash)) return Response.Fail(409, "서버에서 파일이 지워졌어요");
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllBytes(path, r.Body);
                    int seq;
                    lock (seqLock) seq = ++nextSeq;
                    SaveState();
                    // answer now: importing can take a minute in a big project (compile + script reload),
                    // the app follows it through /api/status
                    mainQueue.Enqueue(() =>
                    {
                        quietTicks = 0;
                        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                        lock (seqLock) if (seq > importedSeq) importedSeq = seq;
                        SaveState();
                        quietTicks = 0;
                    });
                    return Response.Json(new SavedDto { seq = seq, hash = HashOf(r.Body) });
                }

                case "GET /api/status":
                {
                    var dto = new StatusDto
                    {
                        compiling = compiling, updating = updating, failed = failed, playing = playing, paused = paused,
                        nextSeq = nextSeq, importedSeq = importedSeq, settledSeq = settledSeq
                    };
                    lock (errorLock) dto.errors = new List<ErrorDto>(errors);
                    return Response.Json(dto);
                }

                case "POST /api/play":
                {
                    r.Query.TryGetValue("on", out var on);
                    bool want = on == "1" || on == "true";
                    OnMain(() =>
                    {
                        // nothing open yet (fresh editor): play the first scene of the build instead of an empty one
                        var active = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene();
                        if (want && string.IsNullOrEmpty(active.path) && !active.isDirty)
                        {
                            var first = EditorBuildSettings.scenes.FirstOrDefault(s => s.enabled && File.Exists(s.path));
                            if (first != null) UnityEditor.SceneManagement.EditorSceneManager.OpenScene(first.path);
                        }
                        EditorApplication.isPlaying = want;
                        return true;
                    });
                    return Response.Json(new MessageDto());
                }
            }
            var extra = RouteLive(r) ?? RouteBuild(r);
            if (extra != null) return extra;
            return Response.Fail(r.Path.StartsWith("/api/") ? 405 : 404, "없는 요청이에요: " + r.Method + " " + r.Path);
        }

        /// <summary>The project-relative path from ?path=, if it is a .cs file inside Assets/; otherwise null.</summary>
        static string SafePath(Request r)
        {
            if (!r.Query.TryGetValue("path", out var p) || string.IsNullOrEmpty(p)) return null;
            p = p.Replace('\\', '/');
            if (!p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) return null;
            if (p.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || p.Contains(":")) return null;
            var full = Path.GetFullPath(Path.Combine(projectRoot, p)).Replace('\\', '/');
            var assets = projectRoot + "Assets/";
            if (!full.StartsWith(assets, StringComparison.OrdinalIgnoreCase)) return null;
            var rel = full.Substring(projectRoot.Length);
            if (rel.Split('/').Any(x => x.StartsWith(".") || x.EndsWith("~"))) return null;
            return rel;
        }

        public static string HashOf(byte[] bytes)
        {
            using (var sha = SHA1.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").Substring(0, 16).ToLowerInvariant();
        }
    }
}
