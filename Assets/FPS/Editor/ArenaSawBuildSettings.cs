using System;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Keeps Player Settings in step with <see cref="ArenaSawInfo"/> (name, developer, package id, version) and the
/// platform choices of the game: Android is IL2CPP / ARM64 / landscape, Windows opens full screen.
/// Runs when the editor loads and again before every build.
/// </summary>
[InitializeOnLoad]
public class ArenaSawBuildSettings : IPreprocessBuildWithReport
{
    static ArenaSawBuildSettings() => EditorApplication.delayCall += Apply;

    public int callbackOrder => -1000;
    public void OnPreprocessBuild(BuildReport report) => Apply();

    [MenuItem("FPS/ArenaSaw 빌드 설정 적용")]
    public static void Apply()
    {
        bool changed = false;
        void Set<T>(T now, T want, Action<T> set) { if (!Equals(now, want)) { set(want); changed = true; } }

        Set(PlayerSettings.companyName, ArenaSawInfo.Developer, v => PlayerSettings.companyName = v);
        Set(PlayerSettings.productName, ArenaSawInfo.Name, v => PlayerSettings.productName = v);
        Set(PlayerSettings.bundleVersion, ArenaSawInfo.Version, v => PlayerSettings.bundleVersion = v);
        Set(PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Android), ArenaSawInfo.Id, v => PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, v));
        Set(PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Standalone), ArenaSawInfo.Id, v => PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Standalone, v));
        Set(PlayerSettings.Android.bundleVersionCode, AndroidCode(ArenaSawInfo.Version), v => PlayerSettings.Android.bundleVersionCode = v);

        // Android: 64-bit ARM phones, landscape
        Set(PlayerSettings.GetScriptingBackend(BuildTargetGroup.Android), ScriptingImplementation.IL2CPP, v => PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, v));
        Set(PlayerSettings.Android.targetArchitectures, AndroidArchitecture.ARM64, v => PlayerSettings.Android.targetArchitectures = v);
        Set(PlayerSettings.Android.minSdkVersion, AndroidSdkVersions.AndroidApiLevel24, v => PlayerSettings.Android.minSdkVersion = v);
        Set(PlayerSettings.defaultInterfaceOrientation, UIOrientation.AutoRotation, v => PlayerSettings.defaultInterfaceOrientation = v);
        Set(PlayerSettings.allowedAutorotateToPortrait, false, v => PlayerSettings.allowedAutorotateToPortrait = v);
        Set(PlayerSettings.allowedAutorotateToPortraitUpsideDown, false, v => PlayerSettings.allowedAutorotateToPortraitUpsideDown = v);
        Set(PlayerSettings.allowedAutorotateToLandscapeLeft, true, v => PlayerSettings.allowedAutorotateToLandscapeLeft = v);
        Set(PlayerSettings.allowedAutorotateToLandscapeRight, true, v => PlayerSettings.allowedAutorotateToLandscapeRight = v);

        // Windows: full screen at the desktop resolution
        Set(PlayerSettings.fullScreenMode, FullScreenMode.FullScreenWindow, v => PlayerSettings.fullScreenMode = v);

        if (changed)
        {
            AssetDatabase.SaveAssets();
            Debug.Log($"ArenaSaw: Player Settings set to {ArenaSawInfo.Name} {ArenaSawInfo.DisplayVersion} ({ArenaSawInfo.Id}, versionCode {PlayerSettings.Android.bundleVersionCode})");
        }
    }

    /// <summary>
    /// Grows with every release: 1.2.3-alpha &lt; 1.2.3-beta &lt; 1.2.3-rc &lt; 1.2.3 &lt; 1.2.4-alpha.
    /// ((X*100 + Y)*100 + Z)*100 + stage, stage = alpha 10+n, beta 40+n, rc 70+n, release 99 (same rule as UniBlocks).
    /// </summary>
    public static int AndroidCode(string version)
    {
        var m = Regex.Match(version.Trim(), @"^v?(\d+)\.(\d+)\.(\d+)(?:-(alpha|beta|rc)(?:\.?(\d+))?)?$", RegexOptions.IgnoreCase);
        if (!m.Success) throw new ArgumentException("ArenaSawInfo.Version must look like 1.2.3 or 1.2.3-alpha: " + version);
        int n = m.Groups[5].Success ? Math.Min(int.Parse(m.Groups[5].Value), 29) : 0;
        int stage = !m.Groups[4].Success ? 99 : m.Groups[4].Value.ToLowerInvariant() switch { "alpha" => 10 + n, "beta" => 40 + n, _ => 70 + n };
        return ((int.Parse(m.Groups[1].Value) * 100 + int.Parse(m.Groups[2].Value)) * 100 + int.Parse(m.Groups[3].Value)) * 100 + stage;
    }
}
