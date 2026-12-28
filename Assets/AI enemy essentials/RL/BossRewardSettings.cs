using UnityEngine;

// =====================================================================
// BossRewardSettings  =  the "score sheet" used while TRAINING the RL boss.
//
// Create one:  Project window > right-click > Create > Boss RL > Reward Settings
// Change the numbers here, never in code.
//
// BIG     win / lose
// MEDIUM  damage dealt / taken
// SMALL   habits - and the ADAPTIVE part: he is paid for pressure when the
//         player is defensive, and for spacing + evading + counter-attacks
//         when the player is aggressive. 'Lean' (-1 defensive .. +1
//         aggressive) comes from PlayerCombatAnalyzer.
// Small rewards must stay small, or he farms them instead of fighting.
// =====================================================================

[CreateAssetMenu(menuName = "Boss RL/Reward Settings", fileName = "BossRewardSettings")]
public class BossRewardSettings : ScriptableObject
{
    [Header("Episode")]
    [Tooltip("One episode = one fight. It ends when someone dies or this time runs out.")]
    public float maxEpisodeSeconds = 90f;
    [Tooltip("Boss health during training (the phases still happen at 65% / 30%).")]
    public int bossTrainingHealth = 300;

    [Header("Win / lose  (big)")]
    public float winReward = 1f;
    public float loseReward = -1f;
    [Tooltip("Nobody died in time. Small penalty so he does not stall.")]
    public float timeoutReward = -0.4f;

    [Header("Damage  (medium)")]
    [Tooltip("Hurting the player. 100% of the player's health = this number.")]
    public float damageDealt = 1f;
    [Tooltip("Getting hurt. 100% of the boss's health = this number.")]
    public float damageTaken = -1f;

    [Header("Habits  (small)")]
    [Tooltip("Cost of every attack. Stops pointless spamming.")]
    public float attackUseCost = -0.004f;
    [Tooltip("Cost of every backstep. Stops backstepping for nothing.")]
    public float backstepUseCost = -0.006f;
    [Tooltip("Per second, pushes him to finish the fight.")]
    public float timePenaltyPerSecond = -0.01f;
    [Tooltip("Per second while farther than 'tooFarDistance' (no hiding).")]
    public float tooFarPerSecond = -0.03f;
    public float tooFarDistance = 9f;

    [Header("vs a DEFENSIVE player: pressure  (small, x how defensive he is)")]
    [Tooltip("Per second inside 'pressureDistance' of the player.")]
    public float pressurePerSecond = 0.03f;
    public float pressureDistance = 3.6f;
    [Tooltip("A heavy hit landed on (or through) the player's guard.")]
    public float guardBreakBonus = 0.06f;

    [Header("vs an AGGRESSIVE player: patience  (small, x how aggressive he is)")]
    [Tooltip("Per second while keeping the player inside this ring (meters).")]
    public float spacingPerSecond = 0.03f;
    public Vector2 spacingRing = new Vector2(4f, 7.5f);
    [Tooltip("The player swung at him and missed (he backed off / backstepped).")]
    public float evadedAttack = 0.05f;
    [Tooltip("After an evade he has an opening for this many seconds...")]
    public float counterWindowSeconds = 1.5f;
    [Tooltip("...and gets this bonus when he hurts the player inside it.")]
    public float counterAttackBonus = 0.15f;
    [Tooltip("A hit landed from range (Leaping Slam / shockwave).")]
    public float rangedHitBonus = 0.05f;
}
