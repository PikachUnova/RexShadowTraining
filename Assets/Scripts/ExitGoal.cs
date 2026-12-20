using UnityEngine;

/// <summary>Trigger at the castle exit. Rex touching it wins the level.</summary>
[RequireComponent(typeof(Collider))]
public class ExitGoal : MonoBehaviour
{
    void Reset()
    {
        GetComponent<Collider>().isTrigger = true;
    }

    void OnTriggerEnter(Collider other)
    {
        if (other.GetComponentInParent<RexController>() == null) return;
        if (GameManager.Instance != null) GameManager.Instance.PlayerReachedExit();
    }
}
