using System;
using UnityEngine;
using UniBlocks.Input;

/// <summary>
/// Body of a first-person player: mouse look, WASD movement with inertia, sprint (Shift), jump (Space),
/// crouch (Q, toggles) and slide (Q while moving), dash (Left Ctrl), wall jump (Space in the air next to a wall) and
/// going limp as a ragdoll (hold R, or a hard landing) through <see cref="PlayerRagdoll"/>.
/// Hierarchy: Player (this + CharacterController) → CameraPitch (cameraPitch) → CameraMotion → Main Camera.
/// Input comes from the keyboard and mouse, the touch controls of the mobile build (<see cref="MobileControls"/>)
/// and the UniBlocks app; with <see cref="useDeviceInput"/> off, set <see cref="virtualInput"/> instead.
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class FirstPersonController : MonoBehaviour
{
    [Serializable]
    public struct PlayerInput
    {
        public Vector2 move;       // x = strafe, y = forward, each -1..1
        public Vector2 look;       // degrees this frame (yaw, pitch)
        public bool jump;          // pressed this frame
        public bool jumpHeld;
        public bool sprint;
        public bool crouch;        // pressed this frame: crouch / stand up, or slide when moving
        public bool ragdoll;       // held: go limp
        public bool dash;          // pressed this frame: a quick burst in the moving direction
    }

    [Header("References")]
    public Transform cameraPitch;
    public PlayerRagdoll ragdoll;

    [Header("Look")]
    public float mouseSensitivity = 2.0f;
    [Tooltip("Seconds the view takes to catch up with the mouse; 0 = raw")]
    public float lookSmoothing = 0.02f;
    public float pitchLimit = 88f;
    public bool invertY;

    [Header("Speed (m/s)")]
    public float walkSpeed = 4.5f;
    public float sprintSpeed = 7.2f;
    public float crouchSpeed = 2.4f;
    public float backwardMultiplier = 0.75f;

    [Header("Inertia (higher = snappier)")]
    public float groundAcceleration = 9f;
    public float groundDeceleration = 7f;
    public float airAcceleration = 2.2f;
    public float airDeceleration = 0.25f;

    [Header("Jump and gravity")]
    [Tooltip("Metres a jump rises; a wall jump rises the same")]
    public float jumpHeight = 1.5f;
    public float gravity = -24f;
    [Tooltip("Extra gravity while falling or after Space is released, for a snappier arc")]
    public float fallGravityMultiplier = 1.45f;
    public float maxFallSpeed = 45f;
    [Tooltip("Jump still works this long after walking off a ledge")]
    public float coyoteTime = 0.12f;
    [Tooltip("Space pressed this long before landing still jumps")]
    public float jumpBufferTime = 0.14f;

    [Header("Crouch")]
    public float standHeight = 1.8f;
    public float crouchHeight = 1.05f;
    public float standEyeHeight = 1.62f;
    public float crouchEyeHeight = 0.92f;
    [Tooltip("How fast the body goes down and up (1/s)")]
    public float crouchTransitionSpeed = 9f;

    [Header("Slide")]
    [Tooltip("Pressing crouch at this speed or faster starts a slide")]
    public float slideStartSpeed = 3.6f;
    [Tooltip("Speed added when a slide starts")]
    public float slideBoost = 2.6f;
    public float slideMaxSpeed = 11.5f;
    [Tooltip("Slowdown on flat ground (m/s²)")]
    public float slideFriction = 4.2f;
    [Tooltip("How strongly slopes speed the slide up or slow it down (share of gravity)")]
    public float slideSlopeFactor = 1.4f;
    [Tooltip("Degrees per second the slide turns with A/D")]
    public float slideSteer = 55f;
    [Tooltip("The slide ends below this speed")]
    public float slideEndSpeed = 2.8f;
    public float slideCooldown = 0.35f;
    public float slideEyeDrop = 0.12f;

    [Header("Wall jump")]
    [Tooltip("How far from a wall (m, beyond the body) Space still pushes off it")]
    public float wallReach = 0.45f;
    [Tooltip("Speed away from the wall")]
    public float wallJumpPush = 2.2f;
    [Tooltip("Seconds before the next wall jump (the same wall again is fine: climb it by jumping off it over and over)")]
    public float wallJumpCooldown = 0.25f;
    [Tooltip("Share of the speed along the wall that is kept")]
    public float wallJumpKeepAlong = 0.8f;
    [Tooltip("Falling while pushing into a wall is slowed to this speed")]
    public float wallSlideMaxFall = 5.5f;

    [Header("Dash")]
    public float dashSpeed = 14f;
    [Tooltip("Seconds the burst lasts")]
    public float dashDuration = 0.18f;
    public float dashCooldown = 0.7f;
    [Tooltip("Speed kept when the burst ends (share of the dash speed)")]
    public float dashExitSpeed = 0.6f;

    [Header("Hard landing")]
    [Tooltip("Landing faster than this (m/s) knocks the player over as a ragdoll; 0 = never")]
    public float ragdollLandingSpeed = 16f;

    [Header("Input")]
    public bool useDeviceInput = true;
    public PlayerInput virtualInput;

    public Vector3 Velocity => new Vector3(horizontal.x, vertical, horizontal.z);
    public Vector3 HorizontalVelocity => horizontal;
    public float HorizontalSpeed => horizontal.magnitude;
    /// <summary>Velocity in the player's own frame (x = right, z = forward).</summary>
    public Vector3 LocalVelocity => transform.InverseTransformDirection(horizontal);
    public bool IsGrounded { get; private set; }
    public bool IsSprinting { get; private set; }
    public bool IsCrouching => wantCrouch || sliding;
    public bool IsSliding => sliding;
    /// <summary>0 = standing, 1 = fully crouched (smoothed).</summary>
    public float CrouchAmount => crouchAmount;
    public bool IsRagdolled => ragdoll != null && ragdoll.IsLimp;
    public bool TouchingWall => Now - lastWallTime < 0.12f;
    public bool IsDashing => dashLeft > 0f;
    /// <summary>True when Dash can be used now (off cooldown, and not already used in this jump).</summary>
    public bool CanDash => Now - lastDashTime >= dashCooldown && !airDashUsed && !IsRagdolled;
    /// <summary>The view rotation applied this frame (yaw, pitch degrees), for weapon/camera sway.</summary>
    public Vector2 LookDelta { get; private set; }
    public float Pitch => pitch;
    public float Yaw => yaw;

    /// <summary>Downward speed (m/s, positive) at the moment of landing.</summary>
    public event Action<float> Landed;
    public event Action Jumped;
    public event Action SlideStarted, SlideEnded;
    /// <summary>The dash direction (world, flat).</summary>
    public event Action<Vector3> Dashed;
    /// <summary>The wall's normal (pointing away from it).</summary>
    public event Action<Vector3> WallJumped;

    CharacterController body;
    Vector3 horizontal;
    float vertical;
    float yaw, pitch, targetYaw, targetPitch;
    float lastGroundedTime = -10f, lastJumpPressTime = -10f;
    bool jumpedSinceGrounded;

    bool wantCrouch, sliding, slideOnLanding;
    float dashLeft, lastDashTime = -10f;
    Vector3 dashDir;
    bool airDashUsed;
    float crouchAmount, slideEndTime = -10f, slideTime;
    Vector3 groundNormal = Vector3.up;

    Vector3 lastWallNormal;
    Collider lastWallCollider;
    float lastWallTime = -10f, lastWallJumpTime = -10f;

    float simulatedTime;   // time for edit-mode tests, where Time.time stands still
    float Now => Application.isPlaying ? Time.time : simulatedTime;

    // eye: blended back from the ragdoll's head after standing up
    Vector3 eyeRecoverFrom;
    float eyeRecover = 1f;
    float eyeLocalY;

    static readonly Collider[] overlap = new Collider[16];

    void Awake()
    {
        body = GetComponent<CharacterController>();
        if (ragdoll == null) ragdoll = GetComponent<PlayerRagdoll>();
        yaw = targetYaw = transform.eulerAngles.y;
        if (cameraPitch != null)
        {
            pitch = cameraPitch.localEulerAngles.x;
            if (pitch > 180f) pitch -= 360f;
            targetPitch = pitch;
            eyeLocalY = cameraPitch.localPosition.y;
        }
        if (standHeight <= 0f) standHeight = body.height;
    }

    void OnEnable()
    {
        if (useDeviceInput && Application.isPlaying && !MobileControls.Active) LockCursor(true);
    }

    void Update()
    {
        if (useDeviceInput) virtualInput = ReadDevices();
        Tick(virtualInput, Time.deltaTime);
        virtualInput.jump = false;
        virtualInput.crouch = false;
        virtualInput.dash = false;
        virtualInput.look = Vector2.zero;
    }

    PlayerInput ReadDevices()
    {
        var input = new PlayerInput();
        bool touch = MobileControls.Active;
        if (!touch)
        {
            if (Input.GetKeyDown(KeyCode.Escape)) LockCursor(false);
            else if (Input.GetMouseButtonDown(0)) LockCursor(true);
        }

        float x = (Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f);
        float y = (Input.GetKey(KeyCode.W) ? 1f : 0f) - (Input.GetKey(KeyCode.S) ? 1f : 0f);
        input.move = new Vector2(x, y);
        input.jump = Input.GetKeyDown(KeyCode.Space);
        input.jumpHeld = Input.GetKey(KeyCode.Space);
        input.sprint = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        input.crouch = Input.GetKeyDown(KeyCode.Q);
        input.ragdoll = Input.GetKey(KeyCode.R);
        input.dash = Input.GetKeyDown(KeyCode.LeftControl);
        if (!touch && Cursor.lockState == CursorLockMode.Locked)
            input.look = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y") * (invertY ? 1f : -1f)) * mouseSensitivity;

        // on-screen controls of the mobile build
        if (touch)
        {
            input.move = Vector2.ClampMagnitude(input.move + MobileControls.Move, 1f);
            input.look += MobileControls.LookDelta;
            input.jump |= MobileControls.JumpPressed;
            input.jumpHeld |= MobileControls.JumpHeld;
            input.sprint |= MobileControls.Sprint;
            input.crouch |= MobileControls.CrouchPressed;
            input.ragdoll |= MobileControls.RagdollHeld;
            input.dash |= MobileControls.DashPressed;
        }

        // touch controls from the UniBlocks app (zero when no app is connected, and in builds)
        input.move = Vector2.ClampMagnitude(input.move + RemoteInput.Move, 1f);
        input.look += RemoteInput.LookDelta;
        input.jump |= RemoteInput.GetButtonDown("jump");
        input.jumpHeld |= RemoteInput.GetButton("jump");
        input.sprint |= RemoteInput.GetButton("sprint");
        input.crouch |= RemoteInput.GetButtonDown("crouch");
        input.ragdoll |= RemoteInput.GetButton("ragdoll");
        input.dash |= RemoteInput.GetButtonDown("dash");
        return input;
    }

    static void LockCursor(bool on)
    {
        Cursor.lockState = on ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !on;
    }

    /// <summary>Advances the player by dt seconds. Called from Update, or directly by tests.</summary>
    public void Tick(PlayerInput input, float dt)
    {
        if (dt <= 0f) return;
        if (body == null) Awake();
        if (!Application.isPlaying) simulatedTime += dt;
        Look(input.look, dt);

        if (ragdoll != null)
        {
            // hold R (as in Casualties: Unknown) to go limp
            if (input.ragdoll && !ragdoll.IsLimp) GoLimp(0f);
            if (ragdoll.IsLimp)
            {
                ragdoll.Tick(input, dt, yaw);
                if (ragdoll.IsLimp) { UpdateEye(dt); return; }
            }
        }

        Move(input, dt);
        UpdateCrouch(dt);
        UpdateEye(dt);
    }

    void Look(Vector2 delta, float dt)
    {
        targetYaw += delta.x;
        targetPitch = Mathf.Clamp(targetPitch + delta.y, -pitchLimit, pitchLimit);
        float t = lookSmoothing <= 0f ? 1f : 1f - Mathf.Exp(-dt / lookSmoothing);
        float newYaw = Mathf.Lerp(yaw, targetYaw, t);
        float newPitch = Mathf.Lerp(pitch, targetPitch, t);
        LookDelta = new Vector2(newYaw - yaw, newPitch - pitch);
        yaw = newYaw;
        pitch = newPitch;
        transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        if (cameraPitch != null) cameraPitch.localRotation = Quaternion.Euler(pitch, 0f, 0f);
    }

    void Move(PlayerInput input, float dt)
    {
        bool wasGrounded = IsGrounded;
        float now = Now;
        var move = Vector2.ClampMagnitude(input.move, 1f);

        // --- crouch / slide button
        if (input.crouch)
        {
            if (sliding) EndSlide(standUp: true);
            else if (IsGrounded && HorizontalSpeed >= slideStartSpeed && now - slideEndTime >= slideCooldown) StartSlide();
            else if (!IsGrounded && HorizontalSpeed >= slideStartSpeed) { slideOnLanding = !slideOnLanding; wantCrouch = slideOnLanding; }
            else if (wantCrouch) { if (CanStandUp()) wantCrouch = false; }
            else wantCrouch = true;
        }
        // sprinting stands up from a crouch
        if (input.sprint && wantCrouch && !sliding && move.y > 0.1f && IsGrounded && CanStandUp()) wantCrouch = false;

        // --- wanted horizontal velocity
        IsSprinting = input.sprint && !IsCrouching && move.y > 0.1f && (IsGrounded || IsSprinting);
        float speed = IsSprinting ? sprintSpeed : walkSpeed;
        speed = Mathf.Lerp(speed, crouchSpeed, crouchAmount);
        if (move.y < 0f) speed *= Mathf.Lerp(1f, backwardMultiplier, -move.y);
        Vector3 wish = (transform.right * move.x + transform.forward * move.y) * speed;

        if (input.dash && CanDash) StartDash(move);
        if (dashLeft > 0f)
        {
            dashLeft -= dt;
            horizontal = dashDir * dashSpeed;
            if (dashLeft <= 0f) horizontal = dashDir * Mathf.Max(dashSpeed * dashExitSpeed, Mathf.Min(speed, dashSpeed));
        }
        else if (sliding) Slide(move, dt);
        else
        {
            // --- inertia: exponential approach, slower in the air
            float rate;
            if (IsGrounded) rate = wish.sqrMagnitude > 0.01f ? groundAcceleration : groundDeceleration;
            else rate = wish.sqrMagnitude > 0.01f ? airAcceleration : airDeceleration;
            // in the air, input can steer but not brake below the current speed (keeps slide and wall-jump momentum)
            if (!IsGrounded && horizontal.magnitude > speed && wish.sqrMagnitude > 0.01f)
                wish = wish.normalized * horizontal.magnitude;
            horizontal = Vector3.Lerp(horizontal, wish, 1f - Mathf.Exp(-rate * dt));
            if (wish.sqrMagnitude < 0.01f && horizontal.sqrMagnitude < 0.0004f) horizontal = Vector3.zero;
        }

        // --- jump with coyote time and buffering, or off a wall
        if (input.jump) lastJumpPressTime = now;
        bool buffered = now - lastJumpPressTime <= jumpBufferTime;
        bool canJump = (IsGrounded || now - lastGroundedTime <= coyoteTime) && !jumpedSinceGrounded;
        if (canJump && buffered)
        {
            if (wantCrouch && !sliding && !CanStandUp()) { /* no room to jump up */ }
            else
            {
                if (sliding) EndSlide(standUp: true);   // slide-jump keeps the slide's speed
                wantCrouch = false;
                vertical = Mathf.Sqrt(2f * jumpHeight * -gravity);
                jumpedSinceGrounded = true;
                lastJumpPressTime = -10f;
                IsGrounded = false;
                Jumped?.Invoke();
            }
        }
        else if (buffered && !IsGrounded && now - lastGroundedTime > coyoteTime) TryWallJump(move, now);

        // --- gravity (heavier on the way down or when Space is let go early)
        if (IsGrounded && vertical <= 0f) vertical = -2f;   // keeps the body pressed to slopes and steps
        else if (dashLeft > 0f) vertical = Mathf.Max(vertical, 0f);   // a dash goes straight, it doesn't drop
        else
        {
            float g = gravity;
            if (vertical < 0f || !input.jumpHeld) g *= fallGravityMultiplier;
            vertical = Mathf.Max(vertical + g * dt, -maxFallSpeed);
            // sliding down a wall while pushing into it
            if (vertical < -wallSlideMaxFall && TouchingWall && Vector3.Dot(wish, -lastWallNormal) > 0.5f)
                vertical = Mathf.MoveTowards(vertical, -wallSlideMaxFall, 60f * dt);
        }

        // --- move
        Vector3 before = transform.position;
        var flags = body.Move((horizontal + Vector3.up * vertical) * dt);
        Vector3 moved = (transform.position - before) / dt;

        // walls take away the velocity pushing into them, so it doesn't build up behind them
        if ((flags & CollisionFlags.Sides) != 0)
        {
            var actual = new Vector3(moved.x, 0f, moved.z);
            if (actual.sqrMagnitude < horizontal.sqrMagnitude) horizontal = Vector3.Lerp(horizontal, actual, 0.8f);
        }
        if ((flags & CollisionFlags.Above) != 0 && vertical > 0f) vertical = 0f;

        IsGrounded = body.isGrounded || (flags & CollisionFlags.Below) != 0;
        if (IsGrounded)
        {
            float impact = -vertical;
            if (!wasGrounded && impact > 2.5f) Landed?.Invoke(impact);
            lastGroundedTime = now;
            jumpedSinceGrounded = false;
            airDashUsed = false;
            if (!wasGrounded && ragdoll != null && ragdollLandingSpeed > 0f && impact > ragdollLandingSpeed)
            {
                GoLimp((impact - ragdollLandingSpeed) * 4f);
                return;
            }
            if (!wasGrounded && slideOnLanding)
            {
                slideOnLanding = false;
                if (HorizontalSpeed >= slideStartSpeed) StartSlide();
            }
        }
        else if (sliding && now - lastGroundedTime > 0.25f) EndSlide(standUp: false);   // flew off a ramp: keep the speed
    }

    // ------------------------------------------------------------------ dash

    void StartDash(Vector2 move)
    {
        // toward the keys held, or straight ahead
        Vector3 dir = transform.right * move.x + transform.forward * move.y;
        dashDir = dir.sqrMagnitude > 0.01f ? dir.normalized : transform.forward;
        dashLeft = dashDuration;
        lastDashTime = Now;
        if (!IsGrounded) airDashUsed = true;   // once per jump
        if (sliding) EndSlide(standUp: false);
        IsSprinting = false;
        Dashed?.Invoke(dashDir);
    }

    // ------------------------------------------------------------------ slide

    void StartSlide()
    {
        sliding = true;
        wantCrouch = true;
        slideOnLanding = false;
        slideTime = 0f;
        float speed = Mathf.Min(HorizontalSpeed + slideBoost, Mathf.Max(slideMaxSpeed, HorizontalSpeed));
        horizontal = horizontal.normalized * speed;
        IsSprinting = false;
        SlideStarted?.Invoke();
    }

    void Slide(Vector2 move, float dt)
    {
        slideTime += dt;
        float speed = horizontal.magnitude;
        Vector3 dir = speed > 0.01f ? horizontal / speed : transform.forward;
        // steer a little with A/D
        dir = Quaternion.AngleAxis(move.x * slideSteer * dt, Vector3.up) * dir;
        if (Physics.Raycast(transform.position + Vector3.up * 0.3f, Vector3.down, out var groundHit, 0.6f, ~0, QueryTriggerInteraction.Ignore))
            groundNormal = groundHit.normal;
        // downhill speeds up, uphill slows down
        Vector3 downhill = Vector3.ProjectOnPlane(Vector3.down, groundNormal);
        float slope = IsGrounded ? Vector3.Dot(new Vector3(downhill.x, 0f, downhill.z), dir) : 0f;
        speed += (-gravity) * slideSlopeFactor * slope * dt;
        speed -= slideFriction * dt * (IsGrounded ? 1f : 0.15f);
        // holding back brakes
        if (move.y < -0.1f) speed -= slideFriction * 1.5f * -move.y * dt;
        speed = Mathf.Min(speed, slideMaxSpeed * 1.4f);
        horizontal = dir * Mathf.Max(0f, speed);
        if (speed < slideEndSpeed && IsGrounded) EndSlide(standUp: false);
    }

    void EndSlide(bool standUp)
    {
        if (!sliding) return;
        sliding = false;
        slideEndTime = Now;
        if (standUp && CanStandUp()) wantCrouch = false;
        SlideEnded?.Invoke();
    }

    void UpdateCrouch(float dt)
    {
        float target = IsCrouching ? 1f : 0f;
        // can't rise into a ceiling
        if (target < crouchAmount && !CanStandUp()) { wantCrouch = true; target = 1f; }
        crouchAmount = Mathf.MoveTowards(crouchAmount, target, crouchTransitionSpeed * dt * (target > crouchAmount ? 1.2f : 1f));
        float eased = crouchAmount * crouchAmount * (3f - 2f * crouchAmount);
        float h = Mathf.Lerp(standHeight, crouchHeight, eased);
        if (!Mathf.Approximately(h, body.height))
        {
            body.height = h;
            body.center = new Vector3(0f, h * 0.5f, 0f);   // feet stay on the ground
        }
    }

    /// <summary>True when there is room above for the standing body.</summary>
    public bool CanStandUp()
    {
        if (body == null) return true;
        float r = body.radius * 0.95f;
        Vector3 bottom = transform.position + Vector3.up * (body.height - r);
        Vector3 top = transform.position + Vector3.up * (standHeight - r + 0.02f);
        if (top.y <= bottom.y) return true;
        int n = Physics.OverlapCapsuleNonAlloc(bottom, top, r, overlap, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
            if (overlap[i] != body && !overlap[i].transform.IsChildOf(transform) && (ragdoll == null || !ragdoll.Owns(overlap[i]))) return false;
        return true;
    }

    // ------------------------------------------------------------------ walls

    void OnControllerColliderHit(ControllerColliderHit hit)
    {
        if (hit.normal.y > 0.65f) groundNormal = hit.normal;
        if (Mathf.Abs(hit.normal.y) < 0.3f)
        {
            lastWallNormal = new Vector3(hit.normal.x, 0f, hit.normal.z).normalized;
            lastWallCollider = hit.collider;
            lastWallTime = Now;
        }
    }

    /// <summary>Looks for a wall within reach: its outward normal and collider.</summary>
    bool FindWall(out Vector3 normal, out Collider wall)
    {
        normal = default; wall = null;
        if (TouchingWall && lastWallCollider != null) { normal = lastWallNormal; wall = lastWallCollider; return true; }
        float r = body.radius + wallReach;
        Vector3 center = transform.position + Vector3.up * (body.height * 0.5f);
        Vector3 a = center + Vector3.up * (body.height * 0.5f - body.radius - 0.1f), b = center - Vector3.up * (body.height * 0.5f - body.radius - 0.1f);
        int n = Physics.OverlapCapsuleNonAlloc(a, b, r, overlap, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var c = overlap[i];
            if (c == body || c.transform.IsChildOf(transform) || (ragdoll != null && ragdoll.Owns(c))) continue;
            if (c is MeshCollider mc && !mc.convex) continue;   // ClosestPoint needs a convex shape
            Vector3 p = c.ClosestPoint(center);
            Vector3 d = center - p;
            d.y = 0f;
            float dist = d.magnitude;
            if (dist < 0.001f || dist > r || dist >= best) continue;
            // only steep surfaces count (the side of a box, not its top)
            if (Mathf.Abs(p.y - center.y) > body.height * 0.45f) continue;
            best = dist; normal = d / dist; wall = c;
        }
        return wall != null;
    }

    void TryWallJump(Vector2 move, float now)
    {
        if (now - lastWallJumpTime < wallJumpCooldown) return;
        if (!FindWall(out var normal, out var wall)) return;

        Vector3 along = Vector3.ProjectOnPlane(horizontal, normal) * wallJumpKeepAlong;
        Vector3 steer = (transform.right * move.x + transform.forward * move.y);
        steer = Vector3.ProjectOnPlane(steer, normal) * 1.5f;
        horizontal = normal * wallJumpPush + along + steer;
        vertical = Mathf.Sqrt(2f * jumpHeight * -gravity);   // as high as a jump from the ground
        lastJumpPressTime = -10f;
        lastWallJumpTime = now;
        if (sliding) EndSlide(standUp: true);
        WallJumped?.Invoke(normal);
        Jumped?.Invoke();
    }

    // ------------------------------------------------------------------ ragdoll

    /// <summary>Goes limp now with the body's current velocity; <paramref name="extraShock"/> keeps it down longer.</summary>
    public void GoLimp(float extraShock)
    {
        if (ragdoll == null || ragdoll.IsLimp) return;
        if (sliding) EndSlide(standUp: false);
        dashLeft = 0f;
        ragdoll.GoLimp(Velocity, extraShock, crouchAmount);
        body.enabled = false;
        horizontal = Vector3.zero;
        vertical = 0f;
        IsGrounded = false;
        IsSprinting = false;
    }

    /// <summary>Called by the ragdoll when it gets up: stand (or crouch, if low on room) at <paramref name="feet"/>.</summary>
    public void StandUpAt(Vector3 feet, bool crouched)
    {
        if (cameraPitch != null) { eyeRecoverFrom = cameraPitch.position; eyeRecover = 0f; }
        transform.position = feet;
        body.enabled = true;
        wantCrouch = crouched;
        crouchAmount = crouched ? 1f : 0.6f;   // rise from a squat
        UpdateCrouch(0f);
        horizontal = Vector3.zero;
        vertical = -2f;
        IsGrounded = true;
        lastGroundedTime = Now;
        Physics.SyncTransforms();
    }

    // ------------------------------------------------------------------ eye height

    void UpdateEye(float dt)
    {
        if (cameraPitch == null) return;
        if (IsRagdolled)
        {
            // the view rides on the ragdoll's head; looking around still works
            cameraPitch.position = ragdoll.EyePosition;
            return;
        }
        float eased = crouchAmount * crouchAmount * (3f - 2f * crouchAmount);
        float wantY = Mathf.Lerp(standEyeHeight, crouchEyeHeight, eased) - (sliding ? slideEyeDrop : 0f);
        eyeLocalY = Mathf.Lerp(eyeLocalY, wantY, 1f - Mathf.Exp(-18f * dt));
        Vector3 local = new Vector3(0f, eyeLocalY, 0f);
        if (eyeRecover < 1f)
        {
            // after getting up the view rises from where the head lay (like Casualties: Unknown's stand-up lerp)
            eyeRecover = Mathf.Min(1f, eyeRecover + dt / 0.9f);
            float k = 1f - Mathf.Pow(1f - eyeRecover, 3f);
            cameraPitch.position = Vector3.Lerp(eyeRecoverFrom, transform.TransformPoint(local), k);
        }
        else cameraPitch.localPosition = local;
    }
}
