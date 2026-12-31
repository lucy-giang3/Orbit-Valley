using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using System.Linq;

// Leave the imported FBX and the original wall collider intact.
public static class LodgeWallBaker
{
    [MenuItem("Tools/Snowboard/Bake lodge window")]
    public static void Bake()
    {
        const string path="Assets/Scenes/LodgeScene 1.unity";
        var scene=SceneManager.GetSceneByPath(path);
        bool opened=!scene.isLoaded;
        if(opened)scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Additive);
        try
        {
            var filters=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<MeshFilter>()).ToArray();
            var wall=filters.First(f=>f.name=="Plane.001");
            var window=filters.First(f=>f.name=="Windows.001");
            var glass=window.sharedMesh.GetSubMesh(1).bounds;
            Vector3 min=window.transform.TransformPoint(glass.min),max=window.transform.TransformPoint(glass.max);
            var mesh=Object.Instantiate(wall.sharedMesh);
            mesh.name="Lodge wall with window";
            var vertices=mesh.vertices.ToList();
            var uv=mesh.uv.ToList();
            var indices=mesh.GetTriangles(1).ToList();
            // Both sides of the back wall are uninterrupted quads.
            int removed=0;
            for(int i=indices.Count-3;i>=0;i-=3)
            {
                var points=indices.GetRange(i,3).Select(j=>wall.transform.TransformPoint(vertices[j])).ToArray();
                if(points.Min(v=>v.z)<min.z-.02f || points.Max(v=>v.x)-points.Min(v=>v.x)<8 ||
                    points.Max(v=>v.y)-points.Min(v=>v.y)<3)continue;
                indices.RemoveRange(i,3);
                removed++;
                if(Vector3.Cross(points[1]-points[0],points[2]-points[0]).z>0 || removed%2!=0)continue;
                float x0=points.Min(v=>v.x),x1=points.Max(v=>v.x),y0=points.Min(v=>v.y),y1=points.Max(v=>v.y);
                float l=Mathf.Min(min.x,max.x),r=Mathf.Max(min.x,max.x),b=Mathf.Min(min.y,max.y),t=Mathf.Max(min.y,max.y);
                void Panel(float left,float bottom,float right,float top)
                {
                    int start=vertices.Count;
                    foreach(var v in new[]{new Vector2(left,bottom),new Vector2(left,top),new Vector2(right,top),new Vector2(right,bottom)})
                    {
                        vertices.Add(wall.transform.InverseTransformPoint(new Vector3(v.x,v.y,points[0].z)));
                        uv.Add(v);
                    }
                    indices.AddRange(new[]{start,start+1,start+2,start,start+2,start+3});
                }
                Panel(x0,y0,l,y1);Panel(r,y0,x1,y1);Panel(l,y0,r,b);Panel(l,t,r,y1);
            }
            if(removed!=4)throw new System.InvalidOperationException("Review lodge FBX rear wall topology.");
            mesh.SetVertices(vertices);mesh.SetUVs(0,uv);mesh.SetTriangles(indices,1);
            mesh.RecalculateNormals();mesh.RecalculateTangents();
            const string dst="Assets/Resources/LodgeWall.asset";
            var old=AssetDatabase.LoadAssetAtPath<Mesh>(dst);
            if(old){EditorUtility.CopySerialized(mesh,old);Object.DestroyImmediate(mesh);}
            else AssetDatabase.CreateAsset(mesh,dst);
            AssetDatabase.SaveAssets();
        }
        finally{if(opened)EditorSceneManager.CloseScene(scene,true);}
    }
}
