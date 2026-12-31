using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(CharacterController))]
public class PlayerInteractor : MonoBehaviour
{
    CharacterController walker;
    BoxCollider zone;
    FrontDeskNPC desk;
    bool inside;

    void Start()
    {
        walker = GetComponent<CharacterController>();
        desk = FindAnyObjectByType<FrontDeskNPC>();
        if (desk) zone = desk.GetComponent<BoxCollider>();
    }

    void Update()
    {
        if(PauseMenu.IsPaused || PauseMenu.Arriving) return;
        inside = zone && zone.isTrigger && zone.enabled && desk.isActiveAndEnabled &&
                 zone.ClosestPoint(walker.bounds.center) == walker.bounds.center;
        if (inside && !desk.Talking && Keyboard.current?.eKey.wasPressedThisFrame == true)
            desk.Interact(this);
    }

    void OnGUI()
    {
        if (!PauseMenu.IsPaused && inside && desk && !desk.Talking)
            DemoHud.Panel(947, 80, 255, 60, "[E] to talk", 24);
    }
}

public abstract class PlayerInteractable : MonoBehaviour
{
    public abstract void Interact(PlayerInteractor player);
}
