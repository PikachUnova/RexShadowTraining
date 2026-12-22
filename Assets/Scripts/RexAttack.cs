using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Ninja takedown, Ninja Peach style: sneak up BEHIND a guard and strike before they turn around.
/// Press Space / left mouse button / gamepad West button.
/// </summary>
public class RexAttack : MonoBehaviour
{
    public RexController rex;
    public Transform katana;
    public float attackRange = 2.4f;
    [Tooltip("Rex must be in the guard's back arc. -1 = exactly behind, 0 = anywhere behind the shoulders.")]
    public float behindDot = -0.3f;
    [Tooltip("Rex must also be facing the guard (1 = dead on).")]
    public float facingDot = 0.3f;
    public float cooldown = 0.6f;

    float cooldownTimer;
    [Tooltip("Seconds into the swing animation when the blade connects.")]
    public float impactDelay = 0.2f;
    public Animator animator;

    [Header("Sound")]
    public AudioClip sliceClip;
    public AudioClip impactClip;
    [Range(0f, 1f)] public float sliceVolume = 0.8f;
    [Range(0f, 1f)] public float impactVolume = 1f;
    AudioSource sfx;

    void Play(AudioClip clip, float volume, float pitchJitter)
    {
        if (clip == null) return;
        if (sfx == null)
        {
            sfx = gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false;
            sfx.spatialBlend = 0f;
        }
        sfx.pitch = Random.Range(1f - pitchJitter, 1f + pitchJitter);
        sfx.PlayOneShot(clip, volume);
    }

    void Awake()
    {
        if (rex == null) rex = GetComponent<RexController>();
        if (animator == null) animator = GetComponentInChildren<Animator>();
    }

    bool AttackPressed()
    {
        var kb = Keyboard.current;
        if (kb != null && kb.spaceKey.wasPressedThisFrame) return true;
        var mouse = Mouse.current;
        if (mouse != null && mouse.leftButton.wasPressedThisFrame) return true;
        var gp = Gamepad.current;
        return gp != null && gp.buttonWest.wasPressedThisFrame;
    }

    void Update()
    {
        cooldownTimer -= Time.deltaTime;
        if (rex == null || !rex.ControlEnabled) return;

        if (cooldownTimer <= 0f && AttackPressed())
        {
            cooldownTimer = cooldown;
            if (animator != null) animator.SetTrigger("Attack");
            Play(sliceClip, sliceVolume, 0.06f);
            StartCoroutine(StabAfterDelay());
        }
    }

    void TryBackstab()
    {
        foreach (var p in FindObjectsByType<Patroller>(FindObjectsSortMode.None))
        {
            if (p.IsDefeated) continue;

            Vector3 toRex = transform.position - p.transform.position;
            toRex.y = 0f;
            if (toRex.magnitude > attackRange) continue;

            Vector3 dirToRex = toRex.normalized;
            bool rexBehindGuard = Vector3.Dot(p.transform.forward, dirToRex) < behindDot;
            bool rexFacingGuard = Vector3.Dot(transform.forward, -dirToRex) > facingDot;

            if (rexBehindGuard && rexFacingGuard)
            {
                p.Defeat();
                Play(impactClip, impactVolume, 0.05f);
                if (GameManager.Instance != null) GameManager.Instance.ShowMessage("Takedown!", 1.0f);
            }
        }
    }

IEnumerator StabAfterDelay()
    {
        yield return new WaitForSeconds(impactDelay);
        TryBackstab();
    }



}
