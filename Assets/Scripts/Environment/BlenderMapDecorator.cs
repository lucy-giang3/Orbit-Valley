using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Turns a map you modelled in Blender into a playable slope:
///   - works out which parts are PATH and which are TERRAIN,
///   - gives each its own material,
///   - scatters trees and rocks on the terrain only (never on the path),
///   - builds a barricade-net fence along the path edges (skipping stretches that have trees).
///
/// HOW IT TELLS PATH FROM TERRAIN
///   In Blender give the path faces their OWN MATERIAL SLOT (name it "Path") and the rest another slot.
///   Unity imports each slot as a submesh. This script treats the "Path" submesh as the path. If you
///   would rather model the path as a separate object, list it under Extra Path Meshes.
///
/// IMPORT CHECKLIST (select the model in the Project window)
///   - Model tab: tick "Read/Write" (the script reads the triangles).
///   - Leave "Generate Colliders" off; this script adds a MeshCollider.
///   - Put the map object on your Ground layer. Apply scale/rotation in Blender, normals facing up.
///
/// USE: add to the map object, fill in the prefabs, then use the component's "..." menu ->
///   Generate Decorations. It saves into the scene, so there is no work at runtime unless you
///   tick Generate On Play. "Clear Decorations" removes it all.
///
/// The zone map is a top-down grid, so overlapping layers (bridges, tunnels) are not supported.
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
public class BlenderMapDecorator : MonoBehaviour
{
    public enum NetAxis { Auto, PlusX, MinusX, PlusY, MinusY, PlusZ, MinusZ }

    [Header("Map (your Blender model)")]
    [Tooltip("The mesh with the path + terrain. Defaults to the MeshFilter on this object.")]
    [SerializeField] private MeshFilter mapMesh;
    [Tooltip("Submesh (material slot) numbers that are PATH. Leave empty to auto-pick the slot whose material name contains the keyword below.")]
    [SerializeField] private int[] pathSubmeshes;
    [SerializeField] private string pathMaterialKeyword = "path";
    [Tooltip("Optional: whole separate objects that are path (all their triangles count as path).")]
    [SerializeField] private MeshFilter[] extraPathMeshes;
    [Tooltip("Adds a MeshCollider to the map (and extra path objects) if they have none.")]
    [SerializeField] private bool addColliders = true;
    [SerializeField] private bool generateOnPlay = false;
    [SerializeField] private int seed = 1;

    [Header("Materials")]
    [SerializeField] private bool applyMaterials = true;
    [Tooltip("Rough snow with lots of marks. Tip: tile the texture and add a normal map.")]
    [SerializeField] private Material pathMaterial;
    [Tooltip("Snowy rocky mountains. Leave empty to keep whatever the model already has.")]
    [SerializeField] private Material terrainMaterial;

    [Header("Zone map")]
    [Tooltip("Meters per cell of the top-down path/terrain grid. Raised automatically for huge maps.")]
    [SerializeField, Min(0.25f)] private float cellSize = 1f;

    [Header("Trees (terrain only)")]
    [SerializeField] private GameObject treePrefab;
    [SerializeField, Min(0)] private int treeCount = 400;
    [SerializeField, Min(0.5f)] private float treeSpacing = 7f;
    [SerializeField, Min(0.5f)] private float treeBundleSpacing = 2.8f;
    [SerializeField] private Vector2Int treeBundleSize = new Vector2Int(6, 14);
    [SerializeField] private Vector2 treeBundleRadius = new Vector2(4f, 9f);
    [Tooltip("Tree-free space between the path edge and any tree.")]
    [SerializeField, Min(0f)] private float treePathClearance = 3f;
    [Tooltip("Keeps trees this far from the map's outer edge.")]
    [SerializeField, Min(0f)] private float treeEdgeMargin = 3f;
    [Tooltip("Tree bundles lining the path edges.")]
    [SerializeField] private bool bundlesAlongPath = true;
    [SerializeField] private Vector2 bundleGap = new Vector2(12f, 28f);
    [SerializeField, Range(0f, 0.6f)] private float bundleSkipChance = 0.25f;
    [Tooltip("How much of the open terrain gets scattered forest.")]
    [SerializeField, Range(0f, 1f)] private float forestDensity = 0.6f;
    [Tooltip("Trees are not placed on ground steeper than this.")]
    [SerializeField, Range(5f, 80f)] private float treeMaxSlope = 35f;
    [SerializeField] private Vector2 treeScaleRange = new Vector2(0.8f, 1.35f);
    [SerializeField, Min(0f)] private float treeEmbedDepth = 0.15f;
    [Tooltip("Off: trees are scenery only (their Obstacle script is disabled). On: they get a collider and wipe the player out.")]
    [SerializeField] private bool treesAreObstacles = false;
    [SerializeField, Min(0.1f)] private float treeColliderHeight = 8f;
    [SerializeField, Min(0.1f)] private float treeColliderRadius = 0.8f;
    [Tooltip("Play mode only: tells NPCRideField where the trees are.")]
    [SerializeField] private bool registerNpcBlockers = false;

