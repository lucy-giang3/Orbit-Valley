using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Visual-only chairlift. Spawns towers between two points (snapped to the ground),
/// builds a looping rope (up-line, bullwheel turn at the top tower, down-line,
/// bullwheel turn at the bottom tower) and moves seats around that loop.
///
/// Usage: put this on an empty GameObject (scale 1,1,1), assign the prefabs and the
/// two endpoint transforms, and press Play (or right-click the component > Rebuild Chairlift).
/// If your slope is generated at runtime, turn off Build On Start and call Rebuild()
/// after the slope mesh + colliders exist.
/// </summary>
public class ChairliftGenerator : MonoBehaviour
{
    [Header("Prefabs")]
    public GameObject polePrefab;
    public GameObject seatPrefab;
    [Tooltip("Name of the empty child inside the pole prefab (center of the crossarm / rope height).")]
    public string orbitPointName = "orbit point";
    [Tooltip("Name of the empty child inside the seat prefab (where it hangs from the rope).")]
    public string seatTopPointName = "seat top point";

    [Header("Endpoints")]
    public Transform slopeBottom;
    public Transform slopePeak;

    [Header("Counts (adjustable, also live in play mode)")]
    [Min(2)] public int towerCount = 6;
    [Min(0)] public int seatCount = 12;

    [Header("Ground Snapping")]
    public LayerMask groundLayer = ~0;
    [Tooltip("Only hits with this tag count as ground. Leave empty to ignore tags.")]
    public string groundTag = "Ground";
    [Tooltip("How far above the highest endpoint the downward ray starts.")]
    public float raycastHeight = 200f;
    [Tooltip("Lift/sink poles if the prefab pivot isn't exactly at its base.")]
    public float poleGroundOffset = 0f;
    [Tooltip("If the crossarm isn't along the pole's local X axis, rotate the pole around Y by this.")]
    public float poleYawOffset = 0f;
    [Tooltip("Shift each pole vertically so the lowest point of its renderers touches the ground (use this if the model pivot isn't at its base). Poles Ground Offset is then applied on top.")]
    public bool alignPoleBottomToGround = true;
    [Tooltip("Keep the corrective rotation baked into the prefab (e.g. -90/90/0 from Blender) and rotate on top of it.")]
    public bool keepPrefabRotation = true;
    public bool disablePoleColliders = false;
    public bool disableSeatColliders = true;

    [Header("Rope")]
    [Tooltip("Distance from the orbit point to each rope line (left/right). Also the radius of the turn at the end towers.")]
    public float ropeHalfWidth = 1.6f;
    [Tooltip("Moves the rope up/down relative to the orbit point.")]
    public float ropeVerticalOffset = 0f;
    [Tooltip("How much the rope droops in the middle of each span.")]
    public float sag = 0.6f;
    [Min(0), Tooltip("Minimum height of the seat bottom above the sampled snow, in metres.")]
    public float minimumSeatClearance = 5f;
    public int segmentsPerSpan = 12;
    public int turnSegments = 24;
    public float ropeWidth = 0.06f;
    public Color ropeColor = new Color(0.1f, 0.1f, 0.1f);
    [Tooltip("Optional. If empty a simple unlit material is created.")]
    public Material ropeMaterial;

    [Header("Motion")]
    public float speed = 2.5f;
    [Tooltip("Rotate seats around Y if their 'front' doesn't face the travel direction.")]
    public float seatYawOffset = 0f;
    public float seatTurnSmoothing = 10f;

    [Header("Behaviour")]
    public bool buildOnStart = true;
    public bool autoRebuildOnChange = true;

    // ---- runtime state ----
    class Seat
    {
        public Transform root;
        public Vector3 topLocalOffset;
        public Quaternion rotation;
        public Quaternion baseRotation; // corrective rotation from the prefab
    }

    Transform container, seatsRoot;
    readonly List<Transform> orbits = new List<Transform>();
    readonly List<Seat> seats = new List<Seat>();
    Vector3[] pathPoints;
    float[] pathCum;
    float loopLength;
    Vector3 dirFlat, lateral;
    float travel;
    int builtTowers, builtSeats;

    const string ContainerName = "ChairliftGenerated";

    void Start()
    {
        if (buildOnStart) Rebuild();
    }

    void OnValidate()
    {
        towerCount = Mathf.Max(2, towerCount);
        seatCount = Mathf.Max(0, seatCount);
        segmentsPerSpan = Mathf.Max(1, segmentsPerSpan);
        turnSegments = Mathf.Max(4, turnSegments);
    }

