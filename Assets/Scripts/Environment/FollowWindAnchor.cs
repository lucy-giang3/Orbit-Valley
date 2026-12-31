using UnityEngine;

public class FollowWindAnchor : MonoBehaviour
{
    [SerializeField] private Transform target;
    [SerializeField] private float heightOffset = 6f;

    private void LateUpdate()
    {
        if (target == null) return;
        transform.position = new Vector3(target.position.x, target.position.y + heightOffset, target.position.z);
    }
}