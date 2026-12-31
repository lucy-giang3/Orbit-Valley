using UnityEngine;
using UnityEngine.UI;

// World-space panels use the existing lodge artwork and live UI lettering.
// Anchors are measured in the placed FBX's world coordinates at import.
public sealed class LodgeDisplays : MonoBehaviour
{
    public Texture desktop, registerBack, registerFront, drink, tap;
    public Material screen;
    public GameObject pine;
    public Transform titleRider;
    public Material powder;
    Material map;
    void OnDestroy()
    {
        if(map)Destroy(map);
    }
    Font font;
    void Start()
    {
        font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        foreach(var light in FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            if(light.type==LightType.Directional)light.intensity=.28f;
            if(light.type!=LightType.Point)continue;
            light.color=new Color(1,.865f,.71f);
            light.intensity=light.name=="Point Light"?3.2f:3.7f;
            light.range=7;
            light.shadows=LightShadows.Soft;
            light.shadowStrength=.42f;
            light.transform.position+=Vector3.down*.62f;
        }
        Glow("Window fill",new Vector3(-29,-12,-897.75f),5.8f,.65f);
        foreach(var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            var mats=r.sharedMaterials;
            if(r.name=="Windows.001")
                gameObject.AddComponent<LodgeView>().Build(r,pine);
            if(r.name=="Cube.017" && mats.Length>1 && mats[1].name=="skimap")
            {
                map=new Material(mats[1]);
                map.EnableKeyword("_EMISSION");
                map.SetTexture("_EmissionMap",map.GetTexture("_BaseMap"));
                map.SetColor("_EmissionColor",Color.white*.76f);
                mats[1]=map;
                r.sharedMaterials=mats;
            }
            int slot=System.Array.IndexOf(mats,screen);
            if(slot<0)continue;
            // Keep the bevels dark behind the illuminated face.
            if(r.name!="Cube.013" && r.name!="Cube.014" && r.name!="Monitor.003")continue;
            mats[slot]=mats[0];
            r.sharedMaterials=mats;
            if(r.name=="Cube.013")
                Display(r,"Drinks",new(-24.655f,-13.205f,-903.718f),new(7.2f,90,0),.17f,.28f,drink,"");
            if(r.name=="Monitor.003")
                Display(r,"Office desktop",new(-33.026f,-13.374f,-901.723f),new(0,-31.4f,0),.678f,.364f,desktop,"");
            if(r.name=="Cube.014")
            {
                Display(r,"Register",new(-29.728f,-13.352f,-901.91f),new(20.3f,0,0),.51f,.294f,registerBack,"");
                Display(r,"Guest display",new(-29.696f,-13.403f,-901.63f),new(20.45f,180,0),.249f,.169f,registerFront,"");
                Display(r,"Tap reader",new(-29.868f,-13.383f,-901.637f),new(20.45f,180,0),.049f,.031f,tap,"");
            }
        }
        var desk=GameObject.Find("Cube.015");
        if(desk)Display(desk.GetComponent<MeshRenderer>(),"Check-in paper",new(-32.204f,-14.003f,-901.438f),new(0,180,0),.52f,.31f,null,"CHECK-IN\nHERE");
    }

    void Glow(string label,Vector3 pos,float range,float power)
    {
        var l=new GameObject(label).AddComponent<Light>();
        l.transform.SetParent(transform);
        l.transform.position=pos;
        l.type=LightType.Point;
        l.color=new Color(.59f,.81f,1);
        l.range=range;
        l.intensity=power;
        l.shadows=LightShadows.None;
    }

    void Display(MeshRenderer owner,string title,Vector3 center,Vector3 angles,float w,float h,Texture texture,string caption)
    {
        var panel=new GameObject(title,typeof(RectTransform),typeof(Canvas),typeof(RawImage));
        var rect=(RectTransform)panel.transform;
        panel.GetComponent<Canvas>().renderMode=RenderMode.WorldSpace;
        rect.sizeDelta=new Vector2(600,600*h/w);
        rect.localScale=Vector3.one*(w/600);
        var rotation=Quaternion.Euler(angles);
        Vector3 normal=rotation*Vector3.back;
        rect.SetPositionAndRotation(center+normal*.004f,rotation);
        rect.SetParent(owner.transform,true);
        var image=panel.GetComponent<RawImage>();
        image.raycastTarget=false;
        image.texture=texture;
        image.color=new Color(.83f,.8f,.71f);
        if(texture && w>.1f)Glow(title+" spill",center+normal*.09f,w*1.4f,.004f);
        if(texture)return;
        var bar=new GameObject("Label",typeof(RectTransform),typeof(Image)).GetComponent<Image>();
        bar.transform.SetParent(rect,false);
        bar.color=Color.clear;
        bar.rectTransform.anchorMin=Vector2.zero;
        bar.rectTransform.anchorMax=Vector2.one;
        bar.rectTransform.offsetMin=bar.rectTransform.offsetMax=Vector2.zero;
        var text=new GameObject("Caption",typeof(RectTransform),typeof(Text)).GetComponent<Text>();
        text.transform.SetParent(bar.transform,false);
        text.rectTransform.anchorMin=Vector2.zero;
        text.rectTransform.anchorMax=Vector2.one;
        text.rectTransform.offsetMin=text.rectTransform.offsetMax=Vector2.zero;
        text.font=font;
        text.fontStyle=FontStyle.Bold;
        text.fontSize=106;
        text.resizeTextForBestFit=true;
        text.resizeTextMaxSize=text.fontSize;
        text.alignment=TextAnchor.MiddleCenter;
        text.color=texture?Color.white:new Color(.18f,.12f,.09f);
        text.text=caption;
    }
}
