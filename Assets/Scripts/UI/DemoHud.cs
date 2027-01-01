using UnityEngine;

public static partial class DemoHud
{
    static readonly Color Ink=new Color32(54,51,49,255);
    static readonly Color Paper=new Color32(255,252,235,255);
    static readonly Color Gold=new Color32(255,214,61,255);
    static readonly Color Red=new Color32(205,46,49,255);
    static readonly Color Shadow=new Color(0,0,0,.38f);

    static Rect Area(float x,float y,float w,float h)
    {
        float k=Mathf.Min(Screen.width/1280f,Screen.height/720f);
        GUI.matrix=Matrix4x4.TRS(new Vector3((Screen.width-1280*k)*.5f,(Screen.height-720*k)*.5f),Quaternion.identity,Vector3.one*k);
        return new Rect(x,y,w,h);
    }

    static Rect Inset(Rect r,float d)=>new(r.x+d,r.y+d,r.width-2*d,r.height-2*d);
    static void Fill(Rect r,Color color,float radius)
    {
        GUI.DrawTexture(r,Texture2D.whiteTexture,ScaleMode.StretchToFill,true,0,color,0,radius);
    }

    static void Frame(Rect r,Color bg,float radius)
    {
        Rect shadow=r;shadow.y+=5;
        Fill(shadow,Shadow,radius);
        Fill(r,Paper,radius);
        Fill(Inset(r,2),Ink,radius-2);
        Fill(Inset(r,6),bg,radius-6);
    }

    static void Text(Rect r,string value,int size,Color color,TextAnchor anchor=TextAnchor.MiddleCenter)
    {
        var style=new GUIStyle(GUI.skin.label){fontStyle=FontStyle.Bold,fontSize=size,alignment=anchor,wordWrap=true,richText=true};
        style.normal.textColor=color;
        style.hover=style.active=style.focused=style.normal;
        GUI.Label(r,value,style);
    }

    public static void Shade(float alpha)
    {
        GUI.matrix=Matrix4x4.identity;
        Fill(new Rect(0,0,Screen.width,Screen.height),new Color(.08f,.06f,.055f,alpha),0);
    }

    public static void Panel(float x,float y,float w,float h,string label,int size,bool hot=false)
    {
        var r=Area(x,y,w,h);
        Frame(r,hot?Gold:Paper,Mathf.Min(h*.5f,30));
        Text(Inset(r,6),label,size,Ink);
    }

    public static void DayTitle()
    {
        var r=Area(55,45,420,55);
        Text(r,"Snowfest - Day 1",33,Ink,TextAnchor.MiddleLeft);
        r.y-=3;
        Text(r,"Snowfest - Day 1",33,Paper,TextAnchor.MiddleLeft);
    }

    public static void Live()
    {
        var badge=Area(48,40,274,54);
        Frame(badge,Gold,27);
        Fill(new Rect(68,59,16,16),Red,8);
        Text(new Rect(88,40,216,54),"LIVE   /   SNOWFEST",18,Ink);
    }

    static void Header(Rect r,string title)
    {
        Fill(r,Paper,25);
        Fill(Inset(r,3),Ink,22);
        // Checkered race badge.
        for(int i=0;i<3;i++)
        for(int j=0;j<3;j++)
            Fill(new Rect(r.x+19+i*8,r.center.y-12+j*8,8,8),(i+j)%2==0?Gold:Ink,0);
        Text(new Rect(r.x+46,r.y,r.width-55,r.height),title,22,Paper);
    }

    public static void Dialogue(string speaker,DialogueTyper typer,string action)
    {
        var r=Area(146,488,988,188);
        Frame(r,Paper,26);
        Header(new Rect(170,461,291,52),speaker);
        Text(new Rect(185,519,913,106),typer.Visible,23,Ink,TextAnchor.UpperLeft);
        Panel(870,628,235,50,"[E]  "+(typer.Complete?action:"Continue"),19,true);
    }

    static void Key(float x,float y,float width,string label)
    {
        var r=new Rect(x,y,width,32);
        Fill(r,Ink,8);
        Fill(new Rect(x+2,y+2,width-4,26),Gold,6);
        Text(new Rect(x,y-1,width,30),label,18,Ink);
    }

    static void TrickInstructions(string body)
    {
        var style=new GUIStyle(GUI.skin.label){fontStyle=FontStyle.Bold,fontSize=20};
        float x=239,y=295;
        foreach(string word in body.Split(' '))
        {
            bool key=word.StartsWith("[");
            string label=word.Trim('[',']');
            float width=Mathf.Ceil(style.CalcSize(new GUIContent(label)).x)+(key?14:0);
            if(x+width>1044){x=239;y+=36;}
            if(key)Key(x,y,width,label);
            else Text(new Rect(x,y,width+2,32),word,20,Ink,TextAnchor.MiddleLeft);
            x+=width+1;
        }
    }

