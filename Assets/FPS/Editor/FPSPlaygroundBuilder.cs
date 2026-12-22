using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Builds the FPS test scene: a grid floor, a few blocks, stairs, a ramp and ledges to test movement against,
/// sun and sky, and the empty first-person player.
/// Menu: FPS ▸ 플레이그라운드 장면 다시 만들기. Batch: -executeMethod FPSPlaygroundBuilder.BuildFromCommandLine
/// </summary>
public static class FPSPlaygroundBuilder
{
    const string Root = "Assets/FPS";
    const string ScenePath = Root + "/Scenes/Playground.unity";

    [MenuItem("FPS/플레이그라운드 장면 다시 만들기")]
    public static void Build()
    {
        Directory.CreateDirectory(Root + "/Scenes");
        Directory.CreateDirectory(Root + "/Textures");
        Directory.CreateDirectory(Root + "/Materials");

        var floorTex = GridTexture("FloorGrid", new Color32(58, 62, 68, 255), new Color32(92, 98, 108, 255), new Color32(140, 148, 160, 255));
        var propTex = GridTexture("PropGrid", new Color32(196, 120, 64, 255), new Color32(214, 140, 84, 255), new Color32(236, 176, 124, 255));
        var wallTex = GridTexture("WallGrid", new Color32(150, 156, 166, 255), new Color32(170, 176, 186, 255), new Color32(200, 206, 214, 255));
        var floorMat = Material("Floor", floorTex, 0.18f);
        var propMat = Material("Prop", propTex, 0.12f);
        var wallMat = Material("Wall", wallTex, 0.1f);

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // ---- light and sky
        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.color = new Color(1f, 0.956f, 0.88f);
        sun.intensity = 1.15f;
        sun.shadows = LightShadows.Soft;
        sun.shadowStrength = 0.85f;
        sun.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
        RenderSettings.sun = sun;
        RenderSettings.skybox = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Skybox.mat");
        // fixed sky/horizon/ground colours: lit right away, no lighting bake needed
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.60f, 0.68f, 0.80f);
        RenderSettings.ambientEquatorColor = new Color(0.48f, 0.50f, 0.54f);
        RenderSettings.ambientGroundColor = new Color(0.30f, 0.29f, 0.28f);
        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = new Color(0.72f, 0.78f, 0.86f);
        RenderSettings.fogStartDistance = 60f;
        RenderSettings.fogEndDistance = 220f;
        QualitySettings.shadowDistance = 90f;
        QualitySettings.shadowCascades = 4;
        QualitySettings.shadows = ShadowQuality.All;
        QualitySettings.shadowResolution = ShadowResolution.VeryHigh;
        QualitySettings.antiAliasing = 4;

        // ---- floor: 120 m square, its top at y = 0
        var level = new GameObject("Level").transform;
        Box("Floor", level, new Vector3(0, -0.5f, 0), new Vector3(120, 1, 120), floorMat, 0.5f);

        // ---- things to move against
        var props = new GameObject("Props").transform;
        props.SetParent(level);
        // crates of different heights: 0.5 m steps up, 1 m needs a jump, 2 m is out of reach
        Box("Crate 0.5m", props, new Vector3(-4, 0.25f, 8), new Vector3(1.5f, 0.5f, 1.5f), propMat, 1f);
        Box("Crate 1m", props, new Vector3(-6.5f, 0.5f, 8), new Vector3(2f, 1f, 2f), propMat, 1f);
        Box("Crate 2m", props, new Vector3(-9.5f, 1f, 8), new Vector3(2f, 2f, 2f), propMat, 1f);
        Box("Crate small", props, new Vector3(-6.9f, 1.25f, 8.4f), new Vector3(0.8f, 0.5f, 0.8f), propMat, 1f);

        // stairs: 0.2 m risers, 0.35 m treads, up to a platform
        var stairs = new GameObject("Stairs").transform;
        stairs.SetParent(props);
        for (int i = 0; i < 10; i++)
        {
            float h = 0.2f * (i + 1);
            Box("Step " + (i + 1), stairs, new Vector3(6, h * 0.5f, 4 + i * 0.35f), new Vector3(3, h, 0.35f), wallMat, 1f);
        }
        Box("Platform", props, new Vector3(6, 1f, 9.5f), new Vector3(3, 2, 4), wallMat, 1f);
        Box("Platform rail", props, new Vector3(7.45f, 2.5f, 9.5f), new Vector3(0.1f, 1f, 4f), propMat, 1f);

