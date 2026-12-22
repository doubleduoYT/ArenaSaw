using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Drives the player in the playground scene without play mode and checks the feel numbers
/// (inertia, jump height, landing, bob, breathing), then renders screenshots.
/// Batch: -executeMethod FPSSelfTest.Run [-fpsshots &lt;dir&gt;]   — writes FPSTEST lines to the log.
/// </summary>
public static class FPSSelfTest
{
    const float Dt = 1f / 60f;
    static int failures;

    static void Check(bool ok, string what)
    {
        Debug.Log((ok ? "FPSTEST ok   " : "FPSTEST FAIL ") + what);
        if (!ok) failures++;
    }

    static void Call(object target, string method) =>
        target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.Invoke(target, null);

    public static void Run()
    {
        failures = 0;
        // the test steps physics itself; the mode is a project setting, so it must go back or the game's physics stops
        var physicsMode = Physics.simulationMode;
        try { RunTests(); }
        catch (Exception e) { Debug.LogException(e); failures++; }
        finally { Physics.simulationMode = physicsMode; }
        Debug.Log(failures == 0 ? "FPSTEST RESULT PASS" : $"FPSTEST RESULT FAIL ({failures})");
        if (Application.isBatchMode) EditorApplication.Exit(failures == 0 ? 0 : 1);
    }

    static FirstPersonController pc;
    static PlayerRagdoll rag;
    static FirstPersonCameraMotion motion;

    static void Sim(float seconds, FirstPersonController.PlayerInput input, Action<int> each = null)
    {
        int frames = Mathf.RoundToInt(seconds / Dt);
        for (int i = 0; i < frames; i++)
        {
            var frameInput = input;
            if (i > 0) { frameInput.jump = false; frameInput.crouch = false; frameInput.dash = false; frameInput.look = input.look; }
            pc.Tick(frameInput, Dt);
            motion.Tick(Dt);
            Physics.Simulate(Dt);   // the ragdoll's rigidbodies
            Physics.SyncTransforms();
            each?.Invoke(i);
        }
    }

    static FirstPersonController.PlayerInput In(float x = 0, float y = 0, bool sprint = false, bool jump = false, bool held = false, float yaw = 0, bool crouch = false, bool rag = false, bool dash = false) =>
        new FirstPersonController.PlayerInput { move = new Vector2(x, y), sprint = sprint, jump = jump, jumpHeld = held, look = new Vector2(yaw, 0), crouch = crouch, ragdoll = rag, dash = dash };

