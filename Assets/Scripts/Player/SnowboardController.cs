using System;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Arcade snowboard controller (Unity 6 / Input System).
///
/// CONTROLS
///   Ground:  A/D or Left/Right = steer & carve   W/Up = small shuffle push (gravity does the real work)   Left Shift = brake   Space = jump
///   Air:     Hold Right Mouse or E to grab, then A/D = spin (yaw), W/S = front/back flip
///            (or hold Left Mouse and drag while grabbing to spin/flip)
///
/// DESIGN NOTES
///   - The parent Rigidbody only ever rotates around Y (its heading). The board nose is the
///     parent's local +X axis, like your original setup.
///   - visualModel is purely cosmetic: it leans into turns, tilts to the slope, and does
///     all the trick rotations in the air. Because of that, spinning never changes where
///     the board actually travels.
///   - Rigidbody: set Interpolate on, Collision Detection = Continuous (this script sets
///     both + freezes X/Z rotation in Awake). Give the board collider a zero-friction
///     Physics Material so the carving code is what controls grip.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class SnowboardController : MonoBehaviour
{
    // ------------------------------------------------------------------ types
    public struct TrickResult
    {
        public float spinDegrees;
        public int flips;
        public float airTime;
        public float grabTime;
        public int comboCount;      // 0 = first trick in a chain
        public float multiplier;
        public bool perfectLanding;
        public int points;          // final points awarded
    }

    // ------------------------------------------------------------------ events (hook your UI to these)
    public event Action<TrickResult> OnTrickLanded;
    public event Action OnWipeout;
    public event Action<float> OnTouchdown;
    public bool OnSnow => grounded && !airborne && !externalControl;
    public event Action<int> OnScoreChanged;

    // ------------------------------------------------------------------ inspector
    [Header("References")]
    public Transform visualModel;   // child mesh object
    public Transform groundCheck;   // empty child at the bottom of the board

    [Header("Ground Movement")]
    [Tooltip("W / Up is only a small shuffle push. Gravity on the slope should provide the speed.")]
    public float pushAcceleration = 3f;      // m/s^2 at a standstill (fades out as you speed up)
    [Tooltip("W stops helping above this speed.")]
    public float pushMaxSpeed = 7f;
    public float maxSpeed = 35f;
    public float overspeedDrag = 10f;        // how fast speed is pulled back down when over maxSpeed
    public float snowFriction = 0.015f;       // light proportional drag
    [Tooltip("Constant deceleration from snow friction (m/s^2). This is what brings you to a stop on flat ground. Gravity beats it on real slopes (break-even is about 9.8 x sin(slope angle)).")]
    public float slideFriction = 0.18f;
    [Tooltip("Extra constant deceleration (m/s^2) applied only when moving uphill along the slope.")]
    [Min(0f)] public float uphillSlideFriction = 2.5f;
    [Tooltip("Extra proportional drag applied only when moving uphill along the slope.")]
    [Min(0f)] public float uphillDrag = 1.5f;
    [Tooltip("Edge hold: cancels the sideways pull of gravity on cross-slopes so you don't drift sideways. 0 = off, 1 = full.")]
    [Range(0f, 1f)] public float crossSlopeHold = 0.85f;
    public float brakeStrength = 3f;         // hold Left Shift
    public float lockedBrakeStrength = 10f;  // hard stop while controls are locked (talking to an NPC)
    public float groundStickForce = 8f;      // keeps the board glued to bumpy slopes

    [Header("Steering & Carving")]
    public float steeringSpeed = 90f;        // deg/sec at low speed
    [Range(0.1f, 1f)] public float minTurnSpeedFactor = 0.45f; // turn rate multiplier at max speed
    public float turnResponsiveness = 6f;    // how quickly steering input ramps in/out
    public float baseGrip = 1f;            // sideways grip when going straight (some slide)
    public float carveGrip = 4.2f;             // sideways grip when fully carving (tight arcs)
    [Range(0f, 1f)] public float carveEnergyRetention = 0.96f; // % of killed sideways speed turned forward

    [Header("Visual Lean / Slope Alignment")]
    public float maxLeanAngle = 25f;         // flip the sign if the board leans out of turns
    public float leanSpeed = 8f;
    public float slopeAlignSpeed = 10f;

    [Header("Jumping")]
    public float jumpSpeed = 8f;             // upward velocity change (mass independent)
    public float coyoteTime = 0.12f;         // can still jump this long after leaving the ground
    public float jumpBufferTime = 0.12f;     // jump pressed slightly early still counts
    [Range(0.1f, 1f)] public float jumpCutMultiplier = 0.5f; // releasing Space early = shorter hop
    public float riseGravityMultiplier = 1.12f;
    public float fallGravityMultiplier = 1.9f;
    public float rampPopBoost = 1.15f;       // extra upward velocity when launching off a ramp
    public LayerMask groundLayer;
    public float groundCheckRadius = 0.4f;
    public float groundRayLength = 1.5f;

    [Header("Air Tricks")]
    public float maxSpinSpeed = 540f;        // deg/sec
    public float spinAcceleration = 960f;
    public float maxFlipSpeed = 420f;
    public float flipAcceleration = 820f;
    public float trickDeceleration = 760f;
    public float mouseTrickSensitivity = 0.15f;

    [Header("Landing")]
    public float landingTolerance = 45f;     // degrees off upright/straight before you wipe out
    public float perfectTolerance = 15f;
    public float perfectBonus = 1.25f;
    public float wipeoutDuration = 1.2f;
    [Range(0f, 1f)] public float wipeoutSpeedKeep = 0.3f;
    public float crashImmunityTime = 1f;     // extra invulnerability after the stun ends (so you don't re-crash instantly)

    [Header("Scoring")]
    public int pointsPerHalfSpin = 100;      // 180 = 100, 360 = 300, 540 = 600, 720 = 1000 ...
    public int pointsPerFlip = 250;          // same escalating curve per full flip
    public float grabPointsPerSecond = 75f;
    public float minGrabTime = 0.3f;
    public float airTimePointsPerSecond = 25f;
    public float minTrickAirTime = 0.35f;
    public float comboWindow = 4f;           // land another trick within this many seconds to chain
    public float comboStep = 0.5f;           // +0.5x per chained trick
    public float maxMultiplier = 4f;

    [Header("Particle Effects")]
    public ParticleSystem snowSprayParticles;
    public int landingBurstCount = 25;

    [Header("Animation")]
    [Tooltip("The Animator on the player model. Auto-found on visualModel's children if empty.")]
    public Animator playerAnimator;
    [Tooltip("The brake animation starts when you brake while moving faster than this, then holds until Shift is released.")]
    public float brakeAnimMinSpeed = 1f;
    [Tooltip("Ramp launches only play the jump animation if they throw you up faster than this, so small bumps don't trigger it.")]
    public float rampAnimMinUpSpeed = 2f;

    [Header("Debug")]
    public bool showDebugHUD = true;
    public bool showGrabIndicator = true;
    public bool IsBraking => !airborne && !externalControl && stunTimer <= 0f && (controlLocked || brakeInput > 0f);

    // ------------------------------------------------------------------ public read-only state
    public int TotalScore => totalScore;
    public int ComboCount => comboTimer > 0f ? comboCount : 0;
    public bool IsAirborne => airborne;
    public bool IsOnRamp => rampGrace > 0f;
    public bool IsStunned => stunTimer > 0f;
    public bool ControlLocked => controlLocked;
    public bool IsExternallyControlled => externalControl;
    public bool IsGrabbing => isGrabbing && airborne;
    public float GrabTime => grabTime;
    public float CurrentSpeed => rb != null ? rb.linearVelocity.magnitude : 0f;
    public float CurrentSpinDegrees => Mathf.Abs(yawAccum);

    public int PendingPoints
    {
        get
        {
            if (!airborne) return 0;
            float raw = CalculateRawPoints(out _, out _, out _);
            return Mathf.RoundToInt(raw * MultiplierFor(comboTimer > 0f ? comboCount + 1 : 0));
        }
    }

    // ------------------------------------------------------------------ private state
    private Rigidbody rb;

    // input (read in Update, consumed in FixedUpdate)
    private float turnInput, accelInput, brakeInput;
    private bool jumpHeld, isGrabbing;
    private Vector2 mouseTrick;
    private float jumpBufferTimer;
    private float flipKeyInput;   // W/S, used for flips in the air
    private float immunityTimer;  // brief crash immunity after a wipeout
    private bool controlLocked;   // input ignored + hard brake (dialogue)
    private bool externalControl; // physics off, something else (chairlift) moves the player
    private bool backwardCamHeld;
    private bool isLookingBack;

    // ground
    private bool grounded;
    private bool airborne;
    private Vector3 groundNormal = Vector3.up;
    private float timeSinceGrounded;
    private float rampGrace;      // > 0 while on (or just touching) a JumpRamp
    private float jumpCooldown;
    private bool isJumpRising;
    private const float AirDebounce = 0.1f; // ignore tiny bumps when deciding "in the air"

    // steering visuals
    private float smoothTurn;
    private float leanAngle;

    // tricks
    private float spinVel, flipVel;
    private float yawAccum, flipAccum;
    private float airTime, grabTime;

    // score
    private int totalScore;
    private int comboCount;
    private float comboTimer;
    private float stunTimer;
    private string lastTrickText = "";
    private float lastTrickTextTimer;

    // ================================================================== lifecycle
    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
    }

    void Start()
    {
        if (visualModel != null) visualModel.localRotation = Quaternion.identity;

        if (playerAnimator == null && visualModel != null)
            playerAnimator = visualModel.GetComponentInChildren<Animator>();
        CacheAnimatorParameters();
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (PauseMenu.IsPaused) return;
        ReadInput();

        if (comboTimer > 0f)
        {
            comboTimer -= dt;
            if (comboTimer <= 0f) comboCount = 0;
        }
        if (lastTrickTextTimer > 0f) lastTrickTextTimer -= dt;

        if (backwardCamHeld != isLookingBack)
        {
            isLookingBack = backwardCamHeld;
            if (isLookingBack)
                CameraManager.TryPush("BackwardShot");
            else
                CameraManager.TryPop();
        }

        if (externalControl) return;

        UpdateAnimator();

        if (visualModel == null) return;

        if (airborne) UpdateAirTricks(dt);
        else UpdateGroundVisuals(dt);
    }

    void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime;

        if (externalControl) return; // chairlift etc. has taken over

        // The heading is steered only through MoveRotation. Any yaw spin that terrain/collider
        // contacts add would otherwise keep turning the board on its own, so cancel it every step.
        rb.angularVelocity = Vector3.zero;

        if (immunityTimer > 0f) immunityTimer -= dt;

        UpdateGroundState(dt);

        if (stunTimer > 0f)
        {
            HandleStun(dt);
            UpdateParticles();
            return;
        }

        HandleJump(dt);

        if (grounded) GroundMovement(dt);
        else AirMovement(dt);

        UpdateParticles();
    }

    // ================================================================== input
    private void ReadInput()
    {
        turnInput = accelInput = brakeInput = flipKeyInput = 0f;
        backwardCamHeld = false;
        jumpHeld = false;
        isGrabbing = false;
        mouseTrick = Vector2.zero;

        if (stunTimer > 0f || controlLocked) return;

        Keyboard kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) turnInput -= 1f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) turnInput += 1f;
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) { accelInput = 1f; flipKeyInput += 1f; }
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) flipKeyInput -= 1f;
            if (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed) brakeInput = 1f;

            jumpHeld = kb.spaceKey.isPressed;
            if (kb.spaceKey.wasPressedThisFrame) jumpBufferTimer = jumpBufferTime;

            backwardCamHeld = kb.tabKey.isPressed;

            if (kb.eKey.isPressed) isGrabbing = true;
        }

        Mouse mouse = Mouse.current;
        if (mouse != null)
        {
            if (mouse.leftButton.isPressed) mouseTrick = mouse.delta.ReadValue();
            if (mouse.rightButton.isPressed) isGrabbing = true;
        }
    }

    // ================================================================== ground detection
    private void UpdateGroundState(float dt)
    {
        bool wasGrounded = grounded;
        Vector3 p = groundCheck != null ? groundCheck.position : transform.position;

        grounded = Physics.CheckSphere(p, groundCheckRadius, groundLayer, QueryTriggerInteraction.Ignore);

        rampGrace -= dt;

        if (grounded)
        {
            groundNormal = Vector3.up;
            if (Physics.Raycast(p + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit,
                    groundRayLength, groundLayer, QueryTriggerInteraction.Ignore))
            {
                groundNormal = hit.normal;
                if (hit.collider.GetComponentInParent<JumpRamp>() != null || hit.collider.CompareTag("Ramp")) rampGrace = 0.2f;
            }
            timeSinceGrounded = 0f;

            // Touched down: the jump pose can end. (Not during the short window right after
            // a jump, when the ground check is still overlapping the snow.)
            if (jumpCooldown <= 0f) animInAir = false;
        }
        else
        {
            timeSinceGrounded += dt;
        }

        // Launched off a ramp (not by jumping) -> little extra pop
        if (wasGrounded && !grounded && jumpCooldown <= 0f)
        {
            Vector3 v = rb.linearVelocity;
            if (v.y > 0.5f)
            {
                v.y *= rampPopBoost;
                rb.linearVelocity = v;
                if (v.y > rampAnimMinUpSpeed && stunTimer <= 0f) TriggerJumpAnim();
            }
        }

        if (!airborne && !grounded && timeSinceGrounded > AirDebounce && stunTimer <= 0f) BeginAir();
        else if (airborne && grounded) Land();
    }

    // ================================================================== jumping
    private void HandleJump(float dt)
    {
        jumpBufferTimer -= dt;
        jumpCooldown -= dt;

        bool canJump = timeSinceGrounded <= coyoteTime && jumpCooldown <= 0f;
        if (jumpBufferTimer > 0f && canJump)
        {
            // Jump away from the slope surface, blended with straight up
            Vector3 dir = Vector3.Slerp(Vector3.up, groundNormal, 0.5f).normalized;
            Vector3 v = rb.linearVelocity;
            float into = Vector3.Dot(v, dir);
            if (into < 0f) v -= dir * into; // cancel velocity pushing into the ground
            rb.linearVelocity = v + dir * jumpSpeed;

            jumpBufferTimer = 0f;
            jumpCooldown = 0.2f;
            timeSinceGrounded = coyoteTime + 1f; // no double jumps
            isJumpRising = true;
            TriggerJumpAnim();
        }

        // Variable jump height: let go of Space early to cut the jump short
        if (isJumpRising)
        {
            Vector3 v = rb.linearVelocity;
            if (v.y <= 0f)
            {
                isJumpRising = false;
            }
            else if (!jumpHeld)
            {
                v.y *= jumpCutMultiplier;
                rb.linearVelocity = v;
                isJumpRising = false;
            }
        }
    }

    // ================================================================== ground movement
    private void GroundMovement(float dt)
    {
        Vector3 vel = rb.linearVelocity;
        float speed = vel.magnitude;

        // --- Steering (slower turn rate at high speed, eased in/out)
        smoothTurn = Mathf.MoveTowards(smoothTurn, turnInput, turnResponsiveness * dt);
        float speedFactor = Mathf.Lerp(1f, minTurnSpeedFactor, Mathf.Clamp01(speed / maxSpeed));
        float turn = smoothTurn * steeringSpeed * speedFactor * dt;
        Quaternion newRot = rb.rotation * Quaternion.Euler(0f, turn, 0f);
        rb.MoveRotation(newRot);

        // Heading along the slope surface (nose = local +X)
        Vector3 heading = Vector3.ProjectOnPlane(newRot * Vector3.right, groundNormal).normalized;

        // --- Push: a small shuffle that only helps at low speed (a board runs on gravity)
        if (accelInput > 0f && brakeInput <= 0f && speed < pushMaxSpeed)
        {
            float fade = 1f - Mathf.Clamp01(speed / pushMaxSpeed);
            vel += heading * pushAcceleration * Mathf.Max(0.25f, fade) * dt;
        }

        // --- Brake (hard stop while controls are locked, e.g. talking to an NPC)
        if (controlLocked)
        {
            vel *= Mathf.Max(0f, 1f - lockedBrakeStrength * dt);
            if (vel.magnitude < 0.6f) vel = Vector3.zero;
        }
        else if (brakeInput > 0f)
        {
            vel *= Mathf.Max(0f, 1f - brakeStrength * dt);
        }

        // --- Carving: kill sideways velocity, redirect part of it forward.
        // More steering input = more edge grip = tighter arc.
        float preCarveSpeed = vel.magnitude;
        float grip = Mathf.Lerp(baseGrip, carveGrip, Mathf.Abs(smoothTurn));
        Vector3 planar = Vector3.ProjectOnPlane(vel, groundNormal);
        Vector3 forwardVel = Vector3.Project(planar, heading);
        Vector3 lateral = planar - forwardVel;
        Vector3 removed = lateral * (1f - Mathf.Exp(-grip * dt));
        vel -= removed;
        if (Vector3.Dot(planar, heading) > 0f)
            vel += heading * (removed.magnitude * carveEnergyRetention);

        // Carving only redirects speed, it must never create it (it was adding speed on flat ground)
        if (vel.magnitude > preCarveSpeed) vel = vel.normalized * preCarveSpeed;

        // --- Friction & speed cap
        if (!IsOnRamp) vel *= Mathf.Max(0f, 1f - snowFriction * dt);

        // Constant snow friction along the surface: gravity beats it on a real slope,
        // but on flat ground it brings you to a stop.
        Vector3 slidePlanar = Vector3.ProjectOnPlane(vel, groundNormal);
        Vector3 slideNormal = vel - slidePlanar;
        vel = Vector3.MoveTowards(slidePlanar, Vector3.zero, (IsOnRamp ? 0f : slideFriction) * dt) + slideNormal;

        // Extra friction applied only when moving uphill along the slope surface.
        Vector3 slopeGravity = Vector3.ProjectOnPlane(Physics.gravity, groundNormal);
        if (!IsOnRamp && slopeGravity.sqrMagnitude > 0.0001f)
        {
            Vector3 downhillDir = slopeGravity.normalized;
            Vector3 uphillDir = -downhillDir;
            float uphillSpeed = Vector3.Dot(vel, uphillDir);
            if (uphillSpeed > 0f)
            {
                Vector3 uphillComponent = uphillDir * uphillSpeed;
                // Let momentum carry the board across ripples. Full drag only on steep climbs.
                float grade = Mathf.InverseLerp(.12f,.42f,slopeGravity.magnitude / Physics.gravity.magnitude);
                float newUphillSpeed = Mathf.Max(0f, uphillSpeed - grade * (uphillSpeed * uphillDrag + uphillSlideFriction) * dt);
                vel += uphillDir * (newUphillSpeed - uphillSpeed);
            }
        }

        if (vel.magnitude > maxSpeed)
            vel = Vector3.MoveTowards(vel, vel.normalized * maxSpeed, overspeedDrag * dt);

        rb.linearVelocity = vel;

        // --- Edge hold: on a cross-slope gravity pulls the board sideways; cancel that part
        if (crossSlopeHold > 0f)
        {
            Vector3 side = Vector3.Cross(groundNormal, heading).normalized;
            Vector3 gravityAlongSlope = Vector3.ProjectOnPlane(Physics.gravity, groundNormal);
            rb.AddForce(-Vector3.Project(gravityAlongSlope, side) * crossSlopeHold, ForceMode.Acceleration);
        }

        // Amplify gravity along the nose on downhill snow, leaving ramp launches ballistic.
        if (!controlLocked && !IsOnRamp && brakeInput == 0 && speed < maxSpeed)
        {
            float descent = Mathf.Clamp(Vector3.Dot(slopeGravity, heading),0,1.6f);
            rb.AddForce(heading * (1.45f * descent), ForceMode.Acceleration);
        }

        // Let the board leave the lip freely.
        if (!IsOnRamp && jumpCooldown <= 0f)
            rb.AddForce(-groundNormal * groundStickForce, ForceMode.Acceleration);
    }

    private void AirMovement(float dt)
    {
        smoothTurn = Mathf.MoveTowards(smoothTurn, 0f, turnResponsiveness * dt);

        // Preserve horizontal launch momentum. The Rigidbody already supplies 1g.
        float gravityScale = rb.linearVelocity.y < 0f ? fallGravityMultiplier : riseGravityMultiplier;
        rb.AddForce(Physics.gravity * (gravityScale - 1f), ForceMode.Acceleration);
    }

    // ================================================================== air tricks (visual + scoring)
    private void BeginAir()
    {
        airborne = true;
        ResetAirState();
    }

    private void ResetAirState()
    {
        spinVel = flipVel = 0f;
        yawAccum = flipAccum = 0f;
        airTime = grabTime = 0f;
    }

    private void UpdateAirTricks(float dt)
    {
        airTime += dt;

        if (isGrabbing) grabTime += dt;

        // Spins and flips require holding a grab first.
        float spinIn = isGrabbing
            ? Mathf.Clamp(turnInput + mouseTrick.x * mouseTrickSensitivity, -1f, 1f)
            : 0f;
        float flipIn = isGrabbing
            ? Mathf.Clamp(flipKeyInput + mouseTrick.y * mouseTrickSensitivity, -1f, 1f)
            : 0f;

        // Share the available torque across both axes. Reversing a committed
        // rotation takes longer than initiating one, especially on descent.
        Vector2 input = Vector2.ClampMagnitude(new Vector2(spinIn,flipIn),1f);
        float torque = Mathf.Lerp(1f,.62f,Mathf.InverseLerp(1f,-5f,rb.linearVelocity.y));
        float RotateAxis(float speed,float axis,float limit,float acceleration)
        {
            if(Mathf.Abs(axis)<.01f)
                return Mathf.MoveTowards(speed,0,trickDeceleration * (isGrabbing ? .48f : 1f) * dt);
            float rate = speed*axis < 0 ? acceleration*.64f : acceleration;
            return Mathf.MoveTowards(speed,axis*limit,rate*torque*dt);
        }
        spinVel = RotateAxis(spinVel,input.x,maxSpinSpeed,spinAcceleration);
        flipVel = RotateAxis(flipVel,input.y,maxFlipSpeed,flipAcceleration);

        float dYaw = spinVel * dt;
        float dFlip = flipVel * dt;

        visualModel.Rotate(Vector3.up, dYaw, Space.World);
        // Nose is local X, so the board's side axis is local Z. Positive Z rotation = nose up,
        // so W (flipIn > 0) uses a negative angle = front flip.
        visualModel.Rotate(Vector3.forward, -dFlip, Space.Self);

        yawAccum += dYaw;
        flipAccum += dFlip;
    }

    private void UpdateGroundVisuals(float dt)
    {
        // Fallback flop for projects without a Wipeout animation; the real animation replaces it.
        bool rollFallback = stunTimer > 0f && !hasWipeoutParam;
        float leanTarget = rollFallback ? 80f : -smoothTurn * maxLeanAngle;
        leanAngle = Mathf.Lerp(leanAngle, leanTarget, Mathf.Clamp01(leanSpeed * dt));

        Quaternion align = Quaternion.FromToRotation(transform.up, groundNormal);
        Quaternion target = align * transform.rotation * Quaternion.AngleAxis(leanAngle, Vector3.right);
        visualModel.rotation = Quaternion.Slerp(visualModel.rotation, target, Mathf.Clamp01(slopeAlignSpeed * dt));
    }

    // ================================================================== landing / scoring
    private void Land()
    {
        OnTouchdown?.Invoke(airTime);
        airborne = false;

        float tilt = visualModel != null ? Vector3.Angle(visualModel.up, groundNormal) : 0f;
        float yawDev = Mathf.Abs(Mathf.Repeat(yawAccum + 90f, 180f) - 90f); // distance to nearest 180 multiple

        if (snowSprayParticles != null) snowSprayParticles.Emit(landingBurstCount);

        // Physics can run before Update refreshes the cached grab input.
        bool held = Keyboard.current?.eKey.isPressed == true || Mouse.current?.rightButton.isPressed == true;
        if (held || tilt > landingTolerance || yawDev > landingTolerance)
        {
            Wipeout(wipeoutSpeedKeep, Vector3.zero);
            ResetAirState();
            return;
        }

        // Clean landing: drop whole 180s of spin so the visual doesn't spin back around
        if (visualModel != null)
        {
            float snapYaw = Mathf.Round(yawAccum / 180f) * 180f;
            visualModel.rotation = Quaternion.AngleAxis(-snapYaw, Vector3.up) * visualModel.rotation;
        }

        float raw = CalculateRawPoints(out int halfSpins, out int flips, out float grabSeconds);
        if (raw > 0f)
        {
            bool chained = comboTimer > 0f;
            comboCount = chained ? comboCount + 1 : 0;
            comboTimer = comboWindow;

            bool perfect = tilt <= perfectTolerance && yawDev <= perfectTolerance;
            float mult = MultiplierFor(comboCount);
            int points = Mathf.RoundToInt(raw * mult * (perfect ? perfectBonus : 1f));

            totalScore += points;

            TrickResult result = new TrickResult
            {
                spinDegrees = halfSpins * 180f,
                flips = flips,
                airTime = airTime,
                grabTime = grabSeconds,
                comboCount = comboCount,
                multiplier = mult,
                perfectLanding = perfect,
                points = points
            };

            lastTrickText = $"{(halfSpins > 0 ? halfSpins * 180 + " spin " : "")}" +
                            $"{(flips > 0 ? flips + " flip " : "")}" +
                            $"{(grabSeconds > 0f ? "grab " : "")}" +
                            $"+{points}{(perfect ? " PERFECT" : "")} x{mult:0.0}";
            lastTrickTextTimer = 3f;

            OnTrickLanded?.Invoke(result);
            OnScoreChanged?.Invoke(totalScore);
        }

        ResetAirState();
    }

    private float CalculateRawPoints(out int halfSpins, out int flips, out float grabSeconds)
    {
        halfSpins = Mathf.RoundToInt(Mathf.Abs(yawAccum) / 180f);
        flips = Mathf.RoundToInt(Mathf.Abs(flipAccum) / 360f);
        grabSeconds = grabTime >= minGrabTime ? grabTime : 0f;

        float raw = Triangle(halfSpins) * pointsPerHalfSpin
                  + Triangle(flips) * pointsPerFlip
                  + grabSeconds * grabPointsPerSecond;

        // Hang-time bonus only counts if you actually did something up there
        if (raw > 0f && airTime >= minTrickAirTime)
            raw += airTime * airTimePointsPerSecond;

        return raw;
    }

    private static int Triangle(int n) => n * (n + 1) / 2;

    private float MultiplierFor(int combo) => Mathf.Min(1f + combo * comboStep, maxMultiplier);

    // ================================================================== animation
    // Animator parameters (names must match exactly in your Animator Controller):
    //   Jump     (Trigger) - fired on a jump or when launching off a ramp
    //   Grabbing (Bool)    - true while grabbing in the air
    //   Braking  (Bool)    - true while holding brake on the ground and moving
    //   InAir    (Bool)    - true from a jump/ramp launch until you touch the ground again
    //   Wipeout  (Bool)    - true for the whole wipeout stun (see wipeoutDuration)
    private static readonly int AnimJump = Animator.StringToHash("Jump");
    private static readonly int AnimGrabbing = Animator.StringToHash("Grabbing");
    private static readonly int AnimBraking = Animator.StringToHash("Braking");
    private static readonly int AnimInAir = Animator.StringToHash("InAir");
    private static readonly int AnimWipeout = Animator.StringToHash("Wipeout");

    private bool hasJumpParam, hasGrabParam, hasBrakeParam, hasInAirParam, hasWipeoutParam;
    private bool animInAir; // true from a jump/ramp launch until the board touches down
    private bool brakeAnimLatched; // brake pose stays on from the moment it starts until Shift is released

    // Only drive parameters that actually exist, so a missing one doesn't spam warnings.
    private void CacheAnimatorParameters()
    {
        hasJumpParam = hasGrabParam = hasBrakeParam = hasInAirParam = hasWipeoutParam = false;
        if (playerAnimator == null || playerAnimator.runtimeAnimatorController == null) return;

        foreach (AnimatorControllerParameter p in playerAnimator.parameters)
        {
            if (p.nameHash == AnimJump && p.type == AnimatorControllerParameterType.Trigger) hasJumpParam = true;
            else if (p.nameHash == AnimGrabbing && p.type == AnimatorControllerParameterType.Bool) hasGrabParam = true;
            else if (p.nameHash == AnimBraking && p.type == AnimatorControllerParameterType.Bool) hasBrakeParam = true;
            else if (p.nameHash == AnimInAir && p.type == AnimatorControllerParameterType.Bool) hasInAirParam = true;
            else if (p.nameHash == AnimWipeout && p.type == AnimatorControllerParameterType.Bool) hasWipeoutParam = true;
        }
    }

    private void UpdateAnimator()
    {
        if (playerAnimator == null) return;

        // Brake pose: starts when you brake while moving, then STAYS until Shift is released
        // (even once you've stopped). Uses !airborne (debounced) so small bumps don't drop it.
        bool canBrake = IsBraking;
        if (!canBrake) brakeAnimLatched = false;
        else if (!brakeAnimLatched && rb.linearVelocity.magnitude > brakeAnimMinSpeed) brakeAnimLatched = true;
        bool braking = brakeAnimLatched;

        if (hasBrakeParam) playerAnimator.SetBool(AnimBraking, braking);
        if (hasGrabParam) playerAnimator.SetBool(AnimGrabbing, IsGrabbing);
        if (hasInAirParam) playerAnimator.SetBool(AnimInAir, animInAir);
        if (hasWipeoutParam) playerAnimator.SetBool(AnimWipeout, stunTimer > 0f);
    }

    private void TriggerJumpAnim()
    {
        animInAir = true; // stays true until we touch the ground again (see UpdateGroundState)
        if (hasJumpParam) playerAnimator.SetTrigger(AnimJump);
    }

    private void ClearAnimator()
    {
        animInAir = false;
        brakeAnimLatched = false;
        if (playerAnimator == null) return;

        if (hasBrakeParam) playerAnimator.SetBool(AnimBraking, false);
        if (hasGrabParam) playerAnimator.SetBool(AnimGrabbing, false);
        if (hasInAirParam) playerAnimator.SetBool(AnimInAir, false);
        if (hasWipeoutParam) playerAnimator.SetBool(AnimWipeout, false);
        if (hasJumpParam) playerAnimator.ResetTrigger(AnimJump);
    }

    // ================================================================== wipeout
    private void Wipeout(float speedKeep, Vector3 knockback)
    {
        stunTimer = wipeoutDuration;
        ClearAnimator(); // drop any jump/grab pose; the Wipeout bool is set next Update
        immunityTimer = wipeoutDuration + crashImmunityTime;
        comboCount = 0;
        comboTimer = 0f;
        rb.linearVelocity = rb.linearVelocity * speedKeep + knockback;
        lastTrickText = "WIPEOUT!";
        lastTrickTextTimer = 2f;
        OnWipeout?.Invoke();
    }

    /// <summary>
    /// Called by Obstacle (trees, NPCs, etc). Returns true if the wipeout was applied,
    /// false if the player is already stunned or still immune from a recent wipeout.
    /// Crashing mid-trick throws away the pending trick points.
    /// </summary>
    public bool Crash(float speedKeep, Vector3 knockback)
    {
        if (externalControl || stunTimer > 0f || immunityTimer > 0f) return false;

        if (airborne)
        {
            airborne = false;
            ResetAirState();
        }

        if (snowSprayParticles != null) snowSprayParticles.Emit(landingBurstCount);
        Wipeout(Mathf.Clamp01(speedKeep), knockback);
        return true;
    }

    private void HandleStun(float dt)
    {
        stunTimer -= dt;
        smoothTurn = 0f;

        // Slide to a stop along the slope
        Vector3 v = rb.linearVelocity;
        Vector3 planar = Vector3.ProjectOnPlane(v, groundNormal);
        rb.linearVelocity = v - planar * (1f - Mathf.Exp(-3f * dt));

        if (grounded && jumpCooldown <= 0f)
            rb.AddForce(-groundNormal * groundStickForce, ForceMode.Acceleration);
    }

    // ================================================================== misc
    private void UpdateParticles()
    {
        if (snowSprayParticles == null) return;

        var emission = snowSprayParticles.emission;
        float speed = rb.linearVelocity.magnitude;

        if (grounded && speed > 1.5f)
        {
            var shape = snowSprayParticles.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            // The spray emitter is pitched upward so local Y runs across the board.
            shape.scale = IsBraking ? new Vector3(.22f,1.65f,.1f) : new Vector3(1.45f,.25f,.1f);
            // More spray the faster you go and the harder you carve
            emission.rateOverTime = Mathf.Lerp(10f, 50f, Mathf.Clamp01(speed / maxSpeed))
                                    + Mathf.Abs(smoothTurn) * 30f + (IsBraking ? 105f : 0f);
        }
        else
        {
            emission.rateOverTime = 0f;
        }
    }

    /// <summary>Call after teleporting/respawning the player.</summary>
    public void ResetState()
    {
        airborne = false;
        stunTimer = 0f;
        smoothTurn = 0f;
        leanAngle = 0f;
        jumpBufferTimer = 0f;
        jumpCooldown = 0f;
        isJumpRising = false;
        comboCount = 0;
        comboTimer = 0f;
        ResetAirState();
        ClearAnimator();
        if (visualModel != null) visualModel.localRotation = Quaternion.identity;
    }

    /// <summary>
    /// Locks input and brakes the player to a stop. Used while talking to NPCs.
    /// </summary>
    public void SetControlLocked(bool locked)
    {
        controlLocked = locked;
        if (locked)
        {
            jumpBufferTimer = 0f;
            turnInput = accelInput = brakeInput = flipKeyInput = 0f;
        }
    }

    /// <summary>
    /// Turns physics off so something else (the chairlift) can move the player directly.
    /// </summary>
    public void BeginExternalControl()
    {
        externalControl = true;
        controlLocked = true;
        airborne = false;
        stunTimer = 0f;
        jumpBufferTimer = 0f;
        smoothTurn = 0f;
        ResetAirState();

        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        ClearAnimator();
        rb.interpolation = RigidbodyInterpolation.None; // we move the transform directly
        rb.isKinematic = true;

        if (snowSprayParticles != null)
        {
            var emission = snowSprayParticles.emission;
            emission.rateOverTime = 0f;
        }
    }

    /// <summary>
    /// Hands the player back to physics at the given pose and unlocks controls.
    /// </summary>
    public void EndExternalControl(Vector3 position, Quaternion rotation)
    {
        transform.SetPositionAndRotation(position, rotation);
        rb.isKinematic = false;
        rb.position = position;
        rb.rotation = rotation;
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        rb.interpolation = RigidbodyInterpolation.Interpolate;

        externalControl = false;
        controlLocked = false;
        ResetState();
        Physics.SyncTransforms();
    }

    public void ResetScore()
    {
        totalScore = 0;
        OnScoreChanged?.Invoke(totalScore);
    }

    // Quick placeholder HUD until you build real UI
    void OnGUI()
    {
        if (PauseMenu.IsPaused || controlLocked) return;
        DrawGrabIndicator();

        if (!showDebugHUD) return;

        GUIStyle style = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold };
        style.normal.textColor = Color.white;

        GUI.Label(new Rect(20, 20, 600, 32), $"Score: {totalScore}", style);
        GUI.Label(new Rect(20, 50, 600, 32), $"Speed: {CurrentSpeed:0.0}", style);

        if (ComboCount > 0)
            GUI.Label(new Rect(20, 80, 600, 32), $"Combo x{MultiplierFor(ComboCount):0.0}", style);

        if (airborne && (Mathf.Abs(yawAccum) > 45f || Mathf.Abs(flipAccum) > 90f || isGrabbing))
            GUI.Label(new Rect(20, 110, 600, 32),
                $"Spin {Mathf.Abs(yawAccum):0}�  Flip {Mathf.Abs(flipAccum):0}�  (+{PendingPoints})", style);

        if (lastTrickTextTimer > 0f)
            GUI.Label(new Rect(20, 140, 800, 32), lastTrickText, style);
    }

    // Top-center "GRAB" badge. The bar fills until the grab is held long enough to score
    // (minGrabTime), then turns gold.
    private void DrawGrabIndicator()
    {
        if (!showGrabIndicator || !IsGrabbing) return;

        DemoHud.Grab(Mathf.Clamp01(grabTime / Mathf.Max(minGrabTime, .01f)));
    }
}
