using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Bakes a grid of "where an NPC snowboarder may ride" from the slope, then answers queries for
/// NPCSnowboarder. Put ONE of these in the scene (an empty GameObject is fine).
///
/// A cell is rideable when:
///   - the ground ray hits the Ground layer,
///   - the surface is not steeper than maxSlopeAngle (rejects cliffs, landmass rims, boundary walls),
///   - nothing with an Obstacle script (trees, rocks...) or on extraBlockingLayers is on it,
///   - it is connected to the biggest rideable region with no steep step in between, so flat
///     landmass tops that can't be reached from the slope are excluded.
/// Each rideable cell also stores its clearance (distance to the nearest blocked cell), which the NPCs
/// use to stay in the middle of open lanes.
///
/// SETUP
///   - Assign Ground Layer (the same mask your SnowboardController uses).
///   - Slope / Terrain Collider are auto-found from the ProceduralSlopeGenerator if left empty.
///   - Keep NPCs OFF the Ground layer.
///
/// TREES: ProceduralSlopeGenerator only spawns trees that are in the camera view, so far-away trees
/// don't exist as colliders when this bakes. See RegisterBlocker below for the 3-line patch that fixes it.
/// </summary>
public class NPCRideField : MonoBehaviour
{
    public static NPCRideField Instance { get; private set; }

    [Header("Source")]
    [SerializeField] private ProceduralSlopeGenerator slope;
    [Tooltip("Collider whose bounds define the baked area. Auto-found from the slope if empty.")]
    [SerializeField] private Collider terrainCollider;
    [SerializeField] private LayerMask groundLayer;

    [Header("Grid")]
    [SerializeField, Min(0.5f)] private float cellSize = 2f;
    [Tooltip("Cells steeper than this are not rideable.")]
    [SerializeField, Range(10f, 80f)] private float maxSlopeAngle = 40f;
    [Tooltip("Neighbouring cells whose height differs by more than this slope are not connected (blocks climbing landmass rims).")]
    [SerializeField, Range(10f, 80f)] private float maxStepAngle = 50f;
    [Tooltip("Extra margin around obstacles, in meters.")]
    [SerializeField, Min(0f)] private float obstaclePadding = 0.5f;
    [SerializeField] private float obstacleCheckHeight = 1.2f;
    [Tooltip("Anything on these layers also blocks cells (nets, fences...). Obstacle scripts always block.")]
    [SerializeField] private LayerMask extraBlockingLayers;
    [Tooltip("Respawn points need at least this much open space around them.")]
    [SerializeField, Min(0f)] private float respawnClearance = 3f;
    [SerializeField, Min(100)] private int cellsPerFrame = 4000;

    [Header("Debug")]
    [Tooltip("Select this object to see rideable cells (red = tight, green = open).")]
    [SerializeField] private bool drawGizmos;

    // ------------------------------------------------------------------ public info
    public bool IsReady { get; private set; }
    public LayerMask GroundLayer => groundLayer;
    public float CellSize => cellSize;
    /// <summary>Flat, normalized direction from the high part of the rideable area to the low part.</summary>
    public Vector3 GlobalDownhill { get; private set; } = Vector3.forward;

    // ------------------------------------------------------------------ data
    private int cols, rows;
    private float originX, originZ;
    private bool[] hasGround, baseOk, ok;
    private float[] height, clearance;
    private int[] respawnCells = new int[0];
    private float minH, maxH;
    private bool dirty;
    private readonly Collider[] overlapBuffer = new Collider[64];