    [Header("Rocks (terrain only)")]
    [SerializeField] private GameObject[] rockPrefabs;
    [SerializeField, Min(0)] private int rockCount = 120;
    [SerializeField] private Vector2 rockScaleRange = new Vector2(0.8f, 1.8f);
    [SerializeField, Min(0f)] private float rockPathClearance = 5f;
    [SerializeField, Min(0f)] private float rockTreeClearance = 3f;
    [SerializeField, Min(0.1f)] private float rockSpacing = 6f;
    [SerializeField, Min(0f)] private float rockEdgeMargin = 1f;
    [Tooltip("Rocks can sit on steeper ground than trees.")]
    [SerializeField, Range(5f, 85f)] private float rockMaxSlope = 60f;
    [Tooltip("0 = upright, 1 = leans fully with the ground.")]
    [SerializeField, Range(0f, 1f)] private float rockAlignToGround = 0.6f;
    [SerializeField, Range(0f, 20f)] private float rockRandomTilt = 6f;
    [SerializeField, Min(0f)] private float rockEmbedDepth = 0.2f;
    [SerializeField, Range(0f, 1f)] private float rockClusterChance = 0.3f;
    [SerializeField] private Vector2Int rockClusterSize = new Vector2Int(1, 3);
    [SerializeField, Min(0.5f)] private float rockClusterRadius = 4f;

    [Header("Barricade nets (along the path edges)")]
    [SerializeField] private GameObject netPrefab;
    [SerializeField] private bool generateNets = true;
    [SerializeField, Min(0.1f)] private float netScale = 1f;
    [Tooltip("Prefab ROOT's local axis that points up along the panel's height. Auto = the axis pointing up when the prefab stands in the scene.")]
    [SerializeField] private NetAxis netUpAxis = NetAxis.Auto;
    [Tooltip("Prefab ROOT's local axis along the panel's length. Auto = the longer remaining axis.")]
    [SerializeField] private NetAxis netLengthAxis = NetAxis.Auto;
    [Tooltip("Distance from the path edge out to the net line.")]
    [SerializeField, Min(0f)] private float netPathOffset = 1f;
    [Tooltip("Net is skipped where a tree is closer than this to the net line.")]
    [SerializeField, Min(0f)] private float netTreeClearance = 4.5f;
    [SerializeField, Min(0f)] private float netMinRunLength = 6f;
    [Tooltip("Also fence path edges that run off the edge of the map.")]
    [SerializeField] private bool fenceMapEdges = false;
    [Tooltip("No net where the ground beside the path is steeper than this (cliffs).")]
    [SerializeField, Range(10f, 90f)] private float netMaxSlope = 55f;
    [SerializeField, Range(0f, 0.2f)] private float netOverlap = 0.03f;
    [SerializeField, Min(0f)] private float netEmbedDepth = 0.05f;

    // ------------------------------------------------------------------ data
    private struct OrientedEdge { public Vector3 from, to; public Vector2 outward; }
    private struct NetPanel { public float width; public Quaternion baseFrame; public Vector3 bottomCenter, scale; }

    private sealed class Hash
    {
        private readonly Dictionary<long, List<Vector2>> cells = new Dictionary<long, List<Vector2>>();
        private readonly float size;
        public Hash(float size) { this.size = Mathf.Max(0.5f, size); }
        private long Key(int x, int z) => ((long)x << 32) ^ (uint)z;
        public void Add(float x, float z)
        {
            long k = Key(Mathf.FloorToInt(x / size), Mathf.FloorToInt(z / size));
            if (!cells.TryGetValue(k, out List<Vector2> l)) cells[k] = l = new List<Vector2>();
            l.Add(new Vector2(x, z));
        }
        public bool AnyWithin(float x, float z, float r)
        {
            int cx = Mathf.FloorToInt(x / size), cz = Mathf.FloorToInt(z / size);
            int span = Mathf.CeilToInt(r / size);
            float r2 = r * r;
            for (int i = -span; i <= span; i++)
                for (int j = -span; j <= span; j++)
                    if (cells.TryGetValue(Key(cx + i, cz + j), out List<Vector2> l))
                        for (int n = 0; n < l.Count; n++)
                        {
                            float dx = l[n].x - x, dz = l[n].y - z;
                            if (dx * dx + dz * dz < r2) return true;
                        }
            return false;
        }
    }

    private readonly List<Vector3> terrainTris = new List<Vector3>();
    private readonly List<Vector3> pathTris = new List<Vector3>();
    private readonly List<Collider> colliders = new List<Collider>();
    private readonly List<List<OrientedEdge>> outline = new List<List<OrientedEdge>>();
    private HashSet<int> pathSet = new HashSet<int>();

    private byte[] cover;          // 0 = nothing, 1 = terrain, 2 = path
    private float[] pathDist, voidDist;
    private int cols, rows;
    private float cs, originX, originZ, topY, bottomY;
    private Hash treeHash, rockHash;
    private Transform root;

    // ================================================================== entry points
    private void Start()
    {
        if (Application.isPlaying && generateOnPlay) Generate();
    }

    [ContextMenu("Generate Decorations")]
    public void Generate()
    {
        Clear();
        if (!Prepare()) return;

        BuildOutline();
        root = new GameObject("Generated Decorations").transform;
        root.SetParent(transform, false);

        System.Random rnd = new System.Random(seed);
        treeHash = new Hash(treeSpacing);
        rockHash = new Hash(rockSpacing);

        GenerateTrees(rnd);
        GenerateRocks(rnd);
        if (generateNets) GenerateNets();
    }

