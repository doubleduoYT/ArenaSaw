using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace UniBlocks
{
    /// <summary>
    /// Light/dark theme. "Auto" follows the Unity editor skin in the editor and the system setting on Android.
    /// Views add themselves with <see cref="Track"/>; the root gets the "dark" class when the dark theme is on.
    /// </summary>
    public static class UniTheme
    {
        public enum Mode { Auto, Light, Dark }
        const string PrefKey = "uniblocks.theme";

        public static event Action Changed;

        public static Mode Current
        {
            get => (Mode)GetPref();
            set { SetPref((int)value); Refresh(); }
        }

        /// <summary>Whether the dark theme is showing now.</summary>
        public static bool IsDark { get; private set; } = Resolve();

        public static string Label(Mode m) => m switch { Mode.Light => L.T("라이트"), Mode.Dark => L.T("다크"), _ => L.T("자동") };

        /// <summary>Auto → Light → Dark → Auto.</summary>
        public static void Cycle() => Current = (Mode)(((int)Current + 1) % 3);

        /// <summary>Re-reads the system/editor setting (call when the app comes back to the front).</summary>
        public static void Refresh()
        {
            bool dark = Resolve();
            if (dark == IsDark) { Changed?.Invoke(); return; }
            IsDark = dark;
            Changed?.Invoke();
        }

        /// <summary>Keeps the "dark" class on <paramref name="root"/> in step with the theme while it is attached.</summary>
        public static void Track(VisualElement root)
        {
            void Apply() => root.EnableInClassList("dark", IsDark);
            root.RegisterCallback<AttachToPanelEvent>(_ => { Changed += Apply; Apply(); });
            root.RegisterCallback<DetachFromPanelEvent>(_ => Changed -= Apply);
            Apply();
        }

        static bool Resolve()
        {
            switch ((Mode)GetPref())
            {
                case Mode.Light: return false;
                case Mode.Dark: return true;
                default: return SystemDark();
            }
        }

        static bool SystemDark()
        {
#if UNITY_EDITOR
            return UnityEditor.EditorGUIUtility.isProSkin;
#elif UNITY_ANDROID
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                using var res = activity.Call<AndroidJavaObject>("getResources");
                using var config = res.Call<AndroidJavaObject>("getConfiguration");
                int uiMode = config.Get<int>("uiMode");
                return (uiMode & 0x30) == 0x20;   // UI_MODE_NIGHT_YES
            }
            catch { return false; }
#else
            return false;
#endif
        }

        static int GetPref()
        {
#if UNITY_EDITOR
            return UnityEditor.EditorPrefs.GetInt(PrefKey, 0);
#else
            return PlayerPrefs.GetInt(PrefKey, 0);
#endif
        }

        static void SetPref(int v)
        {
#if UNITY_EDITOR
            UnityEditor.EditorPrefs.SetInt(PrefKey, v);
#else
            PlayerPrefs.SetInt(PrefKey, v);
            PlayerPrefs.Save();
#endif
        }
    }
}
