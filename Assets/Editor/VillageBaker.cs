using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static UnityEngine.Mathf;

// Bake in the placed transforms so spacing is in metres even on scaled FBX objects.
// Slots 0..5: masonry/timber, roof, fascia, plinth, window, door.
public static class VillageBaker
{
    [MenuItem("Tools/Snowboard/Bake village facades")]
    public static void Run()
    {
        const string path="Assets/Scenes/SlopeTestScene.unity";
        var scene=SceneManager.GetSceneByPath(path);
        bool opened=!scene.isLoaded;
        if(opened) scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Additive);
        try
        {
            Physics.SyncTransforms();
            if(!AssetDatabase.IsValidFolder("Assets/Resources/Night/Facades"))
                AssetDatabase.CreateFolder("Assets/Resources/Night","Facades");
            foreach(var root in scene.GetRootGameObjects())
            {
                if(root.name!="houses" && root.name!="skilodgemodel") continue;
                foreach(var f in root.GetComponentsInChildren<MeshFilter>())
                {
                    if(f.name=="Plane" || f.name=="LightPoles" || f.sharedMesh.vertexCount==0) continue;
                    var bake=new Facade(f,root.name=="skilodgemodel");
                    var mesh=bake.Build();
                    string dst="Assets/Resources/Night/Facades/"+root.name+"_"+f.name+".asset";
                    var old=AssetDatabase.LoadAssetAtPath<Mesh>(dst);
                    if(old) { EditorUtility.CopySerialized(mesh,old); Object.DestroyImmediate(mesh); }
                    else AssetDatabase.CreateAsset(mesh,dst);
                }
            }
            AssetDatabase.SaveAssets();
        }
        finally { if(opened) EditorSceneManager.CloseScene(scene,true); }
    }

    sealed class Facade
    {
        readonly MeshFilter filter;
        readonly bool lodge;
        readonly List<Vector3> vertices=new();
        readonly List<Vector2> uv=new();
        readonly List<Vector2> bands=new();
        readonly List<Vector2> cells=new();
        readonly List<int>[] slots=Enumerable.Range(0,6).Select(_=>new List<int>()).ToArray();
        readonly List<Face> faces=new();
        class Face
        {
            public Vector3 a,b,c,n;
            public float low,high;
            public bool wall;
        }

        public Facade(MeshFilter f,bool wood){filter=f;lodge=wood;}

        void Polygon(int slot,Vector3[] points,Vector2[] coords=null,Vector2 band=default,Vector2 cell=default)
        {
            int start=vertices.Count;
            for(int j=0;j<points.Length;j++)
            {
                vertices.Add(filter.transform.InverseTransformPoint(points[j]));
                uv.Add(coords==null?Vector2.zero:coords[j]);
                bands.Add(band);cells.Add(cell);
                if(j<2) continue;
                slots[slot].Add(start);slots[slot].Add(start+j-1);slots[slot].Add(start+j);
            }
        }

        public Mesh Build()
        {
            var src=filter.sharedMesh;
            var v=src.vertices.Select(filter.transform.TransformPoint).ToArray();
            int[] idx=src.triangles;
            for(int i=0;i<idx.Length;i+=3)
            {
                var a=v[idx[i]];var b=v[idx[i+1]];var c=v[idx[i+2]];
                var normal=Vector3.Cross(b-a,c-a).normalized;
                float lo=Min(a.y,b.y,c.y),hi=Max(a.y,b.y,c.y);
                bool body=!lodge || filter.name=="Cube";
                bool wall=body && Abs(normal.y)<.025f && hi-lo>4.1f;
                if(wall && !lodge)
                {
                    var cross=Vector3.Cross(b-a,c-a);
                    // Vertical span alone also catches the tall, narrow fascia.
                    float run=Max(Vector3.ProjectOnPlane(b-a,Vector3.up).magnitude,
                        Vector3.ProjectOnPlane(c-a,Vector3.up).magnitude,
                        Vector3.ProjectOnPlane(c-b,Vector3.up).magnitude);
                    if(run>2 && cross.magnitude/run<1.2f)
                    {
                        Polygon(1,new[]{a,b,c});
                        continue;
                    }
                }
                faces.Add(new Face{a=a,b=b,c=c,n=normal,low=lo,high=hi,wall=wall});
                if(!wall)
                {
                    bool roof=(normal.y>.28f || (!lodge && normal.y<-.28f && Abs(normal.y)<.98f)) && hi-lo>.48f;
                    Polygon(roof?1:2,new[]{a,b,c});
                }
            }
            var groups=faces.Where(t=>t.wall).GroupBy(t=>(
                RoundToInt(t.n.x*1000),RoundToInt(t.n.z*1000),RoundToInt(Vector3.Dot(t.a,t.n)*10)));
            foreach(var group in groups) Wall(group.ToList());
            var mesh=new Mesh{name=filter.name+" architectural surfaces"};
            mesh.SetVertices(vertices); mesh.SetUVs(0,uv);mesh.SetUVs(1,bands);mesh.SetUVs(2,cells);
            mesh.subMeshCount=slots.Length;
            for(int i=0;i<slots.Length;i++)mesh.SetTriangles(slots[i],i);
            mesh.RecalculateNormals();mesh.RecalculateBounds();
            Debug.Log("SLOTS "+filter.name+" "+string.Join(",",slots.Select(s=>s.Count/3)));
            return mesh;
        }

        static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
        static bool Inside(Vector2 p,Vector2 a,Vector2 b,Vector2 c)
        {
            float u=Cross(b-a,p-a),v=Cross(c-b,p-b),w=Cross(a-c,p-c);
            return (u>=-.002f && v>=-.002f && w>=-.002f)||(u<=.002f && v<=.002f && w<=.002f);
        }

        void Wall(List<Face> group)
        {
            var first=group[0];
            var n=Vector3.ProjectOnPlane(first.n,Vector3.up).normalized;
            var axis=Vector3.Cross(Vector3.up,n);
            var origin=n*Vector3.Dot(n,first.a);
            Vector2 Project(Vector3 p)=>new(Vector3.Dot(axis,p),p.y);
            Vector3 Point(float x,float y)=>origin+axis*x+Vector3.up*y;
            var verts=group.SelectMany(f=>new[]{f.a,f.b,f.c}).ToArray();
            float bottom=group.Min(f=>f.low),top=group.Max(f=>f.high);
            float left=verts.Min(p=>Project(p).x),right=verts.Max(p=>Project(p).x);
            float Ground(float x)
            {
                var p=Point(x,40)+n*.45f;
                return Physics.Raycast(p,Vector3.down,out var h,240,64,QueryTriggerInteraction.Ignore)?Max(bottom,h.point.y):bottom;
            }
            // Only thin sloping verge strips belong to the roof. The broad
            // triangle between the two slopes is masonry up to the ridge.
            // Clip wall triangles against a foundation plane, preserving shared edges.
            float sill=Min(top,Ground((left+right)*.5f)+1.05f);
            foreach(var f in group)
            {
                var tri=new[]{f.a,f.b,f.c};
                var lower=new List<Vector3>();var upper=new List<Vector3>();
                for(int j=0;j<3;j++)
                {
                    var a=tri[j];var b=tri[(j+1)%3];
                    (a.y<sill?lower:upper).Add(a);
                    if((a.y<sill)==(b.y<sill))continue;
                    var cut=Vector3.Lerp(a,b,(sill-a.y)/(b.y-a.y));
                    lower.Add(cut);upper.Add(cut);
                }
                if(lower.Count>=3)Polygon(3,lower.ToArray());
                if(upper.Count>=3)Polygon(0,upper.ToArray());
            }
            // A window needs a complete rectangle on the same plane, clear of the
            // eaves, roof intersections, grade and edges of neighbouring sections.
            // Projecting upper storeys must never acquire their own front doors.
            float entryCeiling=filter.GetComponent<Renderer>().bounds.min.y+8;
            float pitch=lodge?5.1f:5.6f;
            int columns=FloorToInt((right-left+.6f)/pitch);
            for(int col=0;col<columns;col++)
            {
                float x=(left+right)*.5f+(col-(columns-1)*.5f)*pitch;
                float grade=Max(Ground(x-1.6f),Ground(x),Ground(x+1.6f));
                float baseY=Max(bottom,Ceil((grade-bottom-.25f)/6.1f)*6.1f+bottom);
                for(int row=0;row<10;row++)
                {
                    bool door=row==0 && grade<=entryCeiling && (col-columns/2)%6==0 && top-grade>7 && right-left>7;
                    float y=door?grade-.04f:baseY+1.35f+6.1f*row;
                    float h=door?4.75f:3.58f,w=door?1.68f:1.34f;
                    if(y+h>top-.8f)break;
                    if(!door && y<Max(grade+1,sill))continue;
                    bool valid=true;
                    for(int j=-1;j<=1 && valid;j++)
                    for(int k=0;k<=3;k++)
                    {
                        Vector2 probe=new(x+j*(w+.29f),y+.07f+(h+.57f)*k/3);
                        if(!group.Any(f=>Inside(probe,Project(f.a),Project(f.b),Project(f.c)))){valid=false;break;}
                    }
                    if(!valid)continue;
                    // Reject a roof or projecting belt crossing the opening.
                    if(faces.Any(f=>!f.wall && f.high>y+.12f && f.low<y+h+.24f &&
                        Intersects(f,axis,n,Point(x,y),w)))continue;
                    Vector3 offset=n*.048f;
                    Polygon(door?5:4,new[]{Point(x-w,y)+offset,Point(x+w,y)+offset,
                        Point(x+w,y+h)+offset,Point(x-w,y+h)+offset},
                        new[]{Vector2.zero,Vector2.right,Vector2.one,Vector2.up},new Vector2(grade+1,top-.65f),new Vector2(Round(x/pitch),Round(y/6.1f)+Round(origin.z)));
                }
            }
        }
        static bool Intersects(Face f,Vector3 axis,Vector3 n,Vector3 center,float width)
        {
            var a=f.a-center;var b=f.b-center;var c=f.c-center;
            float x=Vector3.Dot(axis,a),y=Vector3.Dot(axis,b),z=Vector3.Dot(axis,c);
            if(Min(x,y,z)>width || Max(x,y,z)<-width)return false;
            x=Vector3.Dot(n,a);y=Vector3.Dot(n,b);z=Vector3.Dot(n,c);
            return Min(x,y,z)<.38f && Max(x,y,z)>.06f;
        }
    }
}