        // ramp: 20°, walkable
        var ramp = Box("Ramp 20deg", props, Vector3.zero, new Vector3(3, 0.3f, 8), propMat, 1f);
        ramp.transform.rotation = Quaternion.Euler(-20f, 0, 0);
        ramp.transform.position = new Vector3(12, 1.2f, 8);
        Box("Ramp top", props, new Vector3(12, 1.25f, 13.6f), new Vector3(3, 2.5f, 3.4f), wallMat, 1f);

        // a steep 50° slope the player slides off
        var steep = Box("Slope 50deg", props, Vector3.zero, new Vector3(3, 0.3f, 5), wallMat, 1f);
        steep.transform.rotation = Quaternion.Euler(-50f, 0, 0);
        steep.transform.position = new Vector3(17, 1.8f, 8);

        // pillars and walls to judge speed and sway against
        for (int i = 0; i < 6; i++)
            Box("Pillar " + (i + 1), props, new Vector3(-14 + i * 5.5f, 2f, 20), new Vector3(0.8f, 4f, 0.8f), wallMat, 1f);
        Box("Wall long", props, new Vector3(0, 1.5f, 26), new Vector3(40, 3, 0.5f), wallMat, 1f);
        Box("Wall side", props, new Vector3(-20, 1.5f, 10), new Vector3(0.5f, 3, 32), wallMat, 1f);
        Box("Low ceiling", props, new Vector3(-12, 2.6f, -2), new Vector3(5, 0.3f, 5), propMat, 1f);
        Box("Low ceiling post A", props, new Vector3(-14.3f, 1.225f, -4.3f), new Vector3(0.4f, 2.45f, 0.4f), wallMat, 1f);
        Box("Low ceiling post B", props, new Vector3(-9.7f, 1.225f, 0.3f), new Vector3(0.4f, 2.45f, 0.4f), wallMat, 1f);

        // crouch tunnel: 1.3 m high, too low to walk through standing
        var tunnel = new GameObject("Crouch tunnel").transform;
        tunnel.SetParent(props);
        Box("Tunnel roof", tunnel, new Vector3(-4f, 1.45f, -13f), new Vector3(3.3f, 0.3f, 6f), propMat, 1f);
        Box("Tunnel wall L", tunnel, new Vector3(-5.45f, 0.65f, -13f), new Vector3(0.4f, 1.3f, 6f), wallMat, 1f);
        Box("Tunnel wall R", tunnel, new Vector3(-2.55f, 0.65f, -13f), new Vector3(0.4f, 1.3f, 6f), wallMat, 1f);

        // wall-jump shaft: two walls 2.2 m apart, 7 m high, beside a 6 m tower to climb onto (and fall off: hard landing)
        var shaft = new GameObject("Wall-jump shaft").transform;
        shaft.SetParent(props);
        Box("Shaft wall W", shaft, new Vector3(19.75f, 3.5f, -10f), new Vector3(0.5f, 7f, 5f), wallMat, 1f);
        Box("Shaft wall E", shaft, new Vector3(22.45f, 3.5f, -10f), new Vector3(0.5f, 7f, 5f), wallMat, 1f);
        Box("Tower 6m", shaft, new Vector3(21.1f, 3f, -14.1f), new Vector3(3.2f, 6f, 3.2f), propMat, 1f);

        // slide hill: a long 12° slope to slide down
        var hill = Box("Slide hill 12deg", props, Vector3.zero, new Vector3(5f, 0.4f, 16f), floorMat, 0.5f);
        hill.transform.rotation = Quaternion.Euler(12f, 0f, 0f);
        hill.transform.position = new Vector3(32f, 1.47f, -14f);
        Box("Hill top", props, new Vector3(32f, 1.55f, -24.5f), new Vector3(5f, 3.1f, 5f), floorMat, 0.5f);

        // ---- player
        var player = new GameObject("Player");
        player.transform.position = new Vector3(0, 0.02f, 0);
        var cc = player.AddComponent<CharacterController>();
        cc.height = 1.8f;
        cc.radius = 0.35f;
        cc.center = new Vector3(0, 0.9f, 0);
        cc.stepOffset = 0.35f;
        cc.slopeLimit = 45f;
        cc.skinWidth = 0.04f;
        cc.minMoveDistance = 0f;

        var pitch = new GameObject("CameraPitch").transform;
        pitch.SetParent(player.transform, false);
        pitch.localPosition = new Vector3(0, 1.62f, 0);
        var motionGo = new GameObject("CameraMotion");
        motionGo.transform.SetParent(pitch, false);
        var camGo = new GameObject("Main Camera");
        camGo.tag = "MainCamera";
        camGo.transform.SetParent(motionGo.transform, false);
        var cam = camGo.AddComponent<Camera>();
        cam.nearClipPlane = 0.03f;
        cam.farClipPlane = 400f;
        cam.fieldOfView = 72f;
        cam.allowMSAA = true;
        camGo.AddComponent<AudioListener>();
        camGo.AddComponent<Crosshair>();

