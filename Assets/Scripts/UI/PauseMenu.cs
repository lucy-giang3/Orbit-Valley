using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using Unity.Cinemachine;

[DefaultExecutionOrder(-500)]
public class PauseMenu : MonoBehaviour
{
    public const string Lodge = "LodgeScene 1", Slope = "SlopeTestScene";
    public static bool IsPaused { get; private set; }
    static bool loading, firstScene;
    static float volume, sensitivity;
    public static float MouseScale => sensitivity;
    bool title, settings;
    int titleSelection;
    TitleRide ride;
    CinemachineBrain brain;
    CursorLockMode previousLock;
    bool visible;
    float arrival;
    bool lodge;
    DemoRun run;
    public static bool Arriving { get; private set; }

    void Awake()
    {
        lodge=gameObject.scene.name==Lodge;
        Arriving=lodge;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Install()
    {
        IsPaused = loading = false;
        firstScene=true;
        volume=Mathf.Clamp01(PlayerPrefs.GetFloat("Snowfest.Volume",1));
        sensitivity=Mathf.Clamp(PlayerPrefs.GetFloat("Snowfest.Mouse",1),.2f,2.5f);
        AudioListener.volume=volume;
        SceneManager.sceneLoaded -= Setup;
        SceneManager.sceneLoaded += Setup;
    }

    static void Setup(Scene scene, LoadSceneMode mode)
    {
        loading = false;
        if (scene.name != Lodge && scene.name != Slope) return;
        var root = new GameObject("Competition demo");
        var menu=root.AddComponent<PauseMenu>();
        menu.title=firstScene && scene.name==Lodge;
        firstScene=false;
        if (scene.name == Slope) menu.run=root.AddComponent<DemoRun>();
        else Instantiate(Resources.Load<LodgeDisplays>("LodgeDisplays"),root.transform);
    }

    public static void Load(string scene)
    {
        if (loading) return;
        loading = true;
        IsPaused = AudioListener.pause = false;
        Time.timeScale = 1;
        SceneManager.LoadSceneAsync(scene);
    }

    void Start()
    {
        if(!title)return;
        ride=new GameObject("Orbit Valley title").AddComponent<TitleRide>();
        ride.Build(Resources.Load<LodgeDisplays>("LodgeDisplays"));
        Cursor.lockState=CursorLockMode.None;
        Cursor.visible=true;
    }

    void StartGame()
    {
        title=false;
        ride.Close();
        Cursor.lockState=CursorLockMode.Locked;
        Cursor.visible=false;
    }

    void CloseSettings()
    {
        settings=false;
        PlayerPrefs.SetFloat("Snowfest.Volume",volume);
        PlayerPrefs.SetFloat("Snowfest.Mouse",sensitivity);
        PlayerPrefs.Save();
    }

    void SelectTitleOption(int index)
    {
        switch(index)
        {
            case 0: StartGame(); break;
            case 1: settings=true; break;
            case 2:
#if UNITY_WEBGL && !UNITY_EDITOR
                Application.OpenURL("https://github.com/lucy-giang3/Orbit-Valley");
#else
                Quit();
#endif
                break;
        }
    }

    void Update()
    {
        if(settings)
        {
            if(Keyboard.current?.escapeKey.wasPressedThisFrame==true)CloseSettings();
            return;
        }
        if(title)
        {
            var kb=Keyboard.current;
            if(kb==null)return;
            if(kb.wKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame ||
               kb.upArrowKey.wasPressedThisFrame || kb.leftArrowKey.wasPressedThisFrame)
                titleSelection=(titleSelection+2)%3;
            else if(kb.sKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame ||
                    kb.downArrowKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame)
                titleSelection=(titleSelection+1)%3;
            else if(kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)
                SelectTitleOption(titleSelection);
            return;
        }
        if (lodge && !IsPaused)
        {
            arrival+=Time.deltaTime;
            Arriving=arrival<2.7f;
        }
        if ((run && run.ShowingResults) || loading || Keyboard.current?.escapeKey.wasPressedThisFrame != true) return;
        Toggle();
    }

    void Toggle()
    {
        if (!IsPaused)
        {
            previousLock = Cursor.lockState;
            visible = Cursor.visible;
            brain = FindAnyObjectByType<CinemachineBrain>();
            if (brain) brain.enabled = false;
        }
        else if (brain) brain.enabled = true;
        IsPaused = AudioListener.pause = !IsPaused;
        Time.timeScale = IsPaused ? 0 : 1;
        Cursor.lockState = IsPaused ? CursorLockMode.None : previousLock;
        Cursor.visible = IsPaused || visible;
    }

    void OnDestroy()
    {
        if (!IsPaused) return;
        IsPaused = AudioListener.pause = false;
        Time.timeScale = 1;
    }

    static void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying=false;
#elif UNITY_WEBGL
        firstScene=true;
        Load(Lodge);
#else
        Application.Quit();
#endif
    }

    void OnGUI()
    {
        GUI.depth=-100;
        if(settings)
        {
            DemoHud.Shade(.58f);
            if(DemoHud.Settings(ref volume,ref sensitivity))CloseSettings();
            AudioListener.volume=volume;
            return;
        }
        if(title)
        {
            int clicked=DemoHud.Title(ref titleSelection);
            if(clicked>=0)SelectTitleOption(clicked);
            return;
        }
        if (!IsPaused && !loading)
        {
            if (lodge && arrival<4.4f)
            {
                GUI.depth=-50;
                DemoHud.Shade(1-Mathf.SmoothStep(0,1,arrival/1.35f));
                float opacity=Mathf.SmoothStep(0,1,(arrival-.55f)/.9f)*Mathf.Clamp01((4.4f-arrival)/1.1f);
                GUI.color=new Color(1,1,1,opacity);
                DemoHud.DayTitle();
            }
            return;
        }
        GUI.depth = -100;
        DemoHud.Shade(loading ? 1 : .67f);
        if (loading) DemoHud.Panel(440,320,400,80,"Loading...",28);
        else
        {
            DemoHud.Panel(449,141,382,88,"PAUSED",36);
            if(DemoHud.Button(544,269,"Resume"))Toggle();
            if(DemoHud.Button(544,337,"Settings"))settings=true;
            if(lodge)
            {
                if(DemoHud.Button(544,405,"End game"))Quit();
            }
            else
            {
                if(DemoHud.Button(544,405,"Restart"))Load(Slope);
                if(DemoHud.Button(544,473,"Back to lodge"))Load(Lodge);
            }
        }
    }
}
