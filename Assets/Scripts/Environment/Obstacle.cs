using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// Put this on anything that should wipe the player out: trees, rocks, fences, and later
/// NPC snowboarders.
///
/// SETUP
///   - Give the object a Collider. Leave "Is Trigger" OFF for a solid obstacle the player
///     bounces off (trees, rocks), or turn it ON for a hit zone the player passes through.
///   - The player needs a Rigidbody and a Collider (you already have both).
///   - For a moving NPC snowboarder, put this script on the NPC (with its own collider) and
///     the relative speed of the two riders is used for the impact check automatically.
/// </summary>
[DisallowMultipleComponent]
public class Obstacle : MonoBehaviour
{
    [Header("Impact")]
    [Tooltip("Hits slower than this just bump the player without a wipeout.")]
    public float minImpactSpeed = 3f;

    [Tooltip("Fraction of the player's speed kept after the crash (0 = dead stop).")]
    [Range(0f, 1f)] public float speedKeep = 0.1f;

    [Tooltip("How hard the player gets pushed back away from the obstacle (m/s).")]
    public float knockbackSpeed = 3f;

    [Header("Events")]
    [Tooltip("Hook up sounds, particles, camera shake, a tree shake animation, etc.")]
    public UnityEvent onPlayerCrash;

    void OnCollisionEnter(Collision collision)
    {
        SnowboardController player = collision.collider.GetComponentInParent<SnowboardController>();
        if (player == null) return;

        // relativeVelocity is the closing speed *before* the collision resolved,
        // so it still works even though the solid collider already stopped the player.
        TryCrash(player, collision.relativeVelocity.magnitude);
    }

    void OnTriggerEnter(Collider other)
    {
        SnowboardController player = other.GetComponentInParent<SnowboardController>();
        if (player == null) return;

        TryCrash(player, player.CurrentSpeed);
    }

    private void TryCrash(SnowboardController player, float impactSpeed)
    {
        if (impactSpeed < minImpactSpeed) return;

        // Push the player away from the obstacle, along the slope (no vertical component).
        Vector3 away = player.transform.position - transform.position;
        away.y = 0f;
        Vector3 knockback = away.sqrMagnitude > 0.0001f
            ? away.normalized * knockbackSpeed
            : Vector3.zero;

        if (player.Crash(speedKeep, knockback))
            onPlayerCrash?.Invoke();
    }
}