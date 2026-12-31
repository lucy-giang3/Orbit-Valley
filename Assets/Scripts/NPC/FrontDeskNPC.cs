using UnityEngine;
using UnityEngine.InputSystem;

public class FrontDeskNPC : PlayerInteractable
{
    [SerializeField] GameObject dialoguePanel, menuPanel;
    [SerializeField] Transform cinematicCameraShot;
    public bool Talking => line >= 0;
    int line = -1, opened;
    DialogueTyper typer;
    readonly string[] lines = {
        "Welcome to Baby Bear Lodge! We're the host of this year's Snowfest.",
        "Are you here to sign up for the snowboard competition?",
        "You're on the list! Here's your boarder's pass. Good luck!"
    };

    Transform bear;
    Vector3 rest, scale;
    float foot;

    void Start()
    {
        bear=transform.Find("NPC Model");
        if(!bear)return;
        rest=bear.localPosition;
        scale=bear.localScale;
        foot=bear.position.y-bear.GetComponentInChildren<Renderer>().bounds.min.y;
    }

    void LateUpdate()
    {
        if(!bear)return;
        float breath=.009f*Mathf.Sin(Time.time*1.85f);
        bear.localScale=Vector3.Scale(scale,new Vector3(1+breath*.35f,1+breath,1+breath*.35f));
        bear.localPosition=rest+Vector3.up*(foot*breath);
    }

    void Awake()
    {
        dialoguePanel.SetActive(false);
        menuPanel.SetActive(false);
        typer=gameObject.AddComponent<DialogueTyper>();
    }

    public override void Interact(PlayerInteractor player)
    {
        if (Talking || PauseMenu.IsPaused) return;
        player.GetComponentInParent<PlayerWalkController>().BeginInteraction(cinematicCameraShot);
        opened = Time.frameCount;
        line=0;
        typer.Begin(lines[line]);
    }

    void Update()
    {
        if (!Talking || PauseMenu.IsPaused || Time.frameCount==opened || line>=lines.Length) return;
        if (!typer.Tick(Keyboard.current?.eKey.wasPressedThisFrame==true)) return;
        if (++line < lines.Length) typer.Begin(lines[line]);
        else PauseMenu.Load(PauseMenu.Slope);
    }

    void OnGUI()
    {
        if(Talking && !PauseMenu.IsPaused && line<lines.Length)
            DemoHud.Dialogue("Rupert",typer,line==0?"Continue.":line==1?"Yes.":"To the slopes.");
    }
}