    [ContextMenu("Clear Decorations")]
    public void Clear()
    {
        Transform old;
        while ((old = transform.Find("Generated Decorations")) != null)
        {
            old.name += " (old)";
            Kill(old.gameObject);
        }
    }

    // ================================================================== preparation
    private bool Prepare()
    {
        if (mapMesh == null) mapMesh = GetComponent<MeshFilter>();
        if (mapMesh == null || mapMesh.sharedMesh == null)
        {
            Debug.LogError("BlenderMapDecorator: assign the map's MeshFilter.", this);
            return false;
        }

        Mesh mesh = mapMesh.sharedMesh;
        if (!mesh.isReadable)
        {
            Debug.LogError("BlenderMapDecorator: tick Read/Write on the model's import settings (Model tab).", this);
            return false;
        }

        ResolvePathSubmeshes();
        if (pathSet.Count == 0 && (extraPathMeshes == null || extraPathMeshes.Length == 0))
        {
            Debug.LogError("BlenderMapDecorator: no path found. Name the path's material slot \"" + pathMaterialKeyword +
                           "\" in Blender, or list its submesh number under Path Submeshes.", this);
            return false;
        }

        terrainTris.Clear();
        pathTris.Clear();
        colliders.Clear();

        CollectTriangles(mapMesh, pathSet, terrainTris, pathTris);
        if (extraPathMeshes != null)
            foreach (MeshFilter extra in extraPathMeshes)
            {
                if (extra == null || extra.sharedMesh == null) continue;
                if (!extra.sharedMesh.isReadable) { Debug.LogError("Tick Read/Write on " + extra.name + "'s model too.", extra); return false; }
                CollectTriangles(extra, null, null, pathTris);
            }

        if (pathTris.Count == 0) { Debug.LogError("BlenderMapDecorator: the path submesh has no triangles.", this); return false; }

        if (applyMaterials) ApplyMaterials();
        SetupColliders();
        BuildGrid();
        return true;
    }

    private void ResolvePathSubmeshes()
    {
        pathSet = new HashSet<int>();
        if (pathSubmeshes != null)
            foreach (int i in pathSubmeshes) pathSet.Add(i);
        if (pathSet.Count > 0) return;

        MeshRenderer r = mapMesh.GetComponent<MeshRenderer>();
        if (r == null || string.IsNullOrEmpty(pathMaterialKeyword)) return;
        Material[] mats = r.sharedMaterials;
        for (int i = 0; i < mats.Length; i++)
            if (mats[i] != null && mats[i].name.ToLowerInvariant().Contains(pathMaterialKeyword.ToLowerInvariant()))
                pathSet.Add(i);
    }

    private static void CollectTriangles(MeshFilter filter, HashSet<int> pathSlots, List<Vector3> terrain, List<Vector3> path)
    {
        Mesh mesh = filter.sharedMesh;
        Vector3[] verts = mesh.vertices;
        Matrix4x4 m = filter.transform.localToWorldMatrix;
        for (int i = 0; i < verts.Length; i++) verts[i] = m.MultiplyPoint3x4(verts[i]);

        for (int s = 0; s < mesh.subMeshCount; s++)
        {
            bool isPath = pathSlots == null || pathSlots.Contains(s);
            List<Vector3> target = isPath ? path : terrain;
            if (target == null) continue;
            int[] tris = mesh.GetTriangles(s);
            for (int t = 0; t < tris.Length; t += 3)
            {
                target.Add(verts[tris[t]]);
                target.Add(verts[tris[t + 1]]);
                target.Add(verts[tris[t + 2]]);
            }
        }
    }

    private void ApplyMaterials()
    {
        MeshRenderer r = mapMesh.GetComponent<MeshRenderer>();
        if (r != null)
        {
            Material[] mats = r.sharedMaterials;
            int count = mapMesh.sharedMesh.subMeshCount;
            if (mats.Length < count) System.Array.Resize(ref mats, count);
            for (int i = 0; i < count; i++)
            {
                if (pathSet.Contains(i)) { if (pathMaterial != null) mats[i] = pathMaterial; }
                else if (terrainMaterial != null) mats[i] = terrainMaterial;
            }
            r.sharedMaterials = mats;
        }

        if (pathMaterial == null || extraPathMeshes == null) return;
        foreach (MeshFilter extra in extraPathMeshes)
        {
            MeshRenderer er = extra != null ? extra.GetComponent<MeshRenderer>() : null;
            if (er == null) continue;
            Material[] mats = er.sharedMaterials;
            for (int i = 0; i < mats.Length; i++) mats[i] = pathMaterial;
            er.sharedMaterials = mats;
        }
    }

    private void SetupColliders()
    {
        void Add(MeshFilter f)
        {
            Collider c = f.GetComponent<Collider>();
            if (c == null && addColliders)
            {
                MeshCollider mc = f.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = f.sharedMesh;
                c = mc;
            }
            if (c != null) colliders.Add(c);
        }
        Add(mapMesh);
        if (extraPathMeshes != null)
            foreach (MeshFilter f in extraPathMeshes) if (f != null) Add(f);
        Physics.SyncTransforms();
    }