    public static int Lesson(int page,int count,string content)
    {
        var r=Area(193,183,894,391);
        Frame(r,Ink,30);
        Fill(new Rect(199,189,882,79),Paper,24);
        Fill(new Rect(199,244,882,24),Paper,0);
        int split=content.IndexOf('\n');
        Header(new Rect(228,203,260,51),content.Substring(0,split));
        for(int j=0;j<count;j++)
            Fill(new Rect(949+j*31,219,19,19),j==page?Red:Ink,10);
        Fill(new Rect(214,284,852,200),Paper,18);
        string body=content.Substring(split).Trim();
        if(page==0)Text(new Rect(242,286,796,148),body,24,Ink);
        if(page==1)
        {
            void Binding(int x,int y,int w,string key,string action)
            {
                Key(x,y,w,key);
                Text(new Rect(x+w+9,y,155,32),action,21,Ink,TextAnchor.MiddleLeft);
            }
            Binding(263,298,38,"W","Push off"); Binding(517,298,72,"A / D","Steer"); Binding(803,298,76,"Shift","Brake");
            Binding(263,342,86,"Space","Jump"); Binding(517,342,64,"Tab","Look back"); Binding(803,342,62,"Esc","Pause");
            Text(new Rect(229,386,822,40),body,21,Ink);
        }
        if(page==2)TrickInstructions(body);
        int x=page==0?476:607;
        Panel(x,500,328,54,page==count-1?"[E]  Ready to ride":"[E]  Continue",21,true);
        if(GUI.Button(new Rect(x,500,328,54),"",GUIStyle.none))return 1;
        return page>0 && Button(367,502,"[Q]  Back") ? -1 : 0;
    }

    public static void Grab(float fill)
    {
        var badge=Area(540,35,200,67);
        Frame(badge,Ink,28);
        Text(new Rect(540,42,200,33),"GRAB",21,Paper);
        Fill(new Rect(568,79,144,8),Paper,4);
        Fill(new Rect(568,79,144*fill,8),fill>=1?Gold:Red,4);
    }

    public static void Result(string title)
    {
        Caption(title,46,65,Gold);
    }

    public static void Countdown(string value)
    {
        Caption(value,229,92,Gold);
    }

    static void GuideText(Rect rect,string label,int size,Color color)
    {
        Rect outline=rect;
        for(int i=0;i<4;i++)
        {
            outline.position=rect.position+new Vector2((i&1)==0?-1.5f:1.5f,(i&2)==0?-1:2);
            Text(outline,label,size,Ink,TextAnchor.MiddleLeft);
        }
        Text(rect,label,size,color,TextAnchor.MiddleLeft);
    }

    public static void RidingGuide()
    {
        Area(0,0,1280,720);
        var original=GUI.matrix;
        GUI.matrix*=Matrix4x4.Scale(new Vector3(.83f,.83f,1));
        void Row(int index,string key,string action,float width)
        {
            bool hint=index==7;
            float height=hint?21:25;
            float y=36+index*30+(hint?6:0);
            var cap=new Rect(94-width,y,width,height);
            Fill(cap,new Color(.075f,.075f,.08f,.68f),6);
            Text(cap,key,hint?13:15,Paper);
            GuideText(new Rect(102,y,180,height),action,hint?14:16,Paper);
        }
        Row(0,"W","Push off",25);
        Row(1,"A / D","Steer",54);
        Row(2,"Shift","Brake",54);
        Row(3,"Space","Jump",64);
        Row(4,"RMB","Hold to grab",49);
        Row(5,"WASD","Spin / flip in grab",60);
        Row(6,"Tab","Look back",45);
        Row(7,"P","to hide",21);
        GUI.matrix=original;
    }

    public static void WrongWay()
    {
        GuideText(Area(40,612,360,60),"!  WRONG WAY",32,Gold);
    }

    public static void Feedback(string rating,string trick,float remaining)
    {
        Color saved=GUI.color;
        float alpha=Mathf.Clamp01(remaining/.42f);
        GUI.color=new Color(1,1,1,alpha);
        Caption(rating,103,39,Paper);
        if(!string.IsNullOrEmpty(trick))
        {
            float age=2-remaining;
            GUI.color=new Color(1,1,1,alpha*Mathf.Clamp01(age/.16f));
            var r=Area(30,261-age*15,390,50);
            Text(r,trick,21,Ink,TextAnchor.MiddleLeft);
            r.position-=new Vector2(1.5f,2);
            Text(r,trick,21,Paper,TextAnchor.MiddleLeft);
        }
        GUI.color=saved;
    }

    static void Caption(string title,float y,int size,Color color)
    {
        var r=Area(125,y,1030,116);
        for(int i=0;i<12;i++)
        {
            float a=i*Mathf.PI/6;
            Rect outline=r;
            outline.position+=new Vector2(Mathf.Cos(a)*5,Mathf.Sin(a)*5+3);
            Text(outline,title,size,Ink);
        }
        Text(r,title,size,color);
    }

    public static bool Button(int x,int y,string label)
    {
        var r=Area(x,y,192,50);
        bool hover=r.Contains(Event.current.mousePosition);
        Frame(r,hover?Gold:Paper,25);
        Text(r,label,19,Ink);
        return GUI.Button(r,"",GUIStyle.none);
    }

    public static void Options(string retry,bool result=false)
    {
        int y=result?616:402;
        if(Button(result?345:437,y,retry)) PauseMenu.Load(PauseMenu.Slope);
        if(Button(result?743:651,y,"Back to lodge")) PauseMenu.Load(PauseMenu.Lodge);
    }
}
