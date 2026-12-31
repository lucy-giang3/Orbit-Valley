using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Installed only in the competition slope. All generated objects belong to that scene.
public sealed class NightCourse : MonoBehaviour
{
    readonly List<Light> floods = new();
    readonly List<Material> created = new();
    readonly List<Vector3> kickers = new();
    PhysicsMaterial glide;
    Transform rider;
    ProceduralSlopeGenerator hill;
    GameObject pole;
    Material steel, lamp, marker, snow;
    float nextLightCheck;

    Material Surface(string shader)
    {
        var material = new Material(Resources.Load<Shader>("Night/"+shader));
        created.Add(material);
        return material;
    }

    Material Lit(Color tint)
    {
        var mat = new Material(Resources.Load<JudgeModels>("Broadcast/Judges").tabletop);
        mat.color = tint;
        created.Add(mat);
        return mat;
    }

    public void Prepare(ProceduralSlopeGenerator slope, SnowboardController player)
    {
        hill = slope;
        rider = player.transform;
        RenderSettings.skybox = Surface("Summit");
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(.42f,.54f,.78f);
        RenderSettings.ambientEquatorColor = new Color(.28f,.37f,.57f);
        RenderSettings.ambientGroundColor = new Color(.23f,.29f,.45f);
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = new Color(.25f,.35f,.51f);
        RenderSettings.fogStartDistance = 54;
        RenderSettings.fogEndDistance = 425;
        foreach(var light in FindObjectsByType<Light>())
        {
            if (light.type != LightType.Directional) continue;
            light.color = new Color(.58f,.72f,1f);
            light.intensity = .61f;
            light.transform.rotation = Quaternion.Euler(38,-34,0);
        }

        steel = Lit(new Color(.045f,.055f,.073f));
        snow = Lit(new Color(.82f,.91f,1));
        lamp = Surface("Beacon");
        lamp.SetColor("_Color",new Color(2.1f,2.7f,3));
        marker = Surface("Beacon");
        marker.SetColor("_Color",new Color(1.1f,.008f,.014f));
        pole = Resources.Load<GameObject>("Night/Floodlight");
        Village();
        FinishZone();
        Storm();
        glide = new PhysicsMaterial("Board glide") { dynamicFriction=0, staticFriction=0,
            frictionCombine=PhysicsMaterialCombine.Minimum, bounciness=0 };
        player.GetComponent<Collider>().sharedMaterial = glide;
        player.pushMaxSpeed = 15;
        player.snowFriction = .005f;
        player.slideFriction = .07f;
        player.uphillDrag = .28f;
        player.uphillSlideFriction = .9f;
        player.groundStickForce = 4;
        foreach(var ramp in GameObject.FindGameObjectsWithTag("Ramp"))
        {
            foreach(var col in ramp.GetComponentsInChildren<Collider>())
            {
                col.sharedMaterial = glide;
                kickers.Add(col.bounds.center);
            }
        }
        for(int path=0;path<hill.TrailCount;path++)
        {
            // Alternate shoulders, keeping the centre clear of poles and ramp entries.
            int side = path%2==0 ? 1 : -1;
            for(float z=100;z<hill.RunoutStart-30;z+=64)
            {
                float offset = side * hill.TrailWidth(path)*.86f;
                Vector3 foot = hill.TrailPoint(path,z,offset);
                Vector3 aim = hill.TrailPoint(path,z-14);
                PlacePole(foot,aim);
                side = -side;
            }
            for(float z=188;z<hill.RunoutStart-90;z+=156) AddRamp(path,z);
        }
        RefreshLights();
    }

