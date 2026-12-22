using UnityEngine;

/// <summary>A small "ArenaSaw v0.1.0-alpha" in the corner, so test builds can be told apart.</summary>
public class VersionLabel : MonoBehaviour
{
    GUIStyle style;

    void OnGUI()
    {
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.label) { fontSize = Mathf.Max(11, Screen.height / 60), alignment = TextAnchor.UpperLeft };
            style.normal.textColor = new Color(1f, 1f, 1f, 0.55f);
        }
        var sa = Screen.safeArea;
        GUI.Label(new Rect(sa.xMin + 12, Screen.height - sa.yMax + 8, 400, 40), ArenaSawInfo.Name + " " + ArenaSawInfo.DisplayVersion, style);
    }
}
