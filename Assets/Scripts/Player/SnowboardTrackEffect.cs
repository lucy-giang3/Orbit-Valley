using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Leaves a single ribbon of "indented snow" behind the board: shaded groove walls with small raised
/// berms on either side. The ribbon fades out with age, and while braking it widens, deepens,
/// darkens and gets rougher (snow being scraped and pushed to the sides).
/// </summary>
public class SnowboardTrackEffect : MonoBehaviour
{
    [Header("Board attachment")]
    [Tooltip("Place this transform at the back/tail of the snowboard. If empty, a child named TrailPoint is searched for.")]
    [SerializeField] private Transform rearTrailPoint;

    [Header("Track shape")]
    [Tooltip("Half the width of the groove while riding normally.")]
    [SerializeField, Min(0.05f)] private float boardHalfWidth = 0.32f;
    [SerializeField, Min(0.02f)] private float sampleSpacing = 0.12f;
    [Tooltip("Lifts the whole ribbon off the snow to avoid z-fighting.")]
    [SerializeField, Min(0f)] private float surfaceOffset = 0.02f;
    [Tooltip("Height of the little snow ridges on either side of the groove.")]
    [SerializeField, Min(0f)] private float bermHeight = 0.025f;

    [Header("Look")]
    [Tooltip("Leave empty to use an automatic double-sided material. A custom material MUST use vertex colors and alpha blending.")]
    [SerializeField] private Material trackMaterial;
    [Tooltip("Shade of the groove walls. Alpha = how dark the groove gets.")]
    [SerializeField] private Color trackColor = new Color(0.55f, 0.68f, 0.80f, 0.55f);

    [Header("Braking")]
    [Tooltip("Side ridge height multiplier while braking (more snow pushed aside).")]
    [SerializeField, Min(1f)] private float brakeBermMultiplier = 2.5f;
    [Tooltip("How uneven the width and ridges get while braking. 0 = smooth.")]
    [SerializeField, Range(0f, 1f)] private float brakeRoughness = 0.35f;
    [Tooltip("Shade of the groove while braking. Usually darker/stronger than Track Color.")]
    [SerializeField] private Color brakeColor = new Color(0.42f, 0.55f, 0.70f, 0.8f);
    [Tooltip("How quickly the trail changes between normal and braking (per second).")]
    [SerializeField, Min(0.1f)] private float brakeBlendSpeed = 6f;

    [Header("Track behavior")]
    [SerializeField, Min(0f)] private float minimumSpeed = 1.5f;
    [SerializeField, Min(0.1f)] private float trackLifetime = 12f;
    [Tooltip("Safety cap on stored samples. Oldest samples are dropped first.")]
    [SerializeField, Min(100)] private int maxPoints = 4000;
    [SerializeField, Min(0.1f)] private float raycastHeight = 2f;
    [SerializeField, Min(0.1f)] private float raycastDepth = 5f;
    [SerializeField] private LayerMask groundLayer = ~0;
    [Tooltip("Fraction of the lifetime that the track stays fully visible before it starts fading.")]
    [SerializeField, Range(0f, 0.95f)] private float fadeStartFraction = 0.35f;
    [Tooltip("X = progress through the fade (0 to 1), Y = opacity multiplier.")]
    [SerializeField] private AnimationCurve fadeCurve = AnimationCurve.EaseInOut(0f, 1f, 1f, 0f);

    // Cross-section of the track, left to right, in units of the groove half-width.
    // Outer edge -> berm crest -> groove wall -> groove floor -> mirrored.
    private const int Columns = 7;
    private static readonly float[] ProfileLateral = { -1.4f, -1.1f, -0.9f, 0f, 0.9f, 1.1f, 1.4f };
    private static readonly float[] ProfileHeight = { 0f, 1f, 0.25f, 0f, 0.25f, 1f, 0f };   // x bermHeight
    private static readonly float[] ProfileAlpha = { 0f, 0.4f, 1f, 0.6f, 1f, 0.4f, 0f };   // x groove alpha

    // A jump between two frames larger than this (respawn/teleport) starts a new strip.
    private const float MaxSegmentLength = 3f;

    private struct TrackPoint
    {
        public Vector3 position;
        public Vector3 normal;
        public Vector3 side;
        public float time;
        public float widthScale;
        public float bermScale;
        public float brake;
        public bool stripStart;
    }

    private readonly List<TrackPoint> points = new List<TrackPoint>();
    private readonly RaycastHit[] groundHits = new RaycastHit[16];
    private readonly List<Vector3> vertices = new List<Vector3>();
    private readonly List<Color32> colors = new List<Color32>();
    private readonly List<int> triangles = new List<int>();

    private Rigidbody playerBody;
    private SnowboardController snowboardController;
    private GameObject meshObject;
    private Mesh mesh;
    private Material generatedTrackMaterial;
    private bool meshHasData;