    // ------------------------------------------------------------------
    // Build
    // ------------------------------------------------------------------
    [ContextMenu("Rebuild Chairlift")]
    public void Rebuild()
    {
        Clear();

        if (polePrefab == null || slopeBottom == null || slopePeak == null)
        {
            Debug.LogWarning("ChairliftGenerator: assign polePrefab, slopeBottom and slopePeak.", this);
            return;
        }

        container = new GameObject(ContainerName).transform;
        container.SetParent(transform, false);

        BuildPoles();
        BuildPath();
        BuildSeats();
        RaiseTowers();
        BuildRope();

        builtTowers = towerCount;
        builtSeats = seatCount;
    }

    [ContextMenu("Clear Chairlift")]
    public void Clear()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            Transform c = transform.GetChild(i);
            if (c.name != ContainerName) continue;
            c.gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(c.gameObject);
            else DestroyImmediate(c.gameObject);
        }
        orbits.Clear();
        seats.Clear();
        container = null;
        seatsRoot = null;
    }

    void BuildPoles()
    {
        orbits.Clear();

        Vector3 b = slopeBottom.position;
        Vector3 p = slopePeak.position;

        dirFlat = p - b;
        dirFlat.y = 0f;
        if (dirFlat.sqrMagnitude < 1e-4f) dirFlat = Vector3.forward;
        dirFlat.Normalize();
        lateral = Vector3.Cross(Vector3.up, dirFlat).normalized;

        float topY = Mathf.Max(b.y, p.y) + raycastHeight;
        Quaternion rot = Quaternion.LookRotation(dirFlat, Vector3.up) * Quaternion.Euler(0f, poleYawOffset, 0f);
        if (keepPrefabRotation) rot *= polePrefab.transform.rotation;

        for (int i = 0; i < towerCount; i++)
        {
            float t = towerCount == 1 ? 0f : i / (float)(towerCount - 1);
            Vector3 xz = Vector3.Lerp(b, p, t);
            float fallbackY = Mathf.Lerp(b.y, p.y, t);
            float y = GroundHeight(xz.x, xz.z, topY, fallbackY);

            Vector3 pos = new Vector3(xz.x, y + poleGroundOffset, xz.z);
            GameObject pole = Instantiate(polePrefab, pos, rot, container);
            pole.name = "Tower_" + i;

            if (alignPoleBottomToGround)
            {
                Renderer[] rs = pole.GetComponentsInChildren<Renderer>();
                if (rs.Length > 0)
                {
                    Bounds bb = rs[0].bounds;
                    for (int r = 1; r < rs.Length; r++) bb.Encapsulate(rs[r].bounds);
                    pole.transform.position += Vector3.up * (y - bb.min.y);
                }
            }
            if (disablePoleColliders)
                foreach (Collider col in pole.GetComponentsInChildren<Collider>()) col.enabled = false;

            Transform orbit = FindDeep(pole.transform, orbitPointName);
            if (orbit == null)
            {
                Debug.LogWarning("ChairliftGenerator: '" + orbitPointName + "' not found in pole prefab, using its root.", pole);
                orbit = pole.transform;
            }
            orbits.Add(orbit);
        }
    }

    void RaiseTowers()
    {
        if (seats.Count == 0 || minimumSeatClearance <= 0) return;
        float seatBottom = float.PositiveInfinity;
        foreach(var r in seats[0].root.GetComponentsInChildren<Renderer>())
            seatBottom = Mathf.Min(seatBottom,r.bounds.min.y);
        Sample(travel,out var attachment,out _);
        float drop = attachment.y-seatBottom;
        float lift = 4f;
        // Sample both sagging spans and terminal turns before drawing the cable.
        for(float s=0;s<loopLength;s+=1f)
        {
            Sample(s,out var point,out _);
            float ground=GroundHeight(point.x,point.z,point.y+raycastHeight,point.y-drop-minimumSeatClearance);
            lift=Mathf.Max(lift,ground+minimumSeatClearance+.6f+drop-point.y);
        }
        foreach(var orbit in orbits)
        {
            var tower=orbit;
            while(tower.parent!=container) tower=tower.parent;
            float foot=float.PositiveInfinity;
            foreach(var r in tower.GetComponentsInChildren<Renderer>())
                foot=Mathf.Min(foot,r.bounds.min.y);
            float height=orbit.position.y-foot;
            if(height<.01f || float.IsInfinity(foot))continue;
            // Scale on a world-aligned parent to preserve the imported Blender rotation.
            var support=new GameObject("Tower extension").transform;
            support.position=new Vector3(tower.position.x,foot,tower.position.z);
            support.SetParent(container,true);
            tower.SetParent(support,true);
            support.localScale=Vector3.Scale(support.localScale,new Vector3(1,1+lift/height,1));
        }
        BuildPath();
        PositionSeats(true,0f);
    }

    float GroundHeight(float x, float z, float startY, float fallbackY)
    {
        Ray ray = new Ray(new Vector3(x, startY, z), Vector3.down);
        RaycastHit[] hits = Physics.RaycastAll(ray, startY + 10000f, groundLayer, QueryTriggerInteraction.Ignore);

        bool found = false;
        float best = fallbackY;
        foreach (RaycastHit h in hits)
        {
            if (!string.IsNullOrEmpty(groundTag) && !h.collider.CompareTag(groundTag)) continue;
            if (!found || h.point.y > best)
            {
                best = h.point.y;
                found = true;
            }
        }

        if (!found)
            Debug.LogWarning("ChairliftGenerator: no ground hit at (" + x.ToString("F1") + ", " + z.ToString("F1") + "), using endpoint interpolation.", this);
        return best;
    }

    Vector3 RopePoint(int pole, float side)
    {
        return orbits[pole].position + Vector3.up * ropeVerticalOffset + lateral * (side * ropeHalfWidth);
    }

    void BuildPath()
    {
        List<Vector3> path = new List<Vector3>();
        int n = orbits.Count;

        // Up line (+side), bottom -> top
        AddSide(path, +1f, true);
        // Turn around the top tower: +lateral -> beyond the tower -> -lateral
        AddTurn(path, orbits[n - 1].position + Vector3.up * ropeVerticalOffset, +1f);
        // Down line (-side), top -> bottom
        AddSide(path, -1f, false);
        // Turn around the bottom tower: -lateral -> beyond the tower -> +lateral
        AddTurn(path, orbits[0].position + Vector3.up * ropeVerticalOffset, -1f);

        pathPoints = path.ToArray();
        pathCum = new float[pathPoints.Length];
        float acc = 0f;
        for (int i = 0; i < pathPoints.Length; i++)
        {
            pathCum[i] = acc;
            Vector3 next = pathPoints[(i + 1) % pathPoints.Length];
            acc += Vector3.Distance(pathPoints[i], next);
        }
        loopLength = acc;
    }

    void AddSide(List<Vector3> path, float side, bool ascending)
    {
        int n = orbits.Count;
        for (int k = 0; k < n - 1; k++)
        {
            int i = ascending ? k : n - 1 - k;
            int j = ascending ? i + 1 : i - 1;
            Vector3 a = RopePoint(i, side);
            Vector3 c = RopePoint(j, side);
            for (int s = 0; s < segmentsPerSpan; s++)
            {
                float t = s / (float)segmentsPerSpan;
                Vector3 pt = Vector3.Lerp(a, c, t);
                pt.y -= sag * 4f * t * (1f - t);
                path.Add(pt);
            }
        }
    }

    // sign +1 = top tower (turn goes forward), -1 = bottom tower (turn goes backward)
    void AddTurn(List<Vector3> path, Vector3 center, float sign)
    {
        for (int s = 0; s < turnSegments; s++)
        {
            float a = s / (float)turnSegments * Mathf.PI;
            Vector3 offset = (lateral * Mathf.Cos(a) * sign + dirFlat * Mathf.Sin(a) * sign) * ropeHalfWidth;
            path.Add(center + offset);
        }
    }

    void BuildRope()
    {
        GameObject go = new GameObject("Rope");
        go.transform.SetParent(container, false);

        LineRenderer lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.loop = true;
        lr.positionCount = pathPoints.Length;
        lr.SetPositions(pathPoints);
        lr.startWidth = lr.endWidth = ropeWidth;
        lr.numCornerVertices = 2;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        if (ropeMaterial != null)
        {
            lr.sharedMaterial = ropeMaterial;
        }
        else
        {
            Material m = new Material(Shader.Find("Sprites/Default"));
            m.color = ropeColor;
            lr.sharedMaterial = m;
        }
        lr.startColor = lr.endColor = ropeColor;
    }

    void BuildSeats()
    {
        if (seatsRoot != null)
        {
            if (Application.isPlaying) Destroy(seatsRoot.gameObject);
            else DestroyImmediate(seatsRoot.gameObject);
        }
        seats.Clear();

        seatsRoot = new GameObject("Seats").transform;
        seatsRoot.SetParent(container, false);

        if (seatPrefab == null || seatCount <= 0 || pathPoints == null || loopLength <= 0f) return;

        for (int i = 0; i < seatCount; i++)
        {
            GameObject go = Instantiate(seatPrefab, Vector3.zero, Quaternion.identity, seatsRoot);
            go.name = "Seat_" + i;
            if (disableSeatColliders)
                foreach (Collider col in go.GetComponentsInChildren<Collider>()) col.enabled = false;

            Transform top = FindDeep(go.transform, seatTopPointName);
            Vector3 localOffset = Vector3.zero;
            if (top != null) localOffset = go.transform.InverseTransformPoint(top.position);
            else Debug.LogWarning("ChairliftGenerator: '" + seatTopPointName + "' not found in seat prefab.", go);

            seats.Add(new Seat
            {
                root = go.transform,
                topLocalOffset = localOffset,
                baseRotation = keepPrefabRotation ? seatPrefab.transform.rotation : Quaternion.identity,
                rotation = Quaternion.identity
            });
        }

        PositionSeats(true, 0f);
        builtSeats = seatCount;
    }

    // ------------------------------------------------------------------
    // Motion
    // ------------------------------------------------------------------
    void Update()
    {
        if (!Application.isPlaying || pathPoints == null) return;

        if (autoRebuildOnChange)
        {
            if (towerCount != builtTowers)
            {
                Rebuild();
                return;
            }
            if (seatCount != builtSeats)
            {
                BuildSeats();
            }
        }

        travel += speed * Time.deltaTime;
        PositionSeats(false, Time.deltaTime);
    }

    void PositionSeats(bool snapRotation, float dt)
    {
        if (seats.Count == 0 || loopLength <= 0f) return;

        float spacing = loopLength / seats.Count;
        float smooth = 1f - Mathf.Exp(-seatTurnSmoothing * dt);

        for (int i = 0; i < seats.Count; i++)
        {
            Seat seat = seats[i];
            Sample(travel + i * spacing, out Vector3 ropePos, out Vector3 tangent);

            tangent.y = 0f;
            if (tangent.sqrMagnitude < 1e-6f) tangent = dirFlat;
            Quaternion target = Quaternion.LookRotation(tangent.normalized, Vector3.up) * Quaternion.Euler(0f, seatYawOffset, 0f) * seat.baseRotation;

            seat.rotation = (snapRotation || seat.rotation == Quaternion.identity)
                ? target
                : Quaternion.Slerp(seat.rotation, target, smooth);

            Vector3 scaledOffset = Vector3.Scale(seat.topLocalOffset, seat.root.localScale);
            seat.root.SetPositionAndRotation(ropePos - seat.rotation * scaledOffset, seat.rotation);
        }
    }

    void Sample(float s, out Vector3 pos, out Vector3 tangent)
    {
        s = Mathf.Repeat(s, loopLength);

        // largest i with pathCum[i] <= s
        int lo = 0, hi = pathCum.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            if (pathCum[mid] <= s) lo = mid; else hi = mid - 1;
        }

        int j = (lo + 1) % pathPoints.Length;
        float segLen = (lo == pathPoints.Length - 1) ? loopLength - pathCum[lo] : pathCum[lo + 1] - pathCum[lo];
        float t = segLen > 1e-5f ? (s - pathCum[lo]) / segLen : 0f;

        pos = Vector3.Lerp(pathPoints[lo], pathPoints[j], t);
        tangent = (pathPoints[j] - pathPoints[lo]).normalized;
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------
    static Transform FindDeep(Transform root, string name)
    {
        if (string.Equals(root.name, name, System.StringComparison.OrdinalIgnoreCase)) return root;
        foreach (Transform child in root)
        {
            Transform r = FindDeep(child, name);
            if (r != null) return r;
        }
        return null;
    }

    void OnDrawGizmosSelected()
    {
        if (slopeBottom == null || slopePeak == null) return;
        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(slopeBottom.position, slopePeak.position);
        Gizmos.DrawWireSphere(slopeBottom.position, 0.8f);
        Gizmos.DrawWireSphere(slopePeak.position, 0.8f);
    }
}