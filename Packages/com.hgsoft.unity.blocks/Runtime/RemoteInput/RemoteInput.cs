using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace UniBlocks.Input
{
    /// <summary>
    /// Touch controls sent from the UniBlocks app while the game runs in the server's editor.
    /// Read it next to your keyboard input, e.g.
    /// <code>move += RemoteInput.Move; if (RemoteInput.GetButtonDown("jump")) Jump();</code>
    /// Everything reads as zero / not pressed when no app is driving the game, and in player builds.
    /// Button names the app sends: "jump", "sprint", "fire", "crouch", "reload", "use".
    /// </summary>
    public static class RemoteInput
    {
        /// <summary>No message for this long releases everything (app closed, network gone).</summary>
        const double TimeoutSeconds = 0.6;

        static readonly object gate = new object();
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static double lastMessage = -10;
        static Vector2 move, lookPending;
        static readonly HashSet<string> held = new HashSet<string>();
        static readonly Dictionary<string, int> presses = new Dictionary<string, int>();

        // per-frame snapshot, so every script sees the same values during one frame
        static int frame = -1;
        static Vector2 frameLook;
        static readonly HashSet<string> frameDown = new HashSet<string>();
        static readonly Dictionary<string, int> seenPresses = new Dictionary<string, int>();

        /// <summary>True while the app is sending controls.</summary>
        public static bool Active { get { lock (gate) return clock.Elapsed.TotalSeconds - lastMessage < TimeoutSeconds; } }

        /// <summary>Left stick: x = strafe, y = forward, each -1..1.</summary>
        public static Vector2 Move { get { lock (gate) return Active ? move : Vector2.zero; } }

        /// <summary>Look drag this frame in degrees (x = yaw, y = pitch, positive = down).</summary>
        public static Vector2 LookDelta { get { Snapshot(); return frameLook; } }

        public static bool GetButton(string name) { lock (gate) return Active && held.Contains(name); }

        /// <summary>True in the one frame after the button was tapped (taps between frames are not lost).</summary>
        public static bool GetButtonDown(string name) { Snapshot(); return frameDown.Contains(name); }

        /// <summary>Called by the bridge (any thread) for each message from the app.</summary>
        public static void Apply(Vector2 newMove, Vector2 lookDelta, IEnumerable<string> heldButtons, IEnumerable<string> pressedButtons)
        {
            lock (gate)
            {
                lastMessage = clock.Elapsed.TotalSeconds;
                move = Vector2.ClampMagnitude(newMove, 1f);
                lookPending += lookDelta;
                held.Clear();
                if (heldButtons != null) foreach (var b in heldButtons) if (!string.IsNullOrEmpty(b)) held.Add(b);
                if (pressedButtons != null)
                    foreach (var b in pressedButtons)
                        if (!string.IsNullOrEmpty(b)) presses[b] = (presses.TryGetValue(b, out var n) ? n : 0) + 1;
            }
        }

        static void Snapshot()
        {
            int f = Time.frameCount;
            if (f == frame) return;
            frame = f;
            lock (gate)
            {
                frameLook = lookPending;
                lookPending = Vector2.zero;
                frameDown.Clear();
                foreach (var kv in presses)
                {
                    seenPresses.TryGetValue(kv.Key, out var seen);
                    if (kv.Value > seen) frameDown.Add(kv.Key);
                    seenPresses[kv.Key] = kv.Value;
                }
            }
        }
    }
}
