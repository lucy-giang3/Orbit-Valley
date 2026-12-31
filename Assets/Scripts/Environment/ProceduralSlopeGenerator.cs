using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Builds a rideable, noise-shaped downhill surface as a mesh.
///
/// Terrain layers (all added on top of the base downhill gradient):
///   Boundary walls : tall, steep ridges around the map edge (unreachable).
///   Boundary masses: flat-topped side features fused into the map edge. The center stays open.
///   Hills          : small/medium mounds shaped like kickers so they work as jump ramps.
///   Bumps          : tiny moguls roughly the size of the player, clustered into patches.
///   Trees          : ground-level bundles along lane edges and in open areas, always outside the lanes.
///
/// Paths are generated FIRST as width-varied rideable lanes. Trees and boundary masses stay clear
/// of them; small hills and bumps are allowed along the lanes.
/// </summary>
[ExecuteAlways]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider))]
public class ProceduralSlopeGenerator : MonoBehaviour
{
    [Header("Slope shape")]
    [SerializeField, Min(20f)] protected float width = 180f;
    [SerializeField, Min(20f)] protected float length = 420f;
    [SerializeField, Min(1f)] private float verticalDrop = 120f;
    [Tooltip("Meters between mesh vertices. Bumps are player-sized, so keep this at or below ~0.75. Lower = finer detail but a heavier mesh/collider.")]
    [SerializeField, Min(0.25f)] private float vertexSpacing = 0.75f;
    [SerializeField] protected int seed = 1234;
    [SerializeField] private bool regenerateOnValidate = true;
    [Tooltip("Mark this generated terrain GameObject as an Occluder Static for Unity's baked occlusion culling.")]
    [SerializeField] private bool markTerrainAsOccluderStatic = true;

    [Header("Player scale")]
    [Tooltip("Approximate radius/size of the player in meters. Bumps are sized relative to this.")]
    [SerializeField, Min(0.1f)] private float playerSize = 1f;

    [Header("Surface variation")]
    [SerializeField, Min(0f)] protected float noiseAmplitude = 1.5f;
    [SerializeField, Min(0.001f)] private float noiseScale = 0.025f;

    [Header("Variable slope steepness")]
    [Tooltip("How much the downhill grade rises and eases along the run. Keep below 1 so the slope always descends.")]
    [SerializeField, Range(0f, 0.8f)] private float steepnessVariation = 0.35f;
    [SerializeField, Min(40f)] private float steepnessWavelength = 180f;

    [Header("Boundary walls")]
    [SerializeField, Min(0f)] private float boundaryHeight = 30f;
    [Tooltip("Width of the raised outer flank, measured in from each side of the map.")]
    [SerializeField, Min(2f)] protected float boundaryWidth = 16f;
    [Tooltip("Additional broad shoulder width that makes the side boundaries read as distant mountain slopes.")]
    [SerializeField, Min(0f)] private float sideRidgeShoulder = 34f;
    [Tooltip("Gentle irregularity along the side ridge so it does not form a straight wall.")]
    [SerializeField, Range(0f, 0.5f)] private float sideRidgeVariation = 0.18f;
    [SerializeField] private bool wallAtTopEnd = true;
    [SerializeField] private bool wallAtBottomEnd = true;

    [Header("Flat runout")]
    [Tooltip("The bottom section reserved for the open, flat stopping area, including its transition.")]
    [SerializeField, Min(10f)] protected float runoutLength = 80f;
    [SerializeField, Min(1f)] protected float runoutTransitionLength = 30f;

    [Header("Boundary landmasses (slope edges only)")]
    [Tooltip("How many masses are distributed along the left and right boundaries (min, max).")]
    [SerializeField] private Vector2Int sideLandmassCount = new Vector2Int(7, 10);
    [SerializeField] private Vector2 sideLandmassRadius = new Vector2(22f, 30f);

    [Header("Boundary mass shape")]
    [SerializeField, Min(0f)] private float landmassHeight = 20f;
    [Tooltip("Fraction of the radius that stays flat at full height.")]
    [SerializeField, Range(0.3f, 0.92f)] private float landmassPlateau = 0.82f;
    [Tooltip("Trees on each landmass plateau (scaled by its area). Kept low so most trees stand at ground level.")]
    [SerializeField, Min(0)] private int landmassTopTrees = 3;
    [SerializeField, Min(0f)] private float minimumFeatureSpacing = 12f;

    [Header("Hills (rideable, jump ramps)")]
    [SerializeField, Min(0)] protected int hillCount = 14;
    [Tooltip("Hill size range (meters, along the slope). Sizes are skewed toward the small end.")]
    [SerializeField] private Vector2 hillRadius = new Vector2(5f, 24f);
    [Tooltip("Global multiplier on hill heights.")]
    [SerializeField, Min(0.1f)] private float hillHeightScale = 1f;
    [Tooltip("Relative chance of each hill type: kicker (sharp-lip ramp), mound (round), roller (long ridge across the slope), table (flat-top jump), whoops (series of small rollers).")]
    [SerializeField] private Vector4 hillTypeWeights = new Vector4(3f, 2f, 2f, 1.5f);
    [SerializeField, Min(0f)] private float whoopsWeight = 1.5f;
    [Tooltip("Chance a hill is placed on a path (as a jump) instead of off to the side.")]
    [SerializeField, Range(0f, 1f)] private float hillOnPathChance = 0.7f;

    [Header("Bumps (tiny, about player-sized)")]
    [SerializeField, Min(0)] protected int bumpCount = 600;
    [Tooltip("Bump radius = playerSize * this range.")]
    [SerializeField] private Vector2 bumpRadiusScale = new Vector2(0.8f, 1.4f);
    [Tooltip("Bump height = playerSize * this range.")]
    [SerializeField] private Vector2 bumpHeightScale = new Vector2(0.2f, 0.45f);

    [Header("Paths (guaranteed rideable lanes)")]
    [SerializeField, Range(1, 5)] protected int pathCount = 3;
    [SerializeField, Min(1f)] private float pathHalfWidth = 7f;
    [Tooltip("Each run gets a deterministic half-width multiplier from this range.")]
    [SerializeField] private Vector2 pathWidthScaleRange = new Vector2(0.7f, 1.4f);
    [Tooltip("Extra space kept between a lane's edge and any landmass.")]
    [SerializeField, Min(0f)] private float pathLandmassClearance = 4f;
    [SerializeField, Min(0f)] private float pathWander = 12f;
    [Tooltip("Depth of the shallow lowered channel along each ride path.")]
    [SerializeField, Min(0f)] protected float pathIndentDepth = 0.45f;
    [Tooltip("Soft transition width at each path edge.")]
    [SerializeField, Min(0.1f)] private float pathShoulderWidth = 2f;

    [Header("Trees")]
    [SerializeField] private GameObject treePrefab;
    [Tooltip("Maximum total trees across bundles, landmass tops and forest fill.")]
    [SerializeField, Min(0)] protected int treeCount = 600;
    [Tooltip("Spacing for scattered forest trees.")]
    [SerializeField, Min(0.1f)] private float treeSpacing = 7f;
    [Tooltip("Spacing inside a tree bundle (tight clumps).")]
    [SerializeField, Min(0.1f)] private float treeBundleSpacing = 2.8f;
    [Tooltip("Trees per bundle (min, max).")]
    [SerializeField] private Vector2Int treeBundleSize = new Vector2Int(6, 14);
    [Tooltip("Radius of a bundle in meters (min, max).")]
    [SerializeField] private Vector2 treeBundleRadius = new Vector2(4f, 9f);
    [Tooltip("Tree-free space between a lane's edge and its tree bundles.")]
    [SerializeField, Min(0f)] protected float treePathClearance = 2.5f;
    [Tooltip("How much of the open ground gets scattered forest. 0 = none, 1 = lots.")]
    [SerializeField, Range(0f, 1f)] private float forestDensity = 0.6f;
    [Tooltip("Extra bundles dropped at random across open ground-level terrain.")]
    [SerializeField, Min(0)] private int meadowBundleCount = 16;
    [Tooltip("Chance a bundle is skipped along a lane edge (leaves openings between bundles).")]
    [SerializeField, Range(0f, 0.6f)] private float treeBeltGapChance = 0.25f;
    [SerializeField, Min(0f)] protected float treeEdgeMargin = 4f;
    [SerializeField, Min(0f)] private float treeMaxHillSlope = 0.3f;
    [SerializeField, Min(0f)] private float treeGroundEmbedDepth = 0.15f;
    [SerializeField] private Vector2 treeScaleRange = new Vector2(0.8f, 1.35f);
    [SerializeField] private bool addTreeColliders = false;
    [SerializeField, Min(0.1f)] private float treeColliderHeight = 8f;
    [SerializeField, Min(0.1f)] private float treeColliderRadius = 0.8f;
    [Tooltip("In Play mode, only instantiate trees visible to the gameplay camera.")]
    [SerializeField] protected bool cullTreesByCamera = true;
    [SerializeField, Min(0.05f)] private float treeCullInterval = 0.25f;
    [Tooltip("Extra viewport margin used to preload trees just before they enter view.")]
    [SerializeField, Range(0f, 0.5f)] private float treeSpawnViewportPadding = 0.15f;
    [Tooltip("Trees remain loaded slightly beyond the view to prevent popping.")]
    [SerializeField, Range(0f, 1f)] private float treeDespawnViewportPadding = 0.35f;
    [SerializeField, Min(10f)] private float treeViewDistance = 160f;

    [Header("Rocks (random, never on paths)")]
    [Tooltip("Assign your rock prefabs. One is picked at random for each rock.")]
    [SerializeField] private GameObject[] rockPrefabs;
    [Tooltip("Maximum total rocks, including cluster members.")]
    [SerializeField, Min(0)] private int rockCount = 120;
    [SerializeField] private Vector2 rockScaleRange = new Vector2(0.8f, 1.8f);
    [Tooltip("Minimum distance from a lane's edge to a rock.")]
    [SerializeField, Min(0f)] private float rockPathClearance = 5f;
    [Tooltip("Minimum distance from any tree to a rock.")]
    [SerializeField, Min(0f)] private float rockTreeClearance = 3f;
    [Tooltip("Minimum distance between two lone rocks.")]
    [SerializeField, Min(0.1f)] private float rockSpacing = 6f;
    [SerializeField, Min(0f)] private float rockEdgeMargin = 1f;
    [Tooltip("Rocks are not placed on terrain steeper than this.")]
    [SerializeField, Min(0f)] private float rockMaxSlope = 0.8f;
    [Tooltip("0 = rocks stay upright, 1 = rocks lean fully with the ground.")]
    [SerializeField, Range(0f, 1f)] private float rockAlignToGround = 0.6f;
    [Tooltip("Random extra lean in degrees.")]
    [SerializeField, Range(0f, 20f)] private float rockRandomTilt = 6f;
    [Tooltip("How far (meters, before scaling) rocks sink into the snow.")]
    [SerializeField, Min(0f)] private float rockEmbedDepth = 0.2f;
    [Tooltip("Chance a rock spawns with a few smaller rocks beside it.")]
    [SerializeField, Range(0f, 1f)] private float rockClusterChance = 0.3f;
    [SerializeField] private Vector2Int rockClusterSize = new Vector2Int(1, 3);
    [SerializeField, Min(0.5f)] private float rockClusterRadius = 4f;

    public enum NetAxis { Auto, PlusX, MinusX, PlusY, MinusY, PlusZ, MinusZ }

    [Header("Slope nets (fence along lane edges, only where there are no trees)")]
    [Tooltip("The single net panel prefab.")]
    [SerializeField] private GameObject netPrefab;
    [SerializeField] private bool generateNets = true;
    [Tooltip("Uniform scale multiplier for each panel (panel length is measured automatically).")]
    [SerializeField, Min(0.1f)] private float netScale = 1f;
    [Tooltip("The prefab ROOT's local axis that points up along the panel's height. Auto uses the axis that points up when the prefab sits in the scene. Set it by hand if the nets look rolled over or lying flat.")]
    [SerializeField] private NetAxis netUpAxis = NetAxis.Auto;
    [Tooltip("The prefab ROOT's local axis that runs along the panel's length. Auto picks the longer of the two remaining axes.")]
    [SerializeField] private NetAxis netLengthAxis = NetAxis.Auto;
    [Tooltip("Distance from the lane edge to the net line.")]
    [SerializeField, Min(0f)] private float netPathOffset = 1f;
    [Tooltip("Net is skipped wherever a tree is closer than this to the net line.")]
    [SerializeField, Min(0f)] private float netTreeClearance = 4.5f;
    [Tooltip("Shortest stretch of net worth building (meters).")]
    [SerializeField, Min(0f)] private float netMinRunLength = 6f;
    [Tooltip("Shortens each stretch at both ends so nets don't touch tree bundles.")]
    [SerializeField, Min(0f)] private float netEndInset = 0.5f;
    [Tooltip("Panels overlap by this fraction of their length so no gaps show on curves.")]
    [SerializeField, Range(0f, 0.2f)] private float netOverlap = 0.03f;
    [SerializeField, Min(0f)] private float netGroundEmbedDepth = 0.05f;

    [Header("Appearance")]
    [SerializeField] private Material snowMaterial;
    [Tooltip("Optional material assigned to the path submesh. Leave empty to use the snow material for both.")]
    [SerializeField] private Material pathMaterial;

    private const float PathSampleSpacing = 2f;
    private const int MaxVertices = 700000;

    private bool isValidating;
    private bool pendingDelayedRegenerate;

    private MeshFilter meshFilter;
    private MeshCollider meshCollider;
    private Material fallbackSnowMaterial;

    private readonly List<Landmass> landmasses = new List<Landmass>();
    private readonly List<Feature> hills = new List<Feature>();
    private readonly List<Bump> bumps = new List<Bump>();
    private float[] pathHalfWidths;
    private List<int>[] bumpCells;
    private int bumpCols;
    private int bumpRows;
    private float bumpCellSize = 6f;
    private float[][] pathTables;
    private readonly List<TreePlacement> treePlacements = new List<TreePlacement>();
    private readonly List<Vector2> treeXZ = new List<Vector2>();
    private readonly Dictionary<int, GameObject> visibleTrees = new Dictionary<int, GameObject>();
    private readonly Stack<GameObject> pooledTrees = new Stack<GameObject>();
    private Transform generatedTreesRoot;
    private float nextTreeCullTime;
    private Camera broadcastView;

    private struct NetPanel
    {
        public float width;
        public Quaternion baseFrame;      // frame built from the root-local length axis (forward) and up axis (up)
        public Vector3 bottomCenter;      // bottom-middle of the panel in root-local space, already scaled
        public Vector3 scale;
    }

    private struct TreePlacement
    {
        public float x, z, yaw, scale;
        public Vector3 baseScale;
        public Vector3 groundPoint;
    }

    private sealed class Landmass
    {
        public readonly List<Feature> parts = new List<Feature>();
        public readonly List<Feature> cores = new List<Feature>();
        public float minX, maxX, minZ, maxZ, cx, cz, boundR;
    }

    private struct Feature
    {
        public float x, z, radiusX, radiusZ, height, shapeSeed;
        public float cos, sin, reach, downhillScale, plateau;
    }

    private struct Bump
    {
        public float x, z, radius, height;
    }

    // ------------------------------------------------------------------ lifecycle

    private void OnEnable()
    {
        GenerateSlope();
    }

    private void OnValidate()
    {
        if (!isActiveAndEnabled || !regenerateOnValidate)
            return;

#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            if (!pendingDelayedRegenerate)
            {
                pendingDelayedRegenerate = true;
                UnityEditor.EditorApplication.delayCall += RunDelayedRegenerate;
            }
            return;
        }
#endif

        GenerateSlope();
    }

#if UNITY_EDITOR
    private void RunDelayedRegenerate()
    {
        pendingDelayedRegenerate = false;
        if (this == null || !isActiveAndEnabled || !regenerateOnValidate || Application.isPlaying)
            return;

        isValidating = true;
        try
        {
            GenerateSlope();
        }
        finally
        {
            isValidating = false;
        }
    }
#endif

    // Refresh on the same frame as a cut, then track the moving shot at the normal rate.
    public void SetBroadcastView(Camera view)
    {
        broadcastView = view;
        if (Application.isPlaying && cullTreesByCamera) CullTreesToCameraView();
    }

    private void LateUpdate()
    {
        if (!Application.isPlaying || PauseMenu.IsPaused || !cullTreesByCamera || treePlacements.Count == 0
            || Time.unscaledTime < nextTreeCullTime)
            return;

        nextTreeCullTime = Time.unscaledTime + (Application.platform == RuntimePlatform.WebGLPlayer
            ? Mathf.Max(.15f, treeCullInterval) : treeCullInterval);
        CullTreesToCameraView();
    }

    [ContextMenu("Regenerate Slope")]
    public void GenerateSlope()
    {
#if UNITY_EDITOR
        if (!Application.isPlaying && markTerrainAsOccluderStatic)
        {
            UnityEditor.StaticEditorFlags flags = UnityEditor.GameObjectUtility.GetStaticEditorFlags(gameObject);
            flags |= UnityEditor.StaticEditorFlags.OccluderStatic;
            UnityEditor.GameObjectUtility.SetStaticEditorFlags(gameObject, flags);
        }
#endif

        if (meshFilter == null)
            meshFilter = GetComponent<MeshFilter>();
        if (meshFilter == null)
            meshFilter = gameObject.AddComponent<MeshFilter>();
        if (meshCollider == null)
            meshCollider = GetComponent<MeshCollider>();
        if (meshCollider == null)
            meshCollider = gameObject.AddComponent<MeshCollider>();
        MeshRenderer meshRenderer = GetComponent<MeshRenderer>();
        if (meshRenderer == null)
            meshRenderer = gameObject.AddComponent<MeshRenderer>();

        BuildFeatures();

        // Keep path clipping and collider alignment on a coarser browser grid.
        float spacing = Mathf.Max(Application.platform == RuntimePlatform.WebGLPlayer ? 2f : 0.25f, vertexSpacing);
        int widthSegments = Mathf.Max(2, Mathf.RoundToInt(width / spacing));
        int lengthSegments = Mathf.Max(2, Mathf.RoundToInt(length / spacing));
        while ((long)(widthSegments + 1) * (lengthSegments + 1) > MaxVertices)
        {
            spacing *= 1.1f;
            widthSegments = Mathf.Max(2, Mathf.RoundToInt(width / spacing));
            lengthSegments = Mathf.Max(2, Mathf.RoundToInt(length / spacing));
        }

        int vertexCount = (widthSegments + 1) * (lengthSegments + 1);

        Mesh previousMesh = meshFilter.sharedMesh;
        if (previousMesh != null && previousMesh.name == "Procedural Slope Mesh")
        {
            meshFilter.sharedMesh = null;
            meshCollider.sharedMesh = null;
            DestroyMesh(previousMesh);
        }

        Mesh generatedMesh = new Mesh { name = "Procedural Slope Mesh" };
        generatedMesh.indexFormat = IndexFormat.UInt32;

        Vector3[] vertices = new Vector3[vertexCount];
        Vector2[] uvs = new Vector2[vertexCount];
        List<int> snowTriangles = new List<int>(widthSegments * lengthSegments * 6);
        List<int> pathTriangles = new List<int>(widthSegments * lengthSegments * 3);

        int rowSize = widthSegments + 1;
        float[] signedDistance = new float[vertexCount]; // <= 0 means the vertex is inside a lane

        for (int z = 0; z <= lengthSegments; z++)
        {
            float alongSlope = z / (float)lengthSegments;
            float localZ = alongSlope * length;

            for (int x = 0; x <= widthSegments; x++)
            {
                float acrossSlope = x / (float)widthSegments;
                float localX = (acrossSlope - 0.5f) * width;
                int vertexIndex = z * rowSize + x;

                vertices[vertexIndex] = new Vector3(localX, CalculateSurfaceHeight(localX, localZ), localZ);
                uvs[vertexIndex] = new Vector2(acrossSlope * width / 10f, alongSlope * length / 10f);
                signedDistance[vertexIndex] = DistanceToNearestPathEdge(localX, localZ);
            }
        }

        // The snow/path boundary is cut exactly through the triangles. Wherever a triangle straddles a lane edge,
        // new vertices are placed precisely on that edge (shared by both sides, so there are no cracks), giving a
        // smooth line that is independent of the mesh resolution.
        List<Vector3> vertexList = new List<Vector3>(vertices);
        List<Vector2> uvList = new List<Vector2>(uvs);
        Dictionary<long, int> cutVertices = new Dictionary<long, int>();

        int GetCut(int a, int b)
        {
            int lo = Mathf.Min(a, b);
            int hi = Mathf.Max(a, b);
            long key = (long)lo * vertexCount + hi;
            if (cutVertices.TryGetValue(key, out int existing))
                return existing;

            Vector3 pa = vertexList[lo];
            Vector3 pb = vertexList[hi];
            bool loInside = signedDistance[lo] <= 0f;
            float t0 = 0f, t1 = 1f;
            for (int i = 0; i < 16; i++)
            {
                float tm = (t0 + t1) * 0.5f;
                bool inside = DistanceToNearestPathEdge(Mathf.Lerp(pa.x, pb.x, tm), Mathf.Lerp(pa.z, pb.z, tm)) <= 0f;
                if (inside == loInside) t0 = tm; else t1 = tm;
            }

            float t = (t0 + t1) * 0.5f;
            float cx = Mathf.Lerp(pa.x, pb.x, t);
            float cz = Mathf.Lerp(pa.z, pb.z, t);
            int index = vertexList.Count;
            vertexList.Add(new Vector3(cx, CalculateSurfaceHeight(cx, cz), cz));
            uvList.Add(new Vector2((cx + width * 0.5f) / 10f, cz / 10f));
            cutVertices[key] = index;
            return index;
        }

        void AddTri(List<int> list, int a, int b, int c)
        {
            list.Add(a);
            list.Add(b);
            list.Add(c);
        }

        void AddClippedTriangle(int a, int b, int c)
        {
            bool ia = signedDistance[a] <= 0f;
            bool ib = signedDistance[b] <= 0f;
            bool ic = signedDistance[c] <= 0f;

            if (ia == ib && ib == ic)
            {
                AddTri(ia ? pathTriangles : snowTriangles, a, b, c);
                return;
            }

            // One vertex (lone) is on the other side of the edge from the other two. Rotating the corners
            // keeps the winding order, so the surface still faces up.
            int lone, p, q;
            bool loneInside;
            if (ia != ib && ia != ic) { lone = a; p = b; q = c; loneInside = ia; }
            else if (ib != ia && ib != ic) { lone = b; p = c; q = a; loneInside = ib; }
            else { lone = c; p = a; q = b; loneInside = ic; }

            int cutP = GetCut(lone, p);
            int cutQ = GetCut(lone, q);
            List<int> loneSide = loneInside ? pathTriangles : snowTriangles;
            List<int> otherSide = loneInside ? snowTriangles : pathTriangles;
            AddTri(loneSide, lone, cutP, cutQ);
            AddTri(otherSide, cutP, p, q);
            AddTri(otherSide, cutP, q, cutQ);
        }

        for (int z = 0; z < lengthSegments; z++)
        {
            for (int x = 0; x < widthSegments; x++)
            {
                int lowerLeft = z * rowSize + x;
                int lowerRight = lowerLeft + 1;
                int upperLeft = lowerLeft + rowSize;
                int upperRight = upperLeft + 1;

                // Winding order faces up so the surface is visible and collidable from above.
                AddClippedTriangle(lowerLeft, upperLeft, lowerRight);
                AddClippedTriangle(lowerRight, upperLeft, upperRight);
            }
        }

        generatedMesh.SetVertices(vertexList);
        generatedMesh.SetUVs(0, uvList);
        generatedMesh.subMeshCount = 2;
        generatedMesh.SetTriangles(snowTriangles, 0);
        generatedMesh.SetTriangles(pathTriangles, 1);
        generatedMesh.RecalculateNormals();
        generatedMesh.RecalculateBounds();

        meshCollider.sharedMesh = null;
        meshFilter.sharedMesh = generatedMesh;
        meshCollider.sharedMesh = generatedMesh;

        if (snowMaterial != null)
            meshRenderer.sharedMaterials = new[] { snowMaterial, pathMaterial != null ? pathMaterial : snowMaterial };
        else
        {
            if (fallbackSnowMaterial == null)
                fallbackSnowMaterial = CreateFallbackSnowMaterial();
            meshRenderer.sharedMaterials = new[] { fallbackSnowMaterial, pathMaterial != null ? pathMaterial : fallbackSnowMaterial };
        }

        GenerateTrees();
        GenerateNets();
        GenerateRocks();
        GenerateExtras();
    }

    /// <summary>Hook for subclasses that add their own objects after the terrain is built.</summary>
    protected virtual void GenerateExtras() { }

    // ------------------------------------------------------------------ layout helpers

    private float InnerHalfWidth => width * 0.5f - boundaryWidth;
    protected float TopMargin => (wallAtTopEnd ? boundaryWidth : 0f) + 6f;
    public int TrailCount => pathCount;
    public float TrailWidth(int path) => GetPathHalfWidth(path);
    public Vector3 TrailPoint(int path, float z, float offset = 0)
    {
        float x = GetPathCenter(path,z) + offset;
        return transform.TransformPoint(new Vector3(x,CalculateSurfaceHeight(x,z),z));
    }

    public float FinishHalfWidth => GetPathHalfWidth(pathCount / 2) + netPathOffset;
    public bool OutsideTrails(Vector3 world)
    {
        var p=transform.InverseTransformPoint(world);
        return p.z<0 || DistanceToNearestPathEdge(p.x,p.z)>netPathOffset;
    }

    public Vector3 RecoveryPoint(float z, out Quaternion facing)
    {
        int main=pathCount/2;
        z=Mathf.Clamp(z-5,TopMargin+3,RunoutStart-14);
        Vector3 center=TrailPoint(main,z);
        Vector3 forward=Vector3.ProjectOnPlane(TrailPoint(main,z+4)-center,Vector3.up);
        facing=Quaternion.LookRotation(forward)*Quaternion.Euler(0,-90,0);
        // Use the physical surface, including ramps and the triangulated snow.
        if(Physics.Raycast(center+Vector3.up*8,Vector3.down,out var hit,16,1<<gameObject.layer,QueryTriggerInteraction.Ignore))
            center=hit.point;
        return center+Vector3.up*1.14f;
    }
    public Vector3 FinishPoint(float x, float depth)
    {
        return TrailPoint(pathCount / 2, RunoutStart + depth, x);
    }

    public float RunoutStart => length - runoutLength;
    protected float BottomLimit => length - runoutLength - 8f;

    /// <summary>Distance to the nearest enabled map edge.</summary>
    protected float GetEdgeDistance(float x, float z)
    {
        float d = width * 0.5f - Mathf.Abs(x);
        if (wallAtTopEnd)
            d = Mathf.Min(d, z);
        if (wallAtBottomEnd)
            d = Mathf.Min(d, length - z);
        return d;
    }

    protected static float Smooth01(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * (3f - 2f * t);
    }

    // ------------------------------------------------------------------ feature generation

    protected virtual void BuildFeatures()
    {
        landmasses.Clear();
        hills.Clear();
        bumps.Clear();
        bumpCells = null;
        pathTables = null;

        BuildPathTables();
        BuildHills(new System.Random(seed * 15485863 + 101));
        BuildBumps(new System.Random(seed * 3571 + 977));
    }

    private static Feature MakeFeature(float x, float z, float radiusX, float radiusZ, float rotationDeg,
        float height, float shapeSeed, float downhillScale = 1f, float plateau = 0f)
    {
        float angle = rotationDeg * Mathf.Deg2Rad;
        return new Feature
        {
            x = x,
            z = z,
            radiusX = radiusX,
            radiusZ = radiusZ,
            height = height,
            shapeSeed = shapeSeed,
            cos = Mathf.Cos(angle),
            sin = Mathf.Sin(angle),
            reach = Mathf.Max(radiusX, radiusZ) * 1.3f,
            downhillScale = downhillScale,
            plateau = plateau
        };
    }

    private static int RandomCount(System.Random random, Vector2Int range)
    {
        int lo = Mathf.Max(0, Mathf.Min(range.x, range.y));
        int hi = Mathf.Max(lo, Mathf.Max(range.x, range.y));
        return random.Next(lo, hi + 1);
    }

    private static void FinishLandmass(Landmass mass)
    {
        float sx = 0f, sz = 0f;
        foreach (Feature core in mass.cores)
        {
            sx += core.x;
            sz += core.z;
        }
        mass.cx = sx / mass.cores.Count;
        mass.cz = sz / mass.cores.Count;

        mass.minX = mass.minZ = float.PositiveInfinity;
        mass.maxX = mass.maxZ = float.NegativeInfinity;
        mass.boundR = 0f;
        foreach (Feature part in mass.parts)
        {
            float e = Mathf.Max(part.radiusX, part.radiusZ) * 1.3f;
            mass.minX = Mathf.Min(mass.minX, part.x - e * 1.05f);
            mass.maxX = Mathf.Max(mass.maxX, part.x + e * 1.05f);
            mass.minZ = Mathf.Min(mass.minZ, part.z - e * 1.05f);
            mass.maxZ = Mathf.Max(mass.maxZ, part.z + e * 1.05f);
            float d = Mathf.Sqrt((part.x - mass.cx) * (part.x - mass.cx) + (part.z - mass.cz) * (part.z - mass.cz));
            mass.boundR = Mathf.Max(mass.boundR, d + e);
        }
    }

    private bool OverlapsExistingLandmass(Landmass mass)
    {
        float gap = minimumFeatureSpacing;
        foreach (Landmass other in landmasses)
        {
            if (mass.minX - gap < other.maxX && mass.maxX + gap > other.minX
                && mass.minZ - gap < other.maxZ && mass.maxZ + gap > other.minZ)
                return true;
        }
        return false;
    }

    private void BuildLandmasses(System.Random random)
    {
        if (landmassHeight <= 0f)
            return;

        int sideCount = RandomCount(random, sideLandmassCount);
        float zMin = TopMargin;
        float zMax = BottomLimit;
        // Every mass is placed at an outer edge and merged into the boundary flank.
        float firstSide = random.NextDouble() < 0.5 ? -1f : 1f;
        for (int k = 0; k < sideCount; k++)
        {
            float preferredSide = (k % 2 == 0) ? firstSide : -firstSide;
            for (int attempt = 0; attempt < 150; attempt++)
            {
                float side = attempt >= 75 ? -preferredSide : preferredSide;
                float r = RandomRange(random, sideLandmassRadius.x, sideLandmassRadius.y);
                float rx = r * RandomRange(random, 0.9f, 1.1f);
                float rz = r * RandomRange(random, 0.95f, 1.25f);

                float slot = Mathf.Lerp(zMin + rz * 0.5f, zMax - rz * 0.5f, (k + 0.5f) / Mathf.Max(1, sideCount));
                float jitter = (zMax - zMin) / Mathf.Max(1, sideCount) * (attempt < 75 ? 0.4f : 0.9f);
                float z = Mathf.Clamp(slot + RandomRange(random, -jitter, jitter), zMin + rz * 0.4f, zMax - rz * 0.4f);
                float x = side * (InnerHalfWidth + RandomRange(random, 0f, boundaryWidth * 0.6f)
                    - rx * RandomRange(random, 0.15f, 0.4f));

                Landmass mass = new Landmass();
                Feature core = MakeFeature(x, z, rx, rz, RandomRange(random, -18f, 18f),
                    landmassHeight * RandomRange(random, 0.9f, 1.1f), RandomRange(random, 0f, 100f),
                    1f, landmassPlateau);
                mass.cores.Add(core);
                mass.parts.Add(core);
                FinishLandmass(mass);
                if (OverlapsExistingLandmass(mass))
                    continue;

                landmasses.Add(mass);
                break;
            }
        }
    }

    private void BuildPathTables()
    {
        int samples = Mathf.CeilToInt(length / PathSampleSpacing) + 1;
        pathTables = new float[pathCount][];
        pathHalfWidths = new float[pathCount];
        System.Random widthRandom = new System.Random(seed ^ 0x29A7);
        float maxHalfWidth = 0f;
        for (int p = 0; p < pathCount; p++)
        {
            pathHalfWidths[p] = pathHalfWidth * RandomRange(widthRandom, pathWidthScaleRange.x, pathWidthScaleRange.y);
            maxHalfWidth = Mathf.Max(maxHalfWidth, pathHalfWidths[p]);
        }

        float maxX = Mathf.Max(0f, InnerHalfWidth - maxHalfWidth - 2f);

        for (int p = 0; p < pathCount; p++)
        {
            float[] table = new float[samples];
            float preferredSide = 0f;
            float clearance = GetPathHalfWidth(p) + pathLandmassClearance;

            for (int i = 0; i < samples; i++)
            {
                float z = i * PathSampleSpacing;
                float x0 = Mathf.Clamp(AnalyticPathCenter(p, z, maxX), -maxX, maxX);
                float chosen = x0;

                if (IsPathBlocked(x0, z, clearance))
                {
                    float first = preferredSide != 0f ? preferredSide : (x0 > 0f ? -1f : 1f);
                    bool found = false;
                    for (float d = 1.5f; d <= width && !found; d += 1.5f)
                    {
                        for (int s = 0; s < 2; s++)
                        {
                            float side = s == 0 ? first : -first;
                            float cx = x0 + side * d;
                            if (Mathf.Abs(cx) > maxX || IsPathBlocked(cx, z, clearance))
                                continue;
                            chosen = cx;
                            preferredSide = side;
                            found = true;
                            break;
                        }
                    }
                }
                else
                {
                    preferredSide = 0f;
                }

                table[i] = chosen;
            }

            // Smooth so lanes bend gently around landmasses instead of kinking.
            float[] temp = new float[samples];
            for (int pass = 0; pass < 3; pass++)
            {
                for (int i = 0; i < samples; i++)
                {
                    float sum = 0f;
                    int n = 0;
                    for (int k = -3; k <= 3; k++)
                    {
                        int j = Mathf.Clamp(i + k, 0, samples - 1);
                        sum += table[j];
                        n++;
                    }
                    temp[i] = Mathf.Clamp(sum / n, -maxX, maxX);
                }
                System.Array.Copy(temp, table, samples);
            }

            pathTables[p] = table;
        }
    }

    private bool IsPathBlocked(float x, float z, float clearance)
    {
        foreach (Landmass mass in landmasses)
        {
            foreach (Feature part in mass.parts)
            {
                if (NormalizedRadius(part, x - clearance, z) < 1f
                    || NormalizedRadius(part, x, z) < 1f
                    || NormalizedRadius(part, x + clearance, z) < 1f)
                    return true;
            }
        }
        return false;
    }

    private enum HillType { Kicker, Mound, Roller, Table, Whoops }

    private HillType PickHillType(System.Random random)
    {
        float[] w = { Mathf.Max(0f, hillTypeWeights.x), Mathf.Max(0f, hillTypeWeights.y),
            Mathf.Max(0f, hillTypeWeights.z), Mathf.Max(0f, hillTypeWeights.w), Mathf.Max(0f, whoopsWeight) };
        float total = w[0] + w[1] + w[2] + w[3] + w[4];
        if (total <= 0f)
            return HillType.Kicker;
        float roll = (float)random.NextDouble() * total;
        for (int i = 0; i < w.Length; i++)
        {
            roll -= w[i];
            if (roll <= 0f)
                return (HillType)i;
        }
        return HillType.Kicker;
    }

    private void BuildHills(System.Random random)
    {
        if (hillCount <= 0)
            return;

        float zMin = TopMargin;
        float zMax = BottomLimit;
        List<Feature> parts = new List<Feature>();

        for (int i = 0; i < hillCount; i++)
        {
            for (int attempt = 0; attempt < 60; attempt++)
            {
                parts.Clear();
                HillType type = PickHillType(random);

                // Skew toward small hills, but allow the occasional big one.
                float sizeT = Mathf.Pow((float)random.NextDouble(), 1.4f);
                float size = Mathf.Lerp(hillRadius.x, hillRadius.y, sizeT);
                float rotation = RandomRange(random, -30f, 30f);
                float shape = RandomRange(random, 0f, 100f);
                float heightMul = hillHeightScale * RandomRange(random, 0.7f, 1.3f);

                float rz, rx, centerZSpan;
                switch (type)
                {
                    case HillType.Kicker:
                        rz = size; rx = size * RandomRange(random, 0.9f, 1.5f); centerZSpan = rz;
                        parts.Add(MakeFeature(0f, 0f, rx, rz, rotation, rz * 0.22f * heightMul, shape, 0.5f));
                        break;
                    case HillType.Mound:
                        rz = size; rx = size * RandomRange(random, 0.9f, 1.2f); centerZSpan = rz;
                        parts.Add(MakeFeature(0f, 0f, rx, rz, rotation, rz * 0.17f * heightMul, shape, 1f));
                        break;
                    case HillType.Roller:
                        rz = Mathf.Max(hillRadius.x, size * 0.5f); rx = rz * RandomRange(random, 2.5f, 4f); centerZSpan = rz;
                        parts.Add(MakeFeature(0f, 0f, rx, rz, rotation * 0.4f, rz * 0.2f * heightMul, shape, 0.85f));
                        break;
                    case HillType.Table:
                        rz = Mathf.Max(hillRadius.x * 1.4f, size); rx = rz * RandomRange(random, 1f, 1.4f); centerZSpan = rz;
                        parts.Add(MakeFeature(0f, 0f, rx, rz, rotation * 0.5f, rz * 0.16f * heightMul, shape, 0.6f,
                            RandomRange(random, 0.35f, 0.5f)));
                        break;
                    default: // Whoops: 2-4 small rollers in a row down the slope
                        {
                            float r = Mathf.Max(hillRadius.x, Mathf.Min(size, hillRadius.x * 2.2f));
                            int n = random.Next(2, 5);
                            rx = r * RandomRange(random, 2f, 3f);
                            rz = r;
                            centerZSpan = r * 1.8f * n * 0.5f;
                            for (int w = 0; w < n; w++)
                            {
                                float offsetZ = (w - (n - 1) * 0.5f) * r * 1.8f;
                                parts.Add(MakeFeature(0f, offsetZ, rx, r, rotation * 0.3f,
                                    r * RandomRange(random, 0.16f, 0.26f) * heightMul, shape + w * 7f, 0.9f));
                            }
                            break;
                        }
                }

                float maxRadiusX = rx;
                float z = RandomRange(random, zMin + centerZSpan, Mathf.Max(zMin + centerZSpan + 1f, zMax - centerZSpan));
                float xLimit = Mathf.Max(1f, InnerHalfWidth - maxRadiusX * 0.6f);
                float x;
                if (random.NextDouble() < hillOnPathChance)
                {
                    int p = random.Next(pathCount);
                    float halfWidth = GetPathHalfWidth(p);
                    x = GetPathCenter(p, z) + RandomRange(random, -halfWidth * 0.72f, halfWidth * 0.72f);
                }
                else
                {
                    x = RandomRange(random, -xLimit, xLimit);
                }
                x = Mathf.Clamp(x, -xLimit, xLimit);

                // Move the parts to the chosen spot, then validate them all.
                bool valid = true;
                for (int k = 0; k < parts.Count && valid; k++)
                {
                    Feature f = parts[k];
                    f.x = x;
                    f.z = z + f.z;
                    parts[k] = f;

                    if (OverlapsLandmass(f, 1.1f))
                    {
                        valid = false;
                        break;
                    }
                    foreach (Feature other in hills)
                    {
                        float dx = (f.x - other.x) / (f.radiusX + other.radiusX + 4f);
                        float dz = (f.z - other.z) / (f.radiusZ + other.radiusZ + 4f);
                        if (dx * dx + dz * dz < 1f)
                        {
                            valid = false;
                            break;
                        }
                    }
                }
                if (!valid)
                    continue;

                hills.AddRange(parts);
                break;
            }
        }
    }

    private bool OverlapsLandmass(Feature f, float threshold)
    {
        if (IsInsideLandmassFootprint(f.x, f.z, threshold))
            return true;
        for (int a = 0; a < 8; a++)
        {
            float angle = a * Mathf.PI * 0.25f;
            float px = f.x + Mathf.Cos(angle) * f.radiusX * 0.95f;
            float pz = f.z + Mathf.Sin(angle) * f.radiusZ * 0.95f;
            if (IsInsideLandmassFootprint(px, pz, threshold))
                return true;
        }
        return false;
    }

    private bool IsInsideLandmassFootprint(float x, float z, float threshold)
    {
        foreach (Landmass mass in landmasses)
            foreach (Feature part in mass.parts)
                if (NormalizedRadius(part, x, z) < threshold)
                    return true;
        return false;
    }

    private bool IsOnLandmassTop(float x, float z)
    {
        float topRadius = landmassPlateau - 0.1f;
        foreach (Landmass mass in landmasses)
            foreach (Feature part in mass.parts)
                if (NormalizedRadius(part, x, z) < topRadius)
                    return true;
        return false;
    }

    private bool IsInsideHillFootprint(float x, float z, float threshold)
    {
        foreach (Feature hill in hills)
            if (NormalizedRadius(hill, x, z, 0.5f) < threshold)
                return true;
        return false;
    }

    private void BuildBumps(System.Random random)
    {
        if (bumpCount <= 0)
            return;

        float maxRadius = playerSize * Mathf.Max(bumpRadiusScale.x, bumpRadiusScale.y);
        bumpCellSize = Mathf.Max(6f, maxRadius * 1.01f);
        bumpCols = Mathf.CeilToInt(width / bumpCellSize) + 1;
        bumpRows = Mathf.CeilToInt(length / bumpCellSize) + 1;
        bumpCells = new List<int>[bumpCols * bumpRows];

        float zMin = TopMargin;
        float zMax = BottomLimit;
        float xLimit = InnerHalfWidth;
        int attempts = bumpCount * 25;

        for (int attempt = 0; attempt < attempts && bumps.Count < bumpCount; attempt++)
        {
            float z = RandomRange(random, zMin, zMax);
            float x;
            if (random.NextDouble() < 0.82d && pathCount > 0)
            {
                int path = random.Next(pathCount);
                float halfWidth = GetPathHalfWidth(path);
                x = GetPathCenter(path, z) + RandomRange(random, -halfWidth * 0.92f, halfWidth * 0.92f);
            }
            else
            {
                x = RandomRange(random, -xLimit, xLimit);
            }

            // Patchy density so bumps form mogul fields instead of uniform speckle.
            float density = Mathf.PerlinNoise(x * 0.018f + seed * 0.29f, z * 0.018f - seed * 0.53f);
            float accept = 0.12f + 0.88f * Smooth01(Mathf.InverseLerp(0.3f, 0.7f, density));
            if (random.NextDouble() > accept)
                continue;
            if (IsInsideLandmassFootprint(x, z, 1f))
                continue;

            Bump bump = new Bump
            {
                x = x,
                z = z,
                radius = playerSize * RandomRange(random, bumpRadiusScale.x, bumpRadiusScale.y),
                height = playerSize * RandomRange(random, bumpHeightScale.x, bumpHeightScale.y)
            };

            int cx = Mathf.Clamp(Mathf.FloorToInt((x + width * 0.5f) / bumpCellSize), 0, bumpCols - 1);
            int cz = Mathf.Clamp(Mathf.FloorToInt(z / bumpCellSize), 0, bumpRows - 1);
            int cell = cz * bumpCols + cx;
            if (bumpCells[cell] == null)
                bumpCells[cell] = new List<int>(4);
            bumpCells[cell].Add(bumps.Count);
            bumps.Add(bump);
        }
    }

    // ------------------------------------------------------------------ paths

    private float AnalyticPathCenter(int pathIndex, float localZ, float maxX)
    {
        float lane = pathCount <= 1 ? 0f : (pathIndex / (float)(pathCount - 1) - 0.5f) * 2f;
        float baseX = lane * maxX * 0.7f;
        float phase = pathIndex * 1.73f + seed * 0.013f;
        float wavelength = Mathf.Max(80f, length * 0.42f);
        return baseX + Mathf.Sin(localZ * (2f * Mathf.PI / wavelength) + phase) * pathWander;
    }

    protected virtual float GetPathCenter(int pathIndex, float localZ)
    {
        if (pathTables == null || pathIndex >= pathTables.Length || pathTables[pathIndex] == null)
        {
            float maxX = Mathf.Max(0f, InnerHalfWidth - GetMaxPathHalfWidth() - 2f);
            return AnalyticPathCenter(pathIndex, localZ, maxX);
        }

        float[] table = pathTables[pathIndex];
        float f = Mathf.Clamp(localZ / PathSampleSpacing, 0f, table.Length - 1f);
        int i = Mathf.Min(Mathf.FloorToInt(f), table.Length - 2);
        return Mathf.Lerp(table[i], table[i + 1], f - i);
    }

    protected float DistanceToNearestPathEdge(float x, float z)
    {
        float best = float.PositiveInfinity;
        for (int p = 0; p < pathCount; p++)
            best = Mathf.Min(best, Mathf.Abs(x - GetPathCenter(p, z)) - GetPathHalfWidth(p));
        return best;
    }

    protected virtual float GetPathHalfWidth(int pathIndex)
    {
        if (pathHalfWidths != null && pathIndex >= 0 && pathIndex < pathHalfWidths.Length)
            return pathHalfWidths[pathIndex];
        return pathHalfWidth;
    }

    private float GetMaxPathHalfWidth()
    {
        float max = pathHalfWidth;
        if (pathHalfWidths != null)
            for (int i = 0; i < pathHalfWidths.Length; i++)
                max = Mathf.Max(max, pathHalfWidths[i]);
        return max;
    }

    // ------------------------------------------------------------------ height field

    protected float CalculateSurfaceHeight(float localX, float localZ)
    {
        return CalculateBaseHeight(localZ) + CalculateReliefHeight(localX, localZ);
    }

    private float CalculateBaseHeight(float localZ)
    {
        float transitionLength = Mathf.Clamp(runoutTransitionLength, 1f, runoutLength);
        float transitionStart = Mathf.Max(0f, length - runoutLength);
        float frequency = 2f * Mathf.PI / Mathf.Max(40f, steepnessWavelength);
        float phase = seed * 0.013f;
        float variation = Mathf.Clamp(steepnessVariation, 0f, 0.8f);
        float distanceToTransition = IntegratedGradeDistance(transitionStart, frequency, phase, variation);
        float transitionGrade = 1f + variation * Mathf.Sin(frequency * transitionStart + phase);
        float effectiveSlopeLength = distanceToTransition + transitionGrade * transitionLength * 0.5f;
        float baseGradient = verticalDrop / Mathf.Max(1f, effectiveSlopeLength);
        if (localZ <= transitionStart)
            return -baseGradient * IntegratedGradeDistance(localZ, frequency, phase, variation);

        float t = Mathf.Clamp01((localZ - transitionStart) / transitionLength);
        float easedDistance = transitionLength * (t - t * t * t + 0.5f * t * t * t * t);
        return -baseGradient * (distanceToTransition + transitionGrade * easedDistance);
    }

    private static float IntegratedGradeDistance(float z, float frequency, float phase, float variation)
    {
        // Integrate a positive sinusoidal grade multiplier so slope steepness changes smoothly
        // while the total vertical drop remains fixed.
        return z + variation * (Mathf.Cos(phase) - Mathf.Cos(frequency * z + phase)) / frequency;
    }

    protected virtual float CalculateReliefHeight(float localX, float localZ)
    {
        // Walls are independent of the runout fade so the map is always enclosed.
        float wall = CalculateWallHeight(localX, localZ);

        float transitionStart = length - runoutLength;
        float transitionEnd = transitionStart + Mathf.Clamp(runoutTransitionLength, 1f, runoutLength);
        float runoutProgress = Mathf.InverseLerp(transitionStart, transitionEnd, localZ);
        float runoutFade = 1f - Mathf.SmoothStep(0f, 1f, runoutProgress);
        if (runoutFade <= 0f)
            return wall;

        float broadNoise = Mathf.PerlinNoise((localX + seed * 0.37f) * noiseScale,
            (localZ + seed * 0.73f) * noiseScale) - 0.5f;
        float fineNoise = Mathf.PerlinNoise((localX - seed * 0.19f) * noiseScale * 3f,
            (localZ + seed * 0.41f) * noiseScale * 3f) - 0.5f;
        float surfaceNoise = (broadNoise * 0.82f + fineNoise * 0.18f) * 2f * noiseAmplitude;

        float relief = surfaceNoise
            + CalculateHillHeight(localX, localZ)
            + CalculateBumpHeight(localX, localZ);

        return (relief - CalculatePathIndent(localX, localZ)) * runoutFade + wall;
    }

    private float CalculateWallHeight(float x, float z)
    {
        if (boundaryHeight <= 0f)
            return 0f;

        float sideDistance = width * 0.5f - Mathf.Abs(x);
        float effectiveWidth = boundaryWidth + sideRidgeShoulder;
        float zNoise = Mathf.PerlinNoise(z * 0.012f + seed * 0.11f, seed * 0.07f + 0.37f);
        float ridgeWidth = effectiveWidth * Mathf.Lerp(1f - sideRidgeVariation, 1f + sideRidgeVariation, zNoise);
        float sideRise = sideDistance >= ridgeWidth ? 0f
            : boundaryHeight * Smooth01(1f - Mathf.Clamp01(sideDistance / ridgeWidth));

        // The end caps stay steep enough to enclose the run, while the long sides
        // become broad, irregular mountain shoulders instead of isolated mesas.
        float endDistance = float.PositiveInfinity;
        if (wallAtTopEnd)
            endDistance = Mathf.Min(endDistance, z);
        if (wallAtBottomEnd)
            endDistance = Mathf.Min(endDistance, length - z);
        float endRise = 0f;
        if (endDistance < boundaryWidth)
            endRise = boundaryHeight * Smooth01(1f - Mathf.Clamp01(endDistance / boundaryWidth));

        float lowFrequencyRidge = Mathf.PerlinNoise(x * 0.018f + seed * 0.29f, z * 0.009f - seed * 0.23f);
        return Mathf.Max(sideRise, endRise) * Mathf.Lerp(0.86f, 1.14f, lowFrequencyRidge);
    }

    private float GetPathOffset(float x, float z, out float halfWidth)
    {
        float closest = float.PositiveInfinity;
        halfWidth = pathHalfWidth;
        for (int p = 0; p < pathCount; p++)
        {
            float offset = Mathf.Abs(x - GetPathCenter(p, z));
            if (offset < closest)
            {
                closest = offset;
                halfWidth = GetPathHalfWidth(p);
            }
        }
        return closest;
    }

    private float CalculatePathIndent(float x, float z)
    {
        float halfWidth;
        float offset = GetPathOffset(x, z, out halfWidth);
        float mask = 1f - Smooth01(Mathf.InverseLerp(halfWidth, halfWidth + pathShoulderWidth, offset));
        return pathIndentDepth * mask;
    }

    private bool IsInsideRidePath(float x, float z)
    {
        float halfWidth;
        return GetPathOffset(x, z, out halfWidth) <= halfWidth;
    }

    private float CalculateLandmassHeight(float x, float z)
    {
        float best = 0f;
        foreach (Landmass mass in landmasses)
        {
            foreach (Feature part in mass.parts)
            {
                float r = NormalizedRadius(part, x, z);
                if (r >= 1f)
                    continue;

                // Mesa: flat top out to `landmassPlateau`, then a short, steep, smooth rim.
                float t = Mathf.InverseLerp(landmassPlateau, 1f, r);
                float profile = 1f - Smooth01(t);
                // Very gentle undulation so the top is flat but not dead-flat.
                float topRoll = 1f + 0.03f * (Mathf.PerlinNoise(x * 0.05f + seed * 0.31f, z * 0.05f - seed * 0.17f) - 0.5f);
                best = Mathf.Max(best, part.height * profile * topRoll);
            }
        }
        return best;
    }

    private float CalculateHillHeight(float x, float z)
    {
        float best = 0f;
        foreach (Feature hill in hills)
        {
            float r = NormalizedRadius(hill, x, z, 0.5f);
            if (r >= 1f)
                continue;
            // Flat top out to `plateau` (tables), cosine falloff beyond it.
            float t = hill.plateau > 0f ? Mathf.Clamp01((r - hill.plateau) / (1f - hill.plateau)) : r;
            best = Mathf.Max(best, hill.height * (0.5f + 0.5f * Mathf.Cos(Mathf.PI * t)));
        }
        return best;
    }

    private float CalculateBumpHeight(float x, float z)
    {
        if (bumpCells == null)
            return 0f;

        int cx = Mathf.Clamp(Mathf.FloorToInt((x + width * 0.5f) / bumpCellSize), 0, bumpCols - 1);
        int cz = Mathf.Clamp(Mathf.FloorToInt(z / bumpCellSize), 0, bumpRows - 1);
        float sum = 0f;

        for (int oz = -1; oz <= 1; oz++)
        {
            int nz = cz + oz;
            if (nz < 0 || nz >= bumpRows)
                continue;
            for (int ox = -1; ox <= 1; ox++)
            {
                int nx = cx + ox;
                if (nx < 0 || nx >= bumpCols)
                    continue;
                List<int> cell = bumpCells[nz * bumpCols + nx];
                if (cell == null)
                    continue;
                for (int k = 0; k < cell.Count; k++)
                {
                    Bump b = bumps[cell[k]];
                    float dx = x - b.x;
                    float dz = z - b.z;
                    float d2 = dx * dx + dz * dz;
                    if (d2 >= b.radius * b.radius)
                        continue;
                    float d = Mathf.Sqrt(d2) / b.radius;
                    sum += b.height * (0.5f + 0.5f * Mathf.Cos(Mathf.PI * d));
                }
            }
        }
        return sum;
    }

    /// <summary>
    /// Normalized elliptical distance (1 = footprint edge) with a wobbly edge.
    /// Positive local Z is downhill; its radius is scaled by downhillScale so hills get a sharper lip.
    /// </summary>
    private static float NormalizedRadius(Feature f, float x, float z, float edgeVariationAmount = 0.5f)
    {
        float dx = x - f.x;
        float dz = z - f.z;
        if (Mathf.Abs(dx) > f.reach || Mathf.Abs(dz) > f.reach)
            return float.MaxValue;

        float rotatedX = dx * f.cos - dz * f.sin;
        float rotatedZ = dx * f.sin + dz * f.cos;
        float nx = rotatedX / f.radiusX;
        float nz = rotatedZ / (rotatedZ > 0f ? f.radiusZ * f.downhillScale : f.radiusZ);

        float direction = Mathf.Atan2(nz, nx);
        float edgeVariation = 1f + edgeVariationAmount * (
            0.12f * Mathf.Sin(direction * 3f + f.shapeSeed)
            + 0.07f * Mathf.Sin(direction * 5f - f.shapeSeed * 0.7f)
            + 0.04f * Mathf.Cos(direction * 2f + f.shapeSeed * 1.3f));
        return Mathf.Sqrt(nx * nx + nz * nz) / edgeVariation;
    }

    // ------------------------------------------------------------------ trees

    private void GenerateTrees()
    {
        Transform oldRoot = transform.Find("Generated Trees");
        if (oldRoot != null)
            DestroyGeneratedObject(oldRoot.gameObject);

        treePlacements.Clear();
        treeXZ.Clear();
        visibleTrees.Clear();
        pooledTrees.Clear();
        generatedTreesRoot = null;

        if (treePrefab == null || treeCount <= 0)
            return;

        Vector3 prefabBaseScale = treePrefab.transform.localScale;
        GameObject rootObject = new GameObject("Generated Trees");
        Transform root = rootObject.transform;
        root.SetParent(transform, false);
        generatedTreesRoot = root;

        System.Random random = new System.Random(seed * 104729 + 31);
        List<Vector2> placed = treeXZ; // shared so rocks and nets know where trees are
        float zMin = TopMargin + 2f;
        float zMax = BottomLimit;

        // Stage A: tight bundles along both edges of every path (ground level). With the
        // landmasses, these clumps wall in the lanes; the gaps between bundles are the openings.
        for (int p = 0; p < pathCount && placed.Count < treeCount; p++)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                float z = zMin + RandomRange(random, 0f, 10f);
                while (z < zMax && placed.Count < treeCount)
                {
                    if (random.NextDouble() >= treeBeltGapChance)
                    {
                        float radius = RandomRange(random, treeBundleRadius.x, treeBundleRadius.y);
                        float offset = GetPathHalfWidth(p) + treePathClearance + 0.5f + radius * RandomRange(random, 0.7f, 1f);
                        PlaceBundle(root, GetPathCenter(p, z) + side * offset, z, radius, random, placed, prefabBaseScale);
                    }
                    z += RandomRange(random, 9f, 20f);
                }
            }
        }

        // Stage B: bundles ringing the base of each landmass (on the ground around it), so trees
        // continue the cliff line. Rays march outward from the landmass center to its union edge.
        foreach (Landmass mass in landmasses)
        {
            if (placed.Count >= treeCount)
                break;

            int bundles = Mathf.Clamp(Mathf.RoundToInt(mass.boundR / 3f), 4, 20);
            for (int i = 0; i < bundles && placed.Count < treeCount; i++)
            {
                if (random.NextDouble() < 0.2f)
                    continue;

                float angle = (i + RandomRange(random, -0.3f, 0.3f)) / bundles * 2f * Mathf.PI;
                Vector2 dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                float edgeT = 0f;
                for (float t = 0f; t < mass.boundR * 1.6f; t += 1f)
                {
                    if (IsInsideLandmassFootprint(mass.cx + dir.x * t, mass.cz + dir.y * t, 1.12f))
                        edgeT = t;
                }

                float radius = RandomRange(random, treeBundleRadius.x, treeBundleRadius.y) * 0.8f;
                float place = edgeT + radius * 0.8f + RandomRange(random, 1.5f, 3f);
                PlaceBundle(root, mass.cx + dir.x * place, mass.cz + dir.y * place, radius, random, placed, prefabBaseScale);
            }
        }

        // Stage B2: bundles in the gaps between neighbouring landmasses (they close off shortcuts;
        // the lane corridor itself always stays clear).
        for (int a = 0; a < landmasses.Count && placed.Count < treeCount; a++)
        {
            for (int b = a + 1; b < landmasses.Count && placed.Count < treeCount; b++)
            {
                Landmass la = landmasses[a];
                Landmass lb = landmasses[b];
                float dist = Vector2.Distance(new Vector2(la.cx, la.cz), new Vector2(lb.cx, lb.cz));
                if (dist > (la.boundR + lb.boundR) * 1.1f)
                    continue;
                float mx = (la.cx + lb.cx) * 0.5f;
                float mz = (la.cz + lb.cz) * 0.5f;
                PlaceBundle(root, mx, mz, RandomRange(random, treeBundleRadius.x, treeBundleRadius.y) * 1.2f,
                    random, placed, prefabBaseScale);
            }
        }

        // Stage B3: a few trees standing on the flat top of each landmass member (area-scaled, kept low).
        foreach (Landmass mass in landmasses)
        {
            foreach (Feature core in mass.cores)
            {
                float areaScale = Mathf.Clamp((core.radiusX * core.radiusZ) / (26f * 26f), 0.3f, 2f);
                int target = Mathf.RoundToInt(landmassTopTrees * areaScale);
                int placedOnTop = 0;
                for (int attempt = 0; attempt < target * 30 && placedOnTop < target && placed.Count < treeCount; attempt++)
                {
                    float angle = RandomRange(random, 0f, 2f * Mathf.PI);
                    float dist = Mathf.Sqrt((float)random.NextDouble()) * landmassPlateau * 0.9f;
                    float tx = core.x + Mathf.Cos(angle) * core.radiusX * dist;
                    float tz = core.z + Mathf.Sin(angle) * core.radiusZ * dist;
                    if (TryPlaceTree(root, tx, tz, treeSpacing, placed, random, prefabBaseScale))
                        placedOnTop++;
                }
            }
        }

        // Stage C: extra bundles dropped across open ground.
        for (int i = 0; i < meadowBundleCount && placed.Count < treeCount; i++)
        {
            float x = RandomRange(random, -InnerHalfWidth, InnerHalfWidth);
            float z = RandomRange(random, zMin, zMax);
            PlaceBundle(root, x, z, RandomRange(random, treeBundleRadius.x, treeBundleRadius.y), random, placed, prefabBaseScale);
        }

        // Stage D: patchy forest fill on the ground between everything else.
        float forestThreshold = Mathf.Lerp(0.65f, 0.25f, forestDensity);
        int attempts = treeCount * 60;
        for (int attempt = 0; attempt < attempts && placed.Count < treeCount; attempt++)
        {
            float x = RandomRange(random, -InnerHalfWidth, InnerHalfWidth);
            float z = RandomRange(random, zMin, zMax);
            float forest = Mathf.PerlinNoise(x * 0.02f + seed * 0.17f, z * 0.02f - seed * 0.41f);
            if (forest < forestThreshold)
                continue;
            TryPlaceTree(root, x, z, treeSpacing, placed, random, prefabBaseScale);
        }
        if (Application.isPlaying)
        {
            NPCRideField.ClearPendingBlockers();
            foreach (TreePlacement t in treePlacements)
                NPCRideField.RegisterBlocker(GroundWorld(t.x, t.z), treeColliderRadius);
        }
    }

    /// <summary>A tight, slightly elongated clump of trees. Invalid spots (lanes, cliffs) are skipped.</summary>
    private void PlaceBundle(Transform root, float cx, float cz, float radius,
        System.Random random, List<Vector2> placed, Vector3 prefabBaseScale)
    {
        int target = random.Next(Mathf.Min(treeBundleSize.x, treeBundleSize.y),
            Mathf.Max(treeBundleSize.x, treeBundleSize.y) + 1);
        float aspect = RandomRange(random, 0.6f, 1.6f);
        int made = 0;
        for (int attempt = 0; attempt < target * 12 && made < target && placed.Count < treeCount; attempt++)
        {
            float angle = RandomRange(random, 0f, 2f * Mathf.PI);
            float dist = Mathf.Sqrt((float)random.NextDouble()) * radius;
            float x = cx + Mathf.Cos(angle) * dist * aspect;
            float z = cz + Mathf.Sin(angle) * dist / aspect;
            if (TryPlaceTree(root, x, z, treeBundleSpacing, placed, random, prefabBaseScale))
                made++;
        }
    }

    private bool TryPlaceTree(Transform root, float x, float z, float spacing,
        List<Vector2> placed, System.Random random, Vector3 prefabBaseScale)
    {
        if (!IsValidTreeSpot(x, z))
            return false;

        Vector2 candidate = new Vector2(x, z);
        float minSqr = spacing * spacing;
        for (int i = 0; i < placed.Count; i++)
            if ((placed[i] - candidate).sqrMagnitude < minSqr)
                return false;

        TreePlacement placement = new TreePlacement
        {
            x = x,
            z = z,
            yaw = RandomRange(random, 0f, 360f),
            scale = RandomRange(random, treeScaleRange.x, treeScaleRange.y),
            baseScale = prefabBaseScale,
            groundPoint = transform.TransformPoint(new Vector3(x, CalculateSurfaceHeight(x, z), z))
        };

        // In the editor keep the full preview. During play, keep only deterministic
        // placement data and instantiate the trees as they enter the camera view.
        if (!Application.isPlaying || !cullTreesByCamera)
        {
            GameObject tree = InstantiateTree(treePrefab, root);
            if (tree == null)
                return false;
            ConfigureTree(tree, placement, placed.Count + 1);
        }
        else
        {
            treePlacements.Add(placement);
        }

        placed.Add(candidate);
        return true;
    }

    private void ConfigureTree(GameObject tree, TreePlacement placement, int number)
    {
        Vector3 groundPoint = placement.groundPoint;
        tree.transform.position = groundPoint;
        tree.transform.rotation = transform.rotation * Quaternion.Euler(0f, placement.yaw, 0f);
        tree.transform.localScale = Vector3.Scale(placement.baseScale, Vector3.one * placement.scale);
        AlignTreeBottom(tree, groundPoint);
        tree.name = $"Snow Tree {number:000}";

        // The imported tree prefab includes the generic crash handler. Keep it off
        // when trees are being used as scenery without colliders.
        Obstacle obstacle = tree.GetComponent<Obstacle>();
        if (!addTreeColliders && obstacle != null)
            obstacle.enabled = false;

        Renderer[] treeRenderers = tree.GetComponentsInChildren<Renderer>();
        for (int i = 0; i < treeRenderers.Length; i++)
            treeRenderers[i].allowOcclusionWhenDynamic = true;

        if (!addTreeColliders || tree.GetComponent<Collider>() != null)
            return;

        CapsuleCollider collider = tree.AddComponent<CapsuleCollider>();
        Vector3 lossyScale = tree.transform.lossyScale;
        float verticalScale = Mathf.Max(0.001f, Mathf.Abs(lossyScale.y));
        float radialScale = Mathf.Max(0.001f, Mathf.Max(Mathf.Abs(lossyScale.x), Mathf.Abs(lossyScale.z)));
        collider.height = treeColliderHeight / verticalScale;
        collider.radius = treeColliderRadius / radialScale;
        collider.center = tree.transform.InverseTransformPoint(
            groundPoint + Vector3.up * (treeColliderHeight * 0.5f));
    }

    private void CullTreesToCameraView()
    {
        Camera camera = broadcastView && broadcastView.isActiveAndEnabled ? broadcastView : Camera.main;
        if (camera == null || generatedTreesRoot == null)
            return;

        Vector3 cameraPosition = camera.transform.position;
        float distance = treeViewDistance;
        if (Application.platform == RuntimePlatform.WebGLPlayer)
            distance = Mathf.Min(distance, broadcastView ? 320f : 180f);
        float maxDistanceSqr = distance * distance;
        List<int> toHide = null;
        foreach (KeyValuePair<int, GameObject> pair in visibleTrees)
        {
            if (IsTreeInView(pair.Key, camera, cameraPosition, maxDistanceSqr,
                treeDespawnViewportPadding))
                continue;
            if (toHide == null)
                toHide = new List<int>();
            toHide.Add(pair.Key);
        }

        if (toHide != null)
        {
            for (int i = 0; i < toHide.Count; i++)
            {
                int index = toHide[i];
                GameObject tree = visibleTrees[index];
                visibleTrees.Remove(index);
                tree.SetActive(false);
                pooledTrees.Push(tree);
            }
        }

        for (int i = 0; i < treePlacements.Count; i++)
        {
            if (visibleTrees.ContainsKey(i)
                || !IsTreeInView(i, camera, cameraPosition, maxDistanceSqr, treeSpawnViewportPadding))
                continue;

            GameObject tree = pooledTrees.Count > 0 ? pooledTrees.Pop() : InstantiateTree(treePrefab, generatedTreesRoot);
            if (tree == null)
                continue;
            ConfigureTree(tree, treePlacements[i], i + 1);
            tree.SetActive(true);
            visibleTrees.Add(i, tree);
        }
    }

    private bool IsTreeInView(int index, Camera camera, Vector3 cameraPosition,
        float maxDistanceSqr, float viewportPadding)
    {
        TreePlacement placement = treePlacements[index];
        Vector3 point = placement.groundPoint;
        if ((point - cameraPosition).sqrMagnitude > maxDistanceSqr)
            return false;

        Vector3 viewport = camera.WorldToViewportPoint(point);
        return viewport.z > 0f
            && viewport.x >= -viewportPadding && viewport.x <= 1f + viewportPadding
            && viewport.y >= -viewportPadding && viewport.y <= 1f + viewportPadding;
    }

    protected virtual bool IsValidTreeSpot(float x, float z)
    {
        if (z < TopMargin || z > BottomLimit || JudgesDesk.InCameraZone(this,x,z))
            return false;
        if (GetEdgeDistance(x, z) < boundaryWidth + treeEdgeMargin)
            return false;
        if (DistanceToNearestPathEdge(x, z) < treePathClearance)
            return false;
        if (IsInsideLandmassFootprint(x, z, 1.12f) && !IsOnLandmassTop(x, z))
            return false;
        if (IsInsideHillFootprint(x, z, 1.05f))
            return false;
        if (IsOnSteepTerrain(x, z))
            return false;
        return true;
    }

    private bool IsOnSteepTerrain(float x, float z)
    {
        const float probeDistance = 2.5f;
        float slopeX = (CalculateReliefHeight(x + probeDistance, z)
            - CalculateReliefHeight(x - probeDistance, z)) / (2f * probeDistance);
        float slopeZ = (CalculateReliefHeight(x, z + probeDistance)
            - CalculateReliefHeight(x, z - probeDistance)) / (2f * probeDistance);
        return Mathf.Sqrt(slopeX * slopeX + slopeZ * slopeZ) > treeMaxHillSlope;
    }

    private Vector3 GetGroundPoint(float localX, float localZ)
    {
        float estimatedY = CalculateSurfaceHeight(localX, localZ);
        Vector3 rayOrigin = transform.TransformPoint(new Vector3(localX, estimatedY + 100f, localZ));
        Ray ray = new Ray(rayOrigin, -transform.up);
        if (meshCollider != null && meshCollider.Raycast(ray, out RaycastHit hit, 500f))
            return hit.point;

        return transform.TransformPoint(new Vector3(localX, estimatedY, localZ));
    }

    private void AlignTreeBottom(GameObject tree, Vector3 groundPoint)
    {
        Renderer[] renderers = tree.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0)
            return;

        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        float offset = groundPoint.y - bounds.min.y - treeGroundEmbedDepth;
        tree.transform.position += Vector3.up * offset;
    }

    // ------------------------------------------------------------------ shared helpers

    private bool AnyTreeWithin(float x, float z, float radius)
    {
        float r2 = radius * radius;
        for (int i = 0; i < treeXZ.Count; i++)
        {
            float dx = treeXZ[i].x - x;
            float dz = treeXZ[i].y - z;
            if (dx * dx + dz * dz < r2)
                return true;
        }
        return false;
    }

    protected float ReliefSlope(float x, float z)
    {
        const float probe = 2.5f;
        float sx = (CalculateReliefHeight(x + probe, z) - CalculateReliefHeight(x - probe, z)) / (2f * probe);
        float sz = (CalculateReliefHeight(x, z + probe) - CalculateReliefHeight(x, z - probe)) / (2f * probe);
        return Mathf.Sqrt(sx * sx + sz * sz);
    }

    /// <summary>Local-space surface normal from the full height field.</summary>
    private Vector3 SurfaceNormal(float x, float z)
    {
        const float d = 0.75f;
        float dx = (CalculateSurfaceHeight(x + d, z) - CalculateSurfaceHeight(x - d, z)) / (2f * d);
        float dz = (CalculateSurfaceHeight(x, z + d) - CalculateSurfaceHeight(x, z - d)) / (2f * d);
        return new Vector3(-dx, 1f, -dz).normalized;
    }

    private Vector3 GroundWorld(float x, float z)
    {
        return transform.TransformPoint(new Vector3(x, CalculateSurfaceHeight(x, z), z));
    }

    private static void AlignBottom(GameObject obj, Vector3 groundPoint, float embedDepth)
    {
        Renderer[] renderers = obj.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0)
            return;

        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        obj.transform.position += Vector3.up * (groundPoint.y - bounds.min.y - embedDepth);
    }

    private static void SafeDestroy(GameObject go)
    {
        if (go == null)
            return;
        go.SetActive(false);
        if (Application.isPlaying)
            Destroy(go);
        else
            DestroyImmediate(go);
    }

    protected void ClearGeneratedRoot(string rootName)
    {
        Transform old;
        while ((old = transform.Find(rootName)) != null)
        {
            old.name = rootName + " (old)";
            SafeDestroy(old.gameObject);
        }
    }

    // ------------------------------------------------------------------ rocks

    private void GenerateRocks()
    {
        ClearGeneratedRoot("Generated Rocks");

        if (rockCount <= 0 || rockPrefabs == null)
            return;

        List<GameObject> prefabs = new List<GameObject>();
        foreach (GameObject prefab in rockPrefabs)
            if (prefab != null)
                prefabs.Add(prefab);
        if (prefabs.Count == 0)
            return;

        Transform root = new GameObject("Generated Rocks").transform;
        root.SetParent(transform, false);

        System.Random random = new System.Random(seed * 7919 + 211);
        List<Vector2> rocks = new List<Vector2>(rockCount);
        float zMin = TopMargin + 2f;
        float zMax = BottomLimit;
        int attempts = rockCount * 40;

        for (int attempt = 0; attempt < attempts && rocks.Count < rockCount; attempt++)
        {
            float x = RandomRange(random, -InnerHalfWidth, InnerHalfWidth);
            float z = RandomRange(random, zMin, zMax);
            if (!TryPlaceRock(root, prefabs, x, z, rockSpacing, 1f, random, rocks))
                continue;

            if (random.NextDouble() >= rockClusterChance)
                continue;

            int extra = RandomCount(random, rockClusterSize);
            for (int e = 0; e < extra && rocks.Count < rockCount; e++)
            {
                for (int tries = 0; tries < 8; tries++)
                {
                    float angle = RandomRange(random, 0f, 2f * Mathf.PI);
                    float dist = RandomRange(random, 1f, rockClusterRadius);
                    if (TryPlaceRock(root, prefabs, x + Mathf.Cos(angle) * dist, z + Mathf.Sin(angle) * dist,
                        rockSpacing * 0.3f, RandomRange(random, 0.4f, 0.8f), random, rocks))
                        break;
                }
            }
        }
    }

    private bool TryPlaceRock(Transform root, List<GameObject> prefabs, float x, float z, float spacing,
        float sizeMultiplier, System.Random random, List<Vector2> rocks)
    {
        if (z < TopMargin + 2f || z > BottomLimit || JudgesDesk.InCameraZone(this,x,z))
            return false;
        if (GetEdgeDistance(x, z) < boundaryWidth + rockEdgeMargin)
            return false;
        if (DistanceToNearestPathEdge(x, z) < rockPathClearance)
            return false;
        if (IsInsideHillFootprint(x, z, 1.05f))
            return false;
        if (ReliefSlope(x, z) > rockMaxSlope)
            return false;
        if (AnyTreeWithin(x, z, rockTreeClearance))
            return false;

        Vector2 candidate = new Vector2(x, z);
        float minSqr = spacing * spacing;
        for (int i = 0; i < rocks.Count; i++)
            if ((rocks[i] - candidate).sqrMagnitude < minSqr)
                return false;

        GameObject prefab = prefabs[random.Next(prefabs.Count)];
        GameObject rock = InstantiateTree(prefab, root);
        if (rock == null)
            return false;

        float scale = RandomRange(random, rockScaleRange.x, rockScaleRange.y) * sizeMultiplier;
        Vector3 groundPoint = GroundWorld(x, z);
        Vector3 normal = transform.TransformDirection(SurfaceNormal(x, z));
        Vector3 up = Vector3.Slerp(transform.up, normal, rockAlignToGround);

        // Keep the prefab's own corrective rotation, then add a random spin and slight lean.
        Quaternion randomTurn = Quaternion.Euler(
            RandomRange(random, -rockRandomTilt, rockRandomTilt),
            RandomRange(random, 0f, 360f),
            RandomRange(random, -rockRandomTilt, rockRandomTilt));
        rock.transform.rotation = Quaternion.FromToRotation(transform.up, up) * randomTurn * prefab.transform.rotation;
        rock.transform.localScale = prefab.transform.localScale * scale;
        rock.transform.position = groundPoint;
        AlignBottom(rock, groundPoint, rockEmbedDepth * scale);
        rock.name = "Rock " + (rocks.Count + 1).ToString("000");

        rocks.Add(candidate);
        return true;
    }

    // ------------------------------------------------------------------ slope nets

    private void GenerateNets()
    {
        ClearGeneratedRoot("Generated Nets");

        if (!generateNets || netPrefab == null || pathCount <= 0)
            return;
        if (!MeasureNetPanel(out NetPanel panel))
        {
            Debug.LogWarning("ProceduralSlopeGenerator: could not measure the net prefab (it needs a Renderer).", this);
            return;
        }

        Transform root = new GameObject("Generated Nets").transform;
        root.SetParent(transform, false);

        const float step = 1f;
        float zMin = TopMargin + 2f;
        float zMax = BottomLimit;
        int panelNumber = 0;

        for (int p = 0; p < pathCount; p++)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                float runStart = -1f;
                float lastOpen = 0f;
                for (float z = zMin; z <= zMax + 0.001f; z += step)
                {
                    bool open = IsNetSpotOpen(p, side, z);
                    if (open)
                    {
                        if (runStart < 0f)
                            runStart = z;
                        lastOpen = z;
                    }

                    bool lastStep = z + step > zMax + 0.001f;
                    if (runStart >= 0f && (!open || lastStep))
                    {
                        float runEnd = lastOpen;
                        if (runEnd - runStart >= netMinRunLength)
                            PlaceNetRun(root, panel, p, side, runStart + netEndInset, runEnd - netEndInset, ref panelNumber);
                        runStart = -1f;
                    }
                }
            }
        }
    }

    private float NetEdgeX(int path, int side, float z)
    {
        return GetPathCenter(path, z) + side * (GetPathHalfWidth(path) + netPathOffset);
    }

    private bool IsNetSpotOpen(int path, int side, float z)
    {
        float x = NetEdgeX(path, side, z);
        if (Mathf.Abs(x) > InnerHalfWidth - 1f)
            return false;
        if (AnyTreeWithin(x, z, netTreeClearance))
            return false;

        // Never fence across another lane.
        for (int q = 0; q < pathCount; q++)
        {
            if (q == path)
                continue;
            if (Mathf.Abs(x - GetPathCenter(q, z)) < GetPathHalfWidth(q) + netPathOffset + 0.75f)
                return false;
        }
        return true;
    }

    private Vector3 NetEdgeWorld(int path, int side, float z)
    {
        float x = NetEdgeX(path, side, z);
        return GroundWorld(x, z);
    }

    /// <summary>
    /// Chains panels end to end along one lane edge. Each panel runs from one point on the terrain to the
    /// next point exactly one panel-length further, so it follows both the lane's curve and the slope.
    /// </summary>
    private void PlaceNetRun(Transform root, NetPanel panel, int path, int side, float z0, float z1, ref int panelNumber)
    {
        if (z1 - z0 < 1f)
            return;

        float chord = panel.width * (1f - netOverlap);
        float z = z0;
        Vector3 a = NetEdgeWorld(path, side, z);

        for (int guard = 0; guard < 4000 && z < z1; guard++)
        {
            // Find the z whose terrain point is exactly one panel-length from `a`.
            float lo = z;
            float hi = z + chord * 2f;
            for (int i = 0; i < 16; i++)
            {
                float mid = (lo + hi) * 0.5f;
                if (Vector3.Distance(NetEdgeWorld(path, side, mid), a) < chord)
                    lo = mid;
                else
                    hi = mid;
            }

            float nextZ = hi;
            if (nextZ > z1)
                break;

            Vector3 b = NetEdgeWorld(path, side, nextZ);
            PlaceNetPanel(root, panel, a, b, ++panelNumber);
            a = b;
            z = nextZ;
        }
    }

    private void PlaceNetPanel(Transform root, NetPanel panel, Vector3 a, Vector3 b, int number)
    {
        Vector3 along = b - a;
        if (along.sqrMagnitude < 1e-6f)
            return;

        // Aim the panel's length axis down the lane (pitched with the slope), keep it standing upright.
        Quaternion target = Quaternion.LookRotation(along.normalized, Vector3.up);
        Quaternion rotation = target * Quaternion.Inverse(panel.baseFrame);
        Vector3 panelUp = target * Vector3.up;

        // Put the middle of the panel's bottom edge on the middle of the a-b chord.
        Vector3 midpoint = (a + b) * 0.5f;
        Vector3 position = midpoint - panelUp * netGroundEmbedDepth - rotation * panel.bottomCenter;

        GameObject net = InstantiateTree(netPrefab, root);
        if (net == null)
            return;
        net.transform.SetPositionAndRotation(position, rotation);
        net.transform.localScale = panel.scale;
        net.name = "Slope Net " + number.ToString("000");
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

    private static int AxisIndex(Vector3 axis)
    {
        return Mathf.Abs(axis.x) > 0.5f ? 0 : (Mathf.Abs(axis.y) > 0.5f ? 1 : 2);
    }

    /// <summary>
    /// Spawns a throwaway copy of the net prefab and measures its mesh box in the ROOT's local space, so the
    /// result does not depend on how the model was rotated on import. It works out which local axis is the
    /// panel's height and which is its length.
    /// </summary>
    private bool MeasureNetPanel(out NetPanel panel)
    {
        panel = default;
        GameObject probe = InstantiateTree(netPrefab, null);
        if (probe == null)
            return false;

        Transform root = probe.transform;
        root.SetPositionAndRotation(Vector3.zero, netPrefab.transform.rotation);
        root.localScale = netPrefab.transform.localScale * netScale;

        bool any = false;
        Vector3 min = Vector3.zero, max = Vector3.zero;
        foreach (MeshFilter filter in probe.GetComponentsInChildren<MeshFilter>())
        {
            if (filter.sharedMesh == null)
                continue;
            Matrix4x4 toRoot = root.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            Bounds b = filter.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = b.center + new Vector3(
                    (i & 1) == 0 ? -b.extents.x : b.extents.x,
                    (i & 2) == 0 ? -b.extents.y : b.extents.y,
                    (i & 4) == 0 ? -b.extents.z : b.extents.z);
                Vector3 p = toRoot.MultiplyPoint3x4(corner);
                if (!any) { min = max = p; any = true; }
                else { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
            }
        }

        bool ok = false;
        if (any)
        {
            Vector3 scale = root.localScale;
            Vector3 center = (min + max) * 0.5f;
            Vector3 size = max - min; // root-local units, before root scale

            // Height axis: the root-local axis that points up while the prefab stands in the scene.
            Vector3 up = netUpAxis != NetAxis.Auto
                ? AxisVector(netUpAxis)
                : SnapToAxis(Quaternion.Inverse(root.rotation) * Vector3.up);
            int upIndex = AxisIndex(up);

            // Length axis: chosen by hand, or the larger of the two remaining axes.
            Vector3 length = AxisVector(netLengthAxis);
            if (netLengthAxis == NetAxis.Auto)
            {
                int best = -1;
                float bestSize = -1f;
                for (int i = 0; i < 3; i++)
                {
                    if (i == upIndex)
                        continue;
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

                // Bottom-middle: the box center pushed down (against `up`) to the panel's lower face.
                Vector3 bottomLocal = center - up * (size[upIndex] * 0.5f);
                panel.bottomCenter = Vector3.Scale(bottomLocal, scale);
                ok = panel.width > 0.01f;
            }
            else
            {
                Debug.LogWarning("ProceduralSlopeGenerator: Net Up Axis and Net Length Axis point along the same axis.", this);
            }
        }

        SafeDestroy(probe);
        return ok;
    }

    // ------------------------------------------------------------------ utilities

    private void OnDrawGizmosSelected()
    {
        if (pathTables == null)
            return;

        // Editor-only scene view guides. These are Gizmos, not mesh geometry, so they are
        // not included in a game build.
        Gizmos.color = Color.blue;
        for (int p = 0; p < pathTables.Length; p++)
        {
            float[] table = pathTables[p];
            if (table == null)
                continue;
            float halfWidth = GetPathHalfWidth(p);
            for (int i = 1; i < table.Length; i += 2)
            {
                float z0 = (i - 1) * PathSampleSpacing;
                float z1 = i * PathSampleSpacing;
                float x0 = table[i - 1];
                float x1 = table[i];
                Vector3 centerA = transform.TransformPoint(new Vector3(x0,
                    CalculateSurfaceHeight(x0, z0) + 0.7f, z0));
                Vector3 centerB = transform.TransformPoint(new Vector3(x1,
                    CalculateSurfaceHeight(x1, z1) + 0.7f, z1));
                Vector3 leftA = transform.TransformPoint(new Vector3(x0 - halfWidth,
                    CalculateSurfaceHeight(x0 - halfWidth, z0) + 0.7f, z0));
                Vector3 leftB = transform.TransformPoint(new Vector3(x1 - halfWidth,
                    CalculateSurfaceHeight(x1 - halfWidth, z1) + 0.7f, z1));
                Vector3 rightA = transform.TransformPoint(new Vector3(x0 + halfWidth,
                    CalculateSurfaceHeight(x0 + halfWidth, z0) + 0.7f, z0));
                Vector3 rightB = transform.TransformPoint(new Vector3(x1 + halfWidth,
                    CalculateSurfaceHeight(x1 + halfWidth, z1) + 0.7f, z1));
                Gizmos.DrawLine(centerA, centerB);
                Gizmos.DrawLine(leftA, leftB);
                Gizmos.DrawLine(rightA, rightB);
                if (i % 10 == 1)
                    Gizmos.DrawLine(leftA, rightA);
            }
        }
    }

    protected static float RandomRange(System.Random random, float min, float max)
    {
        if (max < min)
        {
            float swap = min;
            min = max;
            max = swap;
        }
        return min + (float)random.NextDouble() * (max - min);
    }

    protected static GameObject InstantiateTree(GameObject prefab, Transform parent)
    {
#if UNITY_EDITOR
        if (!Application.isPlaying)
            return UnityEditor.PrefabUtility.InstantiatePrefab(prefab, parent) as GameObject;
#endif
        return Instantiate(prefab, parent);
    }

    private void DestroyGeneratedObject(GameObject generatedObject)
    {
        if (generatedObject == null)
            return;

        if (Application.isPlaying || isValidating)
            Destroy(generatedObject);
        else
            DestroyImmediate(generatedObject);
    }

    private static Material CreateFallbackSnowMaterial()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            shader = Shader.Find("Standard");
        if (shader == null)
            return null;

        Material material = new Material(shader)
        {
            name = "Procedural Slope Snow Material",
            hideFlags = HideFlags.DontSave
        };
        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", new Color(0.86f, 0.92f, 0.98f));
        if (material.HasProperty("_Color"))
            material.SetColor("_Color", new Color(0.86f, 0.92f, 0.98f));
        return material;
    }

    private void DestroyMesh(Mesh mesh)
    {
        if (mesh == null)
            return;

        if (Application.isPlaying || isValidating)
            Destroy(mesh);
        else
            DestroyImmediate(mesh);
    }
}
