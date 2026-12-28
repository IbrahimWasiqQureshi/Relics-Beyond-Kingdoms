using UnityEngine;

// =====================================================================
// RLBossFightStarter  (RL fight scene only)
//
// Starts the fight with the RL copy of the Lord Commander when the player
// comes close, draws a simple health bar, and can put the player right in
// front of him when the scene starts (no need to play the whole level).
// =====================================================================

public class RLBossFightStarter : MonoBehaviour
{
    public RLLordCommanderBoss boss;
    [Tooltip("The fight starts when the player is this close to the boss (m).")]
    public float wakeDistance = 14f;
    [Tooltip("Put the player this many meters in front of the boss when the scene starts. 0 = leave him where he is.")]
    public float startPlayerInFront = 12f;
    public bool showHealthBar = true;

    private Transform player;
    private bool placed;

    private void Update()
    {
        if (boss == null) return;
        if (player == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p == null) return;
            player = p.transform;
        }

        if (!placed && startPlayerInFront > 0f && Time.timeSinceLevelLoad > 0.5f)
        {
            placed = true;
            Vector3 pos = boss.transform.position + boss.transform.forward * startPlayerInFront;
            RaycastHit hit;
            if (Physics.Raycast(pos + Vector3.up * 5f, Vector3.down, out hit, 20f, ~0, QueryTriggerInteraction.Ignore)) pos = hit.point;
            CharacterController cc = player.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            player.position = pos;
            player.rotation = Quaternion.LookRotation(-boss.transform.forward);
            if (cc != null) cc.enabled = true;
        }

        if (!boss.Engaged && !boss.IsDead)
        {
            Vector3 d = player.position - boss.transform.position;
            d.y = 0f;
            if (d.magnitude <= wakeDistance) boss.Wake();
        }
    }

    private void OnGUI()
    {
        if (!showHealthBar || boss == null || !boss.Engaged) return;
        float w = 520f, x = (Screen.width - w) * 0.5f, y = Screen.height - 70f;
        GUI.Label(new Rect(x, y - 22f, w, 22f), boss.displayName + "  (RL)   -   Phase " + boss.Phase);
        GUI.Box(new Rect(x, y, w, 16f), "");
        GUI.color = boss.Phase >= 3 ? new Color(0.85f, 0.1f, 0.1f) : boss.Phase == 2 ? new Color(0.9f, 0.45f, 0.1f) : new Color(0.75f, 0.15f, 0.15f);
        GUI.DrawTexture(new Rect(x + 2f, y + 2f, (w - 4f) * boss.Health01, 12f), Texture2D.whiteTexture);
        GUI.color = Color.white;
    }
}