    // ================================================================== zone grid
    private void BuildGrid()
    {
        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
        topY = float.MinValue; bottomY = float.MaxValue;
        foreach (List<Vector3> list in new[] { terrainTris, pathTris })
            foreach (Vector3 p in list)
            {
                minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
                minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z);
                topY = Mathf.Max(topY, p.y); bottomY = Mathf.Min(bottomY, p.y);
            }
        topY += 5f;

        cs = cellSize;
        while (((maxX - minX) / cs + 6f) * ((maxZ - minZ) / cs + 6f) > 4000000f) cs *= 1.25f;
        originX = minX - cs * 2f;
        originZ = minZ - cs * 2f;
        cols = Mathf.CeilToInt((maxX - minX) / cs) + 5;
        rows = Mathf.CeilToInt((maxZ - minZ) / cs) + 5;

        cover = new byte[cols * rows];
        Rasterize(terrainTris, 1, false);
        Rasterize(pathTris, 2, true);   // path overwrites terrain

        pathDist = Chamfer(2);
        voidDist = Chamfer(0);
    }

    private void Rasterize(List<Vector3> tris, byte value, bool skipVertical)
    {
        for (int t = 0; t + 2 < tris.Count; t += 3)
        {
            Vector3 a = tris[t], b = tris[t + 1], c = tris[t + 2];
            if (skipVertical)
            {
                Vector3 n = Vector3.Cross(b - a, c - a);
                if (n.sqrMagnitude > 1e-10f && Mathf.Abs(n.normalized.y) < 0.3f) continue;
            }

            float det = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
            if (Mathf.Abs(det) < 1e-9f) continue;

            int i0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - originX) / cs));
            int i1 = Mathf.Min(cols - 1, Mathf.FloorToInt((Mathf.Max(a.x, Mathf.Max(b.x, c.x)) - originX) / cs));
            int j0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.z, Mathf.Min(b.z, c.z)) - originZ) / cs));
            int j1 = Mathf.Min(rows - 1, Mathf.FloorToInt((Mathf.Max(a.z, Mathf.Max(b.z, c.z)) - originZ) / cs));

            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    float px = originX + (i + 0.5f) * cs, pz = originZ + (j + 0.5f) * cs;
                    float l1 = ((b.z - c.z) * (px - c.x) + (c.x - b.x) * (pz - c.z)) / det;
                    float l2 = ((c.z - a.z) * (px - c.x) + (a.x - c.x) * (pz - c.z)) / det;
                    float l3 = 1f - l1 - l2;
                    const float e = -1e-4f;
                    if (l1 >= e && l2 >= e && l3 >= e) cover[j * cols + i] = value;
                }
        }
    }

    // distance (m) from each cell to the nearest cell of the given kind
    private float[] Chamfer(byte kind)
    {
        const float INF = 1e9f, D = 1.4142f;
        float[] d = new float[cols * rows];
        for (int k = 0; k < d.Length; k++) d[k] = cover[k] == kind ? 0f : INF;

        for (int j = 0; j < rows; j++)
            for (int i = 0; i < cols; i++)
            {
                int k = j * cols + i;
                float v = d[k];
                if (i > 0) v = Mathf.Min(v, d[k - 1] + 1f);
                if (j > 0)
                {
                    v = Mathf.Min(v, d[k - cols] + 1f);
                    if (i > 0) v = Mathf.Min(v, d[k - cols - 1] + D);
                    if (i < cols - 1) v = Mathf.Min(v, d[k - cols + 1] + D);
                }
                d[k] = v;
            }
        for (int j = rows - 1; j >= 0; j--)
            for (int i = cols - 1; i >= 0; i--)
            {
                int k = j * cols + i;
                float v = d[k];
                if (i < cols - 1) v = Mathf.Min(v, d[k + 1] + 1f);
                if (j < rows - 1)
                {
                    v = Mathf.Min(v, d[k + cols] + 1f);
                    if (i < cols - 1) v = Mathf.Min(v, d[k + cols + 1] + D);
                    if (i > 0) v = Mathf.Min(v, d[k + cols - 1] + D);
                }
                d[k] = v;
            }
        for (int k = 0; k < d.Length; k++) d[k] *= cs;
        return d;
    }

    private bool CellAt(float x, float z, out int idx)
    {
        int i = Mathf.FloorToInt((x - originX) / cs), j = Mathf.FloorToInt((z - originZ) / cs);
        idx = -1;
        if (i < 0 || j < 0 || i >= cols || j >= rows) return false;
        idx = j * cols + i;
        return true;
    }

    private bool SurfaceAt(float x, float z, out Vector3 point, out Vector3 normal)
    {
        point = default;
        normal = Vector3.up;
        Ray ray = new Ray(new Vector3(x, topY, z), Vector3.down);
        float best = float.MaxValue;
        bool found = false;
        foreach (Collider c in colliders)
            if (c.Raycast(ray, out RaycastHit hit, topY - bottomY + 10f) && hit.distance < best)
            {
                best = hit.distance;
                point = hit.point;
                normal = hit.normal;
                found = true;
            }
        return found;
    }

    /// <summary>A spot on terrain (not path), away from the path and map edge, on gentle enough ground.</summary>
    private bool TerrainSpot(float x, float z, float pathClear, float edgeClear, float maxSlope, out Vector3 point, out Vector3 normal)
    {
        point = default;
        normal = Vector3.up;
        if (!CellAt(x, z, out int idx)) return false;
        if (cover[idx] != 1 || pathDist[idx] < pathClear || voidDist[idx] < edgeClear) return false;
        if (!SurfaceAt(x, z, out point, out normal)) return false;
        return Vector3.Angle(Vector3.up, normal) <= maxSlope;
    }

    // ================================================================== path outline (for nets + tree bundles)
    private void BuildOutline()
    {
        outline.Clear();

        // weld vertices by position so the boundary survives Blender's split vertices
        Dictionary<Vector3Int, int> ids = new Dictionary<Vector3Int, int>();
        List<Vector3> pos = new List<Vector3>();
        int Id(Vector3 p)
        {
            Vector3Int q = new Vector3Int(Mathf.RoundToInt(p.x * 100f), Mathf.RoundToInt(p.y * 100f), Mathf.RoundToInt(p.z * 100f));
            if (!ids.TryGetValue(q, out int id)) { id = pos.Count; ids[q] = id; pos.Add(p); }
            return id;
        }

        Dictionary<ulong, int> counts = new Dictionary<ulong, int>();
        Dictionary<ulong, Vector3> opposite = new Dictionary<ulong, Vector3>();
        void Edge(int a, int b, Vector3 other)
        {
            ulong key = a < b ? ((ulong)a << 32) | (uint)b : ((ulong)b << 32) | (uint)a;
            counts.TryGetValue(key, out int n);
            counts[key] = n + 1;
            opposite[key] = other;
        }

        for (int t = 0; t + 2 < pathTris.Count; t += 3)
        {
            int a = Id(pathTris[t]), b = Id(pathTris[t + 1]), c = Id(pathTris[t + 2]);
            if (a == b || b == c || a == c) continue;
            Edge(a, b, pathTris[t + 2]);
            Edge(b, c, pathTris[t]);
            Edge(c, a, pathTris[t + 1]);
        }

        List<(int a, int b)> edges = new List<(int, int)>();
        Dictionary<int, List<int>> at = new Dictionary<int, List<int>>();
        List<Vector3> opp = new List<Vector3>();
        foreach (KeyValuePair<ulong, int> kv in counts)
        {
            if (kv.Value != 1) continue;
            int a = (int)(kv.Key >> 32), b = (int)(kv.Key & 0xFFFFFFFF);
            int e = edges.Count;
            edges.Add((a, b));
            opp.Add(opposite[kv.Key]);
            if (!at.TryGetValue(a, out List<int> la)) at[a] = la = new List<int>();
            if (!at.TryGetValue(b, out List<int> lb)) at[b] = lb = new List<int>();
            la.Add(e);
            lb.Add(e);
        }

        bool[] used = new bool[edges.Count];

        OrientedEdge Make(int e, int fromVertex)
        {
            int to = edges[e].a == fromVertex ? edges[e].b : edges[e].a;
            Vector3 f = pos[fromVertex], t = pos[to];
            Vector2 dir = new Vector2(t.x - f.x, t.z - f.z);
            Vector2 perp = dir.sqrMagnitude > 1e-8f ? new Vector2(-dir.y, dir.x).normalized : Vector2.zero;
            Vector2 toOpp = new Vector2(opp[e].x - f.x, opp[e].z - f.z);
            if (Vector2.Dot(perp, toOpp) > 0f) perp = -perp;   // point AWAY from the path
            return new OrientedEdge { from = f, to = t, outward = perp };
        }

        void Walk(int startEdge, int startVertex)
        {
            List<OrientedEdge> chain = new List<OrientedEdge>();
            int e = startEdge, v = startVertex;
            while (e >= 0 && !used[e])
            {
                used[e] = true;
                OrientedEdge oe = Make(e, v);
                chain.Add(oe);
                v = edges[e].a == v ? edges[e].b : edges[e].a;
                e = -1;
                foreach (int next in at[v]) if (!used[next]) { e = next; break; }
            }
            if (chain.Count > 0) outline.Add(chain);
        }

        // open chains first (start at a dead end), then loops
        foreach (KeyValuePair<int, List<int>> kv in at)
            if (kv.Value.Count == 1 && !used[kv.Value[0]]) Walk(kv.Value[0], kv.Key);
        for (int e = 0; e < edges.Count; e++)
            if (!used[e]) Walk(e, edges[e].a);
    }

    // ================================================================== trees
    private void GenerateTrees(System.Random rnd)
    {
        if (treePrefab == null || treeCount <= 0) return;
        Transform parent = new GameObject("Trees").transform;
        parent.SetParent(root, false);

        int placed = 0;
        Vector3 baseScale = treePrefab.transform.localScale;
        if (registerNpcBlockers && Application.isPlaying) NPCRideField.ClearPendingBlockers();

        bool TryTree(float x, float z, float spacing)
        {
            if (placed >= treeCount) return false;
            if (!TerrainSpot(x, z, treePathClearance, treeEdgeMargin, treeMaxSlope, out Vector3 p, out _)) return false;
            if (treeHash.AnyWithin(x, z, spacing)) return false;

            GameObject tree = Spawn(treePrefab, parent);
            if (tree == null) return false;
            tree.transform.position = p;
            tree.transform.rotation = Quaternion.Euler(0f, Rand(rnd, 0f, 360f), 0f);
            tree.transform.localScale = baseScale * Rand(rnd, treeScaleRange.x, treeScaleRange.y);
            AlignBottom(tree, p, treeEmbedDepth);
            tree.name = "Tree " + (placed + 1).ToString("000");

            Obstacle obstacle = tree.GetComponent<Obstacle>();
            if (!treesAreObstacles)
            {
                if (obstacle != null) obstacle.enabled = false;
            }
            else if (tree.GetComponentInChildren<Collider>() == null)
            {
                CapsuleCollider cc = tree.AddComponent<CapsuleCollider>();
                Vector3 s = tree.transform.lossyScale;
                cc.height = treeColliderHeight / Mathf.Max(0.001f, Mathf.Abs(s.y));
                cc.radius = treeColliderRadius / Mathf.Max(0.001f, Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.z)));
                cc.center = tree.transform.InverseTransformPoint(p + Vector3.up * treeColliderHeight * 0.5f);
            }

            if (registerNpcBlockers && Application.isPlaying) NPCRideField.RegisterBlocker(p, treeColliderRadius);
            treeHash.Add(x, z);
            placed++;
            return true;
        }

        void Bundle(float cx, float cz, float radius)
        {
            int target = rnd.Next(Mathf.Min(treeBundleSize.x, treeBundleSize.y), Mathf.Max(treeBundleSize.x, treeBundleSize.y) + 1);
            float aspect = Rand(rnd, 0.6f, 1.6f);
            for (int a = 0, made = 0; a < target * 12 && made < target && placed < treeCount; a++)
            {
                float ang = Rand(rnd, 0f, Mathf.PI * 2f);
                float dist = Mathf.Sqrt((float)rnd.NextDouble()) * radius;
                if (TryTree(cx + Mathf.Cos(ang) * dist * aspect, cz + Mathf.Sin(ang) * dist / aspect, treeBundleSpacing)) made++;
            }
        }

        // bundles lining the path edges
        if (bundlesAlongPath)
            foreach (List<OrientedEdge> chain in outline)
            {
                float acc = 0f, next = Rand(rnd, 0f, bundleGap.y);
                foreach (OrientedEdge e in chain)
                {
                    float len = Vector3.Distance(e.from, e.to);
                    while (len > 0.001f && acc + len >= next && placed < treeCount)
                    {
                        Vector3 p = Vector3.Lerp(e.from, e.to, (next - acc) / len);
                        float radius = Rand(rnd, treeBundleRadius.x, treeBundleRadius.y);
                        float off = treePathClearance + 0.5f + radius * Rand(rnd, 0.7f, 1f);
                        if (rnd.NextDouble() >= bundleSkipChance)
                            Bundle(p.x + e.outward.x * off, p.z + e.outward.y * off, radius);
                        next += Rand(rnd, bundleGap.x, bundleGap.y);
                    }
                    acc += len;
                }
            }

        // patchy forest across the open terrain
        float threshold = Mathf.Lerp(0.65f, 0.25f, forestDensity);
        float spanX = cols * cs, spanZ = rows * cs;
        for (int a = 0; a < treeCount * 40 && placed < treeCount; a++)
        {
            float x = originX + Rand(rnd, 0f, spanX), z = originZ + Rand(rnd, 0f, spanZ);
            float forest = Mathf.PerlinNoise(x * 0.02f + seed * 0.17f, z * 0.02f - seed * 0.41f);
            if (forest >= threshold) TryTree(x, z, treeSpacing);
        }
    }

    // ================================================================== rocks
    private void GenerateRocks(System.Random rnd)
    {
        if (rockCount <= 0 || rockPrefabs == null) return;
        List<GameObject> prefabs = new List<GameObject>();
        foreach (GameObject g in rockPrefabs) if (g != null) prefabs.Add(g);
        if (prefabs.Count == 0) return;

        Transform parent = new GameObject("Rocks").transform;
        parent.SetParent(root, false);
        int placed = 0;

        bool TryRock(float x, float z, float spacing, float sizeMul)
        {
            if (placed >= rockCount) return false;
            if (!TerrainSpot(x, z, rockPathClearance, rockEdgeMargin, rockMaxSlope, out Vector3 p, out Vector3 n)) return false;
            if (treeHash.AnyWithin(x, z, rockTreeClearance) || rockHash.AnyWithin(x, z, spacing)) return false;

            GameObject prefab = prefabs[rnd.Next(prefabs.Count)];
            GameObject rock = Spawn(prefab, parent);
            if (rock == null) return false;

            float scale = Rand(rnd, rockScaleRange.x, rockScaleRange.y) * sizeMul;
            Vector3 up = Vector3.Slerp(Vector3.up, n, rockAlignToGround);
            Quaternion turn = Quaternion.Euler(Rand(rnd, -rockRandomTilt, rockRandomTilt), Rand(rnd, 0f, 360f), Rand(rnd, -rockRandomTilt, rockRandomTilt));
            rock.transform.rotation = Quaternion.FromToRotation(Vector3.up, up) * turn * prefab.transform.rotation;
            rock.transform.localScale = prefab.transform.localScale * scale;
            rock.transform.position = p;
            AlignBottom(rock, p, rockEmbedDepth * scale);
            rock.name = "Rock " + (placed + 1).ToString("000");

            rockHash.Add(x, z);
            placed++;
            return true;
        }

        float spanX = cols * cs, spanZ = rows * cs;
        for (int a = 0; a < rockCount * 40 && placed < rockCount; a++)
        {
            float x = originX + Rand(rnd, 0f, spanX), z = originZ + Rand(rnd, 0f, spanZ);
            if (!TryRock(x, z, rockSpacing, 1f) || rnd.NextDouble() >= rockClusterChance) continue;

            int extra = rnd.Next(Mathf.Min(rockClusterSize.x, rockClusterSize.y), Mathf.Max(rockClusterSize.x, rockClusterSize.y) + 1);
            for (int e = 0; e < extra && placed < rockCount; e++)
                for (int tries = 0; tries < 8; tries++)
                {
                    float ang = Rand(rnd, 0f, Mathf.PI * 2f), dist = Rand(rnd, 1f, rockClusterRadius);
                    if (TryRock(x + Mathf.Cos(ang) * dist, z + Mathf.Sin(ang) * dist, rockSpacing * 0.3f, Rand(rnd, 0.4f, 0.8f))) break;
                }
        }
    }

    // ================================================================== nets
    private void GenerateNets()
    {
        if (netPrefab == null) return;
        if (!MeasureNetPanel(out NetPanel panel))
        {
            Debug.LogWarning("BlenderMapDecorator: could not measure the net prefab (it needs a Renderer).", this);
            return;
        }

        Transform parent = new GameObject("Nets").transform;
        parent.SetParent(root, false);
        float chord = panel.width * (1f - netOverlap);
        const float step = 0.25f;
        int number = 0;

        foreach (List<OrientedEdge> chain in outline)
        {
            // fine points along the edge, pushed out from the path and snapped to the ground
            List<Vector3> pts = new List<Vector3>();
            List<bool> ok = new List<bool>();
            foreach (OrientedEdge e in chain)
            {
                float len = Vector3.Distance(e.from, e.to);
                int n = Mathf.Max(1, Mathf.CeilToInt(len / step));
                for (int i = 0; i < n; i++)
                {
                    Vector3 p = Vector3.Lerp(e.from, e.to, i / (float)n);
                    p.x += e.outward.x * netPathOffset;
                    p.z += e.outward.y * netPathOffset;

                    bool valid = false;
                    if (CellAt(p.x, p.z, out int idx))
                    {
                        byte zone = cover[idx];
                        valid = zone == 1 || (zone == 0 && fenceMapEdges);   // never fence across another path
                    }
                    if (valid && SurfaceAt(p.x, p.z, out Vector3 ground, out Vector3 normal))
                    {
                        p = ground;
                        if (Vector3.Angle(Vector3.up, normal) > netMaxSlope) valid = false;
                    }
                    if (valid && treeHash.AnyWithin(p.x, p.z, netTreeClearance)) valid = false;

                    pts.Add(p);
                    ok.Add(valid);
                }
            }

            // split into open stretches and fill each with end-to-end panels
            int s = 0;
            while (s < pts.Count)
            {
                if (!ok[s]) { s++; continue; }
                int e = s;
                while (e + 1 < pts.Count && ok[e + 1]) e++;
                if ((e - s) * step >= netMinRunLength) PlaceRun(parent, panel, pts, s, e, chord, ref number);
                s = e + 1;
            }
        }
    }

    private void PlaceRun(Transform parent, NetPanel panel, List<Vector3> pts, int s, int e, float chord, ref int number)
    {
        Vector3 a = pts[s];
        int j = s + 1;
        while (j <= e)
        {
            if (Vector3.Distance(pts[j], a) < chord) { j++; continue; }

            Vector3 lo = pts[j - 1], hi = pts[j];
            for (int i = 0; i < 10; i++)
            {
                Vector3 mid = (lo + hi) * 0.5f;
                if (Vector3.Distance(mid, a) < chord) lo = mid; else hi = mid;
            }
            Vector3 b = (lo + hi) * 0.5f;
            PlaceNetPanel(parent, panel, a, b, ++number);
            a = b;
        }
    }

    private void PlaceNetPanel(Transform parent, NetPanel panel, Vector3 a, Vector3 b, int number)
    {
        Vector3 along = b - a;
        if (along.sqrMagnitude < 1e-6f) return;

        Quaternion target = Quaternion.LookRotation(along.normalized, Vector3.up);
        Quaternion rotation = target * Quaternion.Inverse(panel.baseFrame);
        Vector3 panelUp = target * Vector3.up;
        Vector3 position = (a + b) * 0.5f - panelUp * netEmbedDepth - rotation * panel.bottomCenter;

        GameObject net = Spawn(netPrefab, parent);
        if (net == null) return;
        net.transform.SetPositionAndRotation(position, rotation);
        net.transform.localScale = panel.scale;
        net.name = "Net " + number.ToString("000");
    }

    private static Vector3 AxisVector(NetAxis axis)
    {
        switch (axis)
        {
            case NetAxis.PlusX: return Vector3.right;
            case NetAxis.MinusX: return Vector3.left;
            case NetAxis.PlusY: return Vector3.up;
            case NetAxis.MinusY: return Vector3.down;
            case NetAxis.PlusZ: return Vector3.forward;
            case NetAxis.MinusZ: return Vector3.back;
            default: return Vector3.zero;
        }
    }

    private static Vector3 SnapToAxis(Vector3 v)
    {
        float ax = Mathf.Abs(v.x), ay = Mathf.Abs(v.y), az = Mathf.Abs(v.z);
        if (ax >= ay && ax >= az) return new Vector3(Mathf.Sign(v.x), 0f, 0f);
        if (ay >= az) return new Vector3(0f, Mathf.Sign(v.y), 0f);
        return new Vector3(0f, 0f, Mathf.Sign(v.z));
    }

    private static int AxisIndex(Vector3 axis) => Mathf.Abs(axis.x) > 0.5f ? 0 : (Mathf.Abs(axis.y) > 0.5f ? 1 : 2);

    // Same measuring approach as ProceduralSlopeGenerator: works out the panel's length/height in the prefab root's own space.
    private bool MeasureNetPanel(out NetPanel panel)
    {
        panel = default;
        GameObject probe = Spawn(netPrefab, null);
        if (probe == null) return false;

        Transform r = probe.transform;
        r.SetPositionAndRotation(Vector3.zero, netPrefab.transform.rotation);
        r.localScale = netPrefab.transform.localScale * netScale;

        bool any = false;
        Vector3 min = Vector3.zero, max = Vector3.zero;
        foreach (MeshFilter filter in probe.GetComponentsInChildren<MeshFilter>())
        {
            if (filter.sharedMesh == null) continue;
            Matrix4x4 toRoot = r.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            Bounds bb = filter.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = bb.center + new Vector3((i & 1) == 0 ? -bb.extents.x : bb.extents.x,
                    (i & 2) == 0 ? -bb.extents.y : bb.extents.y, (i & 4) == 0 ? -bb.extents.z : bb.extents.z);
                Vector3 p = toRoot.MultiplyPoint3x4(corner);
                if (!any) { min = max = p; any = true; }
                else { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
            }
        }

        bool ok = false;
        if (any)
        {
            Vector3 scale = r.localScale, center = (min + max) * 0.5f, size = max - min;

            Vector3 up = netUpAxis != NetAxis.Auto ? AxisVector(netUpAxis) : SnapToAxis(Quaternion.Inverse(r.rotation) * Vector3.up);
            int upIndex = AxisIndex(up);

            Vector3 length = AxisVector(netLengthAxis);
            if (netLengthAxis == NetAxis.Auto)
            {
                int best = -1;
                float bestSize = -1f;
                for (int i = 0; i < 3; i++)
                {
                    if (i == upIndex) continue;
                    float scaled = size[i] * Mathf.Abs(scale[i]);
                    if (scaled > bestSize) { bestSize = scaled; best = i; }
                }
                length = best == 0 ? Vector3.right : (best == 1 ? Vector3.up : Vector3.forward);
            }
            int lengthIndex = AxisIndex(length);

            if (lengthIndex != upIndex)
            {
                panel.width = size[lengthIndex] * Mathf.Abs(scale[lengthIndex]);
                panel.baseFrame = Quaternion.LookRotation(length, up);
                panel.scale = scale;
                panel.bottomCenter = Vector3.Scale(center - up * (size[upIndex] * 0.5f), scale);
                ok = panel.width > 0.01f;
            }
            else Debug.LogWarning("BlenderMapDecorator: Net Up Axis and Net Length Axis are the same axis.", this);
        }

        Kill(probe);
        return ok;
    }

    // ================================================================== helpers
    private static float Rand(System.Random rnd, float min, float max)
    {
        if (max < min) { float t = min; min = max; max = t; }
        return min + (float)rnd.NextDouble() * (max - min);
    }

    private static GameObject Spawn(GameObject prefab, Transform parent)
    {
#if UNITY_EDITOR
        if (!Application.isPlaying) return UnityEditor.PrefabUtility.InstantiatePrefab(prefab, parent) as GameObject;
#endif
        return Instantiate(prefab, parent);
    }

    private static void Kill(GameObject go)
    {
        if (go == null) return;
        go.SetActive(false);
        if (Application.isPlaying) Destroy(go); else DestroyImmediate(go);
    }

    private static void AlignBottom(GameObject obj, Vector3 ground, float embed)
    {
        Renderer[] rs = obj.GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) return;
        Bounds b = rs[0].bounds;
        for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
        obj.transform.position += Vector3.up * (ground.y - b.min.y - embed);
    }

    // Scene-view guide: the path edge the nets follow (yellow) and which way is "outside" (cyan ticks).
    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        foreach (List<OrientedEdge> chain in outline)
            foreach (OrientedEdge e in chain)
            {
                Gizmos.DrawLine(e.from + Vector3.up * 0.3f, e.to + Vector3.up * 0.3f);
                Vector3 mid = (e.from + e.to) * 0.5f + Vector3.up * 0.3f;
                Gizmos.color = Color.cyan;
                Gizmos.DrawLine(mid, mid + new Vector3(e.outward.x, 0f, e.outward.y));
                Gizmos.color = Color.yellow;
            }
    }
}
