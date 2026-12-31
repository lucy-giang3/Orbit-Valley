using UnityEngine;

public sealed class CourseAudio : MonoBehaviour
{
    SnowboardController player;
    AudioSource wind, glide, edge, roll, cues;
    AudioClip tick, go, landing, snap;
    float age;
    int lastBeat=-1, lastCard=-1;

    static AudioClip Clip(string name) => Resources.Load<AudioClip>("SnowSounds/"+name);

    AudioSource Source(string name=null,bool loop=false)
    {
        var source=gameObject.AddComponent<AudioSource>();
        source.playOnAwake=false;
        if(name!=null) source.clip=Clip(name);
        if(loop)
        {
            source.loop=true;
            source.volume=0;
            source.Play();
        }
        return source;
    }

    public void Bind(SnowboardController rider)
    {
        player=rider;
        wind=Source("Wind",true);
        glide=Source("Ride",true);
        edge=Source("Brake",true);
        roll=Source("Drumroll");
        cues=Source();
        go=Clip("Go");
        tick=Clip("Tick");
        snap=Clip("Snap");
        landing=Clip("Landing");
        player.OnTouchdown+=Land;
    }

    void Land(float airtime)
    {
        if(airtime>.12f) cues.PlayOneShot(landing,Mathf.Lerp(.25f,.95f,Mathf.Clamp01(airtime*.7f)));
    }

    public void Beat(int beat)
    {
        if(beat<=lastBeat)return;
        lastBeat=beat;
        cues.PlayOneShot(beat==3?go:tick,.62f);
    }

    public void Drumroll(float revealDuration)
    {
        // The final snare accent is at 3.77 seconds in the recording.
        roll.pitch=3.77f/(4.5f+.4f*revealDuration);
        roll.volume=.55f;
        roll.Play();
    }

    public void Card(int index)
    {
        if(index<=lastCard)return;
        lastCard=index;
        cues.PlayOneShot(snap,.82f);
    }

    void Update()
    {
        if(!player || PauseMenu.IsPaused)return;
        float dt=Time.deltaTime;
        age+=dt;
        float speed=Mathf.Clamp01(player.CurrentSpeed/player.maxSpeed);
        float contact=player.OnSnow ? Mathf.SmoothStep(0,1,player.CurrentSpeed/4) : 0;
        bool braking=player.IsBraking;
        float rush=Mathf.Sqrt(speed)*contact;
        wind.volume=Mathf.Lerp(wind.volume,(.13f+.28f*speed)*Mathf.Min(age,1),dt*4);
        wind.pitch=.92f+.18f*speed;
        glide.pitch=.72f+.45f*speed;
        edge.pitch=.83f+.31f*speed;
        glide.volume=Mathf.MoveTowards(glide.volume,rush*(braking?.045f:.155f),dt*2);
        edge.volume=Mathf.MoveTowards(edge.volume,braking?.36f*rush:0,dt*3);
    }

    void OnDestroy()
    {
        if(player)player.OnTouchdown-=Land;
    }
}
