using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Rex's movement. Camera-relative (fixed angled camera, like John Lemon's Haunted Jaunt).
/// Hold Shift (or left shoulder on a gamepad) to sneak: slower, but guards see less far.
/// The Rex model has no animation clips, so a little bob/lean/sway is done in code.
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class RexController : MonoBehaviour
{
    [Header("Movement")]
    public float walkSpeed = 4.2f;
    public float sneakSpeed = 2.0f;
    public float turnSpeed = 14f;
    public float gravity = -20f;

    [Header("Visuals")]
    public Transform model;

    [Header("Refs")]
    public Transform cameraTransform;
    public Animator animator;

    [Header("Footsteps")]
    public AudioClip[] footstepClips;
    [Range(0f, 1f)] public float walkVolume = 0.7f;
    [Range(0f, 1f)] public float sneakVolume = 0.25f;
    [Tooltip("Metres travelled between footfalls (matches the walk/sneak animation cadence).")]
    public float walkStride = 1.37f;
    public float sneakStride = 1.0f;
    AudioSource sfx;
    float stepDistance;
    int lastStep = -1;

    public bool ControlEnabled { get; set; } = true;
    public bool IsSneaking { get; private set; }

    CharacterController cc;
    float verticalVelocity;

void Awake()
    {
        cc = GetComponent<CharacterController>();
        if (animator == null && model != null) animator = model.GetComponent<Animator>();
        if (cameraTransform == null && Camera.main != null)
            cameraTransform = Camera.main.transform;
    }

    Vector2 ReadMove()
    {
        Vector2 v = Vector2.zero;
        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) v.y += 1f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) v.y -= 1f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) v.x += 1f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) v.x -= 1f;
        }
        var gp = Gamepad.current;
        if (gp != null) v += gp.leftStick.ReadValue();
        return Vector2.ClampMagnitude(v, 1f);
    }

    bool ReadSneak()
    {
        var kb = Keyboard.current;
        if (kb != null && (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed)) return true;
        var gp = Gamepad.current;
        return gp != null && gp.leftShoulder.isPressed;
    }

    void Update()
    {
        Vector2 input = ControlEnabled ? ReadMove() : Vector2.zero;
        IsSneaking = ControlEnabled && ReadSneak();

        Vector3 fwd = Vector3.forward;
        if (cameraTransform != null)
        {
            fwd = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up);
            if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.forward;
            fwd.Normalize();
        }
        Vector3 right = Vector3.Cross(Vector3.up, fwd);

        Vector3 dir = fwd * input.y + right * input.x;
        if (dir.sqrMagnitude > 1f) dir.Normalize();

        float speed = IsSneaking ? sneakSpeed : walkSpeed;

        if (dir.sqrMagnitude > 0.0001f)
        {
            Quaternion target = Quaternion.LookRotation(dir, Vector3.up);
            float k = 1f - Mathf.Exp(-turnSpeed * Time.deltaTime);
            transform.rotation = Quaternion.Slerp(transform.rotation, target, k);
        }

        if (cc.isGrounded && verticalVelocity < 0f) verticalVelocity = -1f;
        verticalVelocity += gravity * Time.deltaTime;

        Vector3 velocity = dir * speed + Vector3.up * verticalVelocity;
        cc.Move(velocity * Time.deltaTime);

        UpdateFootsteps(dir.magnitude > 0.1f && cc.isGrounded, speed * dir.magnitude);

        Animate(dir.magnitude);
    }

void Animate(float moveAmount)
    {
        if (animator == null) return;
        animator.SetFloat("Speed", moveAmount, 0.08f, Time.deltaTime);
        animator.SetBool("Sneaking", IsSneaking);
    }

    void UpdateFootsteps(bool moving, float planarSpeed)
    {
        if (footstepClips == null || footstepClips.Length == 0) return;
        if (!moving || !model.gameObject.activeInHierarchy) { stepDistance = 0f; return; }

        stepDistance += planarSpeed * Time.deltaTime;
        float stride = IsSneaking ? sneakStride : walkStride;
        if (stepDistance < stride) return;
        stepDistance -= stride;

        if (sfx == null)
        {
            sfx = gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false;
            sfx.spatialBlend = 0f;
        }
        int i = Random.Range(0, footstepClips.Length);
        if (footstepClips.Length > 1 && i == lastStep) i = (i + 1) % footstepClips.Length;
        lastStep = i;
        sfx.pitch = Random.Range(0.92f, 1.08f);
        sfx.PlayOneShot(footstepClips[i], IsSneaking ? sneakVolume : walkVolume);
    }

    /// <summary>Teleport Rex (used for respawning).</summary>
    public void Warp(Vector3 position, Quaternion rotation)
    {
        if (cc == null) cc = GetComponent<CharacterController>();
        cc.enabled = false;
        transform.SetPositionAndRotation(position, rotation);
        verticalVelocity = 0f;
        cc.enabled = true;
    }

    public void SetVisible(bool visible)
    {
        if (model != null) model.gameObject.SetActive(visible);
    }
}