    static void RunTests()
    {
        EditorSceneManager.OpenScene("Assets/FPS/Scenes/Playground.unity");
        pc = UnityEngine.Object.FindObjectOfType<FirstPersonController>();
        motion = UnityEngine.Object.FindObjectOfType<FirstPersonCameraMotion>();
        Check(pc != null && motion != null && pc.cameraPitch != null, "player, pitch pivot and camera motion are in the scene");
        pc.useDeviceInput = false;
        pc.lookSmoothing = 0f;
        Physics.simulationMode = SimulationMode.Script;
        rag = pc.GetComponent<PlayerRagdoll>();
        Check(rag != null && pc.ragdoll == rag, "the player has a ragdoll");
        Call(rag, "Awake");
        Call(pc, "Awake");
        Call(motion, "Awake");
        Call(motion, "OnEnable");
        Physics.SyncTransforms();

        int landings = 0; float lastLandSpeed = 0;
        pc.Landed += s => { landings++; lastLandSpeed = s; };

        // settle on the floor
        Sim(0.5f, In());
        Check(pc.IsGrounded, $"stands on the floor (y={pc.transform.position.y:0.000})");

        // breathing while standing still
        float minY = 9, maxY = -9, minP = 99, maxP = -99;
        Sim(4.5f, In(), _ => { var o = motion.PositionOffset; minY = Mathf.Min(minY, o.y); maxY = Mathf.Max(maxY, o.y); minP = Mathf.Min(minP, motion.RotationOffset.x); maxP = Mathf.Max(maxP, motion.RotationOffset.x); });
        Check(maxY - minY > 0.008f && maxY - minY < 0.04f, $"idle breathing moves the view gently ({(maxY - minY) * 100:0.00} cm, {maxP - minP:0.00}°)");
        Check(pc.HorizontalSpeed == 0f, "standing still does not drift");

        // inertia: speeding up
        Vector3 start = pc.transform.position;
        Sim(0.1f, In(0, 1));
        float early = pc.HorizontalSpeed;
        Sim(0.9f, In(0, 1));
        float full = pc.HorizontalSpeed;
        Check(early > 0.5f && early < pc.walkSpeed * 0.7f, $"speeds up gradually: {early:0.00} m/s after 0.1 s");
        Check(full > pc.walkSpeed * 0.97f && full <= pc.walkSpeed + 0.01f, $"reaches walking speed: {full:0.00} / {pc.walkSpeed} m/s after 1 s");

        // head bob while walking
        minY = 9; maxY = -9; float minX = 9, maxX = -9, minR = 99, maxR = -99; int steps = 0;
        Action<bool> onStep = _ => steps++;
        motion.Footstep += onStep;
        Sim(2f, In(0, 1), _ =>
        {
            var o = motion.PositionOffset;
            minY = Mathf.Min(minY, o.y); maxY = Mathf.Max(maxY, o.y);
            minX = Mathf.Min(minX, o.x); maxX = Mathf.Max(maxX, o.x);
            minR = Mathf.Min(minR, motion.RotationOffset.z); maxR = Mathf.Max(maxR, motion.RotationOffset.z);
        });
        motion.Footstep -= onStep;
        float stepsPerSecond = steps / 2f;
        Check(maxY - minY > 0.03f && maxY - minY < 0.1f, $"head bob up/down while walking: {(maxY - minY) * 100:0.0} cm");
        Check(maxX - minX > 0.03f, $"side-to-side sway while walking: {(maxX - minX) * 100:0.0} cm, roll {maxR - minR:0.00}°");
        Check(stepsPerSecond > 2.2f && stepsPerSecond < 3.2f, $"footsteps at a walking cadence: {stepsPerSecond:0.0} per second");

        // inertia: stopping
        Sim(0.1f, In());
        float coasting = pc.HorizontalSpeed;
        Sim(1.2f, In());
        Check(coasting > 1f, $"slides on a little after letting go: still {coasting:0.00} m/s after 0.1 s");
        Check(pc.HorizontalSpeed == 0f, "comes to a full stop");

        // strafing tilts the view
        float roll = 0;
        Sim(0.8f, In(1, 0), _ => roll = motion.RotationOffset.z);
        Sim(1.2f, In());
        Check(roll < -0.8f, $"leans into a strafe to the right: roll {roll:0.00}°");

        // sprint, in the open lane at x = 40
        TeleportAndFace(new Vector3(40f, 0.02f, -55f), 0f);
        float sprintSpeed = 0; float fov = 0;
        Sim(2.5f, In(0, 1, sprint: true), _ => { sprintSpeed = pc.HorizontalSpeed; fov = motion.targetCamera.fieldOfView; });
        Check(sprintSpeed > pc.sprintSpeed * 0.97f, $"sprints at {sprintSpeed:0.00} / {pc.sprintSpeed} m/s");
        Check(fov > motion.baseFov + 3f, $"field of view widens while sprinting: {fov:0.0}°");
        Sim(5f, In(0, 1, sprint: true));
        float tired = motion.Breathlessness;
        Sim(1.5f, In());
        Check(tired > 0.6f, $"gets out of breath after sprinting ({tired:0.00})");

        // jump
        Sim(1f, In());
        float groundY = pc.transform.position.y, peak = groundY; landings = 0;
        bool leftGround = false;
        Sim(0.02f, In(jump: true, held: true));
        Sim(1.5f, In(held: true), _ => { peak = Mathf.Max(peak, pc.transform.position.y); leftGround |= !pc.IsGrounded; });
        Check(leftGround, "Space leaves the ground");
        Check(Mathf.Abs(peak - groundY - pc.jumpHeight) < 0.12f, $"jumps {peak - groundY:0.00} m (target {pc.jumpHeight} m)");
        Check(pc.IsGrounded && landings == 1, $"lands again (impact {lastLandSpeed:0.0} m/s)");

        // landing dips the camera
        float dip = 0;
        landings = 0;
        Sim(0.02f, In(jump: true, held: true));
        Sim(1.5f, In(held: true), _ => { if (landings > 0) dip = Mathf.Min(dip, motion.PositionOffset.y); });
        Check(dip < -0.03f, $"camera dips on landing: {dip * 100:0.0} cm");

        // jump buffer: Space pressed just before landing still jumps
        Sim(0.02f, In(jump: true, held: true));
        bool rebounded = false, bufferJumped = false;
        Sim(1.5f, In(held: true), i =>
        {
            if (rebounded && pc.Velocity.y > 3f) bufferJumped = true;
            if (!rebounded && pc.Velocity.y < -3f && pc.transform.position.y < groundY + 0.25f)
            {
                rebounded = true;
                pc.Tick(In(jump: true, held: true), Dt);   // Space a frame or two before touching down
            }
        });
        Check(rebounded && bufferJumped, "Space pressed just before landing jumps again (buffer)");
        Sim(2f, In());

        // walls: running into the 2 m crate stops the body and does not pile up speed
        TeleportAndFace(new Vector3(-9.5f, 0.02f, 4f), 0f);
        Sim(2f, In(0, 1));
        float againstWall = pc.HorizontalSpeed;
        Check(againstWall < 0.6f, $"a wall stops forward speed ({againstWall:0.00} m/s against it)");
        Sim(0.1f, In(0, -1));
        Check(pc.LocalVelocity.z < -0.3f, "backs away from the wall at once (no stored speed)");

        // stairs: walk up to the platform
        TeleportAndFace(new Vector3(6f, 0.02f, 1.5f), 0f);
        Sim(2f, In(0, 1));
        Check(pc.transform.position.y > 1.9f, $"walks up the stairs (y={pc.transform.position.y:0.00})");

        // ramp 20°: walkable
        TeleportAndFace(new Vector3(12f, 0.02f, 1.5f), 0f);
        Sim(2.6f, In(0, 1));
        Check(pc.transform.position.y > 2f, $"walks up the 20° ramp (y={pc.transform.position.y:0.00})");

        // 1 m crate: needs a jump
        TeleportAndFace(new Vector3(-6.5f, 0.02f, 4.5f), 0f);
        Sim(1.2f, In(0, 1));
        float beforeJump = pc.transform.position.y;
        Sim(0.02f, In(0, 1, jump: true, held: true));
        Sim(1.2f, In(0, 1, held: true));
        Check(beforeJump < 0.2f && pc.transform.position.y > 0.95f, $"can't walk onto the 1 m crate but can jump onto it (y {beforeJump:0.00} → {pc.transform.position.y:0.00})");

        // low ceiling: head bump ends the jump early
        TeleportAndFace(new Vector3(-12f, 0.02f, -2f), 0f);
        Sim(0.5f, In());
        float ceilPeak = 0;
        Sim(0.02f, In(jump: true, held: true));
        Sim(1.2f, In(held: true), _ => ceilPeak = Mathf.Max(ceilPeak, pc.transform.position.y));
        Check(ceilPeak < 0.7f && pc.IsGrounded, $"a low ceiling cuts the jump short (peak {ceilPeak:0.00} m)");

        CrouchAndSlide();
        Dash();
        WallJump();
        Ragdoll();
        Touch();
        Shots();
    }

