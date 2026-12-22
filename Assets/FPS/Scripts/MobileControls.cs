using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// On-screen controls for phones and tablets:
/// left side  – a floating stick (push it to the rim while going forward to sprint),
/// right side – drag to look around,
/// buttons    – JUMP, CROUCH/SLIDE (Q), DASH, RUN (toggle) and RAG (hold to go limp).
/// Touches are handled here directly (several at once), the uGUI canvas only draws.
/// Shown on mobile devices, or in the editor with <see cref="showInEditor"/> (the mouse acts as one finger).
/// </summary>
[DefaultExecutionOrder(-100)]
public class MobileControls : MonoBehaviour
{
    public static bool Active { get; private set; }
    public static Vector2 Move { get; private set; }
    /// <summary>Degrees to turn this frame (yaw, pitch).</summary>
    public static Vector2 LookDelta { get; private set; }
    public static bool JumpPressed { get; private set; }
    public static bool JumpHeld { get; private set; }
    public static bool Sprint { get; private set; }
    public static bool CrouchPressed { get; private set; }
    public static bool RagdollHeld { get; private set; }
    public static bool DashPressed { get; private set; }

    public FirstPersonController player;
    public bool showInEditor;
    [Tooltip("Degrees per screen height dragged")]
    public float lookSpeed = 170f;
    [Range(0.2f, 1f)] public float opacity = 0.75f;

    const float RefW = 1920f, RefH = 1080f;
    const float StickRadius = 130f, KnobRadius = 58f;

    class Pad
    {
        public string id, label;
        public Vector2 anchor;      // from the bottom-right corner, canvas units
        public float radius;
        public RectTransform rect;
        public Image image;
        public Text text;
        public int finger = -1;
        public bool on;              // toggles (RUN)
        public bool Held => finger >= 0;
    }

    readonly List<Pad> pads = new List<Pad>();
    Pad jump, crouch, run, rag, dash;
    Canvas canvas;
    RectTransform canvasRect, stickBase, stickKnob;
    Image stickBaseImage, stickKnobImage;
    Vector2 stickRestPos, stickOrigin;
    int stickFinger = -1, lookFinger = -1;
    Vector2 lookLast;
    bool mouseDown;
    Sprite circle;

    void Awake()
    {
        if (player == null) player = FindObjectOfType<FirstPersonController>();
        Active = Application.isMobilePlatform || (Application.isEditor && showInEditor);
        if (!Active) { enabled = false; return; }
        Input.multiTouchEnabled = true;
        Input.simulateMouseWithTouches = false;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        BuildUi();
    }

    void OnDestroy()
    {
        if (Active) { Active = false; Move = LookDelta = Vector2.zero; JumpHeld = Sprint = RagdollHeld = false; }
    }

    // ------------------------------------------------------------------ drawing

    void BuildUi()
    {
        circle = MakeCircle(128);
        var go = new GameObject("Mobile Controls", typeof(Canvas), typeof(CanvasScaler));
        go.transform.SetParent(transform, false);
        canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(RefW, RefH);
        scaler.matchWidthOrHeight = 1f;   // sizes follow the screen height (phones differ mostly in width)
        canvasRect = (RectTransform)go.transform;

        stickBase = Disc("Stick", canvasRect, StickRadius, out stickBaseImage, 0.22f);
        stickKnob = Disc("Knob", stickBase, KnobRadius, out stickKnobImage, 0.55f);
        stickBase.anchorMin = stickBase.anchorMax = Vector2.zero;
        stickRestPos = new Vector2(300f, 280f);
        stickBase.anchoredPosition = stickRestPos;

        jump = AddPad("jump", "JUMP", new Vector2(-230f, 230f), 110f);
        crouch = AddPad("crouch", "CROUCH", new Vector2(-480f, 150f), 84f);
        dash = AddPad("dash", "DASH", new Vector2(-470f, 370f), 80f);
        run = AddPad("run", "RUN", new Vector2(-210f, 490f), 74f);
        rag = AddPad("rag", "RAG", new Vector2(-690f, 190f), 66f);
        ApplySafeArea();
    }

