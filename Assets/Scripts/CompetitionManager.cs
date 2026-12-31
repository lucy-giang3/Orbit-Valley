using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

/// <summary>
/// Runs the trick competition: intro flyover -> line-up -> each rider's run -> winner.
/// E skips the current cinematic or NPC run.
///
/// SETUP: assign the competition slope, the player, 3 NPC_Competitors and a second Camera
/// ("Broadcast Camera", no AudioListener). This script moves that camera for every cinematic angle.
/// Keep your CameraManager in the scene so normal gameplay cameras return for the player's run.
/// </summary>
public class CompetitionManager : MonoBehaviour
{
    [Header("Scene")]
    public CompetitionSlopeGenerator slope;
    public SnowboardController player;
    public NPC_Competitor[] competitors = new NPC_Competitor[3];
    public Camera broadcastCamera;

    [Header("Rules")]
    public string playerName = "You";
    public bool playerGoesFirst = false;
    public float playerTimeLimit = 90f;

    [Header("Events")]
    public UnityEvent<bool> onCompetitionFinished; // true = player won (give tokens, load lodge...)

    private const string ShotName = "CompetitionTV";
    private enum Cam { Gameplay, Flyover, Lineup, Spectate, Winner }

    private class Entry
    {
        public string name;
        public NPC_Competitor npc; // null = player
        public int score;
        public bool done;
    }

    private readonly List<Entry> entries = new List<Entry>();
    private Cam cam = Cam.Gameplay;
    private float camTime;
    private Transform subject;
    private NPC_Competitor spectated;
    private string banner = "", sub = "";
    private bool showBoard;

    private IEnumerator Start()
    {
        yield return null; // let the slope, player and cameras initialise
        Physics.SyncTransforms();

        CameraManager manager = CameraManager.Instance;
        if (manager != null)
        {
            manager.RegisterStaticShot(ShotName, broadcastCamera);
            manager.SetPlayerTarget(player.transform);
        }
        else broadcastCamera.enabled = false;

        entries.Add(new Entry { name = playerName });
        foreach (NPC_Competitor npc in competitors)
            entries.Insert(playerGoesFirst ? entries.Count : entries.Count - 1, new Entry { name = npc.competitorName, npc = npc });

        player.BeginExternalControl();
        for (int i = 0; i < entries.Count; i++)
            Stand(entries[i], (i - (entries.Count - 1) * 0.5f) * 5f, slope.StartZ);

        SetCam(Cam.Flyover);
        banner = "TRICK COMPETITION";
        yield return Wait(8f);

        SetCam(Cam.Lineup);
        sub = string.Join("   |   ", entries.Select(e => e.name));
        yield return Wait(6f);

        for (int i = 0; i < entries.Count; i++)
        {
            Entry entry = entries[i];
            // everyone who hasn't gone waits off to the side of the gate
            int slot = 0;
            foreach (Entry other in entries)
                if (other != entry && !other.done) Stand(other, -14f - 4f * slot++, slope.StartZ);
            Stand(entry, 0f, slope.StartZ);

            if (entry.npc == null) yield return PlayerRun(entry);
            else yield return NpcRun(entry);
        }

        yield return Results();
    }

    private IEnumerator PlayerRun(Entry entry)
    {
        SetCam(Cam.Gameplay);
        yield return Countdown("Your run!");

        player.EndExternalControl(slope.SurfacePoint(0f, slope.StartZ) + Vector3.up * 0.5f, BoardRotation());
        player.ResetScore();
        banner = sub = "";

        float time = 0f;
        while (time < playerTimeLimit)
        {
            time += Time.deltaTime;
            bool past = slope.transform.InverseTransformPoint(player.transform.position).z >= slope.FinishZ;
            if (past && !player.IsAirborne && !player.IsStunned) break;
            yield return null;
        }

        entry.score = player.TotalScore;
        entry.done = true;
        player.SetControlLocked(true);
        banner = "FINISH!";
        sub = $"{entry.name}: {entry.score}";
        yield return new WaitForSeconds(2.5f);

        player.BeginExternalControl();
        Stand(entry, FinishSlot(entry), slope.FinishZ + 30f);
    }

    private IEnumerator NpcRun(Entry entry)
    {
        subject = entry.npc.transform;
        spectated = entry.npc;
        SetCam(Cam.Spectate);
        yield return Countdown($"Now riding: {entry.name}");

        entry.npc.BeginRun(slope, player);
        banner = entry.name;
        while (!entry.npc.IsFinished)
        {
            sub = $"Score {entry.npc.Score}   {entry.npc.LastTrick}      [E] Skip";
            if (SkipPressed()) entry.npc.SkipRun();
            yield return null;
        }

        entry.score = entry.npc.Score;
        entry.done = true;
        sub = $"Final score: {entry.score}";
        yield return Wait(3f);
        spectated = null;
        Stand(entry, FinishSlot(entry), slope.FinishZ + 30f);
    }