    static CharacterController Cc => pc.GetComponent<CharacterController>();

    static void CrouchAndSlide()
    {
        // crouch on the spot, walk crouched, stand up again
        TeleportAndFace(new Vector3(40f, 0.02f, -40f), 0f);
        Sim(0.02f, In(crouch: true));
        Sim(0.7f, In());
        Check(pc.IsCrouching && Mathf.Abs(Cc.height - pc.crouchHeight) < 0.01f, $"Q crouches (body {Cc.height:0.00} m)");
        Check(pc.cameraPitch.localPosition.y < pc.crouchEyeHeight + 0.05f, $"the eye goes down to {pc.cameraPitch.localPosition.y:0.00} m");
        Sim(1.5f, In(0, 1));
        Check(Mathf.Abs(pc.HorizontalSpeed - pc.crouchSpeed) < 0.2f, $"walks crouched at {pc.HorizontalSpeed:0.00} m/s");
        Sim(1.2f, In());
        Sim(0.02f, In(crouch: true));
        Sim(0.7f, In());
        Check(!pc.IsCrouching && Mathf.Abs(Cc.height - pc.standHeight) < 0.01f, "Q again stands up");

        // the 1.3 m tunnel: blocked standing, fine crouched, no standing up inside
        TeleportAndFace(new Vector3(-4f, 0.02f, -8.6f), 180f);
        Sim(1.5f, In(0, 1));
        float blockedZ = pc.transform.position.z;
        Check(blockedZ > -10.1f, $"can't walk into the low tunnel standing (stopped at z={blockedZ:0.00})");
        Sim(0.02f, In(crouch: true));
        Sim(2.2f, In(0, 1));
        float insideZ = pc.transform.position.z;
        Sim(0.5f, In());
        Sim(0.02f, In(crouch: true));
        Sim(0.6f, In());
        Check(insideZ < -11f && insideZ > -16f && pc.IsCrouching, $"crouched gets into the tunnel (z={insideZ:0.00}) and can't stand up under the roof");
        Sim(3f, In(0, 1));
        Sim(0.02f, In(crouch: true));
        Sim(0.7f, In());
        Check(!pc.IsCrouching && pc.transform.position.z < -16f, "stands up again past the tunnel");

        // slide on flat ground
        TeleportAndFace(new Vector3(40f, 0.02f, -55f), 0f);
        int slides = 0; pc.SlideStarted += () => slides++;
        Sim(2f, In(0, 1, sprint: true));
        float before = pc.HorizontalSpeed;
        Sim(0.02f, In(0, 1, crouch: true));
        float boosted = pc.HorizontalSpeed;
        Check(pc.IsSliding && slides == 1 && boosted > before + 1.5f, $"Q while running slides: {before:0.0} → {boosted:0.0} m/s");
        float roll = 0, fov = 0, eye = 9;
        Sim(0.4f, In(0, 1), _ => { roll = motion.RotationOffset.z; fov = motion.targetCamera.fieldOfView; eye = Mathf.Min(eye, pc.cameraPitch.localPosition.y); });
        Check(roll > 1.5f && fov > motion.baseFov + 4f && eye < pc.crouchEyeHeight, $"the view leans {roll:0.0}°, widens to {fov:0.0}° and drops to {eye:0.00} m while sliding");
        Vector3 start = pc.transform.position; float t = 0.42f;
        while (pc.IsSliding && t < 5f) { Sim(Dt, In(0, 1)); t += Dt; }
        float dist = (pc.transform.position - start).magnitude;
        Check(t > 0.8f && t < 3.5f, $"the slide wears off after {t:0.0} s ({dist:0.0} m)");
        Sim(0.6f, In());
        Check(pc.IsCrouching && pc.HorizontalSpeed < pc.crouchSpeed + 0.3f, "ends crouched");
        Sim(0.02f, In(crouch: true)); Sim(0.6f, In());

        // slide-jump keeps the speed
        TeleportAndFace(new Vector3(40f, 0.02f, -55f), 0f);
        Sim(2f, In(0, 1, sprint: true));
        Sim(0.02f, In(0, 1, crouch: true));
        Sim(0.15f, In(0, 1));
        Sim(0.02f, In(0, 1, jump: true, held: true));
        Sim(0.3f, In(0, 1, held: true));
        Check(!pc.IsGrounded && !pc.IsSliding && !pc.IsCrouching && pc.HorizontalSpeed > pc.sprintSpeed + 0.5f,
            $"jumping out of a slide stands up and keeps the speed ({pc.HorizontalSpeed:0.0} m/s in the air)");
        Sim(1.5f, In());

        // downhill: the slope speeds the slide up
        TeleportAndFace(new Vector3(32f, 3.15f, -26.5f), 0f);
        Sim(1.1f, In(0, 1, sprint: true));
        Sim(0.02f, In(0, 1, crouch: true));
        float startSpeed = pc.HorizontalSpeed, peak = 0; t = 0;
        while (pc.IsSliding && t < 6f) { Sim(Dt, In(0, 1)); t += Dt; peak = Mathf.Max(peak, pc.HorizontalSpeed); }
        Check(peak > startSpeed + 1f && t > 1.5f, $"sliding down the 12° hill speeds up {startSpeed:0.0} → {peak:0.0} m/s and lasts {t:0.0} s");
        Sim(0.02f, In(crouch: true)); Sim(0.6f, In());
    }

