using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace UniBlocks.Remote
{
    /// <summary>Talks to BlockBridge (the editor script on the server) over HTTP. Callbacks run on the main thread.</summary>
    public class BridgeClient
    {
        [Serializable] public class Hello { public string name, project, unity, app; public int version; }
        [Serializable] public class FileList { public List<string> files = new List<string>(); }
        [Serializable] public class Saved { public int seq; public string hash; }
        [Serializable] public class CompileError { public string file, message; public int line, column; }
        [Serializable] public class Status
        {
            public bool compiling, updating, failed, playing, paused;
            public int nextSeq, importedSeq, settledSeq;
            public List<CompileError> errors = new List<CompileError>();
        }
        [Serializable] class ErrorBody { public string error; }
        [Serializable] public class LogEntry { public int seq; public string type, message, stack; public float time; }
        [Serializable] public class Logs { public int last; public List<LogEntry> entries = new List<LogEntry>(); }
        [Serializable] public class BuildState
        {
            public string state, target, message, file; public long size; public int logFrom; public float seconds;
            public int pv;            // 0 = server before v0.9.0 (no progress fields)
            public float progress, eta = -1f; public string stage; public bool guess;
        }
        [Serializable] public class InputState { public float mx, my, lx, ly; public string held, pressed; }

        public readonly string BaseUrl, Token;

        /// <summary>Accepts "100.1.2.3", "100.1.2.3:7878", "my-pc.tailnet.ts.net" or a full http:// URL.</summary>
        public BridgeClient(string address, string token)
        {
            address = (address ?? "").Trim().TrimEnd('/');
            if (!address.StartsWith("http://") && !address.StartsWith("https://")) address = "http://" + address;
            var hostPart = address.Substring(address.IndexOf("//", StringComparison.Ordinal) + 2);
            if (!hostPart.Contains(":")) address += ":7878";
            BaseUrl = address;
            Token = (token ?? "").Trim().ToUpperInvariant();
        }

        public void GetHello(Action<Hello, string> done) => Send("GET", "/api/hello", null, (r, e) => done(e == null ? JsonUtility.FromJson<Hello>(r.text) : null, e));

        public void GetFiles(Action<FileList, string> done) => Send("GET", "/api/files", null, (r, e) => done(e == null ? JsonUtility.FromJson<FileList>(r.text) : null, e));

        /// <summary>Gets (text, hash) of a file.</summary>
        public void GetFile(string path, Action<string, string, string> done) =>
            Send("GET", "/api/file?path=" + Uri.EscapeDataString(path), null,
                (r, e) => done(e == null ? r.text : null, e == null ? r.hash : null, e));

        /// <summary>
        /// Writes a file. baseHash is the hash the app read (null for a new file). The callback gets the HTTP code:
        /// 409 = the file changed on the server, 0 = no answer (timeout or the server's Unity was reloading).
        /// </summary>
        public void PutFile(string path, string text, string baseHash, Action<Saved, string, long> done)
        {
            var url = "/api/file?path=" + Uri.EscapeDataString(path) + (string.IsNullOrEmpty(baseHash) ? "" : "&base=" + baseHash);
            Send("PUT", url, Encoding.UTF8.GetBytes(text), (r, e) => done(e == null ? JsonUtility.FromJson<Saved>(r.text) : null, e, r.code), 60);
        }

        /// <summary>The same hash the bridge sends in X-File-Hash, for text written as UTF-8 without BOM.</summary>
        public static string HashOf(string text)
        {
            using (var sha = System.Security.Cryptography.SHA1.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").Substring(0, 16).ToLowerInvariant();
        }

        public void GetStatus(Action<Status, string> done) => Send("GET", "/api/status", null, (r, e) => done(e == null ? JsonUtility.FromJson<Status>(r.text) : null, e));

        public void SetPlaying(bool on, Action<string> done) => Send("POST", "/api/play?on=" + (on ? "1" : "0"), null, (r, e) => done(e));

        public void SetPaused(bool on, Action<string> done) => Send("POST", "/api/pause?on=" + (on ? "1" : "0"), null, (r, e) => done(e));

        /// <summary>Newest Game view frame (JPEG bytes, frame number). "after" = the number the app already shows.</summary>
        public void GetFrame(int width, int height, int quality, int after, Action<byte[], int, string> done) =>
            Send("GET", $"/api/frame?w={width}&h={height}&q={quality}&after={after}", null,
                (r, e) => done(e == null ? r.data : null, int.TryParse(r.frame, out var n) ? n : 0, e), 8);

        public void GetLogs(int after, Action<Logs, string> done) =>
            Send("GET", "/api/logs?after=" + after, null, (r, e) => done(e == null ? JsonUtility.FromJson<Logs>(r.text) : null, e));

        public void SendInput(InputState s, Action<string> done) =>
            Send("POST", "/api/input", Encoding.UTF8.GetBytes(JsonUtility.ToJson(s)), (r, e) => done(e), 3);

        public void StartBuild(string target, Action<BuildState, string> done) =>
            Send("POST", "/api/build?target=" + target, null, (r, e) => done(e == null ? JsonUtility.FromJson<BuildState>(r.text) : null, e));

        /// <summary>The project's run-screen buttons; servers before v0.9.0 don't have them (null, no error → use the default).</summary>
        public void GetControls(Action<ControlLayout> done) =>
            Send("GET", "/api/controls", null, (r, e) =>
            {
                ControlLayout c = null;
                if (e == null) { try { c = JsonUtility.FromJson<ControlLayout>(r.text); } catch (Exception) { } }
                done((c ?? ControlLayout.Default()).Clean());
            });

        public void GetBuild(Action<BuildState, string> done) =>
            Send("GET", "/api/build", null, (r, e) => done(e == null ? JsonUtility.FromJson<BuildState>(r.text) : null, e));

        /// <summary>Downloads the finished build to <paramref name="path"/>; progress 0..1 is reported while it runs.</summary>
        public UnityWebRequest DownloadBuild(string path, Action<string> done)
        {
            var req = new UnityWebRequest(BaseUrl + "/api/build/download", "GET")
            {
                downloadHandler = new DownloadHandlerFile(path) { removeFileOnAbort = true },
                timeout = 900
            };
            req.SetRequestHeader("X-UniBlocks-Token", Token);
            req.SendWebRequest().completed += _ =>
            {
                string error = null;
                if (req.result == UnityWebRequest.Result.ConnectionError) error = L.T("서버에 닿지 않아요: ") + req.error;
                else if (req.responseCode != 200) error = L.F("받지 못했어요 ({0})", req.responseCode);
                req.Dispose();
                try { done(error); } catch (Exception e) { Debug.LogException(e); }
            };
            return req;
        }

        struct Result { public long code; public string text, hash, frame; public byte[] data; }

        void Send(string method, string path, byte[] body, Action<Result, string> done, int timeout = 25)
        {
            var req = new UnityWebRequest(BaseUrl + path, method)
            {
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = timeout
            };
            if (body != null)
            {
                req.uploadHandler = new UploadHandlerRaw(body);
                req.SetRequestHeader("Content-Type", "text/plain; charset=utf-8");
            }
            req.SetRequestHeader("X-UniBlocks-Token", Token);
            req.SetRequestHeader("X-UniBlocks-Lang", L.English ? "en" : "ko");
            req.SendWebRequest().completed += _ =>
            {
                var res = new Result
                {
                    code = req.responseCode,
                    data = req.downloadHandler?.data,
                    hash = req.GetResponseHeader("X-File-Hash"),
                    frame = req.GetResponseHeader("X-Frame-Seq")
                };
                // text only for text answers (frames are JPEG)
                var type = req.GetResponseHeader("Content-Type") ?? "";
                if (!type.StartsWith("image/") && res.data != null)
                {
                    res.text = Encoding.UTF8.GetString(res.data);
                    if (res.text.Length > 0 && res.text[0] == (char)0xFEFF) res.text = res.text.Substring(1);   // like DownloadHandler.text
                }
                string error = null;
                if (req.result == UnityWebRequest.Result.ConnectionError)
                    error = L.T("서버에 닿지 않아요. 주소와 Tailscale 연결, 서버의 Unity가 켜져 있는지 확인하세요. (") + req.error + ")";
                else if (res.code != 200)
                {
                    string msg = null;
                    try { msg = JsonUtility.FromJson<ErrorBody>(res.text)?.error; } catch { }
                    error = string.IsNullOrEmpty(msg) ? L.F("서버 오류 {0}: {1}", res.code, req.error) : msg;
                }
                req.Dispose();
                try { done(res, error); }
                catch (Exception e) { Debug.LogException(e); }
            };
        }
    }
}
