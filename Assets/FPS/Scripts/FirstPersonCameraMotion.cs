using System;
using UnityEngine;

/// <summary>
/// Procedural camera motion for <see cref="FirstPersonController"/>, on the transform between the pitch pivot and
/// the camera: head bob tied to footsteps, sway and tilt while walking and turning, idle breathing that gets
/// heavier after sprinting, a dip on landing, a kick on jumping and a small FOV push while sprinting.
/// Only this transform's local position/rotation (and the camera FOV) are changed.
/// </summary>
public class FirstPersonCameraMotion : MonoBehaviour
{
    public FirstPersonController controller;
    public Camera targetCamera;

    [Header("Head bob")]
    [Tooltip("Metres walked per left+right step pair")]
    public float strideLength = 3.2f;
    public float bobVertical = 0.045f;
    public float bobHorizontal = 0.028f;
    public float bobRoll = 0.55f;
    public float sprintBobMultiplier = 1.45f;

    [Header("Walk sway and tilt")]
    [Tooltip("Degrees of roll per m/s of sideways speed")]
    public float strafeTilt = 0.45f;
    [Tooltip("Degrees of pitch per m/s² of forward acceleration")]
    public float accelerationTilt = 0.16f;
    [Tooltip("How far the view lags behind turning (degrees of offset per degree turned)")]
    public float lookSway = 0.35f;
    public float maxLookSway = 2.5f;

    [Header("Breathing")]
    public float breathPeriod = 4.2f;
    public float breathAmplitude = 0.009f;
    public float breathPitch = 0.35f;
    [Tooltip("Breathing after a long sprint: period and amplitude it moves toward")]
    public float exhaustedBreathPeriod = 1.5f;
    public float exhaustedBreathAmplitude = 0.022f;
    [Tooltip("Seconds of sprinting to get fully out of breath / seconds to recover")]
    public float timeToExhaust = 6f;
    public float timeToRecover = 9f;

    [Header("Jump and landing")]
    public float jumpKick = 1.6f;
    public float landDipPerSpeed = 0.012f;
    public float landPitchPerSpeed = 0.55f;
    public float maxLandDip = 0.16f;

    [Header("Slide and wall jump")]
    [Tooltip("Degrees the view leans while sliding")]
    public float slideRoll = 4f;
    public float slideFovBoost = 9f;
    [Tooltip("Shake while sliding, degrees at full slide speed")]
    public float slideShake = 0.35f;
    [Tooltip("Degrees the view rolls away from a wall when pushing off it")]
    public float wallJumpRoll = 7f;
    [Tooltip("Field of view added during a dash")]
    public float dashFovBoost = 12f;
    [Tooltip("Degrees the view leans toward a sideways dash")]
    public float dashRoll = 3f;

    [Header("Field of view")]
    public float baseFov = 72f;
    public float sprintFovBoost = 6f;

    /// <summary>Raised on each foot touching down (true = left), for footstep sounds.</summary>
    public event Action<bool> Footstep;

    /// <summary>0 = rested, 1 = out of breath.</summary>
    public float Breathlessness { get; private set; }
    public Vector3 PositionOffset { get; private set; }
    public Vector3 RotationOffset { get; private set; }

    Vector3 basePosition;
    float stepPhase, bobWeight, breathPhase, fovVelocity;
    int lastStep;
    Vector3 lastLocalVelocity;
    Vector2 smoothedAccelTilt;
    float slideWeight, shakeTime, dashFov, smoothFov;
    Spring dip = new Spring(140f, 18f), kickPitch = new Spring(110f, 13f), swayYaw = new Spring(90f, 14f), swayPitch = new Spring(90f, 14f), tiltRoll = new Spring(60f, 12f);

    void Awake()
    {
        basePosition = transform.localPosition;
        if (targetCamera == null) targetCamera = GetComponentInChildren<Camera>();
        if (targetCamera != null) targetCamera.fieldOfView = baseFov;
    }

    void OnEnable()
    {
        if (controller == null) controller = GetComponentInParent<FirstPersonController>();
        if (controller != null)
        {
            controller.Landed += OnLanded; controller.Jumped += OnJumped;
            controller.SlideStarted += OnSlide; controller.WallJumped += OnWallJump;
            controller.Dashed += OnDash;
        }
    }