    static void Dash()
    {
        // on the ground: a burst toward the keys held, then back to normal speed
        TeleportAndFace(new Vector3(40f, 0.02f, -55f), 0f);
        Sim(1f, In(1, 0));
        float fovBefore = motion.targetCamera.fieldOfView;
        Vector3 start = pc.transform.position;
        Sim(0.02f, In(1, 0, dash: true));
        float burst = pc.HorizontalSpeed, fovPeak = 0;
        Check(pc.IsDashing && burst > pc.dashSpeed * 0.95f && pc.HorizontalVelocity.x > pc.dashSpeed * 0.9f,
            $"Ctrl dashes toward the keys held: {burst:0.0} m/s to the right");
        Sim(0.2f, In(1, 0), _ => fovPeak = Mathf.Max(fovPeak, motion.targetCamera.fieldOfView));
        float dist = pc.transform.position.x - start.x;
        Check(!pc.IsDashing && dist > 2f && dist < 4f, $"the burst is short: {dist:0.00} m in 0.2 s");
        Check(fovPeak > fovBefore + 6f, $"the view widens during the dash ({fovBefore:0} → {fovPeak:0}°)");
        Sim(0.02f, In(1, 0, dash: true));
        Check(!pc.IsDashing, "no second dash before the cooldown");
        Sim(1.5f, In(1, 0));
        Check(Mathf.Abs(pc.HorizontalSpeed - pc.walkSpeed) < 0.3f, $"back to walking speed afterwards ({pc.HorizontalSpeed:0.0} m/s)");

        // in the air: once per jump, and it doesn't drop while dashing
        Sim(1f, In());
        Sim(0.02f, In(jump: true, held: true));
        Sim(0.25f, In(held: true));
        float y0 = pc.transform.position.y;
        Sim(0.02f, In(0, 1, dash: true, held: true));
        bool airDash = pc.IsDashing;
        Sim(0.15f, In(0, 1, held: true));
        Check(airDash && pc.transform.position.y >= y0 - 0.02f, $"dashes in the air without dropping (y {y0:0.00} → {pc.transform.position.y:0.00})");
        float cooldown = pc.dashCooldown;
        pc.dashCooldown = 0.1f;   // so the cooldown isn't what stops the second one
        Sim(0.15f, In(0, 1, held: true));
        Sim(0.02f, In(0, 1, dash: true, held: true));
        Check(!pc.IsGrounded && !pc.IsDashing, "only one dash per jump");
        pc.dashCooldown = cooldown;
        Sim(2f, In());
        Check(pc.CanDash, "landing gives the air dash back");
    }