    Pad AddPad(string id, string label, Vector2 anchor, float radius)
    {
        var p = new Pad { id = id, label = label, anchor = anchor, radius = radius };
        p.rect = Disc(label, canvasRect, radius, out p.image, 0.3f);
        p.rect.anchorMin = p.rect.anchorMax = new Vector2(1f, 0f);
        p.rect.anchoredPosition = anchor;
        var t = new GameObject("Label", typeof(RectTransform), typeof(Text));
        t.transform.SetParent(p.rect, false);
        var tr = (RectTransform)t.transform;
        tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one; tr.offsetMin = tr.offsetMax = Vector2.zero;
        p.text = t.GetComponent<Text>();
        p.text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        p.text.fontSize = Mathf.RoundToInt(radius * 0.36f);
        p.text.fontStyle = FontStyle.Bold;
        p.text.alignment = TextAnchor.MiddleCenter;
        p.text.color = new Color(1f, 1f, 1f, opacity);
        p.text.text = label;
        p.text.raycastTarget = false;
        pads.Add(p);
        return p;
    }

    RectTransform Disc(string discName, RectTransform parent, float radius, out Image img, float alpha)
    {
        var go = new GameObject(discName, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.sizeDelta = Vector2.one * radius * 2f;
        img = go.GetComponent<Image>();
        img.sprite = circle;
        img.color = new Color(0.08f, 0.09f, 0.11f, alpha * opacity);
        img.raycastTarget = false;
        return rt;
    }

    /// <summary>A soft-edged white disc with a thin ring.</summary>
    static Sprite MakeCircle(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[size * size];
        float c = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / c;
                float fill = Mathf.Clamp01((1f - d) * c * 0.9f);
                float ring = Mathf.Clamp01(1f - Mathf.Abs(d - 0.94f) * c * 0.35f);
                float a = Mathf.Max(fill * 0.85f, ring);
                byte v = (byte)Mathf.Lerp(255f, 235f, fill);
                px[y * size + x] = new Color32(v, v, v, (byte)(a * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    void ApplySafeArea()
    {
        // keep the controls out of notches and rounded corners
        var sa = Screen.safeArea;
        float scale = canvas.scaleFactor > 0 ? canvas.scaleFactor : Screen.height / RefH;
        float left = sa.xMin / scale, right = (Screen.width - sa.xMax) / scale, bottom = sa.yMin / scale;
        stickRestPos = new Vector2(300f + left, 280f + bottom);
        if (stickFinger < 0) stickBase.anchoredPosition = stickRestPos;
        foreach (var p in pads) p.rect.anchoredPosition = p.anchor + new Vector2(-right, bottom);
    }

    // ------------------------------------------------------------------ touches

    struct Finger { public int id; public Vector2 pos; public TouchPhase phase; }
    readonly List<Finger> fingers = new List<Finger>();

    void Update()
    {
        JumpPressed = CrouchPressed = DashPressed = false;
        LookDelta = Vector2.zero;
        if (Screen.width <= 0) return;
        ApplySafeArea();

        fingers.Clear();
        for (int i = 0; i < Input.touchCount; i++)
        {
            var t = Input.GetTouch(i);
            fingers.Add(new Finger { id = t.fingerId, pos = t.position, phase = t.phase });
        }
        if (Input.touchCount == 0 && Application.isEditor)
        {
            // the mouse as one finger, for trying the layout in the editor
            if (Input.GetMouseButtonDown(0)) { mouseDown = true; fingers.Add(new Finger { id = 99, pos = Input.mousePosition, phase = TouchPhase.Began }); }
            else if (mouseDown && Input.GetMouseButton(0)) fingers.Add(new Finger { id = 99, pos = Input.mousePosition, phase = TouchPhase.Moved });
            else if (mouseDown) { mouseDown = false; fingers.Add(new Finger { id = 99, pos = Input.mousePosition, phase = TouchPhase.Ended }); }
        }

        float scale = canvas.scaleFactor > 0 ? canvas.scaleFactor : 1f;
        foreach (var f in fingers)
        {
            Vector2 p = f.pos / scale;   // canvas units from the bottom-left
            switch (f.phase)
            {
                case TouchPhase.Began: Begin(f.id, p); break;
                case TouchPhase.Moved:
                case TouchPhase.Stationary: Drag(f.id, p); break;
                default: End(f.id); break;
            }
        }

        // RUN: toggled, or the stick pushed to its rim while going forward
        bool rimSprint = stickFinger >= 0 && Move.magnitude > 0.95f && Move.y > 0.5f;
        Sprint = run.on || rimSprint;
        JumpHeld = jump.Held;
        RagdollHeld = rag.Held;

        // CROUCH reads SLIDE when a press would slide, STAND when crouched
        if (player != null)
            crouch.text.text = player.IsSliding ? "STAND" : player.IsCrouching ? "STAND" : player.IsGrounded && player.HorizontalSpeed >= player.slideStartSpeed ? "SLIDE" : "CROUCH";

        dash.text.color = new Color(1f, 1f, 1f, opacity * (player == null || player.CanDash ? 1f : 0.35f));
        foreach (var pad in pads)
        {
            bool lit = pad.Held || pad.on;
            pad.image.color = lit ? new Color(1f, 0.62f, 0.18f, 0.55f * opacity + 0.2f) : new Color(0.08f, 0.09f, 0.11f, 0.3f * opacity);
            pad.rect.localScale = Vector3.one * (pad.Held ? 0.93f : 1f);
        }
    }

    /// <summary>Canvas width in canvas units (falls back to the screen before the canvas has a size).</summary>
    float CanvasWidth
    {
        get
        {
            if (canvasRect.rect.width > 1f) return canvasRect.rect.width;
            float scale = canvas.scaleFactor > 0 ? canvas.scaleFactor : 1f;
            return Mathf.Max(Screen.width, 1) / scale;
        }
    }

    void Begin(int id, Vector2 p)
    {
        float w = CanvasWidth;
        foreach (var pad in pads)
        {
            Vector2 center = new Vector2(w, 0f) + pad.rect.anchoredPosition;
            if ((p - center).magnitude <= pad.radius * 1.15f && pad.finger < 0)
            {
                pad.finger = id;
                if (pad == jump) JumpPressed = true;
                else if (pad == crouch) CrouchPressed = true;
                else if (pad == dash) DashPressed = true;
                else if (pad == run) pad.on = !pad.on;
                return;
            }
        }
        if (p.x < w * 0.45f && stickFinger < 0)
        {
            stickFinger = id;
            stickOrigin = p;
            stickBase.anchoredPosition = p;
            stickKnob.anchoredPosition = Vector2.zero;
            stickBaseImage.color = new Color(0.08f, 0.09f, 0.11f, 0.35f * opacity);
            return;
        }
        if (p.x >= w * 0.45f && lookFinger < 0)
        {
            lookFinger = id;
            lookLast = p;
        }
    }

    void Drag(int id, Vector2 p)
    {
        if (id == stickFinger)
        {
            Vector2 d = Vector2.ClampMagnitude(p - stickOrigin, StickRadius);
            stickKnob.anchoredPosition = d;
            var m = d / StickRadius;
            // a small dead zone so a resting thumb doesn't creep
            Move = m.magnitude < 0.12f ? Vector2.zero : m;
        }
        else if (id == lookFinger)
        {
            Vector2 d = p - lookLast;
            lookLast = p;
            LookDelta += new Vector2(d.x, -d.y) / RefH * lookSpeed;
        }
    }

    void End(int id)
    {
        if (id == stickFinger)
        {
            stickFinger = -1;
            Move = Vector2.zero;
            stickBase.anchoredPosition = stickRestPos;
            stickKnob.anchoredPosition = Vector2.zero;
            stickBaseImage.color = new Color(0.08f, 0.09f, 0.11f, 0.22f * opacity);
            run.on = false;   // letting go of the stick ends a toggled sprint
        }
        if (id == lookFinger) lookFinger = -1;
        foreach (var pad in pads) if (pad.finger == id) pad.finger = -1;
    }

    // ------------------------------------------------------------------ for tests

    /// <summary>Screen position (pixels) of a button's centre: "jump", "crouch", "dash", "run" or "rag".</summary>
    public Vector2 ScreenPosOf(string id)
    {
        float scale = canvas.scaleFactor > 0 ? canvas.scaleFactor : 1f;
        foreach (var p in pads)
            if (p.id == id) return (new Vector2(CanvasWidth, 0f) + p.rect.anchoredPosition) * scale;
        return Vector2.zero;
    }

    /// <summary>A screen position (pixels) in the stick area, away from the buttons.</summary>
    public Vector2 StickAreaScreenPos()
    {
        float scale = canvas.scaleFactor > 0 ? canvas.scaleFactor : 1f;
        return new Vector2(CanvasWidth * 0.06f, 110f) * scale;
    }

    /// <summary>Feeds a finger as if it touched the screen at <paramref name="screenPos"/> (pixels).</summary>
    public void SimulateFinger(int id, Vector2 screenPos, TouchPhase phase)
    {
        float scale = canvas.scaleFactor > 0 ? canvas.scaleFactor : 1f;
        var p = screenPos / scale;
        if (phase == TouchPhase.Began) Begin(id, p);
        else if (phase == TouchPhase.Moved) Drag(id, p);
        else End(id);
    }
}