        var controller = player.AddComponent<FirstPersonController>();
        controller.cameraPitch = pitch;
        var motion = motionGo.AddComponent<FirstPersonCameraMotion>();
        motion.controller = controller;
        motion.targetCamera = cam;
        controller.ragdoll = player.AddComponent<PlayerRagdoll>();
        camGo.AddComponent<VersionLabel>();

        // touch controls (only shown on phones and tablets)
        var mobile = new GameObject("Mobile Controls").AddComponent<MobileControls>();
        mobile.player = controller;

        Lightmapping.lightingSettings = new LightingSettings { bakedGI = false, realtimeGI = false };
        EditorSceneManager.SaveScene(scene, ScenePath);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        AssetDatabase.SaveAssets();
        Debug.Log("FPS playground built: " + ScenePath);
    }

    static GameObject Box(string name, Transform parent, Vector3 pos, Vector3 size, Material mat, float uvScale)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.position = pos;
        go.transform.localScale = size;
        go.isStatic = true;
        var mf = go.GetComponent<MeshFilter>();
        mf.sharedMesh = WorldUvCube(size, uvScale, name);
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        return go;
    }

    static readonly Dictionary<string, Mesh> meshCache = new Dictionary<string, Mesh>();

    /// <summary>A cube mesh whose UVs are in metres, so the grid keeps a 1 m size on boxes of any scale.</summary>
    static Mesh WorldUvCube(Vector3 size, float uvScale, string name)
    {
        string key = $"{size.x:0.###}x{size.y:0.###}x{size.z:0.###}@{uvScale}";
        if (meshCache.TryGetValue(key, out var cached) && cached != null) return cached;
        var src = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        var mesh = Object.Instantiate(src);
        mesh.name = "Box " + key;
        var verts = mesh.vertices;
        var normals = mesh.normals;
        var uvs = new Vector2[verts.Length];
        for (int i = 0; i < verts.Length; i++)
        {
            var p = Vector3.Scale(verts[i], size);
            var n = normals[i];
            Vector2 uv;
            if (Mathf.Abs(n.y) > 0.5f) uv = new Vector2(p.x, p.z);
            else if (Mathf.Abs(n.x) > 0.5f) uv = new Vector2(p.z, p.y);
            else uv = new Vector2(p.x, p.y);
            uvs[i] = uv * uvScale;
        }
        mesh.uv = uvs;
        Directory.CreateDirectory(Root + "/Meshes");
        string path = $"{Root}/Meshes/Box_{key.Replace('@', '_')}.asset";
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing != null) { EditorUtility.CopySerialized(mesh, existing); mesh = existing; }
        else AssetDatabase.CreateAsset(mesh, path);
        meshCache[key] = mesh;
        return mesh;
    }

    /// <summary>A 1 m grid tile: base colour, faint 25 cm lines and a stronger 1 m border.</summary>
    static Texture2D GridTexture(string name, Color32 baseColor, Color32 minor, Color32 major)
    {
        const int size = 512;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
        var px = new Color32[size * size];
        var rng = new System.Random(name.GetHashCode());
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                Color32 c = baseColor;
                int mx = x % (size / 4), my = y % (size / 4);
                if (mx < 2 || my < 2) c = minor;
                if (x < 4 || y < 4 || x >= size - 4 || y >= size - 4) c = major;
                // slight grain so large surfaces don't look flat
                int n = rng.Next(-5, 6);
                px[y * size + x] = new Color32((byte)Mathf.Clamp(c.r + n, 0, 255), (byte)Mathf.Clamp(c.g + n, 0, 255), (byte)Mathf.Clamp(c.b + n, 0, 255), 255);
            }
        tex.SetPixels32(px);
        tex.Apply();
        string path = $"{Root}/Textures/{name}.png";
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path);
        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        imp.wrapMode = TextureWrapMode.Repeat;
        imp.filterMode = FilterMode.Trilinear;
        imp.anisoLevel = 8;
        imp.mipmapEnabled = true;
        imp.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Material Material(string name, Texture2D tex, float smoothness)
    {
        string path = $"{Root}/Materials/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Standard"));
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.mainTexture = tex;
        mat.SetFloat("_Glossiness", smoothness);
        mat.SetFloat("_Metallic", 0f);
        mat.enableInstancing = true;
        EditorUtility.SetDirty(mat);
        return mat;
    }

    public static void BuildFromCommandLine()
    {
        ArenaSawBuildSettings.Apply();
        Build();
        EditorApplication.Exit(0);
    }
}
