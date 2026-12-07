using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Tests the collider pairs configured by the existing SelfCollisionVisualizer
/// objects. Their distances, thresholds, visibility and Update order are NOT
/// used. This is a discrete overlap check of those pairs, not a full robot
/// safety certificate or a continuous swept-path check.
/// </summary>
[DisallowMultipleComponent]
public class FrankaSelfCollisionChecker : MonoBehaviour
{
    [Header("References")]
    [Tooltip("The fr3_link0 used by this DLS solver; never the FR3 Animation copy.")]
    [SerializeField] private Transform robotBase;
    [Tooltip("The existing SelfCollisionVisualizer object beside fr3_link0.")]
    [SerializeField] private Transform pairConfigurationRoot;

    [Header("Validation")]
    [Tooltip("This scene has 14 unique configured pairs. A missing pair blocks the check.")]
    [Min(1)] [SerializeField] private int expectedPairCount = 14;
    [Tooltip("Overlap depth above this value is considered collision. 0 detects any positive overlap.")]
    [Min(0f)] [SerializeField] private float penetrationToleranceM = 0f;

    [Header("Last Checked Pose - read only")]
    [SerializeField] private bool checkAvailable;
    [SerializeField] private bool collisionDetected;
    [SerializeField] private int checkedPairCount;
    [SerializeField] private string collisionPair = "";
    [SerializeField] private float maximumPenetrationM;
    [SerializeField] private string checkMessage = "Not checked";

    public bool CheckAvailable => checkAvailable;
    public bool CollisionDetected => collisionDetected;
    public int CheckedPairCount => checkedPairCount;
    public string CollisionPair => collisionPair;
    public float MaximumPenetrationM => maximumPenetrationM;
    public string CheckMessage => checkMessage;

    private sealed class Pair
    {
        public Collider a, b;
        public string label;
    }

    private readonly List<Pair> pairs = new List<Pair>();
    private bool configurationBuilt;
    private string configurationIssue = "";

    private void OnEnable() { configurationBuilt = false; }
    private void OnValidate() { configurationBuilt = false; }

    [ContextMenu("Self Collision - Rebuild Pair Configuration")]
    public void RebuildPairConfiguration()
    {
        pairs.Clear();
        configurationBuilt = true;
        configurationIssue = "";

        FrankaDLSController solver = GetComponent<FrankaDLSController>();
        if (robotBase == null && solver != null)
            robotBase = solver.KinematicBase;
        if (robotBase == null)
        { configurationIssue = "Robot Base is not assigned"; return; }
        if (solver != null && solver.KinematicBase != robotBase)
        { configurationIssue = "Checker Robot Base differs from DLS Robot Base"; return; }
        if (pairConfigurationRoot == null && robotBase.parent != null)
            pairConfigurationRoot = robotBase.parent.Find("SelfCollisionVisualizer");
        if (pairConfigurationRoot == null)
        { configurationIssue = "Pair Configuration Root is not assigned"; return; }

        // Read even disabled visualizer components: these are pair definitions,
        // not the collision detector. Display settings cannot disable a check.
        SelfCollisionVisualizer[] definitions =
            pairConfigurationRoot.GetComponentsInChildren<SelfCollisionVisualizer>(true);
        var seen = new HashSet<string>();
        foreach (SelfCollisionVisualizer definition in definitions)
        {
            Transform a = definition.objectA;
            Transform b = definition.objectB;
            if (a == null || b == null || a == b)
            { configurationIssue = "Invalid endpoints in " + definition.name; return; }
            if (!BelongsToRobot(a) || !BelongsToRobot(b))
            { configurationIssue = "Pair references a different robot: " + definition.name; return; }

            // Exact link components only. Searching descendants could silently
            // select a downstream link or a diagnostic marker instead.
            Collider[] ca = a.GetComponents<Collider>();
            Collider[] cb = b.GetComponents<Collider>();
            if (ca.Length != 1 || cb.Length != 1)
            { configurationIssue = "Expected one link collider on " + a.name + " and " + b.name; return; }
            int ia = ca[0].GetInstanceID(), ib = cb[0].GetInstanceID();
            string key = Math.Min(ia, ib) + ":" + Math.Max(ia, ib);
            if (!seen.Add(key)) continue;
            pairs.Add(new Pair { a = ca[0], b = cb[0], label = a.name + " <-> " + b.name });
        }
        if (expectedPairCount < 1 || pairs.Count != expectedPairCount)
            configurationIssue = "Expected " + expectedPairCount + " unique pairs; found " + pairs.Count;
    }

