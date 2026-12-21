using UnityEngine;

/// <summary>
/// Glues this object to a bone (Rex's katana follows his hand while the animation plays).
/// With useOffsets the object also copies the bone's rotation, so the katana swings with the arm.
/// positionOffset / rotationOffset are stored in the bone's local space (set by Tools > Zen Castle > Build Animations).
/// </summary>
public class BoneFollower : MonoBehaviour
{
    public Transform bone;
    public bool useOffsets;
    public Vector3 positionOffset;
    public Quaternion rotationOffset = Quaternion.identity;

    void LateUpdate()
    {
        if (bone == null) return;
        if (useOffsets)
            transform.SetPositionAndRotation(bone.TransformPoint(positionOffset), bone.rotation * rotationOffset);
        else
            transform.position = bone.position;
    }
}
