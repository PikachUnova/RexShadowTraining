using System.Collections;
using UnityEngine;
using UnityEngine.AI;

public enum PatrolMode { Stationary, Patrol }

/// <summary>
/// A castle guard. Stationary guards stand still (optionally sweeping their view left/right);
/// Patrol guards walk between waypoints on the NavMesh.
/// Both see with a cone that is blocked by walls. Rex inside the cone for a moment = spotted.
/// </summary>
public class Patroller : MonoBehaviour
{
    public PatrolMode mode = PatrolMode.Patrol;

    [Header("Patrol")]
    public Transform[] waypoints;
    public float moveSpeed = 2.2f;
    public float waitAtWaypoint = 1.2f;

    [Header("Stationary scan (0 = stare straight ahead)")]
    public float scanAngle = 0f;
    public float scanSpeed = 0.6f;

    [Header("Vision")]
    public float viewDistance = 7f;
    [Range(10f, 170f)] public float viewAngle = 70f;
    public float eyeHeight = 1.6f;
    [Tooltip("Guards see this much less far when Rex sneaks.")]
    public float sneakRangeMultiplier = 0.55f;
    public float spotDelay = 0.2f;
    public LayerMask obstructionMask;

    [Header("Visuals")]
    public Animator animator;
    public Transform visualRoot;
    public MeshFilter coneFilter;
    public MeshRenderer coneRenderer;
    public Color calmColor = new Color(1f, 0.8f, 0.2f, 0.28f);
    public Color alertColor = new Color(1f, 0.15f, 0.1f, 0.5f);

    public bool IsDefeated { get; private set; }
    public bool Frozen { get; set; }

    const int ConeRays = 24;
    const float ConeY = 0.06f;

    NavMeshAgent agent;
    Mesh coneMesh;
    Vector3[] coneVerts;
    int[] coneTris;
    Material coneMaterial;

    int waypointIndex;
    float waitTimer;
    float baseYaw;
    float scanPhase;
    float seeTimer;
    float shownRange;

    void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
        baseYaw = transform.eulerAngles.y;
        if (animator == null && visualRoot != null) animator = visualRoot.GetComponent<Animator>();
        scanPhase = Random.value * Mathf.PI * 2f;
        shownRange = viewDistance;

        if (coneFilter != null)
        {
            coneMesh = new Mesh { name = "VisionCone" };
            coneMesh.MarkDynamic();
            coneVerts = new Vector3[ConeRays + 2];
            coneTris = new int[ConeRays * 3];
            for (int i = 0; i < ConeRays; i++)
            {
                coneTris[i * 3] = 0;
                coneTris[i * 3 + 1] = i + 1;
                coneTris[i * 3 + 2] = i + 2;
            }
            coneFilter.sharedMesh = coneMesh;
            if (coneRenderer != null) coneMaterial = coneRenderer.material;
        }
    }

    void Start()
    {
        if (mode == PatrolMode.Patrol && agent != null && agent.enabled)
        {
            agent.speed = moveSpeed;
            if (waypoints != null && waypoints.Length > 1 && agent.isOnNavMesh)
            {
                waypointIndex = 0;
                agent.SetDestination(waypoints[waypointIndex].position);
            }
        }
        else if (agent != null)
        {
            agent.enabled = false;
        }
    }

    void Update()
    {
        if (IsDefeated) return;

        if (!Frozen)
        {
            if (mode == PatrolMode.Patrol) UpdatePatrol();
            else UpdateScan();
        }
        else if (agent != null && agent.enabled && agent.isOnNavMesh)
        {
            agent.isStopped = true;
        }

        UpdateSight();
        UpdateCone();
    }

    void UpdatePatrol()
    {
        if (agent == null || !agent.enabled || !agent.isOnNavMesh) return;
        if (waypoints == null || waypoints.Length < 2) return;

        agent.isStopped = false;
        if (!agent.pathPending && agent.remainingDistance <= agent.stoppingDistance + 0.15f)
        {
            waitTimer += Time.deltaTime;
            if (waitTimer >= waitAtWaypoint)
            {
                waitTimer = 0f;
                waypointIndex = (waypointIndex + 1) % waypoints.Length;
                agent.SetDestination(waypoints[waypointIndex].position);
            }
        }
    }

    void UpdateScan()
    {
        if (scanAngle <= 0.01f) return;
        float yaw = baseYaw + Mathf.Sin(Time.time * scanSpeed + scanPhase) * scanAngle;
        transform.rotation = Quaternion.Euler(0f, yaw, 0f);
    }

    void UpdateAnimation()
    {
        if (animator == null) return;
        float speed = 0f;
        if (!Frozen && agent != null && agent.enabled && agent.isOnNavMesh) speed = agent.velocity.magnitude;
        animator.SetFloat("Speed", speed, 0.1f, Time.deltaTime);
    }

    float TargetRange(RexController rex)
    {
        return viewDistance * (rex != null && rex.IsSneaking ? sneakRangeMultiplier : 1f);
    }

    void UpdateSight()
    {
        UpdateAnimation();
        var gm = GameManager.Instance;
        RexController rex = gm != null ? gm.rex : null;
        shownRange = Mathf.MoveTowards(shownRange, TargetRange(rex), 14f * Time.deltaTime);

        if (rex == null || !rex.ControlEnabled || Frozen)
        {
            seeTimer = 0f;
            return;
        }

        bool seen = CanSee(rex.transform);
        seeTimer = seen ? seeTimer + Time.deltaTime : Mathf.Max(0f, seeTimer - Time.deltaTime * 2f);

        if (seeTimer >= spotDelay) gm.PlayerSpotted(this);
    }

    bool CanSee(Transform target)
    {
        Vector3 eye = transform.position + Vector3.up * eyeHeight;
        Vector3 chest = target.position + Vector3.up * 1.0f;
        Vector3 flat = chest - eye;
        flat.y = 0f;

        if (flat.magnitude > shownRange) return false;
        if (Vector3.Angle(transform.forward, flat) > viewAngle * 0.5f) return false;
        return !Physics.Linecast(eye, chest, obstructionMask, QueryTriggerInteraction.Ignore);
    }

    void UpdateCone()
    {
        if (coneMesh == null) return;

        Vector3 originWorld = transform.position + Vector3.up * 0.5f;
        float half = viewAngle * 0.5f;

        coneVerts[0] = new Vector3(0f, ConeY, 0f);
        for (int i = 0; i <= ConeRays; i++)
        {
            float a = -half + viewAngle * i / ConeRays;
            Vector3 dirLocal = Quaternion.Euler(0f, a, 0f) * Vector3.forward;
            Vector3 dirWorld = transform.TransformDirection(dirLocal);
            float d = shownRange;
            if (Physics.Raycast(originWorld, dirWorld, out RaycastHit hit, shownRange, obstructionMask, QueryTriggerInteraction.Ignore))
                d = hit.distance;
            coneVerts[i + 1] = dirLocal * d + Vector3.up * ConeY;
        }

        coneMesh.vertices = coneVerts;
        coneMesh.triangles = coneTris;
        coneMesh.RecalculateBounds();

        if (coneMaterial != null)
            coneMaterial.color = Color.Lerp(calmColor, alertColor, Mathf.Clamp01(seeTimer / Mathf.Max(0.01f, spotDelay)));
    }

    /// <summary>Called when Rex strikes this guard from behind.</summary>
    public void Defeat()
    {
        if (IsDefeated) return;
        IsDefeated = true;
        if (animator != null) animator.enabled = false;
        if (agent != null && agent.enabled) agent.enabled = false;
        if (coneRenderer != null) coneRenderer.enabled = false;
        foreach (var c in GetComponents<Collider>()) c.enabled = false;
        StartCoroutine(DefeatRoutine());
    }

    IEnumerator DefeatRoutine()
    {
        Transform v = visualRoot != null ? visualRoot : transform;
        Quaternion from = v.localRotation;
        Quaternion to = from * Quaternion.Euler(0f, 0f, 90f);
        float t = 0f;
        while (t < 1f)
        {
            t += Time.deltaTime / 0.35f;
            v.localRotation = Quaternion.Slerp(from, to, Mathf.Clamp01(t));
            yield return null;
        }
        yield return new WaitForSeconds(0.6f);
        if (GameManager.Instance != null) GameManager.Instance.SpawnPoof(transform.position);
        gameObject.SetActive(false);
    }
}