    private static readonly List<Vector4> pendingBlockers = new List<Vector4>(); // xyz = world pos, w = radius

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        pendingBlockers.Clear();
        Instance = null;
    }

    // ================================================================== blockers from the generator
    /// <summary>
    /// Tell the field about an obstacle that may not exist as a collider yet (culled trees).
    /// Safe to call before or after the bake.
    /// </summary>
    public static void RegisterBlocker(Vector3 worldPosition, float radius)
    {
        pendingBlockers.Add(new Vector4(worldPosition.x, worldPosition.y, worldPosition.z, radius));
        if (Instance != null) Instance.dirty = true;
    }

    public static void ClearPendingBlockers()
    {
        pendingBlockers.Clear();
        if (Instance != null) Instance.dirty = true;
    }

    // ================================================================== lifecycle
    private void Awake()
    {
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private IEnumerator Start()
    {
        if (groundLayer.value == 0)
        {
            Debug.LogError("NPCRideField: assign the Ground Layer mask.", this);
            yield break;
        }

        if (terrainCollider == null)
        {
            if (slope == null) slope = FindFirstObjectByType<ProceduralSlopeGenerator>();
            if (slope != null) terrainCollider = slope.GetComponent<Collider>();
        }
        if (terrainCollider == null)
        {
            Debug.LogError("NPCRideField: no terrain collider found. Assign Slope or Terrain Collider.", this);
            yield break;
        }

        // let the generator finish building its mesh collider
        yield return null;
        yield return null;
        Physics.SyncTransforms();

        Bounds b = terrainCollider.bounds;
        originX = b.min.x;
        originZ = b.min.z;
        cols = Mathf.Max(1, Mathf.CeilToInt(b.size.x / cellSize));
        rows = Mathf.Max(1, Mathf.CeilToInt(b.size.z / cellSize));
        int count = cols * rows;

        hasGround = new bool[count];
        baseOk = new bool[count];
        ok = new bool[count];
        height = new float[count];
        clearance = new float[count];

        float topY = b.max.y + 5f;
        float rayLength = b.size.y + 10f;
        float maxSlope = maxSlopeAngle;

        int processed = 0;
        for (int cz = 0; cz < rows; cz++)
        {
            for (int cx = 0; cx < cols; cx++)
            {
                int i = cz * cols + cx;
                Vector3 origin = new Vector3(originX + (cx + 0.5f) * cellSize, topY, originZ + (cz + 0.5f) * cellSize);
                if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, rayLength, groundLayer, QueryTriggerInteraction.Ignore))
                {
                    hasGround[i] = true;
                    height[i] = hit.point.y;
                    bool good = Vector3.Angle(hit.normal, Vector3.up) <= maxSlope && !IsBlockedByPhysics(hit.point);
                    baseOk[i] = good;
                }

                if (++processed % cellsPerFrame == 0)
                    yield return null;
            }
        }

        FinalizeField();
        IsReady = true;
    }

    private void Update()
    {
        if (dirty && IsReady)
        {
            dirty = false;
            FinalizeField();
        }
    }

    // ================================================================== baking
    private bool IsBlockedByPhysics(Vector3 groundPoint)
    {
        float radius = cellSize * 0.5f + obstaclePadding;
        int n = Physics.OverlapSphereNonAlloc(groundPoint + Vector3.up * obstacleCheckHeight, radius,
            overlapBuffer, ~0, QueryTriggerInteraction.Collide);

        for (int k = 0; k < n; k++)
        {
            Collider c = overlapBuffer[k];
            if (c == null) continue;

            if (((1 << c.gameObject.layer) & extraBlockingLayers.value) != 0)
                return true;

            Obstacle obstacle = c.GetComponentInParent<Obstacle>();
            if (obstacle != null && obstacle.GetComponentInParent<NPCSnowboarder>() == null)
                return true;
        }
        return false;
    }

    /// <summary>Everything after the raw per-cell scan. Re-run when blockers change.</summary>
    private void FinalizeField()
    {
        System.Array.Copy(baseOk, ok, ok.Length);

        foreach (Vector4 blocker in pendingBlockers)
            ApplyBlocker(blocker);

        KeepLargestRegion();
        BuildClearance();
        BuildRespawnList();
    }

    private void ApplyBlocker(Vector4 b)
    {
        float r = b.w + obstaclePadding + cellSize * 0.5f;
        int x0 = Mathf.Max(0, Mathf.FloorToInt((b.x - r - originX) / cellSize));
        int x1 = Mathf.Min(cols - 1, Mathf.FloorToInt((b.x + r - originX) / cellSize));
        int z0 = Mathf.Max(0, Mathf.FloorToInt((b.z - r - originZ) / cellSize));
        int z1 = Mathf.Min(rows - 1, Mathf.FloorToInt((b.z + r - originZ) / cellSize));

        for (int cz = z0; cz <= z1; cz++)
        {
            for (int cx = x0; cx <= x1; cx++)
            {
                float dx = originX + (cx + 0.5f) * cellSize - b.x;
                float dz = originZ + (cz + 0.5f) * cellSize - b.z;
                if (dx * dx + dz * dz <= r * r)
                    ok[cz * cols + cx] = false;
            }
        }
    }

    // Flood fill: keep only the biggest region that can be reached without a steep step.
    private void KeepLargestRegion()
    {
        int count = ok.Length;
        int[] label = new int[count];
        int[] stack = new int[count];
        float tanStep = Mathf.Tan(maxStepAngle * Mathf.Deg2Rad);
        int bestLabel = 0, bestSize = 0, nextLabel = 1;

        for (int s = 0; s < count; s++)
        {
            if (!ok[s] || label[s] != 0) continue;

            int size = 0, sp = 0;
            stack[sp++] = s;
            label[s] = nextLabel;

            while (sp > 0)
            {
                int i = stack[--sp];
                size++;
                int ix = i % cols, iz = i / cols;

                for (int dz = -1; dz <= 1; dz++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        int nx = ix + dx, nz = iz + dz;
                        if (nx < 0 || nz < 0 || nx >= cols || nz >= rows) continue;

                        int j = nz * cols + nx;
                        if (!ok[j] || label[j] != 0) continue;

                        float dist = cellSize * (dx != 0 && dz != 0 ? 1.4142f : 1f);
                        if (Mathf.Abs(height[j] - height[i]) > tanStep * dist) continue;

                        label[j] = nextLabel;
                        stack[sp++] = j;
                    }
                }
            }

            if (size > bestSize) { bestSize = size; bestLabel = nextLabel; }
            nextLabel++;
        }

        for (int i = 0; i < count; i++)
            if (label[i] != bestLabel) ok[i] = false;
    }

    // Two-pass chamfer distance transform: distance (m) from each rideable cell to the nearest blocked cell.
    private void BuildClearance()
    {
        const float Inf = 1e6f;
        const float Diag = 1.4142f;
        int count = ok.Length;

        for (int cz = 0; cz < rows; cz++)
        {
            for (int cx = 0; cx < cols; cx++)
            {
                int i = cz * cols + cx;
                if (!ok[i]) { clearance[i] = 0f; continue; }
                bool border = cx == 0 || cz == 0 || cx == cols - 1 || cz == rows - 1;
                clearance[i] = border ? 1f : Inf;
            }
        }

        float D(int x, int z) => (x < 0 || z < 0 || x >= cols || z >= rows) ? Inf : clearance[z * cols + x];

        for (int cz = 0; cz < rows; cz++)
        {
            for (int cx = 0; cx < cols; cx++)
            {
                int i = cz * cols + cx;
                if (!ok[i]) continue;
                float v = clearance[i];
                v = Mathf.Min(v, D(cx - 1, cz) + 1f);
                v = Mathf.Min(v, D(cx - 1, cz - 1) + Diag);
                v = Mathf.Min(v, D(cx, cz - 1) + 1f);
                v = Mathf.Min(v, D(cx + 1, cz - 1) + Diag);
                clearance[i] = v;
            }
        }

        for (int cz = rows - 1; cz >= 0; cz--)
        {
            for (int cx = cols - 1; cx >= 0; cx--)
            {
                int i = cz * cols + cx;
                if (!ok[i]) continue;
                float v = clearance[i];
                v = Mathf.Min(v, D(cx + 1, cz) + 1f);
                v = Mathf.Min(v, D(cx + 1, cz + 1) + Diag);
                v = Mathf.Min(v, D(cx, cz + 1) + 1f);
                v = Mathf.Min(v, D(cx - 1, cz + 1) + Diag);
                clearance[i] = v;
            }
        }

        for (int i = 0; i < count; i++)
            if (ok[i]) clearance[i] *= cellSize;
    }

    private void BuildRespawnList()
    {
        List<int> cells = new List<int>();
        minH = float.PositiveInfinity;
        maxH = float.NegativeInfinity;
        for (int i = 0; i < ok.Length; i++)
        {
            if (!ok[i]) continue;
            cells.Add(i);
            minH = Mathf.Min(minH, height[i]);
            maxH = Mathf.Max(maxH, height[i]);
        }

        if (cells.Count == 0)
        {
            respawnCells = new int[0];
            minH = maxH = 0f;
            Debug.LogWarning("NPCRideField: no rideable cells found. Check Ground Layer, Max Slope Angle and the terrain collider.", this);
            return;
        }

        cells.Sort((a, b) => height[b].CompareTo(height[a])); // highest first

        // Overall downhill direction: top 10% centroid -> bottom 10% centroid
        int group = Mathf.Max(1, cells.Count / 10);
        Vector3 top = Vector3.zero, bottom = Vector3.zero;
        for (int k = 0; k < group; k++)
        {
            top += CellWorld(cells[k]);
            bottom += CellWorld(cells[cells.Count - 1 - k]);
        }
        Vector3 flow = (bottom - top) / group;
        flow.y = 0f;
        GlobalDownhill = flow.sqrMagnitude > 0.01f ? flow.normalized : Vector3.forward;

        List<int> spawn = new List<int>();
        foreach (int i in cells)
            if (clearance[i] >= respawnClearance) spawn.Add(i);
        respawnCells = (spawn.Count > 0 ? spawn : cells).ToArray();
    }

    // ================================================================== queries
    private Vector3 CellWorld(int i)
    {
        int cx = i % cols, cz = i / cols;
        return new Vector3(originX + (cx + 0.5f) * cellSize, height[i], originZ + (cz + 0.5f) * cellSize);
    }

    public bool TryCell(Vector3 p, out int cx, out int cz)
    {
        cx = Mathf.FloorToInt((p.x - originX) / cellSize);
        cz = Mathf.FloorToInt((p.z - originZ) / cellSize);
        return IsReady && cx >= 0 && cz >= 0 && cx < cols && cz < rows;
    }

    public bool IsRideable(Vector3 p)
    {
        return TryCell(p, out int cx, out int cz) && ok[cz * cols + cx];
    }

    /// <summary>Meters to the nearest blocked cell (0 if the point isn't rideable).</summary>
    public float Clearance(Vector3 p)
    {
        return TryCell(p, out int cx, out int cz) ? clearance[cz * cols + cx] : 0f;
    }

    public float SurfaceHeight(Vector3 p, float fallback)
    {
        if (TryCell(p, out int cx, out int cz) && hasGround[cz * cols + cx])
            return height[cz * cols + cx];
        return fallback;
    }

    /// <summary>0 at the lowest rideable point, 1 at the highest.</summary>
    public float Height01(Vector3 p)
    {
        if (maxH - minH < 0.01f) return 1f;
        return Mathf.Clamp01((SurfaceHeight(p, p.y) - minH) / (maxH - minH));
    }

    /// <summary>Flat direction of steepest descent measured over +/- baseline meters (smooths out small bumps).</summary>
    public Vector3 DownhillDir(Vector3 p, float baseline, out float steepness)
    {
        float hx = SurfaceHeight(p + Vector3.right * baseline, p.y) - SurfaceHeight(p - Vector3.right * baseline, p.y);
        float hz = SurfaceHeight(p + Vector3.forward * baseline, p.y) - SurfaceHeight(p - Vector3.forward * baseline, p.y);
        Vector3 g = new Vector3(-hx, 0f, -hz);
        steepness = g.magnitude / (2f * baseline);
        return steepness > 0.0001f ? g.normalized : Vector3.zero;
    }

    public bool NearestRideable(Vector3 p, float minClearance, out Vector3 result)
    {
        result = p;
        if (!IsReady) return false;

        int cx0 = Mathf.Clamp(Mathf.FloorToInt((p.x - originX) / cellSize), 0, cols - 1);
        int cz0 = Mathf.Clamp(Mathf.FloorToInt((p.z - originZ) / cellSize), 0, rows - 1);

        for (int r = 0; r <= 40; r++)
        {
            float best = float.PositiveInfinity;
            int bestIndex = -1;
            for (int dz = -r; dz <= r; dz++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != r) continue;
                    int cx = cx0 + dx, cz = cz0 + dz;
                    if (cx < 0 || cz < 0 || cx >= cols || cz >= rows) continue;
                    int i = cz * cols + cx;
                    if (!ok[i] || clearance[i] < minClearance) continue;

                    float d = dx * dx + dz * dz;
                    if (d < best) { best = d; bestIndex = i; }
                }
            }
            if (bestIndex >= 0)
            {
                result = CellWorld(bestIndex);
                return true;
            }
        }
        return false;
    }

    /// <summary>A random open spot in the highest part of the rideable area.</summary>
    public Vector3 RandomRespawnPoint(float topFraction)
    {
        if (!IsReady || respawnCells.Length == 0) return transform.position;
        int pool = Mathf.Clamp(Mathf.CeilToInt(respawnCells.Length * Mathf.Clamp01(topFraction)), 1, respawnCells.Length);
        Vector3 p = CellWorld(respawnCells[Random.Range(0, pool)]);
        p.x += Random.Range(-0.4f, 0.4f) * cellSize;
        p.z += Random.Range(-0.4f, 0.4f) * cellSize;
        return p;
    }

    // ================================================================== debug
    private void OnDrawGizmosSelected()
    {
        if (!drawGizmos || !IsReady) return;
        Vector3 size = new Vector3(cellSize * 0.8f, 0.1f, cellSize * 0.8f);
        for (int i = 0; i < ok.Length; i++)
        {
            if (!ok[i]) continue;
            Gizmos.color = Color.Lerp(Color.red, Color.green, Mathf.Clamp01(clearance[i] / 8f));
            Gizmos.DrawCube(CellWorld(i) + Vector3.up * 0.3f, size);
        }
    }
}
