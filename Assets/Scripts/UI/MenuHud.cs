using UnityEngine;

public static partial class DemoHud
{
    static void OrbitLogo()
    {
        var original=GUI.matrix;
        var center=new Vector2(975,184);
        GUI.matrix=original*Matrix4x4.Translate(center)*Matrix4x4.Rotate(Quaternion.Euler(0,0,-6))*Matrix4x4.Translate(-center);
        var tilt=GUI.matrix;
        // A tilted orbit behind the two lines of lettering.
        Vector2 Orbit(float a)=>center+new Vector2(230*Mathf.Cos(a),65*Mathf.Sin(a)-41*Mathf.Cos(a));
        for(int i=0;i<80;i++)
        {
            Vector2 a=Orbit(i*Mathf.PI/40), d=Orbit((i+1)*Mathf.PI/40)-a;
            GUI.matrix=tilt*Matrix4x4.TRS(a,Quaternion.Euler(0,0,Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg),Vector3.one);
            Fill(new Rect(-1,-3,d.magnitude+2,6),Gold,0);
            GUI.matrix=tilt;
        }
        void Word(string word,float x,float y,int size,Color color)
        {
            var style=new GUIStyle(GUI.skin.label){fontStyle=FontStyle.BoldAndItalic,
                fontSize=size,alignment=TextAnchor.MiddleCenter,wordWrap=false};
            void Draw(float dx,float dy,Color tint)
            {
                style.normal.textColor=tint;
                style.hover=style.normal;
                GUI.Label(new Rect(x-260+dx,y-68+dy,520,136),word,style);
            }
            for(int i=0;i<16;i++)
            {
                float angle=i*Mathf.PI/8;
                Draw(8*Mathf.Cos(angle),4+10*Mathf.Sin(angle),Ink);
            }
            Draw(0,0,color);
        }
        Word("ORBIT",950,136,103,Paper);
        Word("VALLEY",993,222,90,Gold);
        Vector2 satellite=Orbit(-.55f);
        Fill(new Rect(satellite.x-16,satellite.y-16,32,32),Ink,16);
        Fill(new Rect(satellite.x-11,satellite.y-11,22,22),Red,11);
        Fill(new Rect(satellite.x-6,satellite.y-7,7,7),Paper,4);
        GUI.matrix=original;
    }

    public static int Title(ref int selected)
    {
        Area(0,0,1280,720);
        OrbitLogo();
        int clicked=-1, selectedIndex=selected;
        void Option(int index,string label)
        {
            var r=new Rect(841,343+index*74,268,56);
            var ev=Event.current;
            if((ev.type==EventType.MouseMove || ev.type==EventType.MouseDown) &&
                r.Contains(ev.mousePosition))selectedIndex=index;
            bool active=selectedIndex==index;
            Frame(r,active?Gold:Paper,28);
            Text(r,label,22,Ink);
            if(GUI.Button(r,"",GUIStyle.none))clicked=index;
        }
        Option(0,"Start Game");
        Option(1,"Settings");
#if UNITY_WEBGL && !UNITY_EDITOR
        Option(2,"View project");
#else
        Option(2,"Quit");
#endif
        selected=selectedIndex;
        return clicked;
    }

    static float Slider(string label,float y,float value,float min,float max)
    {
        Text(new Rect(300,y,270,44),label,21,Ink,TextAnchor.MiddleLeft);
        Text(new Rect(899,y,85,44),Mathf.RoundToInt(value*100)+"%",20,Ink,TextAnchor.MiddleRight);
        var bar=new Rect(573,y+17,306,10);
        float t=Mathf.InverseLerp(min,max,value);
        Fill(bar,new Color32(191,187,174,255),5);
        Fill(new Rect(bar.x,bar.y,bar.width*t,10),Ink,5);
        var dot=new Rect(bar.x+bar.width*t-13,y+9,26,26);
        Fill(dot,Ink,13);
        Fill(Inset(dot,3),Gold,10);
        var thumb=new GUIStyle{fixedWidth=26,fixedHeight=30};
        return GUI.HorizontalSlider(new Rect(bar.x-13,y+7,bar.width+26,30),value,min,max,GUIStyle.none,thumb);
    }

    public static bool Settings(ref float volume,ref float sensitivity)
    {
        Frame(Area(253,53,774,608),Paper,30);
        Header(new Rect(284,79,219,48),"SETTINGS");
        volume=Slider("Master volume",142,volume,0,1);
        sensitivity=Slider("Mouse sensitivity",198,sensitivity,.2f,2.5f);
        Fill(new Rect(293,262,694,2),new Color(0,0,0,.16f),1);
        Text(new Rect(301,278,295,44),"LODGE",21,Ink,TextAnchor.MiddleLeft);
        Text(new Rect(650,278,295,44),"SLOPE",21,Ink,TextAnchor.MiddleLeft);
        void Binding(float x,int i,string keys,string action)
        {
            float y=324+i*37;
            Key(x,y,96,keys);
            Text(new Rect(x+108,y,226,32),action,18,Ink,TextAnchor.MiddleLeft);
        }
        Binding(300,0,"WASD","Walk");
        Binding(300,1,"Shift","Sprint");
        Binding(300,2,"E","Talk / continue");
        Binding(300,3,"Mouse","Look around");
        Binding(300,4,"Esc","Pause / resume");
        Binding(649,0,"W / A / D","Push off / steer");
        Binding(649,1,"Shift","Brake");
        Binding(649,2,"Space","Jump");
        Binding(649,3,"RMB","Hold right click to grab");
        Binding(649,4,"WASD","Spin / flip while grabbing");
        Binding(649,5,"Tab","Look back");
        Binding(649,6,"P","Show / hide controls");
        return Button(544,589,"Back");
    }
}