    static void WallJump()
    {
        // in the shaft: inner faces at x = 20.0 and 22.2
        TeleportAndFace(new Vector3(20.45f, 0.02f, -10f), 90f);
        int wallJumps = 0; Vector3 lastNormal = default;
        pc.WallJumped += n => { wallJumps++; lastNormal = n; };
        Sim(0.02f, In(jump: true, held: true));
        Sim(0.2f, In(held: true));
        Sim(0.02f, In(jump: true, held: true));
        float jumpUp = Mathf.Sqrt(2f * pc.jumpHeight * -pc.gravity);
        Check(wallJumps == 1 && lastNormal.x > 0.9f && Mathf.Abs(pc.Velocity.y - (jumpUp + pc.gravity * Dt)) < 0.05f && pc.HorizontalVelocity.x > 1f && pc.HorizontalVelocity.x < 3f,
            $"Space in the air beside a wall pushes off it gently ({pc.Velocity.x:0.0} m/s away) and as high as a ground jump ({pc.Velocity.y:0.0} m/s up)");

        // climb by bouncing between the two walls
        float peak = 0;
        for (int i = 0; i < 400 && pc.transform.position.y < 6.2f; i++)
        {
            float x = pc.transform.position.x;
            bool nearWall = x < 20.0f + Cc.radius + 0.3f || x > 22.2f - Cc.radius - 0.3f;
            bool press = nearWall && pc.Velocity.y < 2.5f;
            Sim(Dt, In(held: true, jump: press));
            peak = Mathf.Max(peak, pc.transform.position.y);
        }
        Check(peak > 4.5f && wallJumps >= 4, $"climbs the shaft with {wallJumps} wall jumps (up to {peak:0.0} m)");
        Sim(3f, In());

        // one wall: hold W into it and keep jumping off it to climb (outer face of the shaft's west wall, x = 19.5)
        TeleportAndFace(new Vector3(18.9f, 0.02f, -10f), 90f);
        wallJumps = 0;
        Sim(0.02f, In(0, 1, jump: true, held: true));
        float top = 0; int sameWall = 0;
        pc.WallJumped += n => { if (n.x < -0.9f) sameWall++; };
        for (int i = 0; i < 600 && pc.transform.position.y < 6f; i++)
        {
            bool atWall = pc.transform.position.x > 19.5f - Cc.radius - 0.25f;
            Sim(Dt, In(0, 1, held: true, jump: atWall && pc.Velocity.y < 3f));
            top = Mathf.Max(top, pc.transform.position.y);
        }
        Check(top > 3.5f && sameWall >= 3, $"climbs a single wall by jumping off it again and again ({sameWall} wall jumps, up to {top:0.0} m)");
        for (float t = 0; (pc.IsRagdolled || !pc.IsGrounded) && t < 15f; t += Dt) Sim(Dt, In());
    }

