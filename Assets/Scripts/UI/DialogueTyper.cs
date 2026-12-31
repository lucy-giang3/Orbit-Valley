using UnityEngine;

// A short synthesized syllable per few letters. Scaled time and AudioListener.pause
// keep the cursor and sound in sync when the player opens the pause menu.
public sealed class DialogueTyper : MonoBehaviour
{
    AudioSource source;
    AudioClip chirp;
    float nextLetter, nextSound;
    int cursor;
    string line;
    public string Visible { get; private set; }
    public bool Complete => cursor == line.Length;

    public void Begin(string text,bool announcer=false)
    {
        if(!source)
        {
            source=gameObject.AddComponent<AudioSource>();
            source.playOnAwake=false;
            const int rate=24000;
            float[] samples=new float[1320];
            float phase=0;
            for(int i=0;i<samples.Length;i++)
            {
                float t=i/(float)samples.Length;
                float envelope=Mathf.Sin(Mathf.PI*t);
                phase+=2*Mathf.PI*Mathf.Lerp(announcer?350:510,announcer?235:690,t)/rate;
                samples[i]=envelope*envelope*(Mathf.Sin(phase)+.32f*Mathf.Sin(phase*2)+.19f*Mathf.Sin(phase*3))*.11f;
            }
            chirp=AudioClip.Create("Dialogue tick",samples.Length,1,rate,false);
            chirp.SetData(samples,0);
            source.clip=chirp;
        }
        source.Stop();
        line=text;
        Visible="";
        cursor=0;
        nextLetter=nextSound=Time.time;
    }

    // Returns true only when advancing beyond a fully revealed line.
    public bool Tick(bool advance)
    {
        if(Complete)return advance;
        if(advance)
        {
            cursor=line.Length;
            Visible=line;
            source.Stop();
            return false;
        }
        while(cursor<line.Length && Time.time>=nextLetter)
        {
            char c=line[cursor++];
            nextLetter += ".!?".IndexOf(c) >= 0 ? .19f : c == ',' ? .1f : .027f;
            if(char.IsLetterOrDigit(c) && Time.time>=nextSound)
            {
                source.pitch=.89f+(c%9)*.03f;
                source.Play();
                nextSound=Time.time+.065f;
            }
        }
        if(cursor!=Visible.Length)Visible=line.Substring(0,cursor);
        return false;
    }

    void OnDestroy(){if(chirp)Destroy(chirp);}
}
