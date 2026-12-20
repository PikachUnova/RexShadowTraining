using UnityEngine;

/// <summary>
/// Walk through to set the respawn point. The lantern lights up once it's active.
/// </summary>
[RequireComponent(typeof(Collider))]
public class Checkpoint : MonoBehaviour
{
    public Transform spawnPoint;
    public Light lanternLight;
    public Renderer lanternRenderer;
    public Color inactiveColor = new Color(0.35f, 0.12f, 0.1f);
    public Color activeColor = new Color(1f, 0.75f, 0.25f);

    bool activated;

    void Reset()
    {
        GetComponent<Collider>().isTrigger = true;
    }

    void Start()
    {
        if (spawnPoint == null) spawnPoint = transform;
        ApplyColor(false);
    }

    void OnTriggerEnter(Collider other)
    {
        if (activated || other.GetComponentInParent<RexController>() == null) return;
        activated = true;
        ApplyColor(true);
        if (GameManager.Instance != null) GameManager.Instance.SetCheckpoint(spawnPoint);
    }

    void ApplyColor(bool on)
    {
        Color c = on ? activeColor : inactiveColor;
        if (lanternLight != null)
        {
            lanternLight.color = c;
            lanternLight.intensity = on ? 3f : 0.6f;
        }
        if (lanternRenderer != null)
        {
            lanternRenderer.material.color = c;
            if (lanternRenderer.material.HasProperty("_EmissionColor"))
            {
                lanternRenderer.material.EnableKeyword("_EMISSION");
                lanternRenderer.material.SetColor("_EmissionColor", c * (on ? 2.5f : 0.3f));
            }
        }
    }
}
