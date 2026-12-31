using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Cinemachine; // Use "Cinemachine;" if you are on Cinemachine 2.x

/// <summary>
/// One per scene. Controls which camera is live. It understands BOTH kinds of shot:
///   - Cinemachine cameras (follow-player gameplay cam, ride cam...)   -> `shots`
///   - regular static Cameras (Camera 1, Camera 2, Camera A...)          -> `staticShots`
///
/// Two ways to change the shot:
///   STACK     PushShot / PopShot: "take over, then give it back" (chairlift ride).
///   DIRECTOR  SetDirectorShot("Camera 2"): a cut that sits ABOVE the stack and simply replaces
///             the previous cut. Dialogue lines and cutscenes use this. CutsceneController
///             clears it automatically when the cutscene ends.
///
/// Static cameras are kept switched OFF until used; while one is live the main (Cinemachine)
/// camera is switched off, then back on afterwards. Do not put an AudioListener on static
/// cameras (the main camera keeps its own), and use Screen Space - Overlay canvases.
///
/// SETUP: add this to an empty object, assign the gameplay CinemachineCamera, and list the
/// shots with names. Add extra cameras that should follow the player (e.g. "Camera B") to
/// `playerFollowCameras` so they retarget when a spawn point spawns the player.
/// </summary>
public class CameraManager : MonoBehaviour
{
    public static CameraManager Instance { get; private set; }

    [Serializable] public class NamedShot { public string name; public CinemachineCamera camera; }
    [Serializable] public class NamedStaticShot { public string name; public Camera camera; }

    public CinemachineCamera gameplayCamera;
    [Tooltip("Cinemachine cameras that should follow the player (the gameplay camera is always included).")]
    public CinemachineCamera[] playerFollowCameras;
    public NamedShot[] shots;
    public NamedStaticShot[] staticShots;
    [Tooltip("The camera with the CinemachineBrain. Defaults to Camera.main.")]
    public Camera mainCamera;
    public CinemachineImpulseSource impulse;

    [Header("Priorities")]
    public int gameplayPriority = 10;
    public int restingPriority = 0;
    public int activePriority = 100;

    private class Shot
    {
        public CinemachineCamera vcam;
        public Camera cam;
    }

    private readonly Dictionary<string, CinemachineCamera> vcams = new Dictionary<string, CinemachineCamera>();
    private readonly Dictionary<string, Camera> statics = new Dictionary<string, Camera>();
    private readonly List<Shot> stack = new List<Shot>();
    private Shot director;

    void Awake()
    {
        Instance = this;
        if (mainCamera == null) mainCamera = Camera.main;   // cached now: Camera.main ignores disabled cameras

        if (shots != null)
            foreach (NamedShot s in shots)
                if (s.camera != null && !string.IsNullOrEmpty(s.name)) vcams[s.name] = s.camera;

        if (staticShots != null)
            foreach (NamedStaticShot s in staticShots)
                if (s.camera != null && !string.IsNullOrEmpty(s.name)) statics[s.name] = s.camera;

        Reapply();
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    // ================================================================== static helpers (safe if no manager)
    public static bool TryPush(string shotName) => Instance != null && Instance.PushShot(shotName);
    public static void TryPop() { if (Instance != null) Instance.PopShot(); }
    public static bool TrySetDirector(string shotName, bool instant = false) => Instance != null && Instance.SetDirectorShot(shotName, instant);
    public static void TryClearDirector() { if (Instance != null) Instance.ClearDirectorShot(); }

    // ================================================================== registration
    public void RegisterShot(string shotName, CinemachineCamera cam) { vcams[shotName] = cam; Reapply(); }
    public void RegisterStaticShot(string shotName, Camera cam) { statics[shotName] = cam; Reapply(); }

    // ================================================================== stack
    public bool PushShot(string shotName)
    {
        Shot s = Find(shotName);
        if (s == null) return false;
        stack.Add(s);
        Reapply();
        return true;
    }

    public void PushShot(CinemachineCamera cam)
    {
        stack.Add(new Shot { vcam = cam });
        Reapply();
    }

    public void PopShot()
    {
        if (stack.Count == 0) return;
        stack.RemoveAt(stack.Count - 1);
        Reapply();
    }

    public void PopAll()
    {
        stack.Clear();
        director = null;
        Reapply();
    }

    // ================================================================== director cut
    /// <summary>
    /// Cut to a named shot (Cinemachine or static), replacing the previous cut.
    /// instant = true forces a hard cut even for Cinemachine shots (no blend from the previous
    /// camera). Used for a cutscene's opening shot so the default camera is never seen.
    /// </summary>
    public bool SetDirectorShot(string shotName, bool instant = false)
    {
        Shot s = Find(shotName);
        if (s == null) return false;
        if (instant) ForceHardCut();
        director = s;
        Reapply();
        return true;
    }

    private Coroutine blendRestore;
    private CinemachineBlendDefinition savedBlend;

    // Temporarily turns the brain's default blend into a Cut so the next camera change doesn't blend.
    private void ForceHardCut()
    {
        CinemachineBrain brain = mainCamera != null ? mainCamera.GetComponent<CinemachineBrain>() : null;
        if (brain == null) return;

        if (blendRestore == null) savedBlend = brain.DefaultBlend;
        else StopCoroutine(blendRestore);

        brain.DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.Cut, 0f);
        blendRestore = StartCoroutine(RestoreBlend(brain));
    }

