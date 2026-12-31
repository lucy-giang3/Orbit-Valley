using UnityEngine;
using UnityEngine.InputSystem;

public sealed class DemoRun : MonoBehaviour
{
    enum Phase { Opening, Intro, FadeOut, FadeIn, Instructions, Countdown, Run, Brake, Table, Reveal, Result }
    Phase phase;
    Rigidbody body;
    float reverseTime, recovery;
    bool guideVisible = true;
    bool repositioned;
    public bool ShowingResults => phase == Phase.Result;
    SnowboardController rider;
    ProceduralSlopeGenerator hill;
    Camera broadcast;
    AudioSource sound;
    CourseAudio effects;
    DialogueTyper typer;
    JudgesDesk judges;
    float elapsed, feedback;
    int page, shot = -1, crashes, landed, perfect, total;
    string trick, rating;
    readonly int[] marks = new int[3];
    readonly string[] commentary = {
        "It's time to kick off this year's Snowfest with the Annual Snowboarding Competition. We've got strong winds tonight here on Orbit Valley.",
        "Let's say hello to our Judges Panel. They're looking excited as always to see some fresh talent.",
        "And here comes our next rider! A new face on the valley tonight. Let's see how they do."
    };
    readonly string[] lessons = {
        "OBJECTIVE\nReach the end zone at the bottom of the slope. Show the judges your best tricks along the way to score points.",
        "RIDING\nCarving side to side can help you pick up speed.",
        "TRICKS\nWhile in the air, hold [E] to grab the board. While the board is grabbed, you can hold down the movement keys [WASD] to attempt spins and flips. Release grab early to slow the rotation. Be sure to let go before you land, and more importantly to land upright."
    };

    float Z => hill.transform.InverseTransformPoint(rider.transform.position).z;
    Transform Rider => rider.transform;

    void Awake()
    {
        rider = FindAnyObjectByType<SnowboardController>();
        body = rider.GetComponent<Rigidbody>();
        hill = FindAnyObjectByType<ProceduralSlopeGenerator>();
        rider.BeginExternalControl();
        rider.showDebugHUD = false;
        rider.OnTrickLanded += Trick;
        rider.OnWipeout += Crash;
        Cursor.visible = false;
        Cursor.lockState = CursorLockMode.Locked;
    }

    void Start()
    {
        CameraManager.Instance.SetPlayerTarget(Rider);
        if (HeadLookRig.Instance) HeadLookRig.Instance.InputBlocked = true;
        broadcast = new GameObject("Broadcast A-E").AddComponent<Camera>();
        broadcast.CopyFrom(CameraManager.Instance.mainCamera);
        broadcast.useOcclusionCulling=false;
        broadcast.nearClipPlane = .05f;
        broadcast.farClipPlane = 2000;
        CameraManager.Instance.RegisterStaticShot("Demo", broadcast);
        gameObject.AddComponent<NightCourse>().Prepare(hill, rider);
        judges = new JudgesDesk(hill);
        sound = gameObject.AddComponent<AudioSource>();
        typer=gameObject.AddComponent<DialogueTyper>();
        effects=gameObject.AddComponent<CourseAudio>();
        effects.Bind(rider);
        Cut(0);
    }

    void Trick(SnowboardController.TrickResult t)
    {
        if (phase != Phase.Run && phase != Phase.Brake) return;
        landed++;
        if (t.perfectLanding) perfect++;
        rating = t.perfectLanding ? "Perfect!" : "Nice!";
        trick = (t.spinDegrees > 0 ? $"{t.spinDegrees:0} spin  " : "") +
                (t.flips > 0 ? $"{t.flips} flip  " : "") + (t.grabTime > 0 ? "Grab" : "");
        trick = trick.Trim();
        feedback = 2;
    }

    void Crash()
    {
        if (phase != Phase.Run && phase != Phase.Brake) return;
        crashes++;
        rating = "Wipeout!";
        trick = "";
        feedback = 2;
    }

    void Aim(Vector3 from, Vector3 target, float fov)
    {
        broadcast.transform.SetPositionAndRotation(from,Quaternion.LookRotation(target-from));
        broadcast.fieldOfView = fov;
    }

    void Cut(int index)
    {
        shot = index;
        elapsed=0;
        CameraManager.TrySetDirector("Demo",true);
        Vector3 p = Rider.position;
        Vector3 forward = hill.transform.forward;
        if (index == 0) Aim(p-forward*35+Vector3.up*36,p+forward*75-Vector3.up*10,58);
        if (index == 1) JudgesShot();
        if (index == 2) IntroOrbit();
        hill.SetBroadcastView(broadcast);
    }

    void JudgesShot()
    {
        // A slow arc and small push-in, bounded even if dialogue stays open.
        float arc = 6f * Mathf.Sin(elapsed * .48f - .95f);
        float distance = 6f + .16f * Mathf.Cos(elapsed * .56f);
        Vector3 offset = Quaternion.AngleAxis(arc, Vector3.up) * Vector3.back * distance;
        Aim(judges.center + offset + Vector3.up * .45f, judges.center, 39);
    }