    Mesh finishMesh;
    GameObject finishZone;
    public void HideFinishZone()
    {
        if(finishZone)finishZone.SetActive(false);
    }
    void FinishZone()
    {
        var go=new GameObject("End zone");
        finishZone=go;
        go.transform.SetParent(transform,true);
        var vertices=new List<Vector3>();
        var uv=new List<Vector2>();
        var triangles=new List<int>();
        void Edge(float x,float z,float u)
        {
            var p=hill.FinishPoint(x,z);
            int i=vertices.Count;
            vertices.Add(p-Vector3.up*.25f);
            vertices.Add(p+Vector3.up*2.2f);
            uv.Add(new Vector2(u,0));
            uv.Add(new Vector2(u,1));
            if(i>0)triangles.AddRange(new[]{i-2,i-1,i,i,i-1,i+1});
        }
        float w=hill.FinishHalfWidth;
        int n=Mathf.CeilToInt(w*2);
        for(int j=0;j<=n;j++)Edge(Mathf.Lerp(-w,w,j/(float)n),0,j);
        Edge(w,9,n+9);
        for(int j=0;j<=n;j++)Edge(Mathf.Lerp(w,-w,j/(float)n),9,n+9+j);
        Edge(-w,0,n*2+18);
        finishMesh=new Mesh{name="Finish perimeter"};
        finishMesh.SetVertices(vertices);
        finishMesh.SetUVs(0,uv);
        finishMesh.SetTriangles(triangles,0);
        go.AddComponent<MeshFilter>().sharedMesh=finishMesh;
        var renderer=go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial=Surface("Finish");
        renderer.shadowCastingMode=ShadowCastingMode.Off;
    }

    void Village()
    {
        ApplySurfaces("houses",false);
        ApplySurfaces("skilodgemodel",true);
        var houses = GameObject.Find("houses");
        if (houses)
        foreach(var mesh in houses.GetComponentsInChildren<MeshRenderer>())
        {
            if (mesh.name=="LightPoles")
            {
                mesh.sharedMaterial = steel;
                // This export contains two lamps facing uphill in one mesh.
                Bounds b = mesh.bounds;
                foreach(float sign in new[]{-1f,1f})
                {
                    Vector3 head = b.center + new Vector3(sign*b.extents.x*.9f,b.extents.y*.77f,-b.extents.z*.92f);
                    Fixture(head,Vector3.back,1.3f,head+Vector3.back*18+Vector3.down*18);
                }
            }
        }
    }

    void ApplySurfaces(string group,bool timber)
    {
        var root=GameObject.Find(group);
        if(!root) return;
        var slots=new Material[6];
        for(int i=0;i<slots.Length;i++)
        {
            slots[i]=Surface("Village");
            slots[i].SetFloat("_Lodge",timber?1:0);
            slots[i].SetFloat("_SurfaceKind",i);
        }
        foreach(var filter in root.GetComponentsInChildren<MeshFilter>())
        {
            if(filter.name=="Plane" || filter.name=="LightPoles" || filter.sharedMesh.vertexCount==0) continue;
            var baked=Resources.Load<Mesh>("Night/Facades/"+group+"_"+filter.name);
            if(!baked) { Debug.LogWarning("Missing facade bake for "+filter.name); continue; }
            filter.sharedMesh=baked;
            filter.GetComponent<MeshRenderer>().sharedMaterials=slots;
        }
    }

    void Storm()
    {
        var anchor = GameObject.Find("BlizzardParticles");
        if (!anchor || !anchor.TryGetComponent<ParticleSystem>(out var flakes)) return;
        var main = flakes.main;
        main.maxParticles = Application.platform == RuntimePlatform.WebGLPlayer ? 3300 : 8600;
        // The emitter follows the rider. Keep the densest snow ahead and upwind.
        var box = flakes.shape;
        box.shapeType = ParticleSystemShapeType.Box;

        box.rotation = Quaternion.Inverse(anchor.transform.rotation).eulerAngles;
        box.scale = new Vector3(24,10,31);
        box.position = anchor.transform.InverseTransformVector(new Vector3(4,1,7));
        var renderer = flakes.GetComponent<ParticleSystemRenderer>();
        renderer.maxParticleSize = .018f;
        main.startSize = new ParticleSystem.MinMaxCurve(.025f,.076f);
        main.startLifetime = new ParticleSystem.MinMaxCurve(2.4f,3.7f);
        main.startSpeed = 0;
        var emission = flakes.emission;
        emission.rateOverTime = Application.platform == RuntimePlatform.WebGLPlayer ? 980 : 2590;
        var velocity = flakes.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.x = new ParticleSystem.MinMaxCurve(-4.8f,-2.3f);
        velocity.y = new ParticleSystem.MinMaxCurve(-6.5f,-3.8f);
        velocity.z = new ParticleSystem.MinMaxCurve(-4,-1.5f);
        var noise = flakes.noise;
        noise.enabled = true;
        noise.strength = .85f;
        noise.frequency = .37f;
        noise.scrollSpeed = .45f;
        noise.quality = ParticleSystemNoiseQuality.Low;
    }

