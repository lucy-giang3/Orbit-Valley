using UnityEngine;

public sealed class LodgeView : MonoBehaviour
{
    Material glass, sky, snow;
    Mesh terrain;

    public void Build(MeshRenderer window, GameObject pine)
    {
        var slots=window.sharedMaterials;
        int pane=System.Array.FindIndex(slots,m=>m && m.name=="WindowBlue");
        if(pane<0)return;
        var wall=GameObject.Find("Plane.001").GetComponent<MeshFilter>();
        wall.sharedMesh=Resources.Load<Mesh>("LodgeWall");
        glass=new Material(Resources.Load<Shader>("Night/LodgeGlass"));
        sky=new Material(Resources.Load<Shader>("Night/Summit"));
        RenderSettings.skybox=sky;
        snow=new Material(slots[pane]);
        snow.color=new Color(.69f,.81f,1);
        snow.SetFloat("_Smoothness",.05f);
        snow.EnableKeyword("_EMISSION");
        snow.SetColor("_EmissionColor",new Color(.075f,.13f,.28f));
        slots[pane]=glass;
        window.sharedMaterials=slots;
        window.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;

        var hill=new GameObject("Lodge snowfield");
        hill.transform.SetParent(transform);
        hill.transform.position=window.bounds.center+new Vector3(0,-2.12f,.18f);
        const int cols=100, rows=65;
        var vertices=new Vector3[(cols+1)*(rows+1)];
        var triangles=new int[cols*rows*6];
        int k=0;
        for(int z=0;z<=rows;z++)
        for(int x=0;x<=cols;x++)
        {
            int i=z*(cols+1)+x;
            float across=(x-cols*.5f)*(1+z*.04f);
            float depth=z*(1+z*.018f);
            vertices[i]=new Vector3(across,Height(across,depth),depth);
            if(x==cols||z==rows)continue;
            triangles[k++]=i;triangles[k++]=i+cols+1;triangles[k++]=i+1;
            triangles[k++]=i+1;triangles[k++]=i+cols+1;triangles[k++]=i+cols+2;
        }
        terrain=new Mesh{name="Lodge snowdrifts",vertices=vertices,triangles=triangles};
        terrain.RecalculateNormals();
        hill.AddComponent<MeshFilter>().sharedMesh=terrain;
        hill.AddComponent<MeshRenderer>().sharedMaterial=snow;

        // Keep a winding clearing open between the two stands of course pines.
        var rng=new System.Random(431);
        for(int j=0;j<64;j++)
        {
            float z=9+j*1.05f;
            float x=Mathf.Sin(z*.13f)*2+(j%2==0?1:-1)*(7+z*.12f+(float)rng.NextDouble()*(6+z*.55f));
            var tree=Instantiate(pine,hill.transform);
            tree.transform.localPosition=new Vector3(x,Height(x,z),z);
            var parts=tree.GetComponentsInChildren<Renderer>();
            Bounds TreeBounds()
            {
                var b=parts[0].bounds;
                foreach(var part in parts)b.Encapsulate(part.bounds);
                return b;
            }
            var bounds=TreeBounds();
            float size=3.4f+(float)rng.NextDouble()*4.2f;
            tree.transform.localScale*=size/Mathf.Max(bounds.size.y,.1f);
            float baseY=TreeBounds().min.y;
            tree.transform.position+=Vector3.up*(tree.transform.position.y-baseY-.32f);
            foreach(var c in tree.GetComponentsInChildren<Collider>())c.enabled=false;
        }
    }

    static float Height(float x,float z)
    {
        float bank=Mathf.SmoothStep(0,1,Mathf.Abs(x-4*Mathf.Sin(z*.13f))/10);
        float noise=Mathf.PerlinNoise(24+x*.075f,z*.065f);
        return z*.056f+Mathf.Min(z*.16f,1)*(bank*(.3f+1.6f*noise)+.22f*Mathf.Sin(x*.6f+z*.45f))
            +Mathf.Max(0,z-36)*.065f*noise;
    }
    void OnDestroy()
    {
        if(terrain)Destroy(terrain);
        if(glass)Destroy(glass);
        if(sky)Destroy(sky);
        if(snow)Destroy(snow);
    }
}