    private Vector3 previousContact;
    private Vector3 previousSide;
    private float distanceUntilNextSample;
    private bool hasPreviousContact;
    private bool needStripStart = true;
    private float brakeBlend;

    private void Awake()
    {
        playerBody = GetComponent<Rigidbody>();
        snowboardController = GetComponent<SnowboardController>();
        if (rearTrailPoint == null)
            rearTrailPoint = FindRearTrailPoint(transform);

        mesh = new Mesh { name = "Snow Track Mesh" };
        mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.MarkDynamic();

        // Unparented on purpose: the vertices are in world space, so the mesh must not follow the player.
        meshObject = new GameObject("Snow Track Mesh");
        meshObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer meshRenderer = meshObject.AddComponent<MeshRenderer>();
        meshRenderer.sharedMaterial = GetTrackMaterial();
        meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        meshRenderer.receiveShadows = false;
    }

    private void OnDestroy()
    {
        if (meshObject != null)
            Destroy(meshObject);
        if (mesh != null)
            Destroy(mesh);
        if (generatedTrackMaterial != null)
            Destroy(generatedTrackMaterial);
    }

    private float footprint, previousFootprint;

    private void LateUpdate()
    {
        if (PauseMenu.IsPaused) return;
        float brakeTarget = snowboardController != null && snowboardController.IsBraking ? 1f : 0f;
        brakeBlend = Mathf.MoveTowards(brakeBlend, brakeTarget, brakeBlendSpeed * Time.deltaTime);

        bool sliding = playerBody != null
            && playerBody.linearVelocity.magnitude >= minimumSpeed
            && (snowboardController == null || !snowboardController.IsAirborne);

        if (sliding)
        {
            // A carve leaves one groove at the trailing edge. Only a braking
            // slide sweeps the full length of the board through the snow.
            Vector3 center = transform.position;
            Vector3 halfBoard = rearTrailPoint ? Vector3.ProjectOnPlane(rearTrailPoint.position-center, Vector3.up) : -transform.right;
            float halfLength = Mathf.Clamp(halfBoard.magnitude,.8f,1.25f);
            Vector3 travel = Vector3.ProjectOnPlane(playerBody.linearVelocity,Vector3.up).normalized;
            if (travel.sqrMagnitude < .01f) travel = transform.right;
            Vector3 side = Vector3.Cross(Vector3.up,travel).normalized;
            Vector3 tail = rearTrailPoint ? center + halfBoard : center - travel * halfLength;
            // ProfileLateral extends to 1.4 on each side, including the berm.
            footprint = Mathf.Lerp(boardHalfWidth / 1.4f,halfLength,brakeBlend);
            Vector3 contact = Vector3.Lerp(tail,center-travel*.08f,brakeBlend);

            bool startNewStrip = !hasPreviousContact || Vector3.Dot(side,previousSide) < 0
                || (contact - previousContact).sqrMagnitude > MaxSegmentLength * MaxSegmentLength;

            if (startNewStrip)
            {
                needStripStart = true;
                AddTrackSample(contact, side, footprint);
                previousContact = contact;
                previousSide = side;
                distanceUntilNextSample = sampleSpacing;
                hasPreviousContact = true;
            }
            else
            {
                AddSamplesAlongSegment(contact, side);
            }
            previousFootprint = footprint;
        }
        else
        {
            hasPreviousContact = false;
            needStripStart = true;
        }

        TrimExpired();
        RebuildMesh();
    }

    private static Transform FindRearTrailPoint(Transform parent)
    {
        foreach (Transform child in parent)
        {
            string normalizedName = child.name.Replace(" ", "").Replace("_", "");
            if (normalizedName.Equals("TrailPoint", System.StringComparison.OrdinalIgnoreCase)
                || normalizedName.Equals("RearTrailPoint", System.StringComparison.OrdinalIgnoreCase)
                || normalizedName.Equals("SnowTrailPoint", System.StringComparison.OrdinalIgnoreCase))
                return child;

            Transform found = FindRearTrailPoint(child);
            if (found != null)
                return found;
        }

        return null;
    }

    private Material GetTrackMaterial()
    {
        if (trackMaterial != null)
            return trackMaterial;

        // Sprites/Default is double-sided, alpha-blended and uses vertex colors, and it is always
        // included in builds, so it works in URP without any setup.
        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");

        if (shader != null)
        {
            generatedTrackMaterial = new Material(shader)
            {
                name = "Generated Snow Track Material",
                hideFlags = HideFlags.DontSave
            };
        }
        return generatedTrackMaterial;
    }

    private void AddSamplesAlongSegment(Vector3 currentContact, Vector3 currentSide)
    {
        Vector3 segment = currentContact - previousContact;
        float segmentLength = segment.magnitude;
        if (segmentLength > 0.0001f)
        {
            float consumedDistance = 0f;
            while (distanceUntilNextSample <= segmentLength - consumedDistance)
            {
                consumedDistance += distanceUntilNextSample;
                float fraction = consumedDistance / segmentLength;
                Vector3 samplePosition = Vector3.Lerp(previousContact, currentContact, fraction);
                Vector3 sampleSide = Vector3.Slerp(previousSide, currentSide, fraction).normalized;
                AddTrackSample(samplePosition, sampleSide, Mathf.Lerp(previousFootprint, footprint, fraction));
                distanceUntilNextSample = sampleSpacing;
            }

            distanceUntilNextSample -= segmentLength - consumedDistance;
        }

        previousContact = currentContact;
        previousSide = currentSide;
    }