    void IntroOrbit()
    {
        float angle=-27f+18f*Mathf.Sin(elapsed*.58f-.95f);
        Vector3 offset=Quaternion.AngleAxis(angle,Vector3.up)*(-Rider.forward);
        Aim(Rider.position+offset*4.2f+Vector3.up*.38f,Rider.position-Vector3.up*.5f,43);
    }

    void Orbit()
    {
        Vector3 offset = Quaternion.AngleAxis(34*Mathf.Sin(elapsed*.72f),Vector3.up)*(-Rider.forward);
        Aim(Rider.position+offset*4+Vector3.up*.45f,Rider.position,42);
    }

    void Enter(Phase next)
    {
        if (HeadLookRig.Instance) HeadLookRig.Instance.InputBlocked = next != Phase.Run;
        phase = next;
        elapsed = 0;
    }

    void TurnPage(int delta)
    {
        page=Mathf.Max(0,page+delta);
        if(page<lessons.Length)return;
        Cursor.lockState=CursorLockMode.Locked;
        Cursor.visible=false;
        Enter(Phase.Countdown);
        effects.Beat(0);
    }

    bool CheckCourse()
    {
        if(recovery>0)
        {
            recovery+=Time.deltaTime;
            if(!repositioned && recovery>=.35f)
            {
                var point=hill.RecoveryPoint(Z,out var rotation);
                Rider.SetPositionAndRotation(point,rotation);
                body.position=point;
                body.rotation=rotation;
                rider.ResetState();
                var manager=CameraManager.Instance;
                if(manager.gameplayCamera)manager.gameplayCamera.PreviousStateIsValid=false;
                foreach(var cam in manager.playerFollowCameras)
                    if(cam)cam.PreviousStateIsValid=false;
                repositioned=true;
            }
            if(recovery>=.9f)
            {
                rider.EndExternalControl(Rider.position,Rider.rotation);
                if(HeadLookRig.Instance)HeadLookRig.Instance.InputBlocked=false;
                recovery=0;
            }
            return true;
        }

        Vector3 travel=Vector3.ProjectOnPlane(body.linearVelocity,Vector3.up);
        Vector3 downhill=Vector3.ProjectOnPlane(hill.transform.forward,Vector3.up).normalized;
        bool reversed=travel.sqrMagnitude>2.25f && Vector3.Dot(travel.normalized,downhill)<-.35f;
        reverseTime=reversed ? reverseTime+Time.deltaTime : 0;
        if(!hill.OutsideTrails(Rider.position))return false;
        // Don't interrupt a jump across a gap or let an off-course flight finish early.
        if(rider.OnSnow || hill.transform.InverseTransformPoint(Rider.position).y <
            hill.transform.InverseTransformPoint(hill.TrailPoint(hill.TrailCount/2,Z)).y-15)
        {
            rider.BeginExternalControl();
            if(HeadLookRig.Instance)HeadLookRig.Instance.InputBlocked=true;
            reverseTime=feedback=0;
            repositioned=false;
            recovery=.001f;
        }
        return true;
    }

    void Update()
    {
        if (PauseMenu.IsPaused) return;
        judges.Breathe(Time.time);
        elapsed += Time.deltaTime;
        feedback -= Time.deltaTime;
        bool advance = Keyboard.current?.eKey.wasPressedThisFrame == true;
        switch (phase)
        {
            case Phase.Opening:
                if(elapsed>=1.05f)
                {
                    typer.Begin(commentary[0],true);
                    Enter(Phase.Intro);
                }
                break;
            case Phase.Intro:
                if(shot==1) JudgesShot();
                if(shot==2) IntroOrbit();
                if (!typer.Tick(advance)) break;
                if (shot+1 < commentary.Length)
                {
                    Cut(shot+1);
                    typer.Begin(commentary[shot],true);
                }
                else Enter(Phase.FadeOut);
                break;
            case Phase.FadeOut:
                if (elapsed >= .45f)
                {
                    CameraManager.TryClearDirector();
                    hill.SetBroadcastView(null);
                    Enter(Phase.FadeIn);
                }
                break;
            case Phase.FadeIn:
                if (elapsed >= .45f)
                {
                    Cursor.lockState=CursorLockMode.None;
                    Cursor.visible=true;
                    Enter(Phase.Instructions);
                }
                break;
            case Phase.Instructions:
                if (Keyboard.current?.qKey.wasPressedThisFrame==true) TurnPage(-1);
                else if (advance) TurnPage(1);
                break;
            case Phase.Countdown:
                effects.Beat(Mathf.Min(3,(int)elapsed));
                if (elapsed >= 3)
                {
                    rider.EndExternalControl(Rider.position,Rider.rotation);
                    rider.ResetScore();
                    Enter(Phase.Run);
                }
                break;
            case Phase.Run:
                if (Keyboard.current?.pKey.wasPressedThisFrame == true)
                    guideVisible = !guideVisible;
                if(CheckCourse())break;
                if (Z < hill.RunoutStart) break;
                rider.SetControlLocked(true);
                CameraManager.TrySetDirector("Demo",true);
                Enter(Phase.Brake);
                Orbit();
                hill.SetBroadcastView(broadcast);
                break;
            case Phase.Brake:
                Orbit();
                if (elapsed < 2.4f || rider.IsAirborne || rider.IsStunned) break;
                rider.BeginExternalControl();
                GetComponent<NightCourse>().HideFinishZone();
                total = DemoScoring.Calculate(rider.TotalScore, landed, perfect, crashes, marks);
                Cut(1);
                typer.Begin("And now it's time to see the scores!",true);
                Enter(Phase.Table);
                break;
            case Phase.Table:
                JudgesShot();
                if(typer.Tick(advance))
                {
                    effects.Drumroll(judges.RaiseDuration);
                    Enter(Phase.Reveal);
                }
                break;
            case Phase.Reveal:
                int index = Mathf.Min(2,(int)(elapsed/2));
                float local = elapsed-index*2;
                float x = Mathf.Lerp(Mathf.Max(0,index-1),index,Mathf.SmoothStep(0,1,local/.6f));
                Vector3 focus = judges.center + Vector3.right*((x-1)*JudgesDesk.Spacing) + Vector3.up*.07f;
                Aim(focus-Vector3.forward*3.28f,focus,38);
                float lift=Mathf.Clamp01((local-.5f)/judges.RaiseDuration);
                judges.Lift(index,marks[index],lift);
                if(lift>=.4f)effects.Card(index);
                if (elapsed >= 6)
                {
                    Enter(Phase.Result);
                    Orbit();
                    sound.PlayOneShot(Resources.Load<AudioClip>(total>=18?"Broadcast/Cheers":"Broadcast/Groan"));
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                }
                break;
            case Phase.Result: Orbit(); break;
        }
    }

    void OnGUI()
    {
        if (PauseMenu.IsPaused || shot < 0) return;
        switch (phase)
        {
            case Phase.Opening:
                DemoHud.Shade(1-Mathf.SmoothStep(0,1,elapsed/1.05f));
                break;
            case Phase.Intro:
            case Phase.Table:
                DemoHud.Live();
                DemoHud.Dialogue("Sportscaster Joe",typer,"Continue");
                break;
            case Phase.FadeOut:
            case Phase.FadeIn:
                DemoHud.Shade(Mathf.Clamp01(phase==Phase.FadeOut ? elapsed/.45f : 1-elapsed/.45f));
                break;
            case Phase.Instructions:
                DemoHud.Shade(.32f);
                int turn=DemoHud.Lesson(page,lessons.Length,lessons[page]);
                if(turn!=0)TurnPage(turn);
                break;
            case Phase.Run:
                if(recovery>0)
                {
                    DemoHud.Shade(Mathf.SmoothStep(0,1,Mathf.Min(recovery/.35f,(.9f-recovery)/.4f)));
                    break;
                }
                if(guideVisible) DemoHud.RidingGuide();
                if(reverseTime>.3f) DemoHud.WrongWay();
                if (elapsed < .85f) DemoHud.Countdown("Start!");
                DemoHud.Panel(1010,44,205,60,$"{Mathf.Max(0,hill.RunoutStart-Z):0} m left",22);
                if (feedback > 0) DemoHud.Feedback(rating,trick,feedback);
                break;
            case Phase.Countdown:
                DemoHud.Countdown((3-(int)elapsed).ToString());
                break;
            case Phase.Brake: DemoHud.Panel(465,100,350,86,"Finished!",44,true); break;
            case Phase.Result:
                string title = total==30 ? "Perfect Score!" : total>=18 ? "Nice work!" : "Better luck next time!";
                DemoHud.Result(title);
                if (elapsed > 1)
                {
                    GUI.color = new Color(1,1,1,Mathf.Clamp01((elapsed-1)*2));
                    DemoHud.Options("Play again",true);
                }
                break;
        }
    }
}

public static class DemoScoring
{
    // Difficulty, consistency and precision. Deduct after capping so extra points
    // cannot erase a wipeout, even on a high-scoring run.
    public static int Calculate(int points, int landed, int perfect, int crashes, int[] marks)
    {
        int difficulty = (int)System.Math.Ceiling(points / 150.0);
        marks[0] = difficulty;
        marks[1] = (int)System.Math.Ceiling(difficulty*.5 + landed);
        marks[2] = (int)System.Math.Ceiling((difficulty + perfect + landed)*.5);
        int total = 0;
        for (int i = 0; i < 3; i++)
        {
            marks[i] = System.Math.Max(0, System.Math.Min(marks[i], 10) - crashes);
            total += marks[i];
        }
        // Preserve earned perfect runs and avoid rewarding a run with no tricks.
        if (total == 30 || landed == 0) return total;
        int judge = Random.Range(0,3);
        int changes = Random.value < .45f ? 2 : 1;
        for (int j=0; j<changes; j++)
        {
            int i=(judge+j)%3;
            int amount=Random.Range(1,3);
            int before=marks[i];
            int delta=total-before==20 || before==10 || (before>0 && Random.value<.5f) ? -amount : amount;
            marks[i]=Mathf.Clamp(before+delta,0,10);
            total+=marks[i]-before;
        }
        if(total==30) { marks[judge]--; total--; }
        return total;
    }
}
