using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Trick competition map: one very wide lane, jump ramps down the middle, and raised, craggy, forested
/// sides. Add this INSTEAD of ProceduralSlopeGenerator on a new object on your Ground layer.
/// Assign the same materials and tree/rock/net prefabs, plus a JumpRamp prefab.
/// </summary>
[ExecuteAlways]
public class CompetitionSlopeGenerator : ProceduralSlopeGenerator
{
    public struct Ramp
    {
        public Vector3 entry, forward;
        public float length;
    }

    [Header("Competition lane")]
    [SerializeField, Min(10f)] private float laneHalfWidth = 40f;

    [Header("Sides")]
    [SerializeField, Min(0f)] private float sideRise = 14f;
    [SerializeField, Min(5f)] private float sideRiseDistance = 26f;
    [SerializeField, Min(0f)] private float cragHeight = 16f;
    [SerializeField, Min(0.005f)] private float cragScale = 0.07f;
    [Tooltip("Higher = thinner, sharper peaks.")]
    [SerializeField, Range(1f, 6f)] private float cragSharpness = 3f;
    [SerializeField, Min(0f)] private float maxTreeSlope = 1f;

    [Header("Jump ramps")]
    [SerializeField] private JumpRamp rampPrefab;
    [SerializeField, Range(0, 8)] private int rampCount = 4;
    [SerializeField] private float firstRampZ = 80f;
    [Tooltip("How far ramps may sit left/right of the middle.")]
    [SerializeField, Min(0f)] private float rampSideOffset = 8f;

    private readonly List<Ramp> ramps = new List<Ramp>();
    private readonly List<Vector2> rampSpots = new List<Vector2>();

    public IReadOnlyList<Ramp> Ramps => ramps;
    public float StartZ => TopMargin + 4f;
    public float FinishZ => length - runoutLength;
    public Vector3 Downhill => Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;

    /// <summary>World point on the snow for a local x/z.</summary>
    public Vector3 SurfacePoint(float x, float z) => transform.TransformPoint(new Vector3(x, CalculateSurfaceHeight(x, z), z));

    private float RampLength => rampPrefab != null ? rampPrefab.length : 10f;
    private float RampWidth => rampPrefab != null ? rampPrefab.width : 8f;

    // Runs when the component is first added: sensible competition defaults.
    private void Reset()
    {
        width = 200f;
        hillCount = 0;
        bumpCount = 0;
        noiseAmplitude = 0.6f;
        pathCount = 1;
        pathIndentDepth = 0f;
        treeCount = 800;
        cullTreesByCamera = false; // cinematic cameras look far from the player
        GenerateSlope();
    }

    protected override void BuildFeatures()
    {
        pathCount = 1;
        rampSpots.Clear();
        if (rampPrefab != null && rampCount > 0)
        {
            var random = new System.Random(seed * 613 + 7);
            float last = Mathf.Max(firstRampZ, FinishZ - 40f - RampLength);
            for (int i = 0; i < rampCount; i++)
            {
                float z = rampCount == 1 ? firstRampZ : Mathf.Lerp(firstRampZ, last, i / (float)(rampCount - 1));
                rampSpots.Add(new Vector2(RandomRange(random, -rampSideOffset, rampSideOffset), z));
            }
        }
        base.BuildFeatures();
    }

    protected override float GetPathCenter(int pathIndex, float localZ) => 0f;

    protected override float GetPathHalfWidth(int pathIndex) => Mathf.Min(laneHalfWidth, width * 0.5f - boundaryWidth - 8f);

    protected override float CalculateReliefHeight(float x, float z)
    {
        float relief = base.CalculateReliefHeight(x, z);

        // flatten the snow under each ramp
        foreach (Vector2 r in rampSpots)
        {
            float dx = Mathf.Abs(x - r.x) - RampWidth * 0.5f;
            float dz = Mathf.Max(r.y - z, z - (r.y + RampLength));
            float d = Mathf.Max(dx, dz);
            if (d < 6f) relief *= Smooth01(d / 6f);
        }

        float outside = Mathf.Abs(x) - GetPathHalfWidth(0);
        if (outside <= 0f) return relief;

        float t = Smooth01(outside / sideRiseDistance);
        // ridged noise: creases become sharp crests
        float a = 1f - Mathf.Abs(Mathf.PerlinNoise(x * cragScale + seed * 0.13f, z * cragScale * 0.6f) * 2f - 1f);
        float b = 1f - Mathf.Abs(Mathf.PerlinNoise(x * cragScale * 2.3f, z * cragScale * 2.3f + seed * 0.71f) * 2f - 1f);
        float crag = Mathf.Pow(Mathf.Clamp01(a), cragSharpness) * 0.75f + Mathf.Pow(Mathf.Clamp01(b), cragSharpness) * 0.25f;
        float fade = 1f - Smooth01((z - FinishZ) / Mathf.Max(1f, runoutTransitionLength));

        return relief + (sideRise * t + cragHeight * crag * t) * fade;
    }

    protected override bool IsValidTreeSpot(float x, float z)
    {
        return z >= TopMargin && z <= BottomLimit
            && GetEdgeDistance(x, z) >= boundaryWidth + treeEdgeMargin
            && DistanceToNearestPathEdge(x, z) >= treePathClearance
            && ReliefSlope(x, z) <= maxTreeSlope;
    }

    protected override void GenerateExtras()
    {
        ClearGeneratedRoot("Generated Ramps");
        ramps.Clear();
        if (rampSpots.Count == 0) return;

        Transform root = new GameObject("Generated Ramps").transform;
        root.SetParent(transform, false);

        foreach (Vector2 spot in rampSpots)
        {
            Vector3 entry = SurfacePoint(spot.x, spot.y);
            Vector3 forward = (SurfacePoint(spot.x, spot.y + RampLength) - entry).normalized;

            GameObject ramp = InstantiateTree(rampPrefab.gameObject, root);
            ramp.transform.SetPositionAndRotation(entry, Quaternion.LookRotation(forward, Vector3.up));
            ramps.Add(new Ramp { entry = entry, forward = forward, length = RampLength });
        }
        Physics.SyncTransforms();
    }
}
