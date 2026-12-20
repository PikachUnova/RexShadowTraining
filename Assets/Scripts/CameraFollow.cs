using UnityEngine;

/// <summary>
/// Fixed-angle follow camera. The rotation never changes, so movement stays
/// predictable (same idea as the camera in John Lemon's Haunted Jaunt).
/// </summary>
public class CameraFollow : MonoBehaviour
{
    public Transform target;
    public Vector3 offset = new Vector3(0f, 17f, -7.5f);
    public float smoothing = 6f;

    void Start()
    {
        transform.rotation = Quaternion.LookRotation(-offset.normalized, Vector3.up);
        if (target != null) transform.position = target.position + offset;
    }

    void LateUpdate()
    {
        if (target == null) return;
        Vector3 desired = target.position + offset;
        float k = 1f - Mathf.Exp(-smoothing * Time.deltaTime);
        transform.position = Vector3.Lerp(transform.position, desired, k);
    }

    /// <summary>Snap right away (after a respawn).</summary>
    public void Snap()
    {
        if (target != null) transform.position = target.position + offset;
    }
}
