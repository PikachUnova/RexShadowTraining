using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Game flow: spotted -> Rex turns into a log (ninjutsu) -> respawn at the last checkpoint
/// (or the start). Reaching the exit wins.
/// </summary>
public class GameManager : MonoBehaviour
{
    public static GameManager Instance { get; private set; }

    [Header("Scene refs")]
    public RexController rex;
    public CameraFollow cameraFollow;
    public Transform startPoint;

    [Header("UI")]
    public Text messageText;

    [Header("Ninjutsu log")]
    public Material logMaterial;
    public Material poofMaterial;
    public float logDuration = 1.6f;

    Transform respawnPoint;
    bool busy;
    bool won;
    float messageTimer;

    void Awake()
    {
        Instance = this;
        respawnPoint = startPoint;
    }

    void Start()
    {
        if (rex != null && startPoint != null)
        {
            rex.Warp(startPoint.position, startPoint.rotation);
            if (cameraFollow != null) cameraFollow.Snap();
        }
        ShowMessage("Reach the exit without being spotted!", 3.5f);
    }

    void Update()
    {
        if (messageText != null && messageTimer > 0f)
        {
            messageTimer -= Time.deltaTime;
            if (messageTimer <= 0f) messageText.text = "";
        }

        if (won)
        {
            var kb = Keyboard.current;
            var gp = Gamepad.current;
            if ((kb != null && kb.rKey.wasPressedThisFrame) || (gp != null && gp.startButton.wasPressedThisFrame))
                SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }
    }

    public void ShowMessage(string text, float seconds)
    {
        if (messageText == null) return;
        messageText.text = text;
        messageTimer = seconds;
    }

    public void SetCheckpoint(Transform point)
    {
        if (point == null || respawnPoint == point) return;
        respawnPoint = point;
        ShowMessage("Checkpoint!", 1.8f);
    }

    public void PlayerSpotted(Patroller who)
    {
        if (busy || won) return;
        StartCoroutine(SpottedRoutine());
    }

    IEnumerator SpottedRoutine()
    {
        busy = true;
        rex.ControlEnabled = false;
        SetPatrollersFrozen(true);
        ShowMessage("Spotted!", logDuration + 0.4f);

        // Ninjutsu: Rex vanishes and a log is left behind.
        Vector3 here = rex.transform.position;
        rex.SetVisible(false);
        SpawnPoof(here);
        GameObject log = CreateLog(here);

        yield return new WaitForSeconds(logDuration);

        Destroy(log);
        rex.Warp(respawnPoint.position, respawnPoint.rotation);
        if (cameraFollow != null) cameraFollow.Snap();
        SpawnPoof(respawnPoint.position);
        rex.SetVisible(true);
        SetPatrollersFrozen(false);
        rex.ControlEnabled = true;
        busy = false;
    }

    public void PlayerReachedExit()
    {
        if (won || busy) return;
        won = true;
        rex.ControlEnabled = false;
        SetPatrollersFrozen(true);
        ShowMessage("You escaped Zen Castle!\nPress R to play again", 9999f);
    }

    void SetPatrollersFrozen(bool frozen)
    {
        foreach (var p in FindObjectsByType<Patroller>(FindObjectsSortMode.None))
            p.Frozen = frozen;
    }

    GameObject CreateLog(Vector3 position)
    {
        GameObject log = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        log.name = "NinjutsuLog";
        Destroy(log.GetComponent<Collider>());
        log.transform.position = position + Vector3.up * 0.45f;
        log.transform.rotation = Quaternion.Euler(0f, rex.transform.eulerAngles.y + 90f, 90f);
        log.transform.localScale = new Vector3(0.9f, 0.8f, 0.9f);
        if (logMaterial != null) log.GetComponent<Renderer>().sharedMaterial = logMaterial;
        return log;
    }

    public void SpawnPoof(Vector3 position)
    {
        var go = new GameObject("Poof");
        go.transform.position = position + Vector3.up * 0.8f;

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 0.5f;
        main.loop = false;
        main.startLifetime = 0.8f;
        main.startSpeed = 2.5f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.6f, 1.3f);
        main.startColor = new Color(0.92f, 0.92f, 0.96f, 0.85f);
        main.gravityModifier = -0.05f;
        main.stopAction = ParticleSystemStopAction.Destroy;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 28) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.45f;

        var col = ps.colorOverLifetime;
        col.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) });
        col.color = grad;

        var rend = go.GetComponent<ParticleSystemRenderer>();
        if (poofMaterial != null) rend.sharedMaterial = poofMaterial;

        ps.Play();
    }
}
