using System.Collections;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;

namespace UniBlocks.Live
{
    /// <summary>
    /// Renders the game's cameras into a small JPEG while someone is watching (the bridge serves it to the app).
    /// The cameras are drawn at the size the app asks for, so the picture does not depend on the size of the
    /// Game view tab or on the editor window being in front. Screen-space overlay UI and OnGUI are not included.
    /// The image is read back from the GPU asynchronously, so the game hardly slows down.
    /// </summary>
    public class FrameGrabber : MonoBehaviour
    {
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static long wantedUntilMs;              // keep capturing until this time (set by the bridge thread)
        static int wantedWidth = 960, wantedHeight = 540, wantedQuality = 60;
        static byte[] latest;
        static int latestSeq;
        static readonly object gate = new object();

        public static int MaxFps = 20;

        /// <summary>Asks for frames for the next two seconds at this size and JPEG quality. Any thread.</summary>
        public static void Want(int width, int height, int quality)
        {
            wantedWidth = Mathf.Clamp(width, 160, 1920);
            wantedHeight = Mathf.Clamp(height, 90, 1920);
            wantedQuality = Mathf.Clamp(quality, 10, 95);
            Interlocked.Exchange(ref wantedUntilMs, clock.ElapsedMilliseconds + 2000);
        }

        /// <summary>The newest frame (JPEG) and its number, or null before the first one. Any thread.</summary>
        public static byte[] Latest(out int seq)
        {
            lock (gate) { seq = latestSeq; return latest; }
        }

        public static void Clear()
        {
            lock (gate) { latest = null; latestSeq = 0; }
        }

        RenderTexture target;
        Texture2D cpu;
        bool reading, savedRunInBackground;
        float nextCapture;

        void OnEnable()
        {
            // otherwise the game nearly stops while the editor window is behind other windows
            savedRunInBackground = Application.runInBackground;
            Application.runInBackground = true;
            StartCoroutine(Loop());
        }

        void OnDisable() => Application.runInBackground = savedRunInBackground;

        IEnumerator Loop()
        {
            var endOfFrame = new WaitForEndOfFrame();
            while (true)
            {
                yield return endOfFrame;
                if (reading || clock.ElapsedMilliseconds > Interlocked.Read(ref wantedUntilMs)) continue;
                if (Time.unscaledTime < nextCapture) continue;
                nextCapture = Time.unscaledTime + 1f / Mathf.Max(1, MaxFps);
                Capture();
            }
        }

        void Capture()
        {
            int w = wantedWidth, h = wantedHeight;
            if (target == null || target.width != w || target.height != h)
            {
                if (target != null) target.Release();
                target = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 2 };
            }

            // every camera that draws to the screen, in the order the game draws them
            var cams = Camera.allCameras.Where(c => c.enabled && c.targetTexture == null).OrderBy(c => c.depth).ToArray();
            var prev = RenderTexture.active;
            RenderTexture.active = target;
            GL.Clear(true, true, Color.black);
            RenderTexture.active = prev;
            foreach (var cam in cams)
            {
                cam.targetTexture = target;
                try { cam.Render(); }
                finally { cam.targetTexture = null; }
            }

            if (!SystemInfo.supportsAsyncGPUReadback) { ReadNow(w, h); return; }
            reading = true;
            AsyncGPUReadback.Request(target, 0, TextureFormat.RGBA32, req =>
            {
                reading = false;
                if (req.hasError || this == null) return;
                EnsureCpu(w, h);
                cpu.LoadRawTextureData(req.GetData<byte>());
                Publish(cpu.EncodeToJPG(wantedQuality));
            });
        }

        void EnsureCpu(int w, int h)
        {
            if (cpu != null && cpu.width == w && cpu.height == h) return;
            if (cpu != null) Destroy(cpu);
            cpu = new Texture2D(w, h, TextureFormat.RGBA32, false);
        }

        void ReadNow(int w, int h)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = target;
            EnsureCpu(w, h);
            cpu.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            RenderTexture.active = prev;
            Publish(cpu.EncodeToJPG(wantedQuality));
        }

        static void Publish(byte[] jpg)
        {
            lock (gate) { latest = jpg; latestSeq++; }
        }

        void OnDestroy()
        {
            if (target != null) target.Release();
            if (cpu != null) Destroy(cpu);
        }
    }
}
