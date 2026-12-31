using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Mouse-look camera for the snowboard rider. This object IS the camera head: its position and rotation are
/// where the camera should be (the Cinemachine camera follows/copies it).
///
///   KEEP RIDER CENTERED (0..1)
///     1 = the rider stays dead-centre on screen at all times, even while you look around with
///         the mouse (the camera slides round to keep them there).
///     0 = a pure "turn your head" camera: the camera stays put behind the rider and only
///         rotates, so the rider can drift off-centre when you look away.
///     Anything in between blends the two.
///
///   STEERING (A / D) rotates the camera too: the camera swings round behind the way the board
///   points (Heading Follow Speed) and leans a little into the turn (Steer Yaw), so the keys
///   visibly turn the view. Lower the follow speed / Steer Yaw if it's too much.
///
///   MOUSE look comes back to centre BY ITSELF a moment after you stop moving the mouse
///   (Return Delay), so there's nothing to press. (Optional key: Recenter Key, default none.)
///
/// SETUP
///   1. Add this script to an empty object ("CameraHead") in the slope scene.
///   2. On the gameplay CinemachineCamera:
///        Position Control -> Hard Lock To Target   (or Follow with Offset 0 and Damping 0)
///        Rotation Control -> Rotate With Follow Target
///      No Third Person Follow, no Rotation Composer. Assign the rider target via SetTarget(...)
///      or let HeadLookRig locate a SnowboardController automatically.
/// </summary>
public class HeadLookRig : MonoBehaviour
{
    public static HeadLookRig Instance { get; private set; }

    public enum LookMode
    {
        Always,           // mouse always looks; the cursor is hidden + locked while active
        HoldLeftMouse,    // only while the left button is held (cursor stays free)
        HoldMiddleMouse
    }

    [Header("Camera mount (relative to the rider)")]
    public float distanceBehind = 6f;
    public float height = 2.5f;
    [Tooltip("Point on the rider the camera aims at (the screen centre).")]
    public float aimHeight = 1.2f;

    [Header("Framing")]
    [Range(0f, 1f)]
    [Tooltip("1 = rider always dead-centre, even while looking around with the mouse. 0 = pure head turn (the camera only rotates in place, the rider can leave the centre).")]
    public float keepRiderCentered = 1f;
    [Tooltip("Small smoothing on the camera position (0 = exact).")]
    public float followSmoothTime = 0.08f;
    [Tooltip("Teleports (spawn, chairlift) farther than this snap instead of gliding.")]
    public float snapDistance = 10f;

    [Header("Steering rotates the camera")]
    [Tooltip("How quickly the camera swings round behind the way the board points. Higher = the view turns more with every carve.")]
    public float headingFollowSpeed = 2.5f;
    [Tooltip("Extra degrees the camera leans into a turn while A/D is held. 0 = off.")]
    public float steerYaw = 10f;
    public float steerSmoothing = 4f;

    [Header("Mouse look")]
    public LookMode lookMode = LookMode.Always;
    [Min(0f)]
    public float lookSensitivity = 1f;
    public float degreesPerPixel = 0.12f;
    public bool invertY = false;
    public float yawLimit = 130f;
    [Tooltip("Up/down limits relative to the neutral view (positive = looking down).")]
    public Vector2 pitchLimits = new Vector2(-30f, 40f);
    public float lookSmoothing = 20f;
    public float stickPixelsPerSecond = 900f;

    [Header("Auto return to centre")]
    [Tooltip("Seconds after you stop moving the mouse before the view eases back to centre. 0 = stays where you left it.")]
    public float returnDelay = 1.0f;
    [Tooltip("How fast it eases back (higher = faster).")]
    public float returnSharpness = 3f;
    [Tooltip("Optional manual re-centre key. None = off.")]
    public Key recenterKey = Key.None;

    /// <summary>The transform the Cinemachine cameras follow (this object).</summary>
    public Transform Head => transform;

    private Transform target;
    private float mountYaw;
    private float lookYaw, lookPitch, smoothLookYaw, smoothLookPitch;
    private float steerOffset;
    private Vector3 followVelocity;
    private float idleTimer;
    private bool cursorLocked;
    private int ignoreLookFrames;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void OnDisable()
    {
        SetCursorLockState(false);
    }

    /// <summary>Assigns the rider transform the camera rig tracks.</summary>
    public void SetTarget(Transform t)
    {
        if (t == target) return;
        target = t;
        if (t == null) return;

        mountYaw = HeadingYaw(t);
        lookYaw = lookPitch = smoothLookYaw = smoothLookPitch = steerOffset = 0f;
        followVelocity = Vector3.zero;
        idleTimer = 0f;
        ignoreLookFrames = 2;
        Place(true);
    }

    // ================================================================== input
    public bool InputBlocked { get; set; }

