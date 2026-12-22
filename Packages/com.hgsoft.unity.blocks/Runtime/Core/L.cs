using System;
using System.Collections.Generic;
using UnityEngine;

namespace UniBlocks
{
    /// <summary>
    /// UI language. Texts are written in Korean in the code and looked up in <see cref="StringsEn"/> for English.
    /// "Auto" follows the system language (Korean → 한국어, anything else → English).
    /// </summary>
    public static class L
    {
        public enum Lang { Ko, En }
        const string PrefKey = "uniblocks.lang";   // -1 auto, 0 ko, 1 en

        public static event Action Changed;

        /// <summary>The language shown now.</summary>
        public static Lang Current => (Lang)ResolvedIndex();

        /// <summary>null = follow the system.</summary>
        public static Lang? Choice
        {
            get { int v = GetPref(); return v < 0 ? (Lang?)null : (Lang)v; }
            set { SetPref(value.HasValue ? (int)value.Value : -1); Changed?.Invoke(); }
        }

        /// <summary>Switches between 한국어 and English.</summary>
        public static void Toggle() => Choice = Current == Lang.Ko ? Lang.En : Lang.Ko;

        /// <summary>Label for the language button: the language you would switch to.</summary>
        public static string SwitchLabel => Current == Lang.Ko ? "English" : "한국어";

        public static bool English => Current == Lang.En;

        /// <summary>The text in the current language.</summary>
        public static string T(string ko) => T(ko, Current);

        public static string T(string ko, Lang lang)
        {
            if (lang == Lang.Ko || string.IsNullOrEmpty(ko)) return ko;
            return StringsEn.Map.TryGetValue(ko, out var en) ? en : ko;
        }

        /// <summary>string.Format on the translated pattern ("{0}개" → "{0} items").</summary>
        public static string F(string koPattern, params object[] args) => string.Format(T(koPattern), args);

        public static string F(Lang lang, string koPattern, params object[] args) => string.Format(T(koPattern, lang), args);

        public static bool Has(string ko) => StringsEn.Map.ContainsKey(ko);

        static int ResolvedIndex()
        {
            int v = GetPref();
            if (v >= 0) return v;
            return Application.systemLanguage == SystemLanguage.Korean ? 0 : 1;
        }

        static int GetPref()
        {
#if UNITY_EDITOR
            return UnityEditor.EditorPrefs.GetInt(PrefKey, -1);
#else
            return PlayerPrefs.GetInt(PrefKey, -1);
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
