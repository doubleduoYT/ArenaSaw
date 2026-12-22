using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The player's ragdoll, after the one in Casualties: Unknown:
/// - hold R (or land too hard) and the body goes limp, every limb keeping the velocity the player had;
/// - "shock" keeps it down for a moment (it wears off at 10 per second);
/// - it gets up by itself once shock is low, the body has come to rest on the ground and R is let go;
/// - holding R and a move key while down makes it crawl along in small shoves;
/// - after 60 s down it always gets up.
/// The body is built from primitives when the game starts and is hidden while standing (first person).
/// The view rides on the head while limp, and rises back to eye height after getting up.
/// </summary>
[RequireComponent(typeof(FirstPersonController))]
public class PlayerRagdoll : MonoBehaviour
{
    [Header("Body")]
    public float totalMass = 70f;
    public Color skinColor = new Color(0.93f, 0.76f, 0.62f);
    public Color shirtColor = new Color(0.22f, 0.42f, 0.70f);
    public Color trouserColor = new Color(0.20f, 0.22f, 0.27f);

    [Header("Getting up")]
    public float shockOnRagdoll = 20f;
    public float shockRecoveryPerSecond = 10f;
    public float standShock = 10f;
    [Tooltip("The body must be slower than this (m/s) to get up")]
    public float restSpeed = 0.45f;
    public float maxTimeDown = 60f;

    [Header("Crawl (hold R + move)")]
    public float crawlInterval = 0.8f;
    public float crawlForward = 2.6f;
    public float crawlUp = 1.6f;

    public bool IsLimp { get; private set; }
    public float Shock { get; private set; }
    public float TimeDown { get; private set; }
    public Transform Head => head != null ? head.transform : null;
    public Rigidbody Pelvis => pelvis;
    /// <summary>Where the camera sits while limp: in the middle of the head, a little forward.</summary>
    public Vector3 EyePosition => head != null ? head.worldCenterOfMass + head.transform.forward * 0.06f : transform.position + Vector3.up * 1.6f;

    readonly List<Rigidbody> parts = new List<Rigidbody>();
    readonly HashSet<Collider> colliders = new HashSet<Collider>();
    readonly Dictionary<Rigidbody, (Vector3 pos, Quaternion rot)> pose = new Dictionary<Rigidbody, (Vector3, Quaternion)>();
    Transform root;
    Rigidbody pelvis, chest, head;
    FirstPersonController controller;
    float crawlTimer;

    void Awake()
    {
        controller = GetComponent<FirstPersonController>();
        if (root == null) Build();
        // without physics stepping the body would hang frozen in the air
        if (Application.isPlaying && Physics.simulationMode == SimulationMode.Script)
        {
            Debug.LogWarning("Physics was set to Script mode (Project Settings ▸ Physics ▸ Simulation Mode); switching to Fixed Update so the ragdoll moves.");
            Physics.simulationMode = SimulationMode.FixedUpdate;
        }
    }

    void OnDestroy()
    {
        if (root != null) { if (Application.isPlaying) Destroy(root.gameObject); else DestroyImmediate(root.gameObject); }
    }

    public bool Owns(Collider c) => c != null && colliders.Contains(c);

    // ------------------------------------------------------------------ the body