    void OnDisable()
    {
        if (controller != null)
        {
            controller.Landed -= OnLanded; controller.Jumped -= OnJumped;
            controller.SlideStarted -= OnSlide; controller.WallJumped -= OnWallJump;
            controller.Dashed -= OnDash;
        }
    }

    void OnSlide()
    {
        dip.velocity -= 1.2f;
        kickPitch.velocity += 6f;
    }

    void OnDash(Vector3 dir)
    {
        float side = Vector3.Dot(dir, controller.transform.right);
        tiltRoll.velocity -= side * dashRoll * 14f;
        kickPitch.velocity += 3f;
        dashFov = dashFovBoost;
    }

    void OnWallJump(Vector3 wallNormal)
    {
        // roll away from the wall: a wall on the left (normal pointing right) rolls the view right
        float side = Vector3.Dot(wallNormal, controller.transform.right);
        tiltRoll.velocity += -side * wallJumpRoll * 12f;
        kickPitch.velocity -= 4f;
    }

    void OnLanded(float speed)
    {
        dip.velocity -= Mathf.Min(speed * landDipPerSpeed * 25f, maxLandDip * 25f);
        kickPitch.velocity += speed * landPitchPerSpeed * 7f;
    }

    void OnJumped()
    {
        kickPitch.velocity -= jumpKick * 8f;
        dip.velocity += 0.25f;
    }

    void LateUpdate() => Tick(Time.deltaTime);

