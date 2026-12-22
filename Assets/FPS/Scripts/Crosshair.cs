using UnityEngine;

/// <summary>A small dot in the middle of the screen, hidden while the cursor is free.</summary>
public class Crosshair : MonoBehaviour
{
    public float size = 4f;
    public Color color = new Color(1f, 1f, 1f, 0.85f);
    Texture2D dot;

    void OnGUI()
    {
        if (Cursor.lockState != CursorLockMode.Locked && Application.isPlaying && !Application.isBatchMode && !MobileControls.Active) return;
        if (dot == null)
        {
            dot = new Texture2D(1, 1);
            dot.SetPixel(0, 0, Color.white);
            dot.Apply();
        }
        float s = size * Mathf.Max(1f, Screen.height / 1080f);
        var r = new Rect((Screen.width - s) * 0.5f, (Screen.height - s) * 0.5f, s, s);
        var old = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, color.a * 0.5f);
        GUI.DrawTexture(new Rect(r.x - 1, r.y - 1, s + 2, s + 2), dot);
        GUI.color = color;
        GUI.DrawTexture(r, dot);
        GUI.color = old;
    }
}