    private bool BelongsToRobot(Transform target)
    {
        return target == robotBase || target.IsChildOf(robotBase);
    }

    /// <summary>
    /// Called synchronously by FinishSolve, while the attempted joint pose is
    /// still applied and before any rollback. No Transform writes or forces.
    /// False means unavailable, never 'no collision'.
    /// </summary>
    public bool TryCheckCurrentPose(out bool colliding, out string pair,
        out float penetrationM, out string issue)
    {
        colliding = false;
        pair = "";
        penetrationM = 0f;
        issue = "";
        checkAvailable = false;
        collisionDetected = false;
        collisionPair = "";
        maximumPenetrationM = 0f;
        checkedPairCount = 0;
        if (!isActiveAndEnabled)
        { issue = checkMessage = "Self-collision checker is disabled"; return false; }
        if (!configurationBuilt) RebuildPairConfiguration();
        if (!string.IsNullOrEmpty(configurationIssue))
        { issue = checkMessage = configurationIssue; return false; }
        if (!Finite(penetrationToleranceM) || penetrationToleranceM < 0f)
        { issue = checkMessage = "Invalid penetration tolerance"; return false; }
        FrankaDLSController solver = GetComponent<FrankaDLSController>();
        if (solver != null && solver.KinematicBase != robotBase)
        { issue = checkMessage = "Checker Robot Base no longer matches DLS"; return false; }

        try
        {
            // Explicit world poses are used directly. No overlap queries or
            // cached Collider.bounds are used, so no physics broadphase sync
            // is needed after numerical IK has moved the joint Transforms.
            foreach (Pair candidate in pairs)
            {
                if (!Usable(candidate.a) || !Usable(candidate.b))
                {
                    issue = checkMessage = "Missing, inactive, non-convex or invalid collider: " + candidate.label;
                    return false;
                }
                Vector3 direction;
                float depth;
                bool overlap = Physics.ComputePenetration(
                    candidate.a, candidate.a.transform.position, candidate.a.transform.rotation,
                    candidate.b, candidate.b.transform.position, candidate.b.transform.rotation,
                    out direction, out depth);
                checkedPairCount++;
                if (overlap && (!Finite(depth) || depth < 0f))
                { issue = checkMessage = "Invalid penetration result: " + candidate.label; return false; }
                if (overlap && depth > penetrationToleranceM && depth > penetrationM)
                {
                    colliding = true;
                    pair = candidate.label;
                    penetrationM = depth;
                }
            }
        }
        catch (Exception exception)
        { issue = checkMessage = "Collision check failed: " + exception.Message; return false; }

        checkAvailable = true;
        collisionDetected = colliding;
        collisionPair = pair;
        maximumPenetrationM = penetrationM;
        checkMessage = colliding
            ? "SELF COLLISION: " + pair + " | overlap=" + penetrationM.ToString("F6", System.Globalization.CultureInfo.InvariantCulture) + " m"
            : "No overlap in " + checkedPairCount + " configured pairs";
        return true;
    }

    private static bool Usable(Collider collider)
    {
        if (collider == null || !collider.enabled || !collider.gameObject.activeInHierarchy) return false;
        MeshCollider mesh = collider as MeshCollider;
        if (mesh != null && (!mesh.convex || mesh.sharedMesh == null)) return false;
        if (!(collider is BoxCollider) && !(collider is SphereCollider) &&
            !(collider is CapsuleCollider) && mesh == null) return false;
        Transform t = collider.transform;
        Vector3 p = t.position, s = t.lossyScale;
        Quaternion r = t.rotation;
        return Finite(p.x) && Finite(p.y) && Finite(p.z) &&
            Finite(r.x) && Finite(r.y) && Finite(r.z) && Finite(r.w) &&
            Quaternion.Dot(r, r) > 1e-12f &&
            Finite(s.x) && Finite(s.y) && Finite(s.z) && s.x > 0f && s.y > 0f && s.z > 0f;
    }

    private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }

    [ContextMenu("Self Collision - Check Current Pose")]
    private void CheckCurrentPoseForDiagnostics()
    {
        bool collision;
        string pair, issue;
        float depth;
        if (!TryCheckCurrentPose(out collision, out pair, out depth, out issue))
            Debug.LogWarning("SELF COLLISION CHECK UNAVAILABLE | " + issue, this);
        else if (collision)
            Debug.LogWarning(checkMessage, this);
        else
            Debug.Log(checkMessage, this);
    }
}