    static void Ragdoll()
    {
        // hold R: limp, keeps lying while held, gets up on its own after letting go
        TeleportAndFace(new Vector3(40f, 0.02f, -30f), 0f);
        Sim(0.02f, In(rag: true));
        Check(pc.IsRagdolled && !Cc.enabled, "R goes limp");
        Sim(2f, In(rag: true));
        float pelvisY = rag.Pelvis.position.y;
        Check(pc.IsRagdolled && pelvisY < 0.6f, $"the body falls over (pelvis at {pelvisY:0.00} m) and stays down while R is held");
        Check(Vector3.Distance(pc.cameraPitch.position, rag.Head.position) < 0.3f, "the view rides on the head");
        float t = 0;
        while (pc.IsRagdolled && t < 10f) { Sim(Dt, In()); t += Dt; }
        Check(!pc.IsRagdolled && Cc.enabled && pc.transform.position.y < 0.3f, $"gets up {t:0.0} s after letting go");
        Sim(1.2f, In());
        Check(Mathf.Abs(pc.cameraPitch.localPosition.y - pc.standEyeHeight) < 0.06f, "the view rises back to eye height");

        // crawl: R + forward while down
        TeleportAndFace(new Vector3(40f, 0.02f, -30f), 0f);
        Sim(0.02f, In(rag: true));
        Sim(2f, In(rag: true));
        Vector3 from = rag.Pelvis.position;
        Sim(4f, In(0, 1, rag: true));
        float crawled = Vector3.Dot(rag.Pelvis.position - from, Vector3.forward);
        Check(crawled > 0.5f, $"crawls {crawled:0.00} m holding R and W");
        t = 0;
        while (pc.IsRagdolled && t < 10f) { Sim(Dt, In()); t += Dt; }

        // a 6 m fall knocks the player over
        TeleportAndFace(new Vector3(21.1f, 6.04f, -14.1f), 0f);
        bool knocked = false;
        Sim(3f, In(0, 1), _ => knocked |= pc.IsRagdolled);
        Check(knocked, "walking off the 6 m tower ends in a ragdoll on landing");
        t = 0;
        while (pc.IsRagdolled && t < 12f) { Sim(Dt, In()); t += Dt; }
        Check(!pc.IsRagdolled, $"and gets up again ({t:0.0} s)");
    }

    static void Touch()
    {
        var mc = UnityEngine.Object.FindObjectOfType<MobileControls>();
        Check(mc != null, "the scene has the touch controls");
        if (mc == null) return;
        mc.showInEditor = true;
        mc.player = pc;
        Call(mc, "Awake");
        Check(MobileControls.Active, "touch controls switch on (forced for the test)");
        mc.SimulateFinger(1, mc.ScreenPosOf("jump"), TouchPhase.Began);
        Check(MobileControls.JumpPressed, "tapping JUMP jumps");
        mc.SimulateFinger(1, mc.ScreenPosOf("jump"), TouchPhase.Ended);
        mc.SimulateFinger(2, mc.ScreenPosOf("crouch"), TouchPhase.Began);
        Check(MobileControls.CrouchPressed, "tapping CROUCH crouches/slides");
        mc.SimulateFinger(2, mc.ScreenPosOf("crouch"), TouchPhase.Ended);
        mc.SimulateFinger(4, mc.ScreenPosOf("dash"), TouchPhase.Began);
        Check(MobileControls.DashPressed, "tapping DASH dashes");
        mc.SimulateFinger(4, mc.ScreenPosOf("dash"), TouchPhase.Ended);
        var stickAt = mc.StickAreaScreenPos();
        mc.SimulateFinger(3, stickAt, TouchPhase.Began);
        mc.SimulateFinger(3, stickAt + new Vector2(0, 400f), TouchPhase.Moved);
        Check(MobileControls.Move.y > 0.9f, $"the left stick moves forward ({MobileControls.Move.y:0.00})");
        mc.SimulateFinger(3, stickAt, TouchPhase.Ended);
        Check(MobileControls.Move == Vector2.zero, "letting go of the stick stops");
        touchShotReady = mc;
    }

