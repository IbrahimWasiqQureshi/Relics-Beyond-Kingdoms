using UnityEngine;

// =====================================================================
// ParticleTrailSmoother  =  keeps the ORIGINAL sword trail, only smoother
//
// The sword trail is a particle system whose trails add one point per
// frame. In a heavy level (fewer frames) a fast swing jumps far between
// frames, so the arc turns into straight, spiky pieces.
// This runs the same particle system in small steps instead: between the
// last frame and this one it moves the trail through the in-between sword
// positions (a few degrees apart) and lets the particles update at each,
// so their trails get the missing points and stay a round arc.
// Nothing about the effect itself changes (same particles, colors, material).
// Put it on the "sword trail" object.
// =====================================================================

[DisallowMultipleComponent]
public class ParticleTrailSmoother : MonoBehaviour
{
    [Tooltip("Largest swing (degrees) allowed between two trail points.")]
    [Range(1f, 20f)] public float maxDegreesPerStep = 4f;
    [Range(1, 24)] public int maxSteps = 12;

    private ParticleSystem[] systems;
    private Vector3 prevPos;
    private Quaternion prevRot;
    private bool hasPrev;

    private void Awake()
    {
        systems = GetComponentsInChildren<ParticleSystem>(true);
    }

    private void OnEnable()
    {
        hasPrev = false;
        // we update the particles ourselves (in steps) instead of Unity doing it once per frame
        foreach (ParticleSystem ps in systems)
        {
            ps.Clear(true);
            ps.Simulate(0f, true, true, false);
            ps.Pause(true);
        }
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f || systems == null || systems.Length == 0) return;

        Vector3 curPos = transform.position;
        Quaternion curRot = transform.rotation;
        if (!hasPrev) { prevPos = curPos; prevRot = curRot; hasPrev = true; }

        float angle = Quaternion.Angle(prevRot, curRot);
        int steps = Mathf.Clamp(Mathf.CeilToInt(angle / maxDegreesPerStep), 1, maxSteps);

        Vector3 localPos = transform.localPosition;
        Quaternion localRot = transform.localRotation;

        for (int i = 1; i <= steps; i++)
        {
            float t = (float)i / steps;
            if (i < steps) transform.SetPositionAndRotation(Vector3.Lerp(prevPos, curPos, t), Quaternion.Slerp(prevRot, curRot, t));
            else { transform.localPosition = localPos; transform.localRotation = localRot; }
            foreach (ParticleSystem ps in systems) ps.Simulate(dt / steps, false, false, false);
        }

        prevPos = curPos;
        prevRot = curRot;
    }
}