    private IEnumerator Results()
    {
        Entry winner = entries.OrderByDescending(e => e.score).ThenBy(e => e.npc == null ? 0 : 1).First();

        subject = winner.npc != null ? winner.npc.transform : player.transform;
        SetCam(Cam.Winner);
        banner = "AND THE WINNER IS...";
        sub = "";
        yield return Wait(3f);

        banner = winner.npc == null ? "YOU WIN!" : $"{winner.name.ToUpper()} WINS!";
        showBoard = true;
        yield return null;
        while (!SkipPressed()) yield return null;

        SetCam(Cam.Gameplay);
        onCompetitionFinished?.Invoke(winner.npc == null);
    }

    // ================================================================== helpers
    private float FinishSlot(Entry entry) => (entries.IndexOf(entry) - (entries.Count - 1) * 0.5f) * 5f;

    private Quaternion BoardRotation() => Quaternion.LookRotation(slope.Downhill) * Quaternion.Euler(0f, -90f, 0f); // nose = +X

    private void Stand(Entry entry, float x, float z)
    {
        Vector3 point = slope.SurfacePoint(x, z);
        if (entry.npc != null) { entry.npc.Place(point, slope.Downhill); return; }

        player.transform.SetPositionAndRotation(point + Vector3.up * 0.1f, BoardRotation());
        if (player.visualModel != null) player.visualModel.localRotation = Quaternion.identity;
    }

    private static bool SkipPressed() => Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame;

    private IEnumerator Wait(float seconds)
    {
        yield return null; // so one key press can't skip two things
        for (float t = 0f; t < seconds && !SkipPressed(); t += Time.deltaTime) yield return null;
    }

    private IEnumerator Countdown(string title)
    {
        sub = title;
        for (int i = 3; i > 0; i--)
        {
            banner = i.ToString();
            yield return new WaitForSeconds(1f);
        }
        banner = "GO!";
    }

    // ================================================================== cameras
    private void SetCam(Cam next)
    {
        cam = next;
        camTime = 0f;

        if (next == Cam.Gameplay)
        {
            if (CameraManager.Instance != null) CameraManager.TryClearDirector();
            else broadcastCamera.enabled = false;
        }
        else
        {
            if (CameraManager.Instance != null) CameraManager.TrySetDirector(ShotName, true);
            else broadcastCamera.enabled = true;
        }
    }

    private void LateUpdate()
    {
        if (cam == Cam.Gameplay || slope == null) return;
        camTime += Time.deltaTime;

        Vector3 down = slope.Downhill;
        Vector3 right = Vector3.Cross(Vector3.up, down);
        Vector3 position, look;

        if (cam == Cam.Flyover)
        {
            // from the finish back up to the start gate
            float z = Mathf.Lerp(slope.FinishZ, slope.StartZ + 20f, Mathf.SmoothStep(0f, 1f, camTime / 8f));
            position = slope.SurfacePoint(Mathf.Sin(camTime * 0.5f) * 15f, z) + Vector3.up * 28f;
            look = slope.SurfacePoint(0f, z + 45f);
        }
        else if (cam == Cam.Lineup)
        {
            float x = Mathf.Lerp(-12f, 12f, camTime / 6f);
            position = slope.SurfacePoint(x, slope.StartZ + 9f) + Vector3.up * 2.5f;
            look = slope.SurfacePoint(x * 0.5f, slope.StartZ) + Vector3.up;
        }
        else if (cam == Cam.Winner)
        {
            float angle = camTime * 30f;
            position = subject.position + Quaternion.Euler(0f, angle, 0f) * down * 6f + Vector3.up * 2.5f;
            look = subject.position + Vector3.up;
        }
        else
        {
            // chase cam, cutting to a trackside view around each ramp
            position = subject.position - down * 8f + right * 2f + Vector3.up * 4f;
            look = subject.position + Vector3.up;

            if (spectated != null)
            {
                for (int i = 0; i < slope.Ramps.Count; i++)
                {
                    CompetitionSlopeGenerator.Ramp ramp = slope.Ramps[i];
                    float along = Vector3.Dot(subject.position - ramp.entry, ramp.forward);
                    if (along < -20f || along > ramp.length + 25f) continue;

                    float side = i % 2 == 0 ? 1f : -1f;
                    position = ramp.entry + ramp.forward * (ramp.length + 8f) + right * side * 16f + Vector3.up * 5f;
                    break;
                }
            }
        }

        broadcastCamera.transform.SetPositionAndRotation(position, Quaternion.LookRotation(look - position, Vector3.up));
    }

    // ================================================================== placeholder UI
    private void OnGUI()
    {
        GUIStyle big = new GUIStyle(GUI.skin.label) { fontSize = 40, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        GUIStyle small = new GUIStyle(big) { fontSize = 22 };

        GUI.Label(new Rect(0f, 80f, Screen.width, 50f), banner, big);
        GUI.Label(new Rect(0f, 130f, Screen.width, 32f), sub, small);

        if (!showBoard) return;
        int rank = 1;
        foreach (Entry e in entries.OrderByDescending(x => x.score))
        {
            GUI.Label(new Rect(0f, 170f + rank * 34f, Screen.width, 32f), $"{rank}. {e.name}  -  {e.score}", small);
            rank++;
        }
        GUI.Label(new Rect(0f, Screen.height - 60f, Screen.width, 32f), "[E] Continue", small);
    }
}
