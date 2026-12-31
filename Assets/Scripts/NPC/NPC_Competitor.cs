using System;
using UnityEngine;

/// <summary>
/// An AI rider for the trick competition. Rides from ramp to ramp, does tricks and scores with the
/// SAME rules as the player. CompetitionManager starts and places it.
///
/// PREFAB: root with this script, model as a child (assign as Visual Model). No Rigidbody or
/// NPCSnowboarder needed, and keep it off the Ground layer.
/// Optional Animator parameters: Jump (trigger), InAir, Grabbing, Wipeout (bools).
/// </summary>
public class NPC_Competitor : MonoBehaviour
{
    public string competitorName = "Rider";
    [Range(0f, 1f), Tooltip("Higher = faster, bigger tricks, fewer falls.")]
    public float skill = 0.5f;

    [Header("Model")]
    public Transform visualModel;
    public Animator animator;
    public float modelYawOffset = 0f;   // -90 if the nose is local +X
    public float groundOffset = 0f;

    [Header("Riding")]
    public Vector2 speedRange = new Vector2(16f, 24f);
    public float turnRate = 80f;
    public float jumpSpeed = 6f;
    public float spinRate = 540f;
    public float crashDuration = 1.6f;

    public int Score { get; private set; }
    public bool IsFinished { get; private set; }
    public int NextRamp { get; private set; }
    public string LastTrick { get; private set; } = "";
    public event Action<NPC_Competitor> OnTrickScored;

    private enum State { Idle, Riding, Air, Crashed }
    private State state = State.Idle;

    private CompetitionSlopeGenerator slope;
    private SnowboardController rules;
    private Vector3 heading, velocity, normal = Vector3.up;
    private float speed, airTime, plannedAir, timer, comboTimer, runTime, lean;
    private int combo, halfSpins, flips;
    private float spinDir;
    private bool onRamp;

    /// <summary>Stand the rider somewhere (start gate, finish line).</summary>
    public void Place(Vector3 position, Vector3 facing)
    {
        state = State.Idle;
        heading = Vector3.ProjectOnPlane(facing, Vector3.up).normalized;
        transform.SetPositionAndRotation(position + Vector3.up * groundOffset, Quaternion.LookRotation(heading));
        speed = 0f;
        normal = Vector3.up;
        ApplyVisual(0f, 0f);
    }

    public void BeginRun(CompetitionSlopeGenerator competitionSlope, SnowboardController scoringRules)
    {
        slope = competitionSlope;
        rules = scoringRules;
        Score = combo = NextRamp = 0;
        comboTimer = runTime = 0f;
        IsFinished = onRamp = false;
        LastTrick = "";
        speed = 6f;
        state = State.Riding;
    }

    void Update()
    {
        if (state == State.Idle) { Animate(); return; }

        float dt = Mathf.Min(Time.deltaTime, 0.033f);
        runTime += dt;
        comboTimer -= dt;
        if (comboTimer <= 0f) combo = 0;

        if (state == State.Riding) Ride(dt);
        else if (state == State.Air) Fly(dt);
        else
        {
            timer -= dt;
            speed = Mathf.MoveTowards(speed, 3f, 12f * dt);
            Move(transform.position + heading * speed * dt);
            if (timer <= 0f) state = State.Riding;
            ApplyVisual(0f, 0f);
        }
        Animate();

        if (runTime > 90f) SkipRun(); // safety net
    }

