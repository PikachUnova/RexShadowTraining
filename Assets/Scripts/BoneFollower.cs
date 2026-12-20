using UnityEngine;

/// <summary>
/// Keeps this object glued to a bone's position (Rex's katana follows his hand while the animation plays)
/// but keeps its own rotation, so the sword swing in RexAttack still works.
/// </summary>
public class BoneFollower : MonoBehaviour
{
    public Transform bone;

    void LateUpdate()
    {
        if (bone != null) transform.position = bone.position;
    }
}