    private System.Collections.IEnumerator RestoreBlend(CinemachineBrain brain)
    {
        yield return null;
        yield return null;
        if (brain != null) brain.DefaultBlend = savedBlend;
        blendRestore = null;
    }

    /// <summary>Go back to whatever the stack / gameplay camera says.</summary>
    public void ClearDirectorShot()
    {
        if (director == null) return;
        director = null;
        Reapply();
    }

    // ================================================================== targets / shake
    /// <summary>Makes the gameplay camera (and any playerFollowCameras) follow a newly spawned player.</summary>
    public void SetPlayerTarget(Transform target)
    {
        // With a HeadLookRig the cameras follow ITS head (mounted on the rider, turned by the mouse)
        Transform follow = target;
        if (HeadLookRig.Instance != null)
        {
            HeadLookRig.Instance.SetTarget(target);
            follow = HeadLookRig.Instance.Head;
        }

        if (gameplayCamera != null) { gameplayCamera.Follow = follow; gameplayCamera.LookAt = follow; }
        if (playerFollowCameras == null) return;
        foreach (CinemachineCamera cam in playerFollowCameras)
            if (cam != null) { cam.Follow = follow; cam.LookAt = follow; }
    }

    /// <summary>Point a Cinemachine shot at something (e.g. follow an NPC rider in a replay shot).</summary>
    public void SetTarget(string shotName, Transform target)
    {
        if (vcams.TryGetValue(shotName, out CinemachineCamera cam) && cam != null)
        {
            cam.Follow = target;
            cam.LookAt = target;
        }
    }

    /// <summary>Camera shake (needs a CinemachineImpulseSource, and an Impulse Listener on the camera).</summary>
    public void Shake(float force = 1f)
    {
        if (impulse != null) impulse.GenerateImpulseWithForce(force);
    }

    // ================================================================== internals
    private Shot Find(string shotName)
    {
        if (string.IsNullOrEmpty(shotName)) return null;
        if (vcams.TryGetValue(shotName, out CinemachineCamera v) && v != null) return new Shot { vcam = v };
        if (statics.TryGetValue(shotName, out Camera c) && c != null) return new Shot { cam = c };
        Debug.LogWarning("CameraManager: no shot named '" + shotName + "'.", this);
        return null;
    }

    private void Reapply()
    {
        // Cinemachine priorities
        foreach (CinemachineCamera cam in vcams.Values)
            if (cam != null) cam.Priority = restingPriority;
        if (gameplayCamera != null) gameplayCamera.Priority = gameplayPriority;

        for (int i = 0; i < stack.Count; i++)
            if (stack[i].vcam != null) stack[i].vcam.Priority = activePriority + i;
        if (director != null && director.vcam != null) director.vcam.Priority = activePriority + 1000;

        // static cameras: only the top shot (if it is static) is on, and the main camera steps aside
        Shot top = director != null ? director : (stack.Count > 0 ? stack[stack.Count - 1] : null);
        Camera liveStatic = top != null ? top.cam : null;

        foreach (Camera c in statics.Values)
            if (c != null) c.enabled = c == liveStatic;
        if (mainCamera != null) mainCamera.enabled = liveStatic == null;
    }
}