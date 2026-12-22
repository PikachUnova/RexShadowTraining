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
    [SerializeField] private GameObject logPrefab;
    public float logDuration = 1.6f;
    [Tooltip("Rex shivers and looks around before the hand seal (matches the Rex_Scared clip).")]
    public float scaredTime = 0.9f;
    [Tooltip("How long the ninjutsu hand seal is held before the poof.")]
    [SerializeField] private GameObject poofPrefab;

    [Header("Sound")]
    public AudioClip poofClip;
    [Range(0f, 1f)] public float poofVolume = 0.8f;
    AudioSource sfx;

    public float sealTime = 0.7f;

    Transform respawnPoint;
    bool busy;
    bool won;
    float messageTimer;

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
        ShowMessage("Spotted!", scaredTime + sealTime + logDuration + 0.4f);

        // 1) Rex gets scared and looks side to side, 2) strikes the ninjutsu hand seal
        var attack = rex.GetComponent<RexAttack>();
        GameObject katana = (attack != null && attack.katana != null) ? attack.katana.gameObject : null;
        if (rex.animator != null) rex.animator.SetTrigger("Caught");
        yield return new WaitForSeconds(scaredTime);
        if (katana != null) katana.SetActive(false);   // katana put away for the seal
        yield return new WaitForSeconds(sealTime);
        if (rex.animator != null) rex.animator.ResetTrigger("Caught");

        // 3) Poof: Rex vanishes and a log is left behind.
        Vector3 here = rex.transform.position;
        rex.SetVisible(false);
        SpawnPoof(here);
        GameObject log = CreateLog(here);

        yield return new WaitForSeconds(logDuration);

        Destroy(log);
        rex.Warp(respawnPoint.position, respawnPoint.rotation);
        if (cameraFollow != null) cameraFollow.Snap();
        SpawnPoof(respawnPoint.position);
        rex.SetVisible(true);          // re-enabling the model restarts the animator in Idle
        if (katana != null) katana.SetActive(true);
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
        GameObject spawnedLog = Instantiate(logPrefab, position, Quaternion.identity);
        return spawnedLog; 
    }

    public void SpawnPoof(Vector3 position)
    {
        Play(poofClip, poofVolume, 0.06f);
        if (poofPrefab != null)
            Instantiate(poofPrefab, position, startPoint.transform.rotation);
    }
}
