using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// An NPC snowboarder that rides downhill, carves in S-curves, stays inside the area baked by
/// NPCRideField, jumps off hills, sometimes tries a spin, and crashes when it hits a tree/rock
/// (anything with an Obstacle script) or the player. When the player and an NPC bump, BOTH wipe out.
/// At the bottom of the slope (or when stuck) it teleports to a random open spot near the top.
///
/// SETUP
///   1. Put one NPCRideField in the scene.
///   2. NPC prefab: root with this script + a Rigidbody (this script makes it Kinematic) + a non-trigger
///      Collider (capsule works well). Put the model under it and assign it as Visual Model.
///   3. Keep the NPC OFF the Ground layer, otherwise the player's ground check will treat it as snow.
///   4. Do NOT also add an Obstacle script to the NPC - this script already crashes the player itself.
///
/// MODEL FACING: this script moves along the root's +Z. If your model's nose points along +X
/// (like the player rig), set Model Yaw Offset to -90.
///
/// Optional Animator parameters (only used if they exist): Wipeout (bool), InAir (bool), Grabbing (bool).
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class NPCSnowboarder : MonoBehaviour
{
    public static readonly List<NPCSnowboarder> All = new List<NPCSnowboarder>();

    private enum State { Waiting, Riding, Airborne, Crashed }

    // ------------------------------------------------------------------ inspector
    [Header("References")]
    public Transform visualModel;
    public Animator animator;
    [Tooltip("Rotates the model so its nose points along the root's +Z. Use -90 if the nose is local +X.")]
    public float modelYawOffset = 0f;
    [Tooltip("Lifts the root above the snow surface (use if the pivot is not at the bottom of the board).")]
    public float groundOffset = 0f;

    [Header("Spawning")]
    [Tooltip("On: start at a random open spot near the top. Off: start where placed (moved to the nearest rideable spot if needed).")]
    public bool spawnAtRandomPoint = true;
    [Range(0.05f, 1f)] public float respawnTopFraction = 0.35f;
    [Tooltip("Below this height (0 = bottom of the slope, 1 = top) the NPC finishes its run and respawns.")]
    [Range(0f, 0.3f)] public float respawnBelow01 = 0.04f;
    public float endLingerTime = 2f;
    [Tooltip("Respawn if the NPC makes no progress for this long (stuck in a dead end).")]
    public float stuckTime = 4f;

    [Header("Speed")]
    [Tooltip("Each NPC picks its own top speed from this range.")]
    public Vector2 maxSpeedRange = new Vector2(14f, 26f);
    [Tooltip("The NPC shuffles along to keep at least this speed on flat ground.")]
    public float cruiseSpeed = 4f;
    public float pushAcceleration = 3f;
    public float slideFriction = 0.18f;
    public float snowDrag = 0.015f;
    public float overspeedDrag = 10f;
    [Tooltip("Speed lost while carving hard (fraction per second at full turn).")]
    public float carveDrag = 0.15f;
    public float brakeStrength = 3f;

    [Header("Steering")]
    public float turnRate = 90f;
    [Range(0.1f, 1f)] public float minTurnSpeedFactor = 0.45f;
    [Tooltip("How far ahead (m) it looks at standstill, plus lookAheadPerSpeed per m/s.")]
    public float lookAheadMin = 6f;
    public float lookAheadPerSpeed = 0.7f;
    [Range(3, 21)] public int candidateCount = 11;
    [Range(20f, 120f)] public float fanAngle = 80f;
    [Tooltip("Directions that pass closer than this to a blocked cell are rejected.")]
    public float hardClearance = 1.2f;
    public float clearanceCap = 8f;
    public float clearanceWeight = 0.15f;
    public float globalDownhillWeight = 3f;
    public float localDownhillWeight = 1.5f;
    [Header("Carving style")]
    public float carveFrequency = 0.7f;
    [Range(0f, 1f)] public float carveAmplitude = 0.5f;
    public float carveWeight = 0.8f;
    public float straightWeight = 0.3f;
    public float avoidRadius = 6f;
    public float avoidWeight = 3f;
    public float maxLeanAngle = 25f;

    [Header("Jumps & Tricks")]
    public float airborneGap = 0.25f;
    public float fallGravityMultiplier = 1.4f;
    [Range(0f, 1f)] public float trickChance = 0.6f;
    public float trickSpinRate = 540f;
    public int maxHalfSpins = 4;
    [Range(0f, 1f)] public float landingFailChance = 0.04f;

    [Header("Crashing")]
    public float bodyRadius = 0.6f;
    public float bodyCenterHeight = 0.9f;
    public float crashDuration = 1.5f;
    public float crashImmunity = 1f;
    public float crashFriction = 3f;
    [Tooltip("Random wipeouts per minute while riding fast.")]
    public float randomFallsPerMinute = 0.3f;

    [Header("Hitting the player")]
    [Tooltip("Impacts slower than this just bump (no crash).")]
    public float minImpactSpeed = 3f;
    [Range(0f, 1f)] public float playerSpeedKeep = 0.1f;
    public float playerKnockback = 3f;
    [Range(0f, 1f)] public float npcSpeedKeep = 0.1f;
    public float npcKnockback = 4f;

    [Header("Events")]
    public UnityEvent onCrash;
    public UnityEvent onCrashWithPlayer;

    // ------------------------------------------------------------------ public read-only state
    public float Speed => speed;
    public bool IsCrashed => state == State.Crashed;
    public bool IsAirborne => state == State.Airborne;

    // ------------------------------------------------------------------ private state
    private Rigidbody rb;
    private NPCRideField field;
    private State state = State.Waiting;

    private Vector3 pos, heading = Vector3.forward, groundNormal = Vector3.up, velocity;
    private float speed, myMaxSpeed, carvePhase;
    private float turnAmount, lean, immunity, stuckTimer, endTimer, noGroundTimer;

    // air / tricks
    private float airTime, trickProgress, trickTarget;
    private bool grabbing;
    private bool pendingCrash;
    private float pendingSpeedKeep;
    private Vector3 pendingKnock;

    // crash
    private float crashTimer;
    private Vector3 slideVel;

    private bool snapVisual;
    private readonly Collider[] hitBuffer = new Collider[16];
    private readonly HashSet<int> animParams = new HashSet<int>();

    private static readonly int AnimWipeout = Animator.StringToHash("Wipeout");
    private static readonly int AnimInAir = Animator.StringToHash("InAir");
    private static readonly int AnimGrabbing = Animator.StringToHash("Grabbing");

    // ================================================================== lifecycle
    private void Awake()
    {
        rb = GetComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.useGravity = false;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

        myMaxSpeed = Random.Range(maxSpeedRange.x, maxSpeedRange.y);
        carvePhase = Random.value * 100f;

        if (animator == null && visualModel != null)
            animator = visualModel.GetComponentInChildren<Animator>();
        if (animator != null && animator.runtimeAnimatorController != null)
            foreach (AnimatorControllerParameter p in animator.parameters)
                animParams.Add(p.nameHash);
    }

    private void OnEnable() { All.Add(this); }
    private void OnDisable() { All.Remove(this); }

    private IEnumerator Start()
    {
        while (NPCRideField.Instance == null || !NPCRideField.Instance.IsReady)
            yield return null;

        field = NPCRideField.Instance;
        pos = transform.position;

        if (spawnAtRandomPoint)
        {
            Respawn();
            yield break;
        }

        if (!field.IsRideable(pos) && field.NearestRideable(pos, field.CellSize, out Vector3 near))
            pos = near;

        if (!field.IsRideable(pos))
        {
            Respawn();
            yield break;
        }

        Vector3 fwd = transform.forward;
        fwd.y = 0f;
        heading = fwd.sqrMagnitude > 0.01f ? fwd.normalized : field.GlobalDownhill;
        speed = cruiseSpeed;
        SnapToGround();
        state = State.Riding;
        snapVisual = true;
    }

    private void FixedUpdate()
    {
        if (state == State.Waiting || field == null) return;

        float dt = Time.fixedDeltaTime;
        if (immunity > 0f) immunity -= dt;

        switch (state)
        {
            case State.Riding: TickRiding(dt); break;
            case State.Airborne: TickAirborne(dt); break;
            case State.Crashed: TickCrashed(dt); break;
        }

        if (state == State.Waiting) return;
        rb.MovePosition(pos);
        rb.MoveRotation(Quaternion.LookRotation(heading, Vector3.up));
    }

    // ================================================================== riding
    private void TickRiding(float dt)
    {
        if (CheckObstacles()) return;

        // random wipeouts
        if (speed > 6f && immunity <= 0f && Random.value < randomFallsPerMinute / 60f * dt)
        {
            BeginCrash(0.3f, Vector3.zero);
            return;
        }

        // end of the run
        if (field.Height01(pos) < respawnBelow01)
        {
            endTimer += dt;
            if (endTimer > endLingerTime) { Respawn(); return; }
        }
        else endTimer = 0f;

        bool blocked = Steer(dt);

        // speed: gravity along the slope, friction, a gentle push on flats
        Vector3 along = Vector3.ProjectOnPlane(heading, groundNormal).normalized;
        speed += Vector3.Dot(Physics.gravity, along) * dt;
        speed = Mathf.MoveTowards(speed, 0f, slideFriction * dt);
        speed *= Mathf.Max(0f, 1f - snowDrag * dt);
        speed *= Mathf.Max(0f, 1f - Mathf.Abs(turnAmount) * carveDrag * dt);
        if (!blocked && speed < cruiseSpeed) speed += pushAcceleration * dt;
        if (blocked) speed *= Mathf.Max(0f, 1f - brakeStrength * dt);
        if (speed > myMaxSpeed) speed = Mathf.MoveTowards(speed, myMaxSpeed, overspeedDrag * dt);
        speed = Mathf.Max(0f, speed);

        // stuck detection (no real progress for a while)
        if (blocked || (speed < 0.8f && endTimer <= 0f)) stuckTimer += dt;
        else stuckTimer = Mathf.Max(0f, stuckTimer - dt);
        if (stuckTimer > stuckTime) { Respawn(); return; }

        // move along the surface
        velocity = along * speed;
        Vector3 next = pos + velocity * dt;

        if (SampleGround(next, 2f, 8f, out RaycastHit hit))
        {
            noGroundTimer = 0f;
            float trajectoryY = pos.y + velocity.y * dt;

            if (speed > 3f && hit.point.y + groundOffset < trajectoryY - airborneGap)
            {
                next.y = trajectoryY;
                pos = next;
                BeginAir();
                return;
            }

            next.y = hit.point.y + groundOffset;
            groundNormal = Vector3.Slerp(groundNormal, hit.normal, 0.5f).normalized;
            pos = next;
        }
        else
        {
            noGroundTimer += dt;
            if (noGroundTimer > 1f) Respawn();
        }
    }

    // Picks a heading from a fan of candidate directions. Returns true if nothing ahead was rideable.
    private bool Steer(float dt)
    {
        float look = lookAheadMin + speed * lookAheadPerSpeed;
        float preferred = Mathf.Sin(Time.time * carveFrequency + carvePhase) * carveAmplitude;
        Vector3 global = field.GlobalDownhill;
        Vector3 local = field.DownhillDir(pos, 6f, out float steep);
        float localFactor = Mathf.Clamp01(steep * 8f) * localDownhillWeight;

        float best = Mathf.NegativeInfinity;
        Vector3 bestDir = heading;
        for (int k = 0; k < candidateCount; k++)
        {
            float t = candidateCount == 1 ? 0f : (k / (float)(candidateCount - 1)) * 2f - 1f;
            Vector3 dir = Quaternion.AngleAxis(t * fanAngle, Vector3.up) * heading;
            float s = ScoreDirection(dir, t, look, preferred, global, local, localFactor);
            if (s > best) { best = s; bestDir = dir; }
        }

        bool blocked = float.IsNegativeInfinity(best);
        if (blocked)
        {
            // Nothing ahead is open: head for the nearest open ground
            if (field.NearestRideable(pos, hardClearance, out Vector3 target))
            {
                Vector3 toward = target - pos;
                toward.y = 0f;
                if (toward.sqrMagnitude > 0.01f) bestDir = toward.normalized;
            }
        }

        float maxTurn = turnRate * Mathf.Lerp(1f, minTurnSpeedFactor, Mathf.Clamp01(speed / Mathf.Max(1f, myMaxSpeed))) * dt;
        Vector3 newHeading = Vector3.RotateTowards(heading, bestDir, maxTurn * Mathf.Deg2Rad, 0f);
        newHeading.y = 0f;
        newHeading.Normalize();

        float signed = Vector3.SignedAngle(heading, newHeading, Vector3.up);
        turnAmount = Mathf.Lerp(turnAmount, Mathf.Clamp(signed / Mathf.Max(maxTurn, 0.001f), -1f, 1f), 0.2f);
        heading = newHeading;
        return blocked;
    }

    private float ScoreDirection(Vector3 dir, float t, float look, float preferred,
        Vector3 global, Vector3 local, float localFactor)
    {
        float clearSum = 0f;
        for (int i = 1; i <= 3; i++)
        {
            Vector3 p = pos + dir * (look * i / 3f);
            if (!field.IsRideable(p)) return Mathf.NegativeInfinity;

            float c = field.Clearance(p);
            if (c < hardClearance) return Mathf.NegativeInfinity;
            clearSum += Mathf.Min(c, clearanceCap);
        }

        float score = clearSum / 3f * clearanceWeight;
        score += Vector3.Dot(dir, global) * globalDownhillWeight;
        score += Vector3.Dot(dir, local) * localFactor;
        score -= Mathf.Abs(t - preferred) * carveWeight;
        score -= Mathf.Abs(t) * straightWeight;

        // keep away from other riders
        Vector3 end = pos + dir * look;
        for (int i = 0; i < All.Count; i++)
        {
            NPCSnowboarder other = All[i];
            if (other == this || other.state == State.Waiting) continue;
            float d = Vector3.Distance(end, other.pos);
            if (d < avoidRadius) score -= (1f - d / avoidRadius) * avoidWeight;
        }
        return score;
    }

    // ================================================================== air & tricks
    private void BeginAir()
    {
        state = State.Airborne;
        airTime = 0f;
        trickProgress = 0f;
        trickTarget = 0f;
        grabbing = false;

        // Plan a trick that fits the expected hang time
        float estAir = 2f * Mathf.Max(velocity.y, 0f) / Mathf.Abs(Physics.gravity.y) + 0.2f;
        if (Random.value <= trickChance)
        {
            int maxHalf = Mathf.Min(maxHalfSpins, Mathf.FloorToInt(estAir * 0.8f * trickSpinRate / 180f));
            if (maxHalf >= 1)
                trickTarget = Random.Range(1, maxHalf + 1) * 180f * (Random.value < 0.5f ? -1f : 1f);
            grabbing = estAir > 0.5f;
        }
    }

    private void TickAirborne(float dt)
    {
        airTime += dt;

        float g = Physics.gravity.y * (velocity.y < 0f ? fallGravityMultiplier : 1f);
        velocity += new Vector3(0f, g * dt, 0f);
        Vector3 next = pos + velocity * dt;

        trickProgress = Mathf.MoveTowards(trickProgress, trickTarget, trickSpinRate * dt);

        float rayLength = 1.5f + Mathf.Abs(velocity.y * dt);
        if (SampleGround(next, 1f, rayLength, out RaycastHit hit) && next.y <= hit.point.y + groundOffset)
        {
            Land(new Vector3(next.x, hit.point.y + groundOffset, next.z), hit.normal);
            return;
        }

        pos = next;

        if (airTime > 8f) Respawn();
    }

    private void Land(Vector3 landingPos, Vector3 normal)
    {
        pos = landingPos;
        groundNormal = normal;

        Vector3 planar = Vector3.ProjectOnPlane(velocity, groundNormal);
        speed = planar.magnitude;
        Vector3 flat = new Vector3(velocity.x, 0f, velocity.z);
        if (flat.sqrMagnitude > 0.25f) heading = flat.normalized;
        velocity = planar;

        bool spinDone = Mathf.Abs(trickProgress - trickTarget) < 25f;
        bool failed = !spinDone || Random.value < landingFailChance;

        trickProgress = 0f;
        trickTarget = 0f;
        grabbing = false;
        snapVisual = true;

        if (pendingCrash)
        {
            pendingCrash = false;
            BeginCrash(pendingSpeedKeep, pendingKnock);
        }
        else if (failed)
        {
            BeginCrash(0.3f, Vector3.zero);
        }
        else
        {
            state = State.Riding;
        }
    }

    // ================================================================== crashing
    /// <summary>Wipes the NPC out. Returns false if it is already down or still immune.</summary>
    public bool Crash(float speedKeep, Vector3 knockback)
    {
        if (state == State.Waiting || state == State.Crashed || immunity > 0f) return false;

        if (state == State.Airborne)
        {
            // finish the fall first, then crash on landing
            pendingCrash = true;
            pendingSpeedKeep = speedKeep;
            pendingKnock = knockback;
            trickTarget = trickProgress;
            return true;
        }

        BeginCrash(speedKeep, knockback);
        return true;
    }

    private void BeginCrash(float speedKeep, Vector3 knockback)
    {
        state = State.Crashed;
        crashTimer = crashDuration;
        trickProgress = 0f;
        trickTarget = 0f;
        grabbing = false;

        knockback.y = 0f;
        Vector3 along = Vector3.ProjectOnPlane(heading, groundNormal).normalized;
        slideVel = along * speed * Mathf.Clamp01(speedKeep) + knockback;
        speed = slideVel.magnitude;
        onCrash?.Invoke();
    }

    private void TickCrashed(float dt)
    {
        crashTimer -= dt;
        slideVel *= Mathf.Exp(-crashFriction * dt);

        Vector3 next = pos + slideVel * dt;
        if (SampleGround(next, 2f, 8f, out RaycastHit hit))
        {
            next.y = hit.point.y + groundOffset;
            groundNormal = hit.normal;
            pos = next;
        }
        else slideVel = Vector3.zero;

        speed = slideVel.magnitude;
        velocity = slideVel;

        if (crashTimer <= 0f)
        {
            state = State.Riding;
            immunity = crashImmunity;
            speed = Mathf.Min(speed, 1f);
            stuckTimer = 0f;
        }
    }

    // Trees, rocks and anything else with an Obstacle script. (A kinematic body gets no collision
    // callbacks from static colliders, so the NPC checks for them itself.)
    private bool CheckObstacles()
    {
        if (immunity > 0f) return false;

        int n = Physics.OverlapSphereNonAlloc(pos + Vector3.up * bodyCenterHeight, bodyRadius,
            hitBuffer, ~0, QueryTriggerInteraction.Collide);

        for (int i = 0; i < n; i++)
        {
            Collider c = hitBuffer[i];
            if (c == null || c.transform.IsChildOf(transform)) continue;

            Obstacle obstacle = c.GetComponentInParent<Obstacle>();
            if (obstacle == null || obstacle.GetComponentInParent<NPCSnowboarder>() != null) continue;
            if (speed < obstacle.minImpactSpeed) continue;

            Vector3 away = pos - obstacle.transform.position;
            away.y = 0f;
            Vector3 knock = away.sqrMagnitude > 0.0001f ? away.normalized * obstacle.knockbackSpeed : Vector3.zero;
            BeginCrash(obstacle.speedKeep, knock);
            return true;
        }
        return false;
    }

    // Player collision: if the player actually crashes, the NPC crashes too.
    private void OnCollisionEnter(Collision collision)
    {
        if (state != State.Riding && state != State.Airborne) return;
        if (immunity > 0f) return;

        SnowboardController player = collision.collider.GetComponentInParent<SnowboardController>();
        if (player == null) return;

        Vector3 playerVel = collision.rigidbody != null ? collision.rigidbody.linearVelocity : Vector3.zero;
        float impact = Mathf.Max(collision.relativeVelocity.magnitude, (playerVel - velocity).magnitude);
        if (impact < minImpactSpeed) return;

        Vector3 away = player.transform.position - transform.position;
        away.y = 0f;
        Vector3 dir = away.sqrMagnitude > 0.0001f ? away.normalized : Vector3.zero;

        if (player.Crash(playerSpeedKeep, dir * playerKnockback))
        {
            Crash(npcSpeedKeep, -dir * npcKnockback);
            onCrashWithPlayer?.Invoke();
        }
    }

    // ================================================================== helpers
    private bool SampleGround(Vector3 p, float above, float length, out RaycastHit hit)
    {
        return Physics.Raycast(p + Vector3.up * above, Vector3.down, out hit, length,
            field.GroundLayer, QueryTriggerInteraction.Ignore);
    }

    private void SnapToGround()
    {
        if (SampleGround(pos, 5f, 20f, out RaycastHit hit))
        {
            pos.y = hit.point.y + groundOffset;
            groundNormal = hit.normal;
        }
    }

    /// <summary>Teleports to a random open spot near the top of the slope and starts a new run.</summary>
    public void Respawn()
    {
        if (field == null) return;

        pos = field.RandomRespawnPoint(respawnTopFraction);
        groundNormal = Vector3.up;
        SnapToGround();

        heading = Quaternion.AngleAxis(Random.Range(-25f, 25f), Vector3.up) * field.GlobalDownhill;
        heading.y = 0f;
        heading.Normalize();

        speed = cruiseSpeed;
        velocity = Vector3.zero;
        turnAmount = 0f;
        lean = 0f;
        stuckTimer = endTimer = noGroundTimer = 0f;
        trickProgress = trickTarget = 0f;
        grabbing = pendingCrash = false;
        immunity = 1f;
        myMaxSpeed = Random.Range(maxSpeedRange.x, maxSpeedRange.y);

        state = State.Riding;
        snapVisual = true;

        Quaternion rot = Quaternion.LookRotation(heading, Vector3.up);
        rb.position = pos;
        rb.rotation = rot;
        transform.SetPositionAndRotation(pos, rot);
    }

    // ================================================================== visuals
    private void Update()
    {
        if (state == State.Waiting) return;

        UpdateAnimator();
        if (visualModel == null) return;

        float dt = Time.deltaTime;
        bool hasWipeoutAnim = animParams.Contains(AnimWipeout);
        float leanTarget = state == State.Crashed && !hasWipeoutAnim ? 80f : -turnAmount * maxLeanAngle;
        lean = Mathf.Lerp(lean, leanTarget, Mathf.Clamp01(8f * dt));

        Quaternion align = state == State.Airborne
            ? Quaternion.identity
            : Quaternion.FromToRotation(Vector3.up, groundNormal);
        Quaternion target = Quaternion.AngleAxis(trickProgress, Vector3.up)
                            * align
                            * transform.rotation
                            * Quaternion.AngleAxis(lean, Vector3.forward)
                            * Quaternion.Euler(0f, modelYawOffset, 0f);

        if (snapVisual)
        {
            visualModel.rotation = target;
            snapVisual = false;
        }
        else
        {
            visualModel.rotation = Quaternion.Slerp(visualModel.rotation, target, 1f - Mathf.Exp(-12f * dt));
        }
    }

    private void UpdateAnimator()
    {
        if (animator == null) return;
        if (animParams.Contains(AnimWipeout)) animator.SetBool(AnimWipeout, state == State.Crashed);
        if (animParams.Contains(AnimInAir)) animator.SetBool(AnimInAir, state == State.Airborne);
        if (animParams.Contains(AnimGrabbing)) animator.SetBool(AnimGrabbing, state == State.Airborne && grabbing);
    }

    private void OnDrawGizmosSelected()
    {
        if (!Application.isPlaying || state == State.Waiting) return;
        Gizmos.color = Color.cyan;
        Gizmos.DrawRay(pos + Vector3.up, heading * (lookAheadMin + speed * lookAheadPerSpeed));
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(pos + Vector3.up * bodyCenterHeight, bodyRadius);
    }
}