    static MobileControls touchShotReady;


    static void TeleportAndFace(Vector3 pos, float yaw)
    {
        // let a ragdoll from the last check get up first
        for (float waited = 0; pc.IsRagdolled && waited < 15f; waited += Dt) Sim(Dt, In());
        pc.GetComponent<CharacterController>().enabled = false;
        pc.transform.SetPositionAndRotation(pos, Quaternion.Euler(0, yaw, 0));
        pc.GetComponent<CharacterController>().enabled = true;
        typeof(FirstPersonController).GetField("horizontal", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(pc, Vector3.zero);
        foreach (var f in new[] { "yaw", "targetYaw" })
            typeof(FirstPersonController).GetField(f, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(pc, yaw);
        Physics.SyncTransforms();
        Sim(0.3f, In());
    }

    static void Shots()
    {
        var args = Environment.GetCommandLineArgs();
        int at = Array.IndexOf(args, "-fpsshots");
        if (at < 0 || at + 1 >= args.Length) return;
        string dir = args[at + 1];
        Directory.CreateDirectory(dir);

        TeleportAndFace(new Vector3(-1f, 0.02f, -6f), 18f);
        Sim(2f, In());
        Render(Path.Combine(dir, "fps_start.png"));

        TeleportAndFace(new Vector3(2.5f, 0.02f, -1f), 30f);
        Sim(1.1f, In(0, 1, sprint: true));
        Render(Path.Combine(dir, "fps_sprinting.png"));

        // sliding
        TeleportAndFace(new Vector3(36f, 0.02f, -50f), -10f);
        Sim(1.5f, In(0, 1, sprint: true));
        Sim(0.02f, In(0, 1, crouch: true));
        Sim(0.3f, In(0, 1));
        Render(Path.Combine(dir, "fps_slide.png"));
        Sim(3f, In()); Sim(0.02f, In(crouch: true)); Sim(0.6f, In());

        // in the crouch tunnel
        TeleportAndFace(new Vector3(-4f, 0.02f, -9.5f), 180f);
        Sim(0.02f, In(crouch: true));
        Sim(1.2f, In(0, 1));
        Render(Path.Combine(dir, "fps_tunnel.png"));
        Sim(4f, In(0, 1)); Sim(0.02f, In(crouch: true)); Sim(0.6f, In());

        // ragdoll, seen from outside and from the head
        TeleportAndFace(new Vector3(2f, 0.02f, -3f), 20f);
        Sim(0.5f, In(0, 1, sprint: true));
        Sim(2.5f, In(rag: true));
        var head = rag.Head.position;
        var outside = new GameObject("Shot camera").AddComponent<Camera>();
        outside.transform.position = head + new Vector3(2.2f, 1.4f, -2.2f);
        outside.transform.LookAt(head + Vector3.down * 0.3f);
        outside.fieldOfView = 50f;
        Render(Path.Combine(dir, "fps_ragdoll_outside.png"), outside);
        UnityEngine.Object.DestroyImmediate(outside.gameObject);
        Render(Path.Combine(dir, "fps_ragdoll_view.png"));
        float waited = 0;
        while (pc.IsRagdolled && waited < 10f) { Sim(Dt, In()); waited += Dt; }

        // the touch controls over the game
        if (touchShotReady != null)
        {
            var canvas = touchShotReady.GetComponentInChildren<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = motion.targetCamera;
            canvas.planeDistance = 0.2f;
            TeleportAndFace(new Vector3(-1f, 0.02f, -6f), 18f);
            Sim(1f, In());
            Render(Path.Combine(dir, "fps_touch.png"));
        }

    }

    static void Render(string path, Camera cam = null)
    {
        cam ??= motion.targetCamera;
        var rt = new RenderTexture(1600, 900, 24) { antiAliasing = 4 };
        cam.targetTexture = rt;
        Canvas.ForceUpdateCanvases();
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        RenderTexture.active = null;
        cam.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(rt);
        UnityEngine.Object.DestroyImmediate(tex);
        Debug.Log("FPSTEST shot " + path);
    }
}
