using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Checks the ragdoll in real play mode, with Unity stepping physics itself (as in the game): hold R for 2 s,
/// the body must fall, then let go and it must get up.
/// Batch: -executeMethod PlayModeRagdollCheck.Run   — writes PLAYCHECK lines and exits 0 (pass) or 1.
/// </summary>
[InitializeOnLoad]
public static class PlayModeRagdollCheck
{
    const string Key = "PlayModeRagdollCheck.active";

    static PlayModeRagdollCheck()
    {
        // entering play mode reloads scripts: pick the check up again afterwards
        if (SessionState.GetBool(Key, false)) EditorApplication.playModeStateChanged += OnState;
    }

    public static void Run()
    {
        SessionState.SetBool(Key, true);
        Debug.Log("PLAYCHECK physics mode " + Physics.simulationMode);
        EditorSceneManager.OpenScene("Assets/FPS/Scenes/Playground.unity");
        EditorApplication.playModeStateChanged += OnState;
        EditorApplication.isPlaying = true;
    }

    static float started;
    static int stage;
    static Vector3 pelvisStart;
    static float lowest;

    static void OnState(PlayModeStateChange s)
    {
        if (s == PlayModeStateChange.EnteredPlayMode)
        {
            started = Time.realtimeSinceStartup;
            stage = 0;
            EditorApplication.update += Drive;
        }
    }

    static void Finish(bool pass, string why)
    {
        EditorApplication.update -= Drive;
        SessionState.SetBool(Key, false);
        Debug.Log((pass ? "PLAYCHECK PASS " : "PLAYCHECK FAIL ") + why);
        EditorApplication.isPlaying = false;
        if (Application.isBatchMode) EditorApplication.Exit(pass ? 0 : 1);
    }

    static void Drive()
    {
        var pc = Object.FindObjectOfType<FirstPersonController>();
        if (pc == null) { Finish(false, "no player"); return; }
        var rag = pc.ragdoll;
        float t = Time.realtimeSinceStartup - started;
        pc.useDeviceInput = false;

        switch (stage)
        {
            case 0:   // settle, then press R
                if (t < 1f) return;
                pc.virtualInput.ragdoll = true;
                stage = 1;
                return;
            case 1:
                if (!pc.IsRagdolled) { if (t > 2f) Finish(false, "R did not go limp"); return; }
                pelvisStart = rag.Pelvis.position;
                lowest = pelvisStart.y;
                started = Time.realtimeSinceStartup;
                stage = 2;
                return;
            case 2:   // hold R for 2 s: the body must fall
                lowest = Mathf.Min(lowest, rag.Pelvis.position.y);
                if (t < 2f) return;
                Debug.Log($"PLAYCHECK pelvis {pelvisStart.y:0.00} m → lowest {lowest:0.00} m, moved {Vector3.Distance(pelvisStart, rag.Pelvis.position):0.00} m, physics {Physics.simulationMode}, fixed steps {Time.fixedDeltaTime:0.000}s");
                if (pelvisStart.y - lowest < 0.3f) { Finish(false, "the body did not fall (frozen)"); return; }
                pc.virtualInput.ragdoll = false;
                started = Time.realtimeSinceStartup;
                stage = 3;
                return;
            case 3:   // let go: it must get up
                if (!pc.IsRagdolled) { Finish(true, $"fell and got up again {t:0.0} s after letting go"); return; }
                if (t > 10f) Finish(false, "did not get up within 10 s");
                return;
        }
    }
}
