using UnityEngine;

/// <summary>Name and version of the game. Assets/FPS/Editor/ArenaSawBuildSettings.cs copies them into Player Settings.</summary>
public static class ArenaSawInfo
{
    public const string Name = "ArenaSaw";
    public const string Developer = "HGSoft";
    public const string Id = "com.hgsoft.arenasaw";
    /// <summary>"X.Y.Z", with "-alpha", "-beta" or "-rc" (and a number, as in "-beta.2") for test releases.</summary>
    public const string Version = "0.1.0-alpha";
    public static string DisplayVersion => "v" + Version;
}