    void Update()
    {
        if (PauseMenu.IsPaused) return;
        bool canLook = Application.isFocused && !InputBlocked;
        UpdateCursor(canLook);

        if (target == null || !target.gameObject.activeInHierarchy)
        {
            SnowboardController rider = FindAnyObjectByType<SnowboardController>();
            if (rider != null) SetTarget(rider.transform);
        }
        if (target == null) return;

        float dt = Time.deltaTime;

        if (canLook)
        {
            Vector2 look = ReadLook();
            if (ignoreLookFrames > 0) { ignoreLookFrames--; look = Vector2.zero; }

            float sens = degreesPerPixel * lookSensitivity * PauseMenu.MouseScale;
            lookYaw = Mathf.Clamp(lookYaw + look.x * sens, -yawLimit, yawLimit);
            lookPitch = Mathf.Clamp(lookPitch + (invertY ? look.y : -look.y) * sens, pitchLimits.x, pitchLimits.y);

            if (recenterKey != Key.None && Keyboard.current != null && Keyboard.current[recenterKey].wasPressedThisFrame)
                lookYaw = lookPitch = 0f;

            // the view eases back to centre on its own once the mouse has been still for a moment
            if (look.sqrMagnitude > 0.01f) idleTimer = 0f; else idleTimer += dt;
            if (returnDelay > 0f && idleTimer > returnDelay)
            {
                float back = 1f - Mathf.Exp(-returnSharpness * dt);
                lookYaw = Mathf.Lerp(lookYaw, 0f, back);
                lookPitch = Mathf.Lerp(lookPitch, 0f, back);
            }
        }

        // A/D: lean the camera into the turn
        float steer = canLook ? ReadSteer() : 0f;
        steerOffset = Mathf.Lerp(steerOffset, steer * steerYaw, 1f - Mathf.Exp(-steerSmoothing * dt));

        // the mount swings round behind the way the board points
        if (headingFollowSpeed > 0f)
            mountYaw = Mathf.LerpAngle(mountYaw, HeadingYaw(target), 1f - Mathf.Exp(-headingFollowSpeed * dt));

        float k = lookSmoothing <= 0f ? 1f : 1f - Mathf.Exp(-lookSmoothing * Time.unscaledDeltaTime);
        smoothLookYaw = Mathf.Lerp(smoothLookYaw, lookYaw, k);
        smoothLookPitch = Mathf.Lerp(smoothLookPitch, lookPitch, k);
    }

    private Vector2 ReadLook()
    {
        Vector2 d = Vector2.zero;

        Mouse m = Mouse.current;
        if (m != null)
        {
            bool allowed = lookMode == LookMode.Always
                        || (lookMode == LookMode.HoldLeftMouse && m.leftButton.isPressed)
                        || (lookMode == LookMode.HoldMiddleMouse && m.middleButton.isPressed);
            if (allowed) d += m.delta.ReadValue();
        }

        Gamepad g = Gamepad.current;
        if (g != null) d += g.rightStick.ReadValue() * stickPixelsPerSecond * Time.unscaledDeltaTime;

        return d;
    }

    private static float ReadSteer()
    {
        float s = 0f;
        Keyboard k = Keyboard.current;
        if (k != null)
        {
            if (k.dKey.isPressed || k.rightArrowKey.isPressed) s += 1f;
            if (k.aKey.isPressed || k.leftArrowKey.isPressed) s -= 1f;
        }
        if (Gamepad.current != null) s += Gamepad.current.leftStick.ReadValue().x;
        return Mathf.Clamp(s, -1f, 1f);
    }

    private void UpdateCursor(bool canLook)
    {
        bool want = lookMode == LookMode.Always && isActiveAndEnabled && canLook;
        if (want == cursorLocked) return;

        SetCursorLockState(want);
        if (want) ignoreLookFrames = 2;   // locking makes the first mouse delta jump
    }

    private void SetCursorLockState(bool locked)
    {
        if (locked == cursorLocked) return;
        cursorLocked = locked;

        if (!Application.isPlaying) return;
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }

    // ================================================================== output
    void LateUpdate()
    {
        if (!PauseMenu.IsPaused && target != null) Place(false);
    }

    private void Place(bool snap)
    {
        Vector3 aim = target.position + Vector3.up * aimHeight;
        float rise = height - aimHeight;
        float radius = Mathf.Sqrt(distanceBehind * distanceBehind + rise * rise);
        float neutralPitch = Mathf.Atan2(rise, distanceBehind) * Mathf.Rad2Deg;
        float yaw = mountYaw + steerOffset;

        // pose A, pure head turn: fixed mount behind the rider, rotating in place
        Quaternion mount = Quaternion.Euler(0f, yaw, 0f);
        Vector3 headPos = target.position + mount * new Vector3(0f, height, -distanceBehind);
        Quaternion headRot = mount * Quaternion.Euler(neutralPitch + smoothLookPitch, smoothLookYaw, 0f);

        // pose B, rider locked in the centre: the camera slides round the rider as you look around
        Quaternion orbitRot = Quaternion.Euler(neutralPitch + smoothLookPitch, yaw + smoothLookYaw, 0f);
        Vector3 orbitPos = aim - orbitRot * Vector3.forward * radius;

        float c = keepRiderCentered;
        Vector3 goal = Vector3.Lerp(headPos, orbitPos, c);

        if (snap || followSmoothTime <= 0f || (goal - transform.position).sqrMagnitude > snapDistance * snapDistance)
        {
            transform.position = goal;
            followVelocity = Vector3.zero;
        }
        else
        {
            transform.position = Vector3.SmoothDamp(transform.position, goal, ref followVelocity, followSmoothTime);
        }

        // looking straight at the rider from wherever the camera is = rider exactly in the centre
        Vector3 toAim = aim - transform.position;
        Quaternion lookAtRider = toAim.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(toAim, Vector3.up) : headRot;
        transform.rotation = Quaternion.Slerp(headRot, lookAtRider, c);
    }

    // Snowboard nose is local +X.
    private static float HeadingYaw(Transform t)
    {
        Vector3 h = t.right;
        h.y = 0f;
        return h.sqrMagnitude < 0.0001f ? 0f : Mathf.Atan2(h.x, h.z) * Mathf.Rad2Deg;
    }
}
