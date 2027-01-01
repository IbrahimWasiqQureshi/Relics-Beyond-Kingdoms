using UnityEngine;

// =====================================================================
// Checkpoint  =  walk through it to set your respawn point + auto-save
//
// Put on any object with a collider (e.g. a cube). The collider becomes
// a trigger and the cube is invisible while playing (still visible in
// the editor so you can place it).
//   - reaching it: "CHECKPOINT REACHED / Game auto-saved"
//   - refills your healing flasks the FIRST time you reach it (once per checkpoint,
//     so walking back and forth through it is not a free refill)
//   - you respawn here when you die
// =====================================================================

[RequireComponent(typeof(Collider))]
public class Checkpoint : MonoBehaviour
{
    [Header("Checkpoint")]
    [Tooltip("Where you respawn. Empty = this object's position.")]
    [SerializeField] private Transform respawnPoint;
    [Tooltip("Hide the cube while playing.")]
    [SerializeField] private bool hideWhilePlaying = true;
    [SerializeField] private bool refillFlasks = true;

    [Header("Message")]
    [SerializeField] private string title = "CHECKPOINT REACHED";
    [SerializeField] private string subtitle = "Game auto-saved";

    private string id;

    // checkpoints that already gave their refill (cleared when a level loads)
    private static readonly System.Collections.Generic.HashSet<string> refilled = new System.Collections.Generic.HashSet<string>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetRefills()
    {
        refilled.Clear();
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnLevelLoaded;
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnLevelLoaded;
    }

    private static void OnLevelLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        if (mode == UnityEngine.SceneManagement.LoadSceneMode.Single)
            refilled.Clear();
    }

    private void Awake()
    {
        Vector3 p = transform.position;
        id = gameObject.scene.name + "/" + name + "@" + Mathf.RoundToInt(p.x) + "," + Mathf.RoundToInt(p.y) + "," + Mathf.RoundToInt(p.z);

        foreach (Collider c in GetComponents<Collider>()) c.isTrigger = true;

        if (hideWhilePlaying)
            foreach (Renderer r in GetComponentsInChildren<Renderer>()) r.enabled = false;
    }

    private void OnTriggerEnter(Collider other)
    {
        Transform root = other.attachedRigidbody != null ? other.attachedRigidbody.transform : other.transform.root;
        if (!root.CompareTag("Player") && !other.CompareTag("Player"))
            return;

        GameObject player = root.CompareTag("Player") ? root.gameObject : other.gameObject;
        Activate(player);
    }

    private void Activate(GameObject player)
    {
        // each checkpoint refills once per level load (see OnLevelLoaded)

        bool didRefill = false;
        if (refillFlasks && !refilled.Contains(id))
        {
            HealingFlaskSystem flask = player.GetComponentInParent<HealingFlaskSystem>();
            if (flask != null && flask.HasFlask())
            {
                refilled.Add(id);
                didRefill = flask.GetCurrentFlasks() < flask.GetMaxFlasks();
                flask.RefillFlask();
            }
        }

        if (CheckpointManager.Instance == null)
            return;

        Transform at = respawnPoint != null ? respawnPoint : transform;
        Quaternion facing = respawnPoint != null ? respawnPoint.rotation : player.transform.rotation;
        bool isNew = CheckpointManager.Instance.ReachCheckpoint(id, at.position, facing);
        if (isNew) GameAudio.Play("checkpoint", at.position + Vector3.up);

        if (isNew)
            ChronisHUD.Flash(title, didRefill ? subtitle + "  -  Flasks refilled" : subtitle);
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = new Color(0.95f, 0.78f, 0.3f, 0.6f);
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.DrawWireCube(Vector3.zero, Vector3.one);
    }
}