using UnityEngine;

/// <summary>
/// Marks a jump ramp (the player gets no snow/uphill friction on it) and, optionally, builds a simple
/// curved kicker mesh so you don't need a model.
///
/// Origin = middle of the entry edge, +Z = direction of travel, lip at z = length.
///
/// PREFAB: empty object -> add JumpRamp -> give the MeshRenderer a material -> set the layer to your
/// Ground layer -> drag into the Project window. If you use your own model, turn Build Mesh off,
/// put this on the model's root and give the model a MeshCollider.
/// </summary>
[ExecuteAlways]
public class JumpRamp : MonoBehaviour
{
    public bool buildMesh = true;
    [Min(2f)] public float length = 10f;
    [Min(2f)] public float width = 8f;
    [Min(0.3f)] public float height = 3.5f;
    [Range(4, 32)] public int segments = 14;

    private Mesh mesh;

    void OnEnable() { Build(); }

#if UNITY_EDITOR
    void OnValidate() { UnityEditor.EditorApplication.delayCall += () => { if (this != null) Build(); }; }
#endif

    public void Build()
    {
        if (!buildMesh || !gameObject.scene.IsValid()) return;

        MeshFilter filter = GetComponent<MeshFilter>();
        if (filter == null) filter = gameObject.AddComponent<MeshFilter>();
        if (GetComponent<MeshRenderer>() == null) gameObject.AddComponent<MeshRenderer>();
        MeshCollider col = GetComponent<MeshCollider>();
        if (col == null) col = gameObject.AddComponent<MeshCollider>();

        var v = new System.Collections.Generic.List<Vector3>();
        var t = new System.Collections.Generic.List<int>();
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(c); v.Add(d);
            t.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
        }

        float half = width * 0.5f;
        const float bottom = -1f; // skirt sinks into the snow so there are no gaps
        for (int s = 0; s < segments; s++)
        {
            float u0 = s / (float)segments, u1 = (s + 1) / (float)segments;
            float z0 = u0 * length, z1 = u1 * length;
            float y0 = height * u0 * u0 - 0.03f, y1 = height * u1 * u1 - 0.03f;

            Quad(new Vector3(-half, y0, z0), new Vector3(-half, y1, z1), new Vector3(half, y1, z1), new Vector3(half, y0, z0));
            Quad(new Vector3(-half, bottom, z0), new Vector3(-half, bottom, z1), new Vector3(-half, y1, z1), new Vector3(-half, y0, z0));
            Quad(new Vector3(half, bottom, z0), new Vector3(half, y0, z0), new Vector3(half, y1, z1), new Vector3(half, bottom, z1));
        }
        float lip = height - 0.03f;
        Quad(new Vector3(-half, bottom, length), new Vector3(half, bottom, length), new Vector3(half, lip, length), new Vector3(-half, lip, length));

        if (mesh == null) mesh = new Mesh { name = "Jump Ramp", hideFlags = HideFlags.DontSave };
        mesh.Clear();
        mesh.SetVertices(v);
        mesh.SetTriangles(t, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        filter.sharedMesh = mesh;
        col.sharedMesh = null;
        col.sharedMesh = mesh;
    }
}