    /// <summary>Builds the mannequin (about 1.8 m) as a separate, hidden object; called once.</summary>
    public void Build()
    {
        if (root != null) return;
        controller = GetComponent<FirstPersonController>();
        root = new GameObject(name + " Ragdoll").transform;
        root.gameObject.hideFlags = Application.isPlaying ? HideFlags.None : HideFlags.DontSave;

        var skin = Mat(skinColor, 0.35f);
        var shirt = Mat(shirtColor, 0.2f);
        var trousers = Mat(trouserColor, 0.15f);

        // positions in the standing pose, feet at y = 0, facing +z
        pelvis = Part("Pelvis", PrimitiveType.Cube, new Vector3(0, 0.98f, 0), new Vector3(0.32f, 0.2f, 0.2f), trousers, 0.15f, null);
        chest = Part("Chest", PrimitiveType.Cube, new Vector3(0, 1.3f, 0), new Vector3(0.38f, 0.44f, 0.22f), shirt, 0.3f, pelvis,
            new Vector3(0, 1.1f, 0), Vector3.right, -35f, 25f, 15f, 15f);
        head = Part("Head", PrimitiveType.Sphere, new Vector3(0, 1.65f, 0.01f), new Vector3(0.22f, 0.25f, 0.23f), skin, 0.08f, chest,
            new Vector3(0, 1.53f, 0), Vector3.right, -40f, 40f, 30f, 35f);

        for (int side = -1; side <= 1; side += 2)
        {
            string s = side < 0 ? "Left" : "Right";
            var upperArm = Part(s + " Upper Arm", PrimitiveType.Capsule, new Vector3(0.27f * side, 1.36f, 0), new Vector3(0.11f, 0.16f, 0.11f), shirt, 0.03f, chest,
                new Vector3(0.24f * side, 1.5f, 0), Vector3.right, -100f, 70f, 80f, 40f);
            Part(s + " Forearm", PrimitiveType.Capsule, new Vector3(0.27f * side, 1.06f, 0), new Vector3(0.09f, 0.15f, 0.09f), skin, 0.02f, upperArm,
                new Vector3(0.27f * side, 1.21f, 0), Vector3.right, 0f, 120f, 10f, 10f);
            var thigh = Part(s + " Thigh", PrimitiveType.Capsule, new Vector3(0.1f * side, 0.69f, 0), new Vector3(0.15f, 0.22f, 0.15f), trousers, 0.1f, pelvis,
                new Vector3(0.1f * side, 0.9f, 0), Vector3.right, -25f, 100f, 30f, 10f);
            Part(s + " Shin", PrimitiveType.Capsule, new Vector3(0.1f * side, 0.25f, 0), new Vector3(0.12f, 0.24f, 0.12f), trousers, 0.05f, thigh,
                new Vector3(0.1f * side, 0.47f, 0), Vector3.right, -120f, 0f, 5f, 5f);
        }

        // spread the mass by the share each part was given
        float shares = 0f;
        foreach (var rb in parts) shares += rb.mass;
        foreach (var rb in parts) rb.mass = rb.mass / shares * totalMass;
        foreach (var rb in parts) pose[rb] = (rb.transform.localPosition, rb.transform.localRotation);
        head.interpolation = RigidbodyInterpolation.Interpolate;
        root.gameObject.SetActive(false);
    }

    static Material Mat(Color c, float smooth)
    {
        var shader = Shader.Find("Standard") ?? Shader.Find("Universal Render Pipeline/Lit");
        var m = new Material(shader) { color = c };
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
        return m;
    }

    // Twist limits are about the part's right axis, and a positive angle bends a limb forward (the same sign
    // Unity's own ragdoll builder uses): hips (-25, 100) swing mostly forward, knees (-120, 0) only fold back,
    // elbows (0, 120) only fold forward.
    Rigidbody Part(string partName, PrimitiveType shape, Vector3 pos, Vector3 size, Material mat, float massShare, Rigidbody parent,
        Vector3 anchor = default, Vector3 axis = default, float lowTwist = 0, float highTwist = 0, float swing1 = 0, float swing2 = 0)
    {
        var go = GameObject.CreatePrimitive(shape);
        go.name = partName;
        go.transform.SetParent(root, false);
        go.transform.localPosition = pos;
        go.transform.localScale = size;
        go.GetComponent<Renderer>().sharedMaterial = mat;
        var col = go.GetComponent<Collider>();
        colliders.Add(col);
        var rb = go.AddComponent<Rigidbody>();
        rb.mass = massShare;
        rb.drag = 0.05f;
        rb.angularDrag = 1.5f;   // limbs settle instead of flailing
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        rb.solverIterations = 12;
        parts.Add(rb);
        if (parent != null)
        {
            var j = go.AddComponent<CharacterJoint>();
            j.connectedBody = parent;
            j.anchor = go.transform.InverseTransformPoint(root.TransformPoint(anchor));
            j.axis = axis;
            j.swingAxis = Vector3.forward;
            j.lowTwistLimit = new SoftJointLimit { limit = lowTwist };
            j.highTwistLimit = new SoftJointLimit { limit = highTwist };
            j.swing1Limit = new SoftJointLimit { limit = swing1 };
            j.swing2Limit = new SoftJointLimit { limit = swing2 };
            j.enableProjection = true;
            j.enablePreprocessing = false;
        }
        return rb;
    }

    // ------------------------------------------------------------------ limp / stand

