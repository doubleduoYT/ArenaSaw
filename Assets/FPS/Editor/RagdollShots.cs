using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Pictures of the ragdoll falling, from outside, frame by frame — for judging how it moves.
/// Batch: -executeMethod RagdollShots.Run -ragshots &lt;dir&gt;
/// </summary>
public static class RagdollShots
{
    const float Dt = 1f / 60f;
    static FirstPersonController pc;
    static PlayerRagdoll rag;
    static Camera cam;

    public static void Run()
    {
        var physicsMode = Physics.simulationMode;   // a project setting: put it back afterwards
        try { Go(); }
        catch (Exception e) { Debug.LogException(e); }
        finally { Physics.simulationMode = physicsMode; }
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }

    static void Call(object target, string method) =>
        target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.Invoke(target, null);

    static void Go()
    {
        var args = Environment.GetCommandLineArgs();
        string dir = args[Array.IndexOf(args, "-ragshots") + 1];
        Directory.CreateDirectory(dir);
        EditorSceneManager.OpenScene("Assets/FPS/Scenes/Playground.unity");
        pc = UnityEngine.Object.FindObjectOfType<FirstPersonController>();
        rag = pc.GetComponent<PlayerRagdoll>();
        pc.useDeviceInput = false;
        pc.lookSmoothing = 0f;
        Physics.simulationMode = SimulationMode.Script;
        Call(rag, "Awake");
        Call(pc, "Awake");
        cam = new GameObject("Shot camera").AddComponent<Camera>();
        cam.fieldOfView = 45f;

        // 1) standing still, R
        Place(new Vector3(40f, 0.02f, -30f), 0f);
        Series(dir, "stand", new FirstPersonController.PlayerInput { ragdoll = true }, new[] { 0f, 0.15f, 0.35f, 0.6f, 1.0f, 2.0f }, new Vector3(3.2f, 1.3f, 0.5f));
        Recover();

        // 2) running, R
        Place(new Vector3(40f, 0.02f, -50f), 0f);
        Sim(1.5f, new FirstPersonController.PlayerInput { move = Vector2.up, sprint = true });
        Series(dir, "run", new FirstPersonController.PlayerInput { ragdoll = true }, new[] { 0f, 0.2f, 0.5f, 1.0f, 2.0f }, new Vector3(3.5f, 1.4f, 1.5f));
        Recover();

        // 3) the 6 m fall
        Place(new Vector3(21.1f, 6.04f, -14.1f), 0f);
        var walk = new FirstPersonController.PlayerInput { move = Vector2.up };
        for (int i = 0; i < 400 && !pc.IsRagdolled; i++) Step(walk);
        Series(dir, "fall", new FirstPersonController.PlayerInput { ragdoll = true }, new[] { 0f, 0.2f, 0.6f, 1.5f }, new Vector3(0f, 2.2f, 3.5f));
        Recover();

        // getting up: the first frames after standing
        Place(new Vector3(40f, 0.02f, -30f), 0f);
        Sim(2f, new FirstPersonController.PlayerInput { ragdoll = true });
        Debug.Log($"RAGSHOT parts after 2 s: {Describe()}");
        UnityEngine.Object.DestroyImmediate(cam.gameObject);
        Debug.Log("RAGSHOT done");
    }

    static string Describe()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var rb in rag.GetComponentsInChildren<Rigidbody>(true)) sb.Append(rb.name).Append(' ');
        var root = rag.Head.parent;
        foreach (Transform t in root)
            sb.Append($"\n  {t.name}: pos {t.position.y:0.00} up {Vector3.Angle(t.up, Vector3.up):0}°");
        return sb.ToString();
    }

    static void Place(Vector3 pos, float yaw)
    {
        var cc = pc.GetComponent<CharacterController>();
        cc.enabled = false;
        pc.transform.SetPositionAndRotation(pos, Quaternion.Euler(0, yaw, 0));
        cc.enabled = true;
        typeof(FirstPersonController).GetField("horizontal", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(pc, Vector3.zero);
        foreach (var f in new[] { "yaw", "targetYaw" })
            typeof(FirstPersonController).GetField(f, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(pc, yaw);
        Physics.SyncTransforms();
        Sim(0.3f, default);
    }

    static void Recover()
    {
        for (float t = 0; pc.IsRagdolled && t < 15f; t += Dt) Step(default);
    }

    static void Step(FirstPersonController.PlayerInput input)
    {
        pc.Tick(input, Dt);
        Physics.Simulate(Dt);
        Physics.SyncTransforms();
    }

    static void Sim(float seconds, FirstPersonController.PlayerInput input)
    {
        for (int i = 0; i < Mathf.RoundToInt(seconds / Dt); i++) Step(input);
    }

    static void Series(string dir, string name, FirstPersonController.PlayerInput input, float[] times, Vector3 offset)
    {
        float t = 0;
        Step(input);
        Vector3 anchor = rag.Pelvis.position;
        foreach (var at in times)
        {
            while (t < at) { Step(input); t += Dt; }
            Vector3 target = rag.Pelvis.position + Vector3.up * 0.3f;
            cam.transform.position = anchor + Quaternion.Euler(0, pc.transform.eulerAngles.y, 0) * offset;
            cam.transform.LookAt(target);
            Render(Path.Combine(dir, $"{name}_{at:0.00}.png"));
        }
    }

    static void Render(string path)
    {
        var rt = new RenderTexture(800, 600, 24) { antiAliasing = 4 };
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(800, 600, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 800, 600), 0, 0);
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        RenderTexture.active = null;
        cam.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(rt);
        UnityEngine.Object.DestroyImmediate(tex);
    }
}