    /// <summary>Advances the effects by dt seconds. Called from LateUpdate, or directly by tests.</summary>
    public void Tick(float dt)
    {
        if (controller == null || dt <= 0f) return;
        dt = Mathf.Min(dt, 0.05f);

        Vector3 local = controller.LocalVelocity;
        float speed = new Vector2(local.x, local.z).magnitude;
        bool grounded = controller.IsGrounded && !controller.IsSliding && !controller.IsRagdolled;

        // ---------- head bob: phase follows distance walked, so feet and bob stay in step at any speed
        float moving = grounded ? Mathf.Clamp01(speed / Mathf.Max(0.1f, controller.walkSpeed)) : 0f;
        bobWeight = Mathf.Lerp(bobWeight, moving, 1f - Mathf.Exp(-(moving > bobWeight ? 6f : 4f) * dt));
        if (grounded) stepPhase += speed * dt / strideLength * Mathf.PI * 2f;
        else if (bobWeight < 0.05f) stepPhase = Mathf.Lerp(stepPhase, Mathf.Round(stepPhase / Mathf.PI) * Mathf.PI, dt * 4f);

        float sprintMul = Mathf.Lerp(1f, sprintBobMultiplier, Mathf.InverseLerp(controller.walkSpeed, controller.sprintSpeed, speed));
        float amp = bobWeight * sprintMul;
        // vertical: lowest as each foot lands (twice per cycle); sideways: once per cycle, toward the planted foot
        float vertical = -Mathf.Abs(Mathf.Sin(stepPhase)) * bobVertical * amp + bobVertical * amp * 0.5f;
        float sideways = Mathf.Sin(stepPhase) * bobHorizontal * amp;
        float bobRollDeg = -Mathf.Sin(stepPhase) * bobRoll * amp;

        int step = Mathf.FloorToInt(stepPhase / Mathf.PI);
        if (step != lastStep)
        {
            if (grounded && speed > 0.5f) Footstep?.Invoke((step & 1) == 0);
            lastStep = step;
        }

        // ---------- breathing: heavier after sprinting
        if (controller.IsSprinting && speed > controller.walkSpeed * 0.8f) Breathlessness = Mathf.Min(1f, Breathlessness + dt / timeToExhaust);
        else Breathlessness = Mathf.Max(0f, Breathlessness - dt / timeToRecover * (speed < 0.5f ? 1.4f : 0.7f));
        float period = Mathf.Lerp(breathPeriod, exhaustedBreathPeriod, Breathlessness);
        float breathAmp = Mathf.Lerp(breathAmplitude, exhaustedBreathAmplitude, Breathlessness);
        breathPhase += dt / period * Mathf.PI * 2f;
        // inhale is a little quicker than exhale
        float breath = Mathf.Sin(breathPhase + 0.35f * Mathf.Sin(breathPhase));
        float breathWeight = Mathf.Lerp(1f, 0.35f, bobWeight);
        float breathY = breath * breathAmp * breathWeight;
        float breathPitchDeg = -breath * breathPitch * breathWeight * (1f + Breathlessness);

        // ---------- sway: roll into strafing, pitch with acceleration, lag behind turning
        Vector3 accel = (local - lastLocalVelocity) / dt;
        lastLocalVelocity = local;
        smoothedAccelTilt = Vector2.Lerp(smoothedAccelTilt, new Vector2(accel.z, accel.x), 1f - Mathf.Exp(-8f * dt));
        tiltRoll.target = -local.x * strafeTilt - smoothedAccelTilt.y * accelerationTilt * 0.4f;
        slideWeight = Mathf.Lerp(slideWeight, controller.IsSliding ? 1f : 0f, 1f - Mathf.Exp(-10f * dt));
        tiltRoll.target += slideRoll * slideWeight;
        float slideSpeed01 = Mathf.Clamp01(speed / Mathf.Max(1f, controller.slideMaxSpeed));
        float shake = slideShake * slideWeight * slideSpeed01;
        shakeTime += dt * 31f;
        Vector2 slideJitter = new Vector2(Mathf.PerlinNoise(shakeTime, 0.3f) - 0.5f, Mathf.PerlinNoise(0.7f, shakeTime) - 0.5f) * 2f * shake;
        float accelPitch = Mathf.Clamp(smoothedAccelTilt.x * accelerationTilt, -2f, 2f);

        Vector2 look = controller.LookDelta;
        swayYaw.target = Mathf.Clamp(-look.x / dt * lookSway * 0.02f, -maxLookSway, maxLookSway);
        swayPitch.target = Mathf.Clamp(-look.y / dt * lookSway * 0.02f, -maxLookSway, maxLookSway);

        dip.Step(dt); kickPitch.Step(dt); swayYaw.Step(dt); swayPitch.Step(dt); tiltRoll.Step(dt);
        dip.value = Mathf.Max(dip.value, -maxLandDip);

        PositionOffset = new Vector3(sideways, vertical + breathY + dip.value, 0f);
        RotationOffset = new Vector3(
            breathPitchDeg + accelPitch + kickPitch.value + swayPitch.value * 0.5f + slideJitter.x,
            swayYaw.value * 0.5f + slideJitter.y,
            bobRollDeg + tiltRoll.value);

        transform.localPosition = basePosition + PositionOffset;
        transform.localRotation = Quaternion.Euler(RotationOffset);

        if (targetCamera != null)
        {
            float wantFov = baseFov + (controller.IsSprinting ? sprintFovBoost * Mathf.Clamp01(speed / controller.sprintSpeed) : 0f)
                            + slideFovBoost * slideWeight * Mathf.Clamp01(speed / Mathf.Max(1f, controller.sprintSpeed));
            if (smoothFov <= 0f) smoothFov = targetCamera.fieldOfView;
            smoothFov = Mathf.SmoothDamp(smoothFov, wantFov, ref fovVelocity, 0.18f, Mathf.Infinity, dt);
            // a dash punches the view wide at once, then lets go
            targetCamera.fieldOfView = smoothFov + dashFov;
            dashFov = Mathf.MoveTowards(dashFov, 0f, dashFovBoost * dt / 0.35f);
        }
    }

    /// <summary>Damped spring pulled toward target; kicks are added to velocity.</summary>
    [Serializable]
    struct Spring
    {
        public float value, velocity, target, stiffness, damping;
        public Spring(float stiffness, float damping) { value = velocity = target = 0f; this.stiffness = stiffness; this.damping = damping; }

        public void Step(float dt)
        {
            // two half steps keep it stable at low frame rates
            for (int i = 0; i < 2; i++)
            {
                float h = dt * 0.5f;
                velocity += ((target - value) * stiffness - velocity * damping) * h;
                value += velocity * h;
            }
        }
    }
}
