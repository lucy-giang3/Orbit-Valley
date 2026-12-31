using UnityEngine;
using System.Collections.Generic;

// A side-on tracking shot. Only the scenery loops, keeping the rider in frame.
public sealed class TitleRide : MonoBehaviour
{
    Camera lodgeCamera, shot;
    Transform rider;
    Material snow;
    readonly List<Transform> trees=new();
    const float Span=46f;
    float distance;

    public void Build(LodgeDisplays assets)
    {
        lodgeCamera=Camera.main;
        shot=new GameObject("Title camera").AddComponent<Camera>();
        shot.transform.SetParent(transform);
        shot.CopyFrom(lodgeCamera);
        shot.fieldOfView=34;
        shot.farClipPlane=100;
        shot.useOcclusionCulling=false;
        lodgeCamera.enabled=false;

        var hill=new GameObject("Snowfest hillside").transform;
        hill.SetParent(transform);
        hill.rotation=Quaternion.Euler(0,0,-13);
        var ground=GameObject.CreatePrimitive(PrimitiveType.Cube);
        ground.transform.SetParent(hill,false);
        ground.transform.localPosition=new Vector3(0,-1,7);
        ground.transform.localScale=new Vector3(70,2,27);
        Destroy(ground.GetComponent<Collider>());
        snow=new Material(Resources.Load<JudgeModels>("Broadcast/Judges").tabletop);
        snow.color=new Color(.62f,.78f,1);
        ground.GetComponent<Renderer>().sharedMaterial=snow;

        rider=Instantiate(assets.titleRider,hill);
        rider.localPosition=Vector3.up*1.145f;
        rider.localRotation=Quaternion.identity;
        var spray=new GameObject("Tail spray").AddComponent<ParticleSystem>();
        spray.transform.SetParent(hill,false);
        spray.transform.localPosition=new Vector3(-.68f,.045f,0);
        spray.transform.localRotation=Quaternion.LookRotation(new Vector3(-1,.26f,0));
        var shape=spray.shape;
        shape.shapeType=ParticleSystemShapeType.Cone;
        shape.radius=.045f;
        shape.angle=12;
        var main=spray.main;
        main.startSize=new ParticleSystem.MinMaxCurve(.012f,.05f);
        main.startSpeed=new ParticleSystem.MinMaxCurve(3,6);
        main.startLifetime=new ParticleSystem.MinMaxCurve(.18f,.44f);
        main.gravityModifier=1.1f;
        var emission=spray.emission;
        emission.rateOverTime=240;
        spray.GetComponent<ParticleSystemRenderer>().sharedMaterial=assets.powder;
        var light=new GameObject("Moonlight").AddComponent<Light>();
        light.transform.SetParent(transform);
        light.type=LightType.Spot;
        light.transform.position=new Vector3(3,5,-4);
        light.transform.LookAt(Vector3.zero);
        light.intensity=55;
        light.spotAngle=97;
        light.innerSpotAngle=55;
        light.range=24;
        light.shadows=LightShadows.Soft;
        light.color=new Color(.92f,.96f,1);

        var rng=new System.Random(12);
        for(int i=0;i<22;i++)
        {
            var tree=Instantiate(assets.pine,hill).transform;
            var parts=tree.GetComponentsInChildren<Renderer>();
            Bounds BoundsOfTree()
            {
                var bounds=parts[0].bounds;
                foreach(var part in parts)bounds.Encapsulate(part.bounds);
                return bounds;
            }
            tree.rotation=assets.pine.transform.rotation;
            tree.localScale*=(3.2f+3*(float)rng.NextDouble())/BoundsOfTree().size.y;
            float baseOffset=tree.position.y-BoundsOfTree().min.y;
            tree.localPosition=new Vector3(0,baseOffset-.25f,5+i%3*5+(float)rng.NextDouble()*2);
            foreach(var collider in tree.GetComponentsInChildren<Collider>())collider.enabled=false;
            trees.Add(tree);
        }
    }

    void LateUpdate()
    {
        float time=Time.time;
        distance=Mathf.Repeat(distance+Time.deltaTime*4.8f,Span);
        for(int i=0;i<trees.Count;i++)
        {
            Vector3 p=trees[i].localPosition;
            p.x=Mathf.Repeat(i*Span/trees.Count-distance,Span)-Span*.5f;
            trees[i].localPosition=p;
        }
        float lean=Mathf.Sin(time*1.7f);
        rider.localRotation=Quaternion.Euler(lean*6,lean*3,0);
        float depth=5.7f*Mathf.Max(1,1.65f/shot.aspect);
        Vector3 target=new Vector3(depth*shot.aspect*.113f,.97f,0);
        shot.transform.position=target+new Vector3(.11f,.07f,-1)*depth;
        shot.transform.LookAt(target);
    }

    public void Close()
    {
        lodgeCamera.enabled=true;
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    void OnDestroy()
    {
        if(snow)Destroy(snow);
    }
}
