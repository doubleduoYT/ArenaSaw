using UnityEngine;

/// <summary>
/// Frame rate: synced to the display (VSync), set before the first scene loads.
/// PC: VSync on, no extra cap, so the game runs at the monitor's refresh rate without tearing.
/// Phones: they always sync to the display, but Unity caps mobile games at 30 fps by default;
/// here the cap is the screen's own refresh rate (60, 90, 120 Hz …).
/// </summary>
public static class FrameRateSettings
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Apply()
    {
        if (Application.isMobilePlatform)
        {
            QualitySettings.vSyncCount = 0;   // ignored on phones; targetFrameRate decides
            Application.targetFrameRate = DisplayHz();
        }
        else
        {
            QualitySettings.vSyncCount = 1;
            Application.targetFrameRate = -1;
        }
    }

    /// <summary>The screen's refresh rate, at least 60.</summary>
    public static int DisplayHz()
    {
        double hz = Screen.currentResolution.refreshRateRatio.value;
        return Mathf.Max(60, Mathf.RoundToInt((float)hz));
    }
}