    private void AddTrackSample(Vector3 center, Vector3 side, float halfWidth)
    {
        if (!TryProjectToSnow(center, out Vector3 position, out Vector3 normal))
        {
            needStripStart = true; // left the ground: break the ribbon here
            return;
        }

        Vector3 lateral = Vector3.ProjectOnPlane(side, normal).normalized;
        if (lateral.sqrMagnitude < 0.001f)
            lateral = side;

        // Braking makes the groove wider and the ridges taller and uneven, like scraped snow.
        float rough = brakeBlend * brakeRoughness;
        TrackPoint point = new TrackPoint
        {
            position = position,
            normal = normal,
            side = lateral,
            time = Time.time,
            widthScale = halfWidth / boardHalfWidth * (1f + Random.Range(-rough, rough) * .12f),
            bermScale = Mathf.Lerp(1f, brakeBermMultiplier, brakeBlend) * (1f + Random.Range(-rough, rough)),
            brake = brakeBlend,
            stripStart = needStripStart
        };
        points.Add(point);
        needStripStart = false;
    }

    private bool TryProjectToSnow(Vector3 point, out Vector3 projected, out Vector3 normal)
    {
        Vector3 origin = point + Vector3.up * raycastHeight;
        int hitCount = Physics.RaycastNonAlloc(origin, Vector3.down, groundHits, raycastDepth, groundLayer,
            QueryTriggerInteraction.Ignore);
        float nearestDistance = float.PositiveInfinity;
        RaycastHit nearestHit = default;
        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit hit = groundHits[i];
            if (hit.transform == transform || hit.transform.IsChildOf(transform))
                continue;
            if (hit.distance < nearestDistance)
            {
                nearestDistance = hit.distance;
                nearestHit = hit;
            }
        }

        if (nearestDistance < float.PositiveInfinity)
        {
            normal = nearestHit.normal;
            projected = nearestHit.point + normal * surfaceOffset;
            return true;
        }

        projected = default;
        normal = Vector3.up;
        return false;
    }

    private void TrimExpired()
    {
        float oldestAllowed = Time.time - trackLifetime;
        int removeCount = 0;
        while (removeCount < points.Count && points[removeCount].time < oldestAllowed)
            removeCount++;

        int excess = points.Count - removeCount - maxPoints;
        if (excess > 0)
            removeCount += excess;

        if (removeCount > 0)
            points.RemoveRange(0, removeCount);
    }

    private void RebuildMesh()
    {
        int count = points.Count;
        if (count < 2)
        {
            if (meshHasData)
            {
                mesh.Clear();
                meshHasData = false;
            }
            return;
        }

        vertices.Clear();
        colors.Clear();
        triangles.Clear();

        float now = Time.time;
        float fadeStartAge = trackLifetime * fadeStartFraction;

        for (int i = 0; i < count; i++)
        {
            TrackPoint p = points[i];

            // Opacity from age, so the track fades away instead of being cut off.
            float age = now - p.time;
            float fade = Mathf.Clamp01(fadeCurve.Evaluate(Mathf.InverseLerp(fadeStartAge, trackLifetime, age)));

            Color shade = Color.Lerp(trackColor, brakeColor, p.brake);
            if (QualitySettings.activeColorSpace == ColorSpace.Linear) shade = shade.linear;
            float width = boardHalfWidth * p.widthScale;
            float berm = bermHeight * p.bermScale;

            for (int c = 0; c < Columns; c++)
            {
                vertices.Add(p.position
                    + p.side * (ProfileLateral[c] * width)
                    + p.normal * (ProfileHeight[c] * berm));
                colors.Add(new Color(shade.r, shade.g, shade.b, shade.a * ProfileAlpha[c] * fade));
            }

            // Connect to the previous sample unless this one starts a new strip (after a jump, stop, etc).
            if (i > 0 && !p.stripStart)
            {
                int a = (i - 1) * Columns;
                int b = i * Columns;
                for (int c = 0; c < Columns - 1; c++)
                {
                    triangles.Add(a + c);
                    triangles.Add(b + c);
                    triangles.Add(a + c + 1);

                    triangles.Add(a + c + 1);
                    triangles.Add(b + c);
                    triangles.Add(b + c + 1);
                }
            }
        }

        mesh.Clear();
        mesh.SetVertices(vertices);
        mesh.SetColors(colors);
        mesh.SetTriangles(triangles, 0, false);
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 10000f); // world-space mesh: never cull it
        meshHasData = true;
    }
}