    private void Ride(float dt)
    {
        float maxSpeed = Mathf.Lerp(speedRange.x, speedRange.y, skill);
        Vector3 pos = transform.position;
        Vector3 desired = slope.Downhill;
        bool finishing = slope.transform.InverseTransformPoint(pos).z >= slope.FinishZ;

        onRamp = false;
        if (NextRamp < slope.Ramps.Count)
        {
            CompetitionSlopeGenerator.Ramp ramp = slope.Ramps[NextRamp];
            float along = Vector3.Dot(pos - ramp.entry, ramp.forward);

            // chase a point on the ramp's centre line, a little way ahead
            desired = ramp.entry + ramp.forward * (along + 14f) - pos;
            if (along < -35f) desired = Quaternion.Euler(0f, Mathf.Sin(runTime * 1.8f) * 25f, 0f) * desired;

            onRamp = along >= 0f && along <= ramp.length;
            if (along >= ramp.length - speed * dt - 0.3f) { Launch(); return; }
        }
        else if (!finishing)
        {
            desired = Quaternion.Euler(0f, Mathf.Sin(runTime * 1.8f) * 30f, 0f) * desired;
        }

        desired.y = 0f;
        Vector3 newHeading = Vector3.RotateTowards(heading, desired.normalized, turnRate * Mathf.Deg2Rad * dt, 0f);
        float turn = Mathf.Clamp(Vector3.SignedAngle(heading, newHeading, Vector3.up) / Mathf.Max(0.01f, turnRate * dt), -1f, 1f);
        lean = Mathf.Lerp(lean, -turn * 25f, 8f * dt);
        heading = newHeading.normalized;

        if (finishing)
        {
            speed = Mathf.MoveTowards(speed, 0f, 14f * dt);
            if (speed <= 0.1f) { IsFinished = true; state = State.Idle; }
        }
        else
        {
            Vector3 slopeDir = Vector3.ProjectOnPlane(heading, normal).normalized;
            speed += Vector3.Dot(Physics.gravity, slopeDir) * dt;
            speed = Mathf.Clamp(speed, 10f, maxSpeed);
        }

        Move(transform.position + Vector3.ProjectOnPlane(heading, normal).normalized * speed * dt);
        ApplyVisual(0f, 0f);
    }

    private void Launch()
    {
        CompetitionSlopeGenerator.Ramp ramp = slope.Ramps[NextRamp];
        velocity = Vector3.ProjectOnPlane(heading, normal).normalized * speed;
        // take the lip angle from the ramp surface itself
        velocity.y = Mathf.Max(velocity.y, speed * 0.3f) * rules.rampPopBoost + jumpSpeed * Mathf.Lerp(0.6f, 1f, skill);
        NextRamp++;
        onRamp = false;
        airTime = 0f;
        plannedAir = 2f * velocity.y / Mathf.Abs(Physics.gravity.y) + 0.2f;
        PlanTrick(plannedAir);
        state = State.Air;
        if (Has("Jump")) animator.SetTrigger("Jump");
    }

    private void PlanTrick(float air)
    {
        int maxSpins = Mathf.Clamp(Mathf.FloorToInt(air * 0.75f * spinRate / 180f), 1, 2 + Mathf.RoundToInt(skill * 3f));
        halfSpins = UnityEngine.Random.Range(1, maxSpins + 1);
        flips = air > 1.2f && UnityEngine.Random.value < skill * 0.5f ? 1 : 0;
        spinDir = UnityEngine.Random.value < 0.5f ? -1f : 1f;
    }

    private void Fly(float dt)
    {
        airTime += dt;
        float g = Physics.gravity.y * (velocity.y < 0f ? rules.fallGravityMultiplier : 1f);
        velocity.y += g * dt;
        Vector3 next = transform.position + velocity * dt;

        float t = Mathf.SmoothStep(0f, 1f, airTime / (plannedAir * 0.8f));
        transform.position = next;
        ApplyVisual(halfSpins * 180f * spinDir * t, flips * 360f * t);

        if (velocity.y < 0f && Ground(next, out RaycastHit hit) && next.y <= hit.point.y + groundOffset)
        {
            normal = hit.normal;
            transform.position = hit.point + Vector3.up * groundOffset;
            speed = Vector3.ProjectOnPlane(velocity, normal).magnitude;
            Land(airTime);
        }
    }

