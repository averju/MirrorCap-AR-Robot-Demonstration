using System;
using UnityEngine;

/// <summary>
/// Classifies completed IK snapshots; never moves the robot or changes IK.
/// SAFE means pose IK converged within joint POSITION limits and outside the
/// near-limit band. When enabled, the solver additionally rejects overlaps in
/// the configured self-collision pairs. This is not full collision/dynamic safety.
/// INFEASIBLE is operational: no valid solution found within this solve budget,
/// not a mathematical proof that no solution exists.
/// </summary>
[DefaultExecutionOrder(200)]
public class FrankaFeasibilityEvaluator : MonoBehaviour
{
    public enum FeasibilityState { Unknown, Safe, NearLimit, Infeasible }

    [Header("References")]
    [SerializeField] private FrankaDLSController solver;
    [SerializeField] private UMITargetFollower follower;

    [Header("Classification")]
    [Tooltip("Fraction of the FULL joint range at EACH end. 0.05 means 5%.")]
    [Range(0f, 0.5f)]
    [SerializeField] private float nearLimitFraction = 0.05f;

    [Tooltip("Maximum age of a displayed IK result in seconds. 1 s supports the existing 3 Hz solver.")]
    [Min(0.05f)]
    [SerializeField] private float maxResultAgeSeconds = 1f;

    [Header("Logging")]
    [SerializeField] private bool logStateChanges = true;
    [Min(0.1f)]
    [SerializeField] private float logIntervalSeconds = 1f;

    [Header("Runtime Status — inspect, do not edit")]
    [SerializeField] private FeasibilityState currentState = FeasibilityState.Unknown;
    [SerializeField] private string reason = "Waiting for IK";
    [SerializeField] private int closestJointNumber;
    [SerializeField] private float closestLimitPercent = float.NaN;
    [SerializeField] private float resultAgeSeconds = float.PositiveInfinity;
    [SerializeField] private bool matchesCurrentTarget;

    private ulong invalidatedSequence;
    private bool waitForNewSolve = true;
    private bool hasSnapshot;
    private ulong snapshotSequence;
    private ulong snapshotReferenceVersion;
    private ulong snapshotUmiSampleSequence;
    private float snapshotTime;
    private double positionError = double.NaN;
    private double rotationErrorDeg = double.NaN;
    private Vector3 snapshotTargetPosition;
    private Quaternion snapshotTargetRotation = Quaternion.identity;
    private FrankaDLSController.IKSolveStatus snapshotSolveStatus;
    private bool snapshotSelfCollisionDetected;
    private FeasibilityState snapshotState = FeasibilityState.Unknown;
    private string snapshotReason = "Waiting for IK";
    private double[] snapshotQ = new double[0];
    private bool[] snapshotNearLimitJoints = new bool[7];
    private double snapshotMinimumMargin = double.NaN;
    private int snapshotClosestJoint;
    private float classifiedFraction = float.NaN;
    private FeasibilityState loggedState = FeasibilityState.Unknown;
    private string loggedReason = "";
    private float nextLogTime;

    public FeasibilityState CurrentState => currentState;
    public string Reason => reason;
    public bool HasEvaluatedSnapshot => hasSnapshot;
    public FeasibilityState LastSnapshotState => snapshotState;
    public ulong EvaluatedSolveSequence => snapshotSequence;
    public ulong EvaluatedReferenceVersion => snapshotReferenceVersion;
    public ulong EvaluatedUmiSampleSequence => snapshotUmiSampleSequence;
    public float EvaluatedSolveTime => hasSnapshot ? snapshotTime : float.NegativeInfinity;
    public FrankaDLSController.IKSolveStatus EvaluatedSolveStatus => snapshotSolveStatus;
    public bool EvaluatedSelfCollisionDetected => snapshotSelfCollisionDetected;
    // Keep the recording classification (Infeasible for collision) separate
    // from the independent on-screen kinematic and collision warnings.
    public bool HasCurrentSelfCollision => isActiveAndEnabled && hasSnapshot &&
        currentState != FeasibilityState.Unknown && snapshotSelfCollisionDetected;
    public FeasibilityState CurrentKinematicState => GetKinematicWarningState(
        currentState, snapshotSolveStatus,
        Array.IndexOf(snapshotNearLimitJoints, true) >= 0);

    public static FeasibilityState GetKinematicWarningState(
        FeasibilityState evaluatedState, FrankaDLSController.IKSolveStatus status,
        bool hasNearLimitJoint)
    {
        if (evaluatedState == FeasibilityState.Unknown)
            return FeasibilityState.Unknown;
        // SelfCollision is assigned only after pose IK has converged.
        if (status == FrankaDLSController.IKSolveStatus.SelfCollision)
            return hasNearLimitJoint ? FeasibilityState.NearLimit : FeasibilityState.Safe;
        return evaluatedState;
    }

    public double PositionError => positionError;
    public double RotationErrorDeg => rotationErrorDeg;
    public int ClosestJointNumber => closestJointNumber; // 1..7, or 0 if unavailable
    public double MinimumNormalizedMargin => snapshotMinimumMargin;
    public float ResultAgeSeconds => resultAgeSeconds;
    public bool MatchesCurrentTarget => matchesCurrentTarget;
    public Vector3 EvaluatedTargetPosition => snapshotTargetPosition;
    public Quaternion EvaluatedTargetRotation => snapshotTargetRotation;
    public double[] GetEvaluatedJointAnglesRad() => (double[])snapshotQ.Clone();
    public bool[] GetEvaluatedNearLimitFlags() => (bool[])snapshotNearLimitJoints.Clone();

    // One notification per evaluated solve, not once per rendered frame.
    // Logging should use the solve timestamp/sequence and snapshot pose.
    public event Action<FrankaFeasibilityEvaluator> SnapshotEvaluated;

    private void Awake()
    {
        if (solver == null) solver = GetComponent<FrankaDLSController>();
        if (follower == null && solver != null) follower = solver.GetComponent<UMITargetFollower>();
        if (follower == null) follower = GetComponent<UMITargetFollower>();
    }

    private void OnEnable()
    {
        waitForNewSolve = true;
        invalidatedSequence = solver != null ? solver.SolveSequence : 0;
        SetUnknown("Waiting for a new IK solve");
    }

    private void OnDisable()
    {
        waitForNewSolve = true;
        invalidatedSequence = solver != null ? solver.SolveSequence : 0;
        SetUnknown("Evaluator disabled");
    }

    // Runs after the controller's default-order LateUpdate. Explicit project
    // execution-order overrides should preserve follower -> solver -> evaluator.
    private void LateUpdate()
    {
        EvaluateLatestResult();
        if (logStateChanges && (loggedState != currentState || loggedReason != reason) &&
            Time.unscaledTime >= nextLogTime)
        {
            Debug.Log($"FRANKA FEASIBILITY | {currentState} | {reason} | " +
                $"Solve={snapshotSequence} | Age={resultAgeSeconds:F2}s | " +
                $"Closest Joint={closestJointNumber} | Limit Margin={closestLimitPercent:F2}%");
            loggedState = currentState;
            loggedReason = reason;
            nextLogTime = Time.unscaledTime + (Finite(logIntervalSeconds) ? Mathf.Max(0.1f, logIntervalSeconds) : 1f);
        }
    }

    private void EvaluateLatestResult()
    {
        if (solver == null) { Block("Solver not assigned"); return; }
        if (follower == null) { Block("UMI follower not assigned"); return; }
        if (!Finite(nearLimitFraction) || nearLimitFraction < 0f || nearLimitFraction > 0.5f ||
            !Finite(maxResultAgeSeconds) || maxResultAgeSeconds <= 0f)
        { Block("Invalid evaluator settings"); return; }
        if (!solver.isActiveAndEnabled || !follower.isActiveAndEnabled)
        { Block("Solver or follower disabled"); return; }
        if (!follower.ReferenceCaptured)
        { Block("Capture UMI-Franka reference first"); return; }
        if (!follower.HasFreshAcceptedSample)
        { Block("UMI sample unavailable or rejected: " + follower.SampleStatus); return; }

        FrankaDLSController.RealtimeReadiness readiness = solver.CurrentRealtimeReadiness;
        if (readiness != FrankaDLSController.RealtimeReadiness.Ready)
        { Block("Realtime IK: " + readiness); return; }
        if (waitForNewSolve && solver.SolveSequence == invalidatedSequence)
        { SetUnknown("Waiting for a new IK solve"); return; }
        if (!solver.LastSolveWasRealtime || !solver.HasSolveTarget ||
            solver.LastSolveStatus == FrankaDLSController.IKSolveStatus.NotSolved)
        { Block("No completed realtime IK result"); return; }
        if (solver.LastReferenceVersion != follower.ReferenceVersion)
        { Block("Reference changed; waiting for new IK"); return; }
        float age = Time.unscaledTime - solver.LastSolveTime;
        if (!Finite(age) || age < 0f || age > maxResultAgeSeconds)
        { Block("IK result is stale"); return; }
        if (!solver.JointLimitsValid)
        { Block("Joint state invalid: " + solver.JointStateMessage); return; }

        waitForNewSolve = false;
        bool newSnapshot = !hasSnapshot || snapshotSequence != solver.SolveSequence;
        bool recompute = newSnapshot || classifiedFraction != nearLimitFraction;
        if (recompute)
        {
            CaptureAndClassifySnapshot();
        }
        resultAgeSeconds = age;
        matchesCurrentTarget = solver.HasCurrentRealtimeResult;
        currentState = snapshotState;
        reason = snapshotReason;
        closestJointNumber = snapshotClosestJoint;
        closestLimitPercent = (float)(100.0 * snapshotMinimumMargin);
        // Color is intentionally sample-and-hold at the solver's update rate.
        // It refers to this snapshot, not a newly solved target each render frame.
        if (newSnapshot) SnapshotEvaluated?.Invoke(this);
    }