    void PlacePole(Vector3 foot,Vector3 aim)
    {
        Vector3 forward = Vector3.ProjectOnPlane(aim-foot,Vector3.up).normalized;
        var post = Instantiate(pole,foot-Vector3.up*.28f,Quaternion.LookRotation(forward),transform);
        post.GetComponentInChildren<MeshRenderer>().sharedMaterial = steel;
        Fixture(post.transform.TransformPoint(0,14.3f,2.57f),forward,1,aim);
    }

    void Fixture(Vector3 head,Vector3 forward,float scale,Vector3 aim)
    {
        var panel = Bar("Floodlight",head,Quaternion.LookRotation(forward)*Quaternion.Euler(13,0,0),
            new Vector3(4,3,.12f)*scale,lamp);
        for (int i=-1; i<=1; i++)
            Bar("Lamp grille",head + panel.forward*(.078f*scale) + panel.right*(i*scale),
                panel.rotation,new Vector3(.063f,3,.045f)*scale,steel);
        Bar("Lamp grille",head + panel.forward*(.078f*scale),panel.rotation,new Vector3(4,.085f,.045f)*scale,steel);
        var spot = new GameObject("Course beam").AddComponent<Light>();
        spot.transform.SetParent(transform,false);
        spot.transform.position = panel.position+forward*scale;
        spot.transform.LookAt(aim);
        spot.type = LightType.Spot;
        spot.range = 72;
        spot.spotAngle = 84;
        spot.innerSpotAngle = 42;
        spot.intensity = 650;
        spot.color = new Color(.82f,.93f,1);
        spot.shadows = LightShadows.None;
        spot.enabled = false;
        floods.Add(spot);
    }

    Transform Bar(string label,Vector3 position,Quaternion rotation,Vector3 size,Material material)
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        g.name = label;
        g.transform.SetParent(transform,false);
        g.transform.SetPositionAndRotation(position,rotation);
        g.transform.localScale = size;
        g.GetComponent<Collider>().enabled = false;
        var renderer = g.GetComponent<Renderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        return g.transform;
    }

    void AddRamp(int path,float z)
    {
        const float length=13, width=12, height=3.15f;
        Vector3 start=hill.TrailPoint(path,z);
        Vector3 end=hill.TrailPoint(path,z+length);
        foreach(var other in kickers)
            if ((other-start).sqrMagnitude < 78*78) return;
        // Reject sharp ridges and hollows that would bury the lip or expose the entry.
        if(Mathf.Abs(end.y-start.y)>3 || Mathf.Abs(hill.TrailPoint(path,z+length*.5f).y-(start.y+end.y)*.5f)>.65f) return;
        var g=new GameObject("Snow kicker");
        g.SetActive(false);
        g.layer=hill.gameObject.layer;
        g.tag="Ramp";
        g.transform.SetParent(transform,false);
        g.transform.SetPositionAndRotation(start-Vector3.up*.07f,Quaternion.LookRotation(end-start));
        var ramp=g.AddComponent<JumpRamp>();
        ramp.length=length;
        ramp.height=height;
        ramp.width=width;
        g.SetActive(true);
        g.GetComponent<MeshCollider>().sharedMaterial=glide;
        g.GetComponent<MeshRenderer>().sharedMaterial=snow;
        kickers.Add(start);
        Bar("Takeoff stripe",g.transform.TransformPoint(0,height-.1f,length-.2f),
            g.transform.rotation*Quaternion.Euler(-26,0,0),new Vector3(width,.045f,.36f),marker);
    }

    void Update()
    {
        if (PauseMenu.IsPaused || Time.time < nextLightCheck) return;
        RefreshLights();
    }

    void RefreshLights()
    {
        nextLightCheck=Time.time+.2f;
        foreach(var spot in floods)
            spot.enabled=(spot.transform.position-rider.position).sqrMagnitude<115*115;
    }

    void OnDestroy()
    {
        if(finishMesh)Destroy(finishMesh);
        foreach(var mat in created) Destroy(mat);
        if (glide) Destroy(glide);
    }
}
