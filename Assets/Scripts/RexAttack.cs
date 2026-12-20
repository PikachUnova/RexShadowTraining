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
    bool swinging;
    Quaternion katanaRestRot;

    void Awake()
    {
        if (rex == null) rex = GetComponent<RexController>();
        if (katana != null) katanaRestRot = katana.localRotation;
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
            StartCoroutine(Swing());
            TryBackstab();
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
                if (GameManager.Instance != null) GameManager.Instance.ShowMessage("Takedown!", 1.0f);
            }
        }
    }

    IEnumerator Swing()
    {
        if (katana == null || swinging) yield break;
        swinging = true;

        Quaternion windUp = katanaRestRot * Quaternion.Euler(0f, -70f, 0f);
        Quaternion slash = katanaRestRot * Quaternion.Euler(0f, 70f, 0f);

        float t = 0f;
        while (t < 1f)
        {
            t += Time.deltaTime / 0.08f;
            katana.localRotation = Quaternion.Slerp(katanaRestRot, windUp, Mathf.Clamp01(t));
            yield return null;
        }
        t = 0f;
        while (t < 1f)
        {
            t += Time.deltaTime / 0.12f;
            katana.localRotation = Quaternion.Slerp(windUp, slash, Mathf.Clamp01(t));
            yield return null;
        }
        t = 0f;
        while (t < 1f)
        {
            t += Time.deltaTime / 0.2f;
            katana.localRotation = Quaternion.Slerp(slash, katanaRestRot, Mathf.Clamp01(t));
            yield return null;
        }
        katana.localRotation = katanaRestRot;
        swinging = false;
    }
}