    private void CaptureAndClassifySnapshot()
    {
        snapshotSequence = solver.SolveSequence;
        snapshotReferenceVersion = solver.LastReferenceVersion;
        snapshotUmiSampleSequence = solver.LastUmiSampleSequence;
        snapshotTime = solver.LastSolveTime;
        snapshotSolveStatus = solver.LastSolveStatus;
        snapshotSelfCollisionDetected = solver.LastSelfCollisionDetected;
        snapshotTargetPosition = solver.LastTargetPosition;
        snapshotTargetRotation = solver.LastTargetRotation;
        positionError = solver.LastPositionError;
        rotationErrorDeg = solver.LastRotationErrorDeg;
        snapshotQ = solver.GetLastSolvedJointAnglesRad();
        classifiedFraction = nearLimitFraction;
        hasSnapshot = true;
        snapshotState = ClassifySnapshot(snapshotSolveStatus, snapshotQ,
            solver.GetJointLowerLimitsRad(), solver.GetJointUpperLimitsRad(),
            positionError, rotationErrorDeg, nearLimitFraction,
            out snapshotMinimumMargin, out snapshotClosestJoint,
            out snapshotNearLimitJoints, out snapshotReason);
        if (snapshotSolveStatus == FrankaDLSController.IKSolveStatus.SelfCollision ||
            snapshotSolveStatus == FrankaDLSController.IKSolveStatus.CollisionCheckUnavailable ||
            solver.LastSelfCollisionDetected)
            snapshotReason = solver.LastSolveMessage;
    }

    /// <summary>
    /// Pure classification; contains no Transform writes or solver changes.
    /// nearFraction is applied to each end of the full per-joint range.
    /// Caller must separately validate tracking, result age and reference.
    /// </summary>
    public static FeasibilityState ClassifySnapshot(
        FrankaDLSController.IKSolveStatus status,
        double[] q, double[] lower, double[] upper,
        double positionError, double rotationErrorDeg, double nearFraction,
        out double minimumMargin, out int closestJoint,
        out bool[] nearJoints, out string explanation)
    {
        minimumMargin = double.NaN;
        closestJoint = 0;
        nearJoints = new bool[7];
        explanation = "No valid IK evaluation";
        if (!Finite(nearFraction) || nearFraction < 0.0 || nearFraction > 0.5 ||
            q == null || lower == null || upper == null ||
            q.Length != 7 || lower.Length != 7 || upper.Length != 7)
        { explanation = "Invalid classification inputs"; return FeasibilityState.Unknown; }

        // Validate ALL joints before publishing any partial margin/flags.
        for (int i = 0; i < 7; i++)
        {
            double range = upper[i] - lower[i];
            if (!Finite(q[i]) || !Finite(lower[i]) || !Finite(upper[i]) ||
                !Finite(range) || range <= 0.0 || q[i] < lower[i] || q[i] > upper[i])
            { explanation = $"Invalid or out-of-range joint state: J{i + 1}"; return FeasibilityState.Unknown; }
        }
        if (!Finite(positionError) || !Finite(rotationErrorDeg) || positionError < 0.0 || rotationErrorDeg < 0.0)
        { explanation = "Invalid pose error"; return FeasibilityState.Unknown; }
        if (status != FrankaDLSController.IKSolveStatus.Converged &&
            status != FrankaDLSController.IKSolveStatus.MaxIterations &&
            status != FrankaDLSController.IKSolveStatus.SelfCollision)
        { explanation = "IK not evaluable: " + status; return FeasibilityState.Unknown; }

        minimumMargin = double.PositiveInfinity;
        bool near = false;
        for (int i = 0; i < 7; i++)
        {
            double margin = Math.Min(q[i] - lower[i], upper[i] - q[i]) / (upper[i] - lower[i]);
            nearJoints[i] = margin <= nearFraction;
            near |= nearJoints[i];
            if (margin < minimumMargin) { minimumMargin = margin; closestJoint = i + 1; }
        }
        if (status == FrankaDLSController.IKSolveStatus.SelfCollision)
        {
            explanation = "IK reached the target but the candidate has a self collision";
            return FeasibilityState.Infeasible;
        }
        if (status == FrankaDLSController.IKSolveStatus.MaxIterations)
        {
            explanation = "No valid IK solution found within the iteration budget";
            return FeasibilityState.Infeasible;
        }
        if (near)
        {
            explanation = "IK converged; at least one joint is near a position limit";
            return FeasibilityState.NearLimit;
        }
        explanation = "IK converged; all joints outside the near-limit band";
        return FeasibilityState.Safe;
    }

    private void Block(string message)
    {
        waitForNewSolve = true;
        invalidatedSequence = solver != null ? solver.SolveSequence : 0;
        SetUnknown(message);
    }

    private void SetUnknown(string message)
    {
        currentState = FeasibilityState.Unknown;
        reason = message;
        matchesCurrentTarget = false;
        closestJointNumber = 0;
        closestLimitPercent = float.NaN;
        resultAgeSeconds = hasSnapshot ? Time.unscaledTime - snapshotTime : float.PositiveInfinity;
        // Historical snapshot data remains available for diagnostics. It MUST
        // NOT be treated as current while CurrentState is Unknown.
    }

    private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}
