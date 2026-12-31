using System;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class JudgesDesk
{
    public const float Spacing = 1.55f;
    const float Scale = 1.4f;
    readonly JudgeModels models;
    readonly Transform root;
    readonly Judge[] panel = new Judge[3];
    public readonly Vector3 center;
    public float RaiseDuration => Mathf.Min(1.15f,models.raise.length);

    sealed class Judge
    {
        public GameObject model;
        public Transform breathPivot;
        public float lift;
        public Transform left, right, card;
        public TextMesh score;

        public Vector3 Grip => (Palm(left) + Palm(right)) * .5f;
        static Vector3 Palm(Transform hand) => Vector3.Lerp(hand.position,hand.GetChild(0).position,.6f);
    }

    public JudgesDesk(ProceduralSlopeGenerator hill) : this(FindGround(hill)) {}

    static Vector3 Site(ProceduralSlopeGenerator hill) => new(52,0,hill.RunoutStart-20);

    // Reserve both the wide and tracking camera positions plus a canopy margin.
    public static bool InCameraZone(ProceduralSlopeGenerator hill,float x,float z)
    {
        if (hill.gameObject.scene.name != PauseMenu.Slope) return false;
        var site=Site(hill);
        return Mathf.Abs(x-site.x)<15 && z>site.z-19 && z<site.z+12;
    }

    static Vector3 FindGround(ProceduralSlopeGenerator hill)
    {
        Vector3 point = hill.transform.TransformPoint(Site(hill));
        return Physics.Raycast(point+Vector3.up*150,Vector3.down,out var hit,500,1<<hill.gameObject.layer)
            ? hit.point : point;
    }

    public JudgesDesk(Vector3 ground)
    {
        models = Resources.Load<JudgeModels>("Broadcast/Judges");
        root = new GameObject("Finish | Judges").transform;
        root.position = ground;
        root.localScale = Vector3.one * Scale;
        center = ground + Vector3.up * (1.09f * Scale);

        // Both exports use head height as their origin. Bring the desk back to the wrists.
        var desk = Object.Instantiate(models.table,root,false);
        desk.transform.localPosition = new Vector3(0,1.126f,.985f);
        desk.GetComponentInChildren<Renderer>().sharedMaterial = models.tabletop;
        var fill = new GameObject("Broadcast fill").AddComponent<Light>();
        fill.transform.SetParent(root,false);
        fill.transform.localPosition = new Vector3(0,2.35f,-2.3f);
        fill.transform.LookAt(center);
        fill.type = LightType.Spot;
        fill.spotAngle = 82;
        fill.innerSpotAngle = 60;
        fill.intensity = 13;
        fill.range = 7;
        fill.color = new Color(1,.89f,.8f);

        Create(0,"Deer",models.deer);
        Create(1,"Beaver",models.beaver);
        Create(2,"Rabbit",models.rabbit);
    }

    void Create(int index,string species,Material fur)
    {
        var judge = panel[index] = new Judge();
        // Separate the floor-level breathing pivot from the sampled armature.
        judge.breathPivot = new GameObject(species+" idle").transform;
        judge.breathPivot.SetParent(root,false);
        judge.breathPivot.localPosition = Vector3.right*((index-1)*Spacing/Scale);
        var model = judge.model = Object.Instantiate(models.character,judge.breathPivot,false);
        model.name = species;
        // Player builds require an active Animator to sample non-legacy FBX clips.
        if (!model.TryGetComponent<Animator>(out var animator)) animator=model.AddComponent<Animator>();
        animator.runtimeAnimatorController=null;
        animator.enabled=true;
        animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
        models.resting.SampleAnimation(model,0);
        model.transform.localPosition = Vector3.up*1.126f;
        var bones = model.GetComponentsInChildren<Transform>(true);
        judge.left = bones.Single(t=>t.name=="Hand.L");
        judge.right = bones.Single(t=>t.name=="Hand.R");

        foreach(var mesh in model.GetComponentsInChildren<Renderer>(true))
        {
            if (mesh is SkinnedMeshRenderer skin) skin.updateWhenOffscreen = true;
            string name = mesh.name.ToLowerInvariant();
            bool accessory = name.StartsWith("deer") || name.StartsWith("beaver") || name.StartsWith("rabbit");
            mesh.enabled = !accessory || name.StartsWith(species,StringComparison.OrdinalIgnoreCase);
            if (!mesh.enabled) continue;
            mesh.gameObject.SetActive(true);
            Material[] slots = mesh.sharedMaterials;
            for(int i=0;i<slots.Length;i++)
            {
                if (name.Contains("antler")) slots[i] = models.antler;
                else if (name.Contains("nose")) slots[i] = index==0 ? models.redNose : models.black;
                else if (name.StartsWith("rabbitears") && i==1) slots[i] = models.innerEar;
                else slots[i] = fur;
            }
            mesh.sharedMaterials = slots;
        }

        // Temporary face details until the heads have painted textures.
        foreach(float x in new[]{-.163f,.163f})
        {
            Part(model.transform,"Eye",new(x,.067f,-.39f),new(.057f,.084f,.052f),models.black,true);
            Part(model.transform,"Catchlight",new(x-.009f,.083f,-.413f),Vector3.one*.015f,models.rabbit,true);
        }
        if(index==2) Part(model.transform,"Nose",new(0,-.043f,-.423f),new(.079f,.052f,.035f),models.innerEar,true);

        judge.card = new GameObject(species+" scorecard").transform;
        judge.card.SetParent(root,false);
        Part(judge.card,"Rim",Vector3.zero,new(.52f,.31f,.027f),models.trim);
        Part(judge.card,"Face",new(0,0,-.016f),new(.49f,.28f,.01f),models.tabletop);
        foreach (float side in new[]{-.23f,.23f})
            Part(judge.card,"Grip",new(side,-.045f,.057f),new(.046f,.18f,.105f),models.tabletop);
        var score = judge.score = new GameObject("Score").AddComponent<TextMesh>();
        score.transform.SetParent(judge.card,false);
        score.transform.localPosition = new Vector3(0,0,-.025f);
        score.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        score.GetComponent<Renderer>().sharedMaterial = score.font.material;
        score.anchor = TextAnchor.MiddleCenter;
        score.fontSize = 100;
        score.characterSize = .029f;
        score.fontStyle = FontStyle.Bold;
        PositionCard(judge,0);
        score.text = "—";
    }

    static Transform Part(Transform parent,string name,Vector3 pos,Vector3 size,Material mat,bool round=false)
    {
        var item = GameObject.CreatePrimitive(round ? PrimitiveType.Sphere : PrimitiveType.Cube);
        item.name = name;
        item.GetComponent<Collider>().enabled = false;
        item.transform.SetParent(parent,false);
        item.transform.localPosition = pos;
        item.transform.localScale = size;
        item.GetComponent<Renderer>().sharedMaterial = mat;
        return item.transform;
    }

    void PositionCard(Judge judge,float t)
    {
        Vector3 grip = root.InverseTransformPoint(judge.Grip);
        // Rest the bottom edge on the desk, then clear the muzzle as the wrists rise.
        grip.y += Mathf.Lerp(.115f,-.065f,t);
        grip.z -= Mathf.Lerp(.064f,.115f,t);
        judge.card.localPosition = grip;
    }

    public void Breathe(float time)
    {
        for(int i=0;i<panel.Length;i++)
        {
            var judge=panel[i];
            float breath=.009f*Mathf.Sin(time*(1.7f+i*.14f)+i*2.1f);
            float width=1+breath*.35f;
            judge.breathPivot.localScale=new Vector3(width,1+breath,width);
            // Cards stay planted on the desk until lifted, then follow the hands.
            if(judge.lift>0) PositionCard(judge,judge.lift);
        }
    }

    public void Lift(int index,int mark,float t)
    {
        var judge = panel[index];
        judge.lift=t;
        // Sampling the non-looping portion keeps the pose fixed during pause and after the reveal.
        models.raise.SampleAnimation(judge.model,Mathf.Min(t,.9999f)*models.raise.length);
        PositionCard(judge,t);
        if (t >= .4f) judge.score.text = mark.ToString();
    }
}