    /// <summary>Puts the body where the player stands (crouched if <paramref name="crouch"/> &gt; 0.5) and lets it fall.</summary>
    public void GoLimp(Vector3 velocity, float extraShock, float crouch)
    {
        if (root == null) Build();
        IsLimp = true;
        TimeDown = 0f;
        crawlTimer = 0f;
        Shock = Mathf.Max(Shock, shockOnRagdoll) + Mathf.Max(0f, extraShock);
        // a crouching player is shorter: squash the pose down a little
        float squash = Mathf.Lerp(1f, 0.6f, crouch);
        root.SetPositionAndRotation(transform.position, Quaternion.Euler(0f, transform.eulerAngles.y, 0f));
        foreach (var rb in parts)
        {
            var (p, r) = pose[rb];
            rb.transform.localPosition = new Vector3(p.x, p.y * squash, p.z);
            rb.transform.localRotation = r;
        }
        root.gameObject.SetActive(true);
        Physics.SyncTransforms();
        foreach (var rb in parts)
        {
            rb.isKinematic = false;
            rb.velocity = velocity;   // every limb keeps the player's speed (Casualties: Unknown does the same)
            rb.angularVelocity = Vector3.zero;
            rb.WakeUp();
        }
        // a little tip so standing still doesn't balance forever
        chest.AddForce(root.forward * 18f + Random.insideUnitSphere * 6f, ForceMode.Impulse);
    }

    /// <summary>Called by the controller each frame while limp.</summary>
    public void Tick(FirstPersonController.PlayerInput input, float dt, float viewYaw)
    {
        if (!IsLimp) return;
        TimeDown += dt;
        Shock = Mathf.Max(0f, Shock - shockRecoveryPerSecond * dt);
        // holding R keeps the shock topped up (as Ragdoll() does every frame in Casualties: Unknown)
        if (input.ragdoll) Shock = Mathf.Max(Shock, shockOnRagdoll);

        // crawl: hold R and a move key to shove the body along
        crawlTimer += dt;
        if (input.ragdoll && input.move.sqrMagnitude > 0.1f && crawlTimer >= crawlInterval && OnGround(out _))
        {
            crawlTimer = 0f;
            Vector3 dir = Quaternion.Euler(0f, viewYaw, 0f) * new Vector3(input.move.x, 0f, input.move.y).normalized;
            chest.AddForce((dir * crawlForward + Vector3.up * crawlUp) * chest.mass, ForceMode.Impulse);
            pelvis.AddForce(dir * crawlForward * 0.5f * pelvis.mass, ForceMode.Impulse);
        }

        bool rested = pelvis.velocity.magnitude < restSpeed && chest.velocity.magnitude < restSpeed * 1.5f;
        if ((!input.ragdoll && Shock < standShock && rested && OnGround(out _)) || TimeDown > maxTimeDown)
            TryStand();
    }

    bool OnGround(out RaycastHit hit)
    {
        var from = pelvis.worldCenterOfMass + Vector3.up * 0.3f;
        var hits = Physics.RaycastAll(from, Vector3.down, 1.2f, ~0, QueryTriggerInteraction.Ignore);
        hit = default;
        float best = float.MaxValue;
        foreach (var h in hits)
        {
            if (colliders.Contains(h.collider) || h.collider.transform.IsChildOf(transform)) continue;
            if (h.distance < best) { best = h.distance; hit = h; }
        }
        return best < float.MaxValue;
    }

    /// <summary>Gets up where the body lies, if there is room (standing, else crouched).</summary>
    public bool TryStand()
    {
        if (!IsLimp) return true;
        if (!OnGround(out var ground))
        {
            if (TimeDown <= maxTimeDown) return false;
            ground.point = pelvis.position + Vector3.down * 0.5f;
        }
        var cc = GetComponent<CharacterController>();
        Vector3 feet = new Vector3(pelvis.position.x, ground.point.y + 0.02f, pelvis.position.z);
        bool crouched = false;
        if (Blocked(feet, controller.standHeight, cc.radius))
        {
            if (Blocked(feet, controller.crouchHeight, cc.radius)) { if (TimeDown <= maxTimeDown) return false; }
            else crouched = true;
        }
        Vector3 eyeFrom = EyePosition;
        IsLimp = false;
        Shock = 0f;
        foreach (var rb in parts) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; rb.isKinematic = true; }
        root.gameObject.SetActive(false);
        controller.cameraPitch.position = eyeFrom;
        controller.StandUpAt(feet, crouched);
        return true;
    }

    bool Blocked(Vector3 feet, float height, float radius)
    {
        float r = radius * 0.95f;
        var a = feet + Vector3.up * (r + 0.05f);
        var b = feet + Vector3.up * (height - r);
        foreach (var c in Physics.OverlapCapsule(a, b, r, ~0, QueryTriggerInteraction.Ignore))
        {
            if (colliders.Contains(c) || c.transform.IsChildOf(transform)) continue;
            return true;
        }
        return false;
    }
}