    private void Land(float air)
    {
        float difficulty = halfSpins + flips * 2;
        float failChance = Mathf.Lerp(0.25f, 0.03f, skill) + difficulty * 0.02f;
        if (UnityEngine.Random.value < failChance)
        {
            combo = 0;
            comboTimer = 0f;
            LastTrick = "WIPEOUT!";
            state = State.Crashed;
            timer = crashDuration;
        }
        else
        {
            AddPoints(air);
            state = State.Riding;
        }
        OnTrickScored?.Invoke(this);
    }

    // Mirrors SnowboardController's scoring so the contest is fair.
    private void AddPoints(float air)
    {
        float grab = air * 0.6f;
        float raw = halfSpins * (halfSpins + 1) / 2 * rules.pointsPerHalfSpin
                  + flips * (flips + 1) / 2 * rules.pointsPerFlip
                  + grab * rules.grabPointsPerSecond
                  + air * rules.airTimePointsPerSecond;

        combo = comboTimer > 0f ? combo + 1 : 0;
        comboTimer = rules.comboWindow;
        float mult = Mathf.Min(1f + combo * rules.comboStep, rules.maxMultiplier);
        bool perfect = UnityEngine.Random.value < skill * 0.6f;
        int points = Mathf.RoundToInt(raw * mult * (perfect ? rules.perfectBonus : 1f));

        Score += points;
        LastTrick = $"{halfSpins * 180} spin {(flips > 0 ? "+ flip " : "")}+{points}{(perfect ? " PERFECT" : "")}";
    }

    /// <summary>Resolves the rest of the run instantly (when the player skips spectating).</summary>
    public void SkipRun()
    {
        if (state == State.Air) { AddPoints(plannedAir); }
        for (; NextRamp < slope.Ramps.Count; NextRamp++)
        {
            float air = UnityEngine.Random.Range(1.4f, 2f);
            PlanTrick(air);
            comboTimer = 0f; // ramps are too far apart to chain
            if (UnityEngine.Random.value >= Mathf.Lerp(0.3f, 0.07f, skill)) AddPoints(air);
        }
        IsFinished = true;
        state = State.Idle;
    }

    private bool Ground(Vector3 p, out RaycastHit hit)
    {
        return Physics.Raycast(p + Vector3.up * 3f, Vector3.down, out hit, 10f, rules.groundLayer, QueryTriggerInteraction.Ignore);
    }

    private void Move(Vector3 next)
    {
        if (Ground(next, out RaycastHit hit))
        {
            next.y = hit.point.y + groundOffset;
            normal = hit.normal;
        }
        transform.position = next;
    }

    private void ApplyVisual(float spin, float flip)
    {
        if (heading.sqrMagnitude < 0.01f) return;
        transform.rotation = Quaternion.LookRotation(heading);
        if (visualModel == null) return;

        Quaternion align = state == State.Air ? Quaternion.identity : Quaternion.FromToRotation(Vector3.up, normal);
        visualModel.rotation = Quaternion.AngleAxis(spin, Vector3.up) * align * transform.rotation
            * Quaternion.AngleAxis(flip, Vector3.right)
            * Quaternion.AngleAxis(state == State.Air ? 0f : lean, Vector3.forward)
            * Quaternion.Euler(0f, modelYawOffset, 0f);
    }

    private void Animate()
    {
        if (Has("InAir")) animator.SetBool("InAir", state == State.Air);
        if (Has("Grabbing")) animator.SetBool("Grabbing", state == State.Air && airTime > 0.25f && airTime < plannedAir * 0.75f);
        if (Has("Wipeout")) animator.SetBool("Wipeout", state == State.Crashed);
    }

    // only drive parameters that exist, to avoid console warnings
    private bool Has(string parameter)
    {
        if (animator == null || animator.runtimeAnimatorController == null) return false;
        foreach (AnimatorControllerParameter p in animator.parameters)
            if (p.name == parameter) return true;
        return false;
    }
}
