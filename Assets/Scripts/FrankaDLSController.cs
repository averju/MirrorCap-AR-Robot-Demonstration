using UnityEngine;

/// <summary>
/// Controls the virtual Franka FR3 using a numerical 6-DoF
/// Damped Least Squares (DLS) inverse kinematics solver.
///
/// Main pipeline:
///
/// IKTarget
///     -> 6D pose error
///     -> Numerical 6x7 Jacobian
///     -> DLS IK
///     -> Joint increments dq
///     -> Franka joints
///     -> FrankaTCP approaches IKTarget
///
/// Realtime behaviour:
///
/// The IK solver runs at a configurable update rate.
/// At each IK update, the current robot joint state is used
/// as the warm start and multiple DLS iterations are executed
/// until the target is reached or maxIterations is exceeded.
/// A solve is transactional: only a converged result is committed.
/// Failed or exhausted solves restore the joint state that existed
/// at the beginning of that solve, while retaining diagnostics for
/// the failed candidate.
/// </summary>
public class FrankaDLSController : MonoBehaviour
{
    // ============================================================
    // 1. SCENE REFERENCES
    // ============================================================

    [Header("IK References")]

    [Tooltip("Desired end-effector pose generated from the UMI motion.")]
    [SerializeField] private Transform ikTarget;

    [Tooltip("Current Tool Center Point of the virtual Franka.")]
    [SerializeField] private Transform frankaTCP;

    [Tooltip("Fixed base coordinate frame of the Franka robot.")]
    [SerializeField] private Transform robotBase;

    [Header("Self Collision")]
    [Tooltip("Reject completed IK candidates that overlap in the configured collider pairs.")]
    [SerializeField] private bool checkSelfCollision = true;
    [SerializeField] private FrankaSelfCollisionChecker selfCollisionChecker;


    [Header("Franka Joints")]

    [SerializeField] private Transform joint1;
    [SerializeField] private Transform joint2;
    [SerializeField] private Transform joint3;
    [SerializeField] private Transform joint4;
    [SerializeField] private Transform joint5;
    [SerializeField] private Transform joint6;
    [SerializeField] private Transform joint7;

    [Header("UMI Motion State")]

    [SerializeField]
    private UMITargetFollower umiTargetFollower;

    // ============================================================
    // 2. IK / DLS PARAMETERS
    // ============================================================

    [Header("Numerical Jacobian")]

    [Tooltip(
        "Small joint perturbation used to numerically estimate " +
        "the Jacobian."
    )]
    [SerializeField] private float jacobianTestStepDeg = 0.1f;


    [Header("6DoF DLS Settings")]

    [Tooltip(
        "DLS damping factor. Higher values improve stability " +
        "near singularities but reduce responsiveness."
    )]
    [SerializeField] private float damping = 0.05f;

    [Tooltip(
        "Maximum joint change allowed during one DLS iteration."
    )]
    [SerializeField] private float maxJointStepDeg = 3f;

    [Header("Null-Space Posture Control")]

    [Tooltip(
    "Keep joints 1-6 close to their captured initial pose " +
    "while allowing joint 7 to absorb more tool-axis rotation."
)]
    [SerializeField] private bool enablePostureControl = true;

    [Tooltip(
        "Strength of the null-space posture correction. " +
        "Start with 0.10."
    )]
    [Range(0f, 0.5f)]
    [SerializeField] private float postureGain = 0.10f;


    [Header("IK Convergence")]

    [Tooltip(
        "Position error below this value is considered converged."
    )]
    [SerializeField] private float positionTolerance = 0.001f;

    [Tooltip(
        "Orientation error below this value is considered converged."
    )]
    [SerializeField] private float rotationToleranceDeg = 1f;

    [Tooltip(
        "Maximum DLS iterations used during each IK solve."
    )]
    [SerializeField] private int maxIterations = 20;


    // ============================================================
    // 3. REALTIME IK SETTINGS
    // ============================================================

    [Header("Realtime IK")]

    [Tooltip("Enable realtime IK solving.")]
    [SerializeField] private bool enableRealtimeIK = false;

    [Tooltip(
        "Requested number of complete realtime IK solves per second."
    )]
    [Min(1f)]
    [SerializeField] private float ikUpdateRateHz = 30f;

    [Header("External Target Replay (simulation only)")]

    [Tooltip(
        "Allows a validated external replay component to drive IKTarget " +
        "without requiring live UMI samples. Never use for physical-robot control."
    )]
    [SerializeField] private bool externalTargetReplayMode = false;


    private float ikUpdateTimer = 0f;

    [Header("Debug Logging")]
    [SerializeField] private float debugLogInterval = 1.0f;

    private float nextRealtimeIKLogTime = 0f;

    // Joint-position feasibility only. Independent validation against real FR3
    // zero frames is still required before using these values in a user study.
    // Source: https://frankarobotics.github.io/docs/robot_specifications.html
    // FR3 joint-space q_min/q_max, not Panda or rectangular velocity bounds.
    private static readonly double[] LowerRad =
        { -2.9007, -1.8361, -2.9007, -3.0770, -2.8763, 0.4398, -3.0508 };
    private static readonly double[] UpperRad =
        { 2.9007, 1.8361, 2.9007, -0.1169, 2.8763, 4.6216, 3.0508 };
    private static readonly Vector3[] JointAxes =
        { Vector3.up, Vector3.right, Vector3.right, Vector3.right,
          Vector3.right, Vector3.right, Vector3.right };
    private static readonly float[] JointSigns = { -1f, 1f, -1f, -1f, 1f, -1f, -1f };
    private static readonly Quaternion[] ZeroRotations =
    {
        Quaternion.identity, Quaternion.Euler(0f, 0f, 90f),
        Quaternion.Euler(0f, 0f, -90f), Quaternion.Euler(0f, 0f, -90f),
        Quaternion.Euler(0f, 0f, 90f), Quaternion.Euler(0f, 0f, -90f),
        Quaternion.Euler(0f, 0f, -90f)
    };
    private const double RadToDeg = 180.0 / System.Math.PI;
    private const double DegToRad = System.Math.PI / 180.0;
    // Comparison tolerance for float Unity quaternions, NOT an IK tolerance.
    private const double RotationStateToleranceDeg = 0.1;

    public enum IKSolveStatus
    {
        NotSolved, Converged, MaxIterations, StepCompleted,
        NumericalFailure, InvalidJointState, MissingReferences, InvalidConfiguration,
        SelfCollision, CollisionCheckUnavailable
    }
    public enum RealtimeReadiness
    {
        Disabled, MissingReferences, MissingFollower, FollowerDisabled,
        ReferenceMissing, WaitingForMotion, SampleUnavailable, SampleRejected,
        InvalidJointState, InvalidConfiguration, Ready
    }

    [Header("Runtime Diagnostics (read only through public API)")]
    [SerializeField] private IKSolveStatus lastSolveStatus = IKSolveStatus.NotSolved;
    [SerializeField] private RealtimeReadiness realtimeReadiness = RealtimeReadiness.Disabled;
    [SerializeField] private string jointStateMessage = "Not initialized";
    [SerializeField] private string lastSolveMessage = "Not solved";

    private Transform[] joints;
    private double[] qRad;
    private Quaternion[] expectedJointRotations;
    private Quaternion[] initialJointRotations;
    private double[] initialQRad;
    private bool initialPoseCaptured;
    private bool jointStateInitialized;
    private bool jointStateValid;
    private readonly bool[] stepLimited = new bool[7];
    private readonly bool[] positionLimited = new bool[7];
    private readonly bool[] perturbationBlocked = new bool[7];
    private double[] lastSolvedQRad = CreateUnknownAngles();

    // Each complete IK solve is treated as a transaction. RunDlsIteration
    // temporarily moves the live Unity joint hierarchy because numerical FK
    // and Jacobian evaluation depend on those Transforms. These arrays retain
    // the solve-start state so a non-converged candidate cannot leak into the
    // rendered Franka or become the next realtime warm start.
    private double[] solveStartQRad;
    private Quaternion[] solveStartJointRotations;
    private Quaternion[] solveStartExpectedJointRotations;
    private bool hasSolveStartState;

    private double lastPositionError = double.NaN;
    private double lastRotationErrorDeg = double.NaN;
    private int lastIterations;
    private ulong solveSequence;
    private float lastSolveTime = float.NegativeInfinity;
    private Vector3 solveTargetPosition;
    private Quaternion solveTargetRotation = Quaternion.identity;
    private bool hasSolveTarget;
    private bool lastSolveWasRealtime;
    private ulong lastReferenceVersion;
    private ulong lastUmiSampleSequence;
    private IKSolveStatus stepFailureStatus;
    private string stepFailureMessage;
    private float nextGateWarningTime;
    private bool lastSelfCollisionChecked;
    private bool lastSelfCollisionDetected;
    private string lastSelfCollisionPair = "";
    private float lastSelfCollisionPenetrationM;

    public IKSolveStatus LastSolveStatus => lastSolveStatus;
    public string LastSolveMessage => lastSolveMessage;
    public string JointStateMessage => jointStateMessage;
    public double LastPositionError => lastPositionError;
    public double LastRotationErrorDeg => lastRotationErrorDeg;
    public int LastIterations => lastIterations;
    public ulong SolveSequence => solveSequence;
    public float LastSolveTime => lastSolveTime;

    public float RequestedIkUpdateRateHz => ikUpdateRateHz;
    public Transform IkTarget => ikTarget;
    public bool ExternalTargetReplayMode => externalTargetReplayMode;
    public bool LastSolveWasRealtime => lastSolveWasRealtime;
    public bool SelfCollisionCheckEnabled => checkSelfCollision;
    public bool LastSelfCollisionChecked => lastSelfCollisionChecked;
    public bool LastSelfCollisionDetected => lastSelfCollisionDetected;
    public string LastSelfCollisionPair => lastSelfCollisionPair;
    public float LastSelfCollisionPenetrationM => lastSelfCollisionPenetrationM;
    public ulong LastUmiSampleSequence => lastUmiSampleSequence;
    public ulong LastReferenceVersion => lastReferenceVersion;
    public bool HasSolveTarget => hasSolveTarget;
    public Vector3 LastTargetPosition => solveTargetPosition;
    public Quaternion LastTargetRotation => solveTargetRotation;
    public RealtimeReadiness CurrentRealtimeReadiness => EvaluateReadiness();
    public bool JointLimitsValid => ValidateJointState();
    public bool[] GetLastStepLimitedFlags() => (bool[])stepLimited.Clone();
    public bool[] GetLastPositionLimitedFlags() => (bool[])positionLimited.Clone();
    public bool[] GetLastPerturbationBlockedFlags() => (bool[])perturbationBlocked.Clone();
    public double[] GetLastSolvedJointAnglesRad() => (double[])lastSolvedQRad.Clone();
    public double[] GetJointLowerLimitsRad() => (double[])LowerRad.Clone();
    public double[] GetJointUpperLimitsRad() => (double[])UpperRad.Clone();

    // LastSolveStatus describes a historical solve snapshot. Use this property
    // before treating that result as applicable to the CURRENT realtime target.
    // Accepted samples are only this follower's checks, not SDK tracking proof.
    public bool HasCurrentRealtimeResult
    {
        get
        {
            bool sourceStillCurrent = externalTargetReplayMode ||
                (umiTargetFollower != null &&
                 umiTargetFollower.ReferenceVersion == lastReferenceVersion);
            return lastSolveWasRealtime && hasSolveTarget &&
                lastSolveStatus != IKSolveStatus.NotSolved &&
                EvaluateReadiness() == RealtimeReadiness.Ready &&
                sourceStillCurrent &&
                (ikTarget.position - solveTargetPosition).sqrMagnitude <= 1e-12f &&
                QuaternionDistanceDeg(ikTarget.rotation, solveTargetRotation) <= 0.001;
        }
    }

    /// <summary>
    /// Enables simulation-only replay and aligns IKTarget to the current TCP
    /// before the replay component captures its start-relative origin.
    /// </summary>
    // Deterministic, simulation-only evaluation. One call = one IK solve.
    // Realtime LateUpdate is disabled so display speed cannot add extra solves.
    public Transform KinematicBase => robotBase;
    public Transform KinematicTCP => frankaTCP;
    public string KinematicConfigurationSignature => string.Join("|", new string[] {
        jacobianTestStepDeg.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        damping.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        maxJointStepDeg.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        enablePostureControl.ToString(),
        postureGain.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        positionTolerance.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        rotationToleranceDeg.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        maxIterations.ToString(System.Globalization.CultureInfo.InvariantCulture),
        checkSelfCollision.ToString() });

    public bool SolveKinematicEvaluationTarget(Vector3 position, Quaternion rotation)
    {
        if (!isActiveAndEnabled || !HasRequiredReferences())
            throw new System.InvalidOperationException("Solver disabled or missing IK references");
        externalTargetReplayMode = true;
        enableRealtimeIK = false;
        ikUpdateTimer = 0f;
        ikTarget.SetPositionAndRotation(position, rotation);
        return SolveTarget(false, maxIterations, false, false);
    }

    public bool BeginExternalTargetReplay()
    {
        if (!isActiveAndEnabled || !HasRequiredReferences() ||
            !ValidateJointState() || !ValidSolverConfiguration())
        {
            Debug.LogError(
                "POLICY REPLAY IK BLOCKED | DLS references, joint state, or " +
                "configuration are invalid.",
                this);
            return false;
        }

        ikTarget.SetPositionAndRotation(frankaTCP.position, frankaTCP.rotation);
        externalTargetReplayMode = true;
        enableRealtimeIK = true;
        ikUpdateTimer = 0f;
        realtimeReadiness = RealtimeReadiness.Ready;
        ClearSolveResult();
        Debug.Log(
            "POLICY REPLAY IK ENABLED | IKTarget aligned to FrankaTCP; " +
            "live UMI gates bypassed for virtual replay only.",
            this);
        return true;
    }

    public void EndExternalTargetReplay()
    {
        externalTargetReplayMode = false;
        enableRealtimeIK = false;
        ikUpdateTimer = 0f;
        realtimeReadiness = RealtimeReadiness.Disabled;
        Debug.Log("POLICY REPLAY IK DISABLED.", this);
    }

    private void Awake()
    {
        joints = new[] { joint1, joint2, joint3, joint4, joint5, joint6, joint7 };
        if (umiTargetFollower == null)
            umiTargetFollower = GetComponent<UMITargetFollower>();
        if (selfCollisionChecker == null)
            selfCollisionChecker = GetComponent<FrankaSelfCollisionChecker>();
        CaptureInitialFrankaPose();
    }

    private void CaptureInitialFrankaPose()
    {
        if (!HasJointReferences())
        {
            InvalidateJointState("Missing joint references");
            Debug.LogError("Cannot capture initial Franka pose: joint references are missing.");
            return;
        }
        initialJointRotations = new Quaternion[7];
        expectedJointRotations = new Quaternion[7];
        for (int i = 0; i < 7; i++)
        {
            initialJointRotations[i] = joints[i].localRotation;
            expectedJointRotations[i] = joints[i].localRotation;
        }
        initialPoseCaptured = true;
        qRad = CreateUnknownAngles();
        double[] candidate = new double[7];
        for (int i = 0; i < 7; i++)
        {
            string reason;
            if (!TryReadInitialJointAngle(i, initialJointRotations[i], out candidate[i], out reason))
            {
                InvalidateJointState($"J{i + 1}: {reason}");
                Debug.LogError("Franka initial joint state invalid: " + jointStateMessage);
                return;
            }
        }
        qRad = candidate;
        initialQRad = (double[])candidate.Clone();
        jointStateInitialized = true;
        jointStateValid = true;
        jointStateMessage = "Scene pose synchronized; physical FR3 zero frames not independently verified";
        ClearSolveResult();
        Debug.Log("Initial Franka pose and continuous joint angles captured. FR3 position limits active.");
    }

    private bool TryReadInitialJointAngle(int i, Quaternion rotation, out double q, out string reason)
    {
        q = double.NaN;
        reason = "";
        if (!IsUsable(rotation)) { reason = "Invalid quaternion"; return false; }
        Quaternion relative = rotation * Quaternion.Inverse(ZeroRotations[i]);
        double projected = relative.x * JointAxes[i].x +
            relative.y * JointAxes[i].y + relative.z * JointAxes[i].z;
        if (projected * projected + (double)relative.w * relative.w < 1e-12)
        { reason = "Cannot extract a single-axis angle"; return false; }
        double raw = 2.0 * System.Math.Atan2(projected, relative.w) / JointSigns[i];
        // Each FR3 joint range is narrower than 2*pi: at most one legal branch.
        // Do not use the uninitialized q array as a nearest-angle reference.
        int matches = 0;
        for (int k = -2; k <= 2; k++)
        {
            double equivalent = raw + k * 2.0 * System.Math.PI;
            // Float quaternion roundoff at an exact limit is not a different
            // physical startup pose. Only snap this tiny numerical tolerance;
            // genuinely out-of-range initial poses are rejected, never moved.
            if (equivalent >= LowerRad[i] - 1e-7 && equivalent <= UpperRad[i] + 1e-7)
            { q = Clamp(equivalent, LowerRad[i], UpperRad[i]); matches++; }
        }
        if (matches != 1)
        { reason = "InitialPoseOutsideLimits or ambiguous angle branch"; return false; }
        Quaternion rebuilt = Quaternion.AngleAxis((float)(JointSigns[i] * q * RadToDeg), JointAxes[i]) * ZeroRotations[i];
        if (QuaternionDistanceDeg(rotation, rebuilt) > RotationStateToleranceDeg)
        { reason = "Scene rotation does not match the configured single-axis zero convention"; return false; }
        return true;
    }

    // Run after UMITargetFollower.Update so a rejected sample in this frame
    // cannot be mistaken for the previous frame's accepted sample.
    private void LateUpdate()
    {
        realtimeReadiness = EvaluateReadiness();
        if (realtimeReadiness != RealtimeReadiness.Ready)
        {
            ikUpdateTimer = 0f;
            if (enableRealtimeIK && Time.unscaledTime >= nextGateWarningTime &&
                (realtimeReadiness == RealtimeReadiness.MissingFollower ||
                 realtimeReadiness == RealtimeReadiness.MissingReferences ||
                 realtimeReadiness == RealtimeReadiness.InvalidJointState ||
                 realtimeReadiness == RealtimeReadiness.InvalidConfiguration))
            {
                Debug.LogWarning($"REALTIME IK BLOCKED | {realtimeReadiness} | {jointStateMessage}");
                nextGateWarningTime = Time.unscaledTime + LogInterval;
            }
            return;
        }
        float updateInterval = 1f / ikUpdateRateHz;

        ikUpdateTimer += Time.unscaledDeltaTime;

        if (ikUpdateTimer < updateInterval)
            return;

        // Preserve accumulated timing remainder instead of resetting to zero.
        // This reduces systematic frequency loss at non-divisible frame rates.
        ikUpdateTimer -= updateInterval;

        // Do not execute multiple expensive IK solves in one Unity frame.
        // If the application stalls, retain at most one interval of backlog.
        if (ikUpdateTimer > updateInterval)
            ikUpdateTimer = updateInterval;

        SolveTarget(false, maxIterations, true, false);
        if (Time.unscaledTime >= nextRealtimeIKLogTime)
        {
            Debug.Log($"REALTIME IK STATUS | {lastSolveStatus} | " +
                $"Position Error={lastPositionError:F4} m | Rotation Error={lastRotationErrorDeg:F2} deg | " +
                $"Joint Limits Valid={jointStateValid}");
            nextRealtimeIKLogTime = Time.unscaledTime + LogInterval;
        }
    }

    private float LogInterval => IsFinite(debugLogInterval) ? Mathf.Max(0.1f, debugLogInterval) : 1f;

    private RealtimeReadiness EvaluateReadiness()
    {
        if (!enableRealtimeIK || !isActiveAndEnabled) return RealtimeReadiness.Disabled;
        if (!HasRequiredReferences()) return RealtimeReadiness.MissingReferences;
        if (externalTargetReplayMode)
        {
            if (!ValidateJointState()) return RealtimeReadiness.InvalidJointState;
            if (!ValidSolverConfiguration() || !IsFinite(ikUpdateRateHz) || ikUpdateRateHz <= 0f)
                return RealtimeReadiness.InvalidConfiguration;
            return RealtimeReadiness.Ready;
        }
        if (umiTargetFollower == null) return RealtimeReadiness.MissingFollower;
        if (!umiTargetFollower.isActiveAndEnabled) return RealtimeReadiness.FollowerDisabled;
        if (!umiTargetFollower.ReferenceCaptured) return RealtimeReadiness.ReferenceMissing;
        if (umiTargetFollower.SampleStatus == UMITargetFollower.UmiSampleStatus.RejectedJump ||
            umiTargetFollower.SampleStatus == UMITargetFollower.UmiSampleStatus.InvalidPose)
            return RealtimeReadiness.SampleRejected;
        if (!umiTargetFollower.HasFreshAcceptedSample) return RealtimeReadiness.SampleUnavailable;
        if (!umiTargetFollower.MotionStarted) return RealtimeReadiness.WaitingForMotion;
        if (!ValidateJointState()) return RealtimeReadiness.InvalidJointState;
        if (!ValidSolverConfiguration() || !IsFinite(ikUpdateRateHz) || ikUpdateRateHz <= 0f)
            return RealtimeReadiness.InvalidConfiguration;
        return RealtimeReadiness.Ready;
    }

    private bool SolveCurrentTarget(bool logResult)
    {
        return SolveTarget(logResult, maxIterations, false, false);
    }

    private void SolveSingleDebugStep()
    {
        RunOne6DoFDLSStep(true);
    }

    // Preserve the old private diagnostic entry point for reflection-based
    // Editor panels; production solves use RunDlsIteration internally.
    private bool RunOne6DoFDLSStep(bool logStep)
    {
        SolveTarget(logStep, 1, false, true);
        return lastSolveStatus == IKSolveStatus.Converged || lastSolveStatus == IKSolveStatus.StepCompleted;
    }

    private bool SolveTarget(bool logResult, int budget, bool realtime, bool singleStep)
    {
        ClearSolveResult();
        solveSequence++;
        lastSolveTime = Time.unscaledTime;
        lastSolveWasRealtime = realtime;
        lastReferenceVersion = !externalTargetReplayMode && umiTargetFollower != null
            ? umiTargetFollower.ReferenceVersion : 0;
        lastUmiSampleSequence = !externalTargetReplayMode && umiTargetFollower != null
            ? umiTargetFollower.SampleSequence : 0;
        if (!HasRequiredReferences())
            return FinishSolve(IKSolveStatus.MissingReferences, "Missing IK references", logResult);
        if (!ValidSolverConfiguration() || budget < 1)
            return FinishSolve(IKSolveStatus.InvalidConfiguration, "Invalid solver parameter", logResult);
        if (!ValidateJointState())
            return FinishSolve(IKSolveStatus.InvalidJointState, jointStateMessage, logResult);
        solveTargetPosition = ikTarget.position;
        solveTargetRotation = ikTarget.rotation;
        hasSolveTarget = IsFinite(solveTargetPosition) && IsUsable(solveTargetRotation);
        if (!hasSolveTarget)
            return FinishSolve(IKSolveStatus.NumericalFailure, "Invalid target pose", logResult);

        if (!CaptureSolveStartState())
            return FinishSolve(IKSolveStatus.InvalidJointState,
                "Could not capture the solve-start joint state", logResult);

        try
        {
            for (int i = 0; i < budget; i++)
            {
                double[] error = GetPoseErrorForTarget(solveTargetPosition, solveTargetRotation);
                if (!RecordErrors(error))
                    return FinishSolve(IKSolveStatus.NumericalFailure, "Non-finite pose error", logResult);
                if (WithinTolerance())
                    return FinishSolve(IKSolveStatus.Converged, "Pose tolerances reached", logResult);
                if (!RunDlsIteration(error))
                    return FinishSolve(stepFailureStatus, stepFailureMessage, logResult);
                lastIterations++;
            }
            // Recheck AFTER the final update, including the last allowed step.
            if (!RecordErrors(GetPoseErrorForTarget(solveTargetPosition, solveTargetRotation)))
                return FinishSolve(IKSolveStatus.NumericalFailure, "Non-finite final error", logResult);
            if (WithinTolerance())
                return FinishSolve(IKSolveStatus.Converged, "Pose tolerances reached on final update", logResult);
            return FinishSolve(singleStep ? IKSolveStatus.StepCompleted : IKSolveStatus.MaxIterations,
                singleStep ? "One diagnostic step completed" : "Iteration budget exhausted; not proof of unreachability", logResult);
        }
        catch (System.Exception ex)
        {
            return FinishSolve(IKSolveStatus.NumericalFailure, ex.Message, logResult);
        }
    }

    private bool FinishSolve(IKSolveStatus status, string message, bool log)
    {
        lastSolveStatus = status;
        lastSolveMessage = message;
        if (hasSolveTarget && HasRequiredReferences())
            RecordErrors(GetPoseErrorForTarget(solveTargetPosition, solveTargetRotation));
        bool valid = ValidateJointState();
        if (status == IKSolveStatus.Converged && (!valid || !WithinTolerance()))
        {
            lastSolveStatus = valid ? IKSolveStatus.NumericalFailure : IKSolveStatus.InvalidJointState;
            lastSolveMessage = "Final result failed state/error validation";
        }

        // Check the attempted candidate BEFORE saving its diagnostics and
        // BEFORE rollback. The rendered robot may already be restored by the
        // time the evaluator runs; it must use this solve's captured status.
        if (checkSelfCollision && valid && hasSolveTarget &&
            (lastSolveStatus == IKSolveStatus.Converged ||
             lastSolveStatus == IKSolveStatus.MaxIterations))
        {
            if (selfCollisionChecker == null)
                selfCollisionChecker = GetComponent<FrankaSelfCollisionChecker>();
            bool colliding = false;
            string pair = "", issue = "FrankaSelfCollisionChecker is missing or disabled";
            float depth = 0f;
            bool available = selfCollisionChecker != null &&
                selfCollisionChecker.isActiveAndEnabled &&
                selfCollisionChecker.TryCheckCurrentPose(out colliding, out pair, out depth, out issue);
            lastSelfCollisionChecked = available;
            if (!available)
            {
                lastSolveStatus = IKSolveStatus.CollisionCheckUnavailable;
                lastSolveMessage = "Self-collision check unavailable: " + issue;
            }
            else
            {
                lastSelfCollisionDetected = colliding;
                lastSelfCollisionPair = pair;
                lastSelfCollisionPenetrationM = depth;
                if (colliding)
                {
                    // Keep MaxIterations as the primary IK failure; collision
                    // information is still retained in its message/reason.
                    if (lastSolveStatus == IKSolveStatus.Converged)
                        lastSolveStatus = IKSolveStatus.SelfCollision;
                    lastSolveMessage += " | SELF COLLISION: " + pair +
                        " | overlap=" + depth.ToString("F6", System.Globalization.CultureInfo.InvariantCulture) + " m";
                }
            }
        }

        // Preserve the attempted candidate for evaluators and recorders before
        // restoring the live robot. A MaxIterations sample can therefore still
        // report its candidate q and final errors, but that candidate never
        // becomes the displayed Franka state or the next solve's warm start.
        lastSolvedQRad = valid ? (double[])qRad.Clone() : CreateUnknownAngles();

        // StepCompleted is an explicit one-step Editor diagnostic and keeps its
        // historical behaviour. Every production failure is rolled back.
        bool shouldRollback =
            lastSolveStatus != IKSolveStatus.Converged &&
            lastSolveStatus != IKSolveStatus.StepCompleted &&
            hasSolveStartState;

        if (shouldRollback)
        {
            if (RestoreSolveStartState())
            {
                lastSolveMessage += " Live Franka restored to the solve-start state.";
            }
            else
            {
                lastSolveStatus = IKSolveStatus.InvalidJointState;
                lastSolveMessage = "IK failed and the solve-start joint state could not be restored";
            }
        }

        DiscardSolveStartState();

        if (log)
            Debug.Log($"6DoF IK | {lastSolveStatus} | Iterations={lastIterations} | " +
                $"Position Error={lastPositionError:F6} m | Rotation Error={lastRotationErrorDeg:F3} deg | {lastSolveMessage}");
        return lastSolveStatus == IKSolveStatus.Converged;
    }

    private bool CaptureSolveStartState()
    {
        DiscardSolveStartState();

        if (!ValidateJointState() || qRad == null || qRad.Length != 7 ||
            expectedJointRotations == null || expectedJointRotations.Length != 7)
            return false;

        solveStartQRad = (double[])qRad.Clone();
        solveStartJointRotations = new Quaternion[7];
        solveStartExpectedJointRotations = new Quaternion[7];

        for (int i = 0; i < 7; i++)
        {
            if (joints[i] == null || !IsUsable(joints[i].localRotation) ||
                !IsUsable(expectedJointRotations[i]))
            {
                DiscardSolveStartState();
                return false;
            }

            solveStartJointRotations[i] = joints[i].localRotation;
            solveStartExpectedJointRotations[i] = expectedJointRotations[i];
        }

        hasSolveStartState = true;
        return true;
    }

    private bool RestoreSolveStartState()
    {
        if (!hasSolveStartState || !HasJointReferences() ||
            solveStartQRad == null || solveStartQRad.Length != 7 ||
            solveStartJointRotations == null || solveStartJointRotations.Length != 7 ||
            solveStartExpectedJointRotations == null || solveStartExpectedJointRotations.Length != 7 ||
            !AllFinite(solveStartQRad))
            return false;

        for (int i = 0; i < 7; i++)
        {
            if (!IsUsable(solveStartJointRotations[i]) ||
                !IsUsable(solveStartExpectedJointRotations[i]))
                return false;
        }

        for (int i = 0; i < 7; i++)
        {
            joints[i].localRotation = solveStartJointRotations[i];
            expectedJointRotations[i] = solveStartExpectedJointRotations[i];
        }

        qRad = (double[])solveStartQRad.Clone();
        jointStateInitialized = true;
        jointStateValid = true;
        jointStateMessage = "Last converged joint state restored after unsuccessful IK solve";

        return ValidateJointState();
    }

    private void DiscardSolveStartState()
    {
        solveStartQRad = null;
        solveStartJointRotations = null;
        solveStartExpectedJointRotations = null;
        hasSolveStartState = false;
    }

    private void ClearSolveResult()
    {
        lastSolveStatus = IKSolveStatus.NotSolved;
        lastSolveMessage = "Not solved";
        lastPositionError = double.NaN;
        lastRotationErrorDeg = double.NaN;
        lastIterations = 0;
        lastSolveTime = float.NegativeInfinity;
        lastSolveWasRealtime = false;
        lastReferenceVersion = 0;
        lastUmiSampleSequence = 0;
        hasSolveTarget = false;
        solveTargetPosition = Vector3.zero;
        solveTargetRotation = Quaternion.identity;
        lastSolvedQRad = CreateUnknownAngles();
        lastSelfCollisionChecked = false;
        lastSelfCollisionDetected = false;
        lastSelfCollisionPair = "";
        lastSelfCollisionPenetrationM = 0f;
        DiscardSolveStartState();
        System.Array.Clear(stepLimited, 0, 7);
        System.Array.Clear(positionLimited, 0, 7);
        System.Array.Clear(perturbationBlocked, 0, 7);
    }

    private bool RecordErrors(double[] error)
    {
        if (!AllFinite(error))
        {
            lastPositionError = lastRotationErrorDeg = double.NaN;
            return false;
        }
        lastPositionError = GetPositionErrorMagnitude(error);
        lastRotationErrorDeg = GetRotationErrorDegrees(error);
        return IsFinite(lastPositionError) && IsFinite(lastRotationErrorDeg);
    }

    private bool WithinTolerance() => IsFinite(lastPositionError) && IsFinite(lastRotationErrorDeg) &&
        lastPositionError <= positionTolerance && lastRotationErrorDeg <= rotationToleranceDeg;

    private double[] GetPoseError6D()
    {
        if (!HasRequiredReferences()) return null;
        return GetPoseErrorForTarget(ikTarget.position, ikTarget.rotation);
    }

    private double[] GetPoseErrorForTarget(Vector3 targetPosition, Quaternion targetRotation)
    {
        Vector3 p;
        Quaternion r;
        if (!TryGetTcpPose(out p, out r) || !IsFinite(targetPosition) || !IsUsable(targetRotation)) return null;
        Vector3 deltaP = robotBase.InverseTransformPoint(targetPosition) - p;
        Quaternion targetInBase = Quaternion.Inverse(robotBase.rotation) * targetRotation;
        Vector3 deltaR;
        if (!IsFinite(deltaP) || !TryRotationVector(targetInBase * Quaternion.Inverse(r), out deltaR)) return null;
        return new double[] { deltaP.x, deltaP.y, deltaP.z, deltaR.x, deltaR.y, deltaR.z };
    }

    private bool TryGetTcpPose(out Vector3 position, out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;
        if (robotBase == null || frankaTCP == null || !IsFinite(robotBase.position) ||
            !IsUsable(robotBase.rotation) || !IsFinite(frankaTCP.position) || !IsUsable(frankaTCP.rotation)) return false;
        Vector3 scale = robotBase.lossyScale;
        if (!IsFinite(scale) || Mathf.Abs(scale.x) < 1e-8f || Mathf.Abs(scale.y) < 1e-8f || Mathf.Abs(scale.z) < 1e-8f) return false;
        // Retains the existing base-coordinate convention. Base-coordinate
        // lengths equal physical metres only with the intended model scaling.
        position = robotBase.InverseTransformPoint(frankaTCP.position);
        rotation = Quaternion.Inverse(robotBase.rotation) * frankaTCP.rotation;
        return IsFinite(position) && IsUsable(rotation);
    }

    private static bool TryRotationVector(Quaternion rotation, out Vector3 vector)
    {
        vector = Vector3.zero;
        if (!IsUsable(rotation)) return false;
        double x = rotation.x, y = rotation.y, z = rotation.z, w = rotation.w;
        if (w < 0) { x = -x; y = -y; z = -z; w = -w; }
        double length = System.Math.Sqrt(x * x + y * y + z * z);
        if (length < 1e-12) return true;
        double factor = 2.0 * System.Math.Atan2(length, w) / length;
        vector = new Vector3((float)(x * factor), (float)(y * factor), (float)(z * factor));
        return IsFinite(vector);
    }

    public double[,] GetNumericalFullJacobian()
    {
        // Public diagnostics must not overwrite the last solve's limit flags.
        bool[] diagnosticBlocked = new bool[7];
        if (!HasRequiredReferences() || !ValidateJointState() ||
            !IsFinite(jacobianTestStepDeg) || jacobianTestStepDeg <= 0f)
        {
            Debug.LogError("Cannot compute numerical Jacobian: invalid references, state or perturbation.");
            return null;
        }
        double[,] result = BuildNumericalJacobian(diagnosticBlocked);
        if (result == null) Debug.LogError("Numerical Jacobian failed; joint perturbations restored.");
        return result;
    }

    private double[,] BuildNumericalJacobian(bool[] blocked)
    {
        Quaternion[] saved = new Quaternion[7];
        for (int i = 0; i < 7; i++) saved[i] = joints[i].localRotation;
        try
        {
            Vector3 p0;
            Quaternion r0;
            if (!TryGetTcpPose(out p0, out r0)) return null;
            double[,] J = new double[6, 7];
            double epsilon = jacobianTestStepDeg * DegToRad;
            for (int i = 0; i < 7; i++)
            {
                double up = UpperRad[i] - qRad[i];
                double down = qRad[i] - LowerRad[i];
                double h = up >= epsilon ? epsilon :
                    down >= epsilon ? -epsilon : (up >= down ? up : -down);
                if (!IsFinite(h) || System.Math.Abs(h) < 1e-7)
                { blocked[i] = true; continue; }
                // Convert through float degrees because this is the exact input
                // Unity applies. The signed denominator must match that input.
                float perturbationDeg = (float)(h * RadToDeg);
                double appliedRad = perturbationDeg * DegToRad;
                if ((appliedRad > up) || (-appliedRad > down))
                {
                    perturbationDeg *= 0.999999f;
                    appliedRad = perturbationDeg * DegToRad;
                }
                if (System.Math.Abs(appliedRad) < 1e-7)
                { blocked[i] = true; continue; }
                joints[i].localRotation = Quaternion.AngleAxis(JointSigns[i] * perturbationDeg, JointAxes[i]) * saved[i];
                Vector3 p1;
                Quaternion r1;
                if (!TryGetTcpPose(out p1, out r1)) return null;
                Vector3 angular;
                if (!TryRotationVector(r1 * Quaternion.Inverse(r0), out angular)) return null;
                Vector3 delta = p1 - p0;
                J[0, i] = delta.x / appliedRad;
                J[1, i] = delta.y / appliedRad;
                J[2, i] = delta.z / appliedRad;
                J[3, i] = angular.x / appliedRad;
                J[4, i] = angular.y / appliedRad;
                J[5, i] = angular.z / appliedRad;
                joints[i].localRotation = saved[i];
            }
            foreach (double value in J) if (!IsFinite(value)) return null;
            return J;
        }
        finally
        {
            for (int i = 0; i < 7; i++)
                if (joints[i] != null) joints[i].localRotation = saved[i];
            // qRad and expectedJointRotations were never changed.
        }
    }

    private bool RunDlsIteration(double[] error)
    {
        stepFailureStatus =
            IKSolveStatus.NumericalFailure;

        stepFailureMessage =
            "Numerical DLS step failed";


        // --------------------------------------------------------
        // Build the 6x7 numerical Jacobian
        // --------------------------------------------------------

        double[,] J =
            BuildNumericalJacobian(
                perturbationBlocked
            );

        if (J == null)
        {
            return false;
        }


        // --------------------------------------------------------
        // Build:
        //
        // A = J * J^T + lambda^2 * I
        // --------------------------------------------------------

        double[,] A =
            new double[6, 6];

        for (int r = 0; r < 6; r++)
        {
            for (int c = 0; c < 6; c++)
            {
                for (int k = 0; k < 7; k++)
                {
                    A[r, c] +=
                        J[r, k] *
                        J[c, k];
                }

                if (r == c)
                {
                    A[r, c] +=
                        (double)damping *
                        damping;
                }

                if (!IsFinite(A[r, c]))
                {
                    return false;
                }
            }
        }


        // --------------------------------------------------------
        // Primary 6D pose task:
        //
        // dqTask =
        // J^T * inverse(A) * error
        // --------------------------------------------------------

        double[] y =
            SolveLinearSystem(
                A,
                error
            );

        if (!AllFinite(y))
        {
            return false;
        }


        double[] dq =
            new double[7];

        for (int j = 0; j < 7; j++)
        {
            for (int r = 0; r < 6; r++)
            {
                dq[j] +=
                    J[r, j] *
                    y[r];
            }
        }


        // --------------------------------------------------------
        // Secondary null-space posture task
        //
        // Keep q1-q6 close to the captured initial pose.
        // Do not pull q7 back to its initial angle, allowing q7
        // to absorb more rotation around the tool axis.
        //
        // dq =
        // dqTask + (I - J#J) * postureVelocity
        // --------------------------------------------------------

        if (
            enablePostureControl &&
            initialQRad != null &&
            initialQRad.Length == 7 &&
            qRad != null &&
            qRad.Length == 7 &&
            AllFinite(initialQRad) &&
            AllFinite(qRad)
        )
        {
            double[] postureVelocity =
                new double[7];


            // Keep joints 1-6 near their initial configuration.
            for (int j = 0; j < 6; j++)
            {
                postureVelocity[j] =
                    postureGain *
                    (initialQRad[j] - qRad[j]);
            }


            // Do not pull joint 7 back to its initial value.
            postureVelocity[6] = 0.0;


            // Calculate J * postureVelocity.
            double[] taskSpacePosture =
                new double[6];

            for (int r = 0; r < 6; r++)
            {
                for (int j = 0; j < 7; j++)
                {
                    taskSpacePosture[r] +=
                        J[r, j] *
                        postureVelocity[j];
                }
            }


            // Calculate inverse(A) * J * postureVelocity.
            double[] postureProjection =
                SolveLinearSystem(
                    A,
                    taskSpacePosture
                );

            if (!AllFinite(postureProjection))
            {
                return false;
            }


            // Calculate:
            //
            // (I - J#J) * postureVelocity
            //
            // and add it to the primary DLS result.
            for (int j = 0; j < 7; j++)
            {
                double projectedVelocity =
                    0.0;

                for (int r = 0; r < 6; r++)
                {
                    projectedVelocity +=
                        J[r, j] *
                        postureProjection[r];
                }

                dq[j] +=
                    postureVelocity[j] -
                    projectedVelocity;
            }
        }


        if (!AllFinite(dq))
        {
            return false;
        }


        return ApplyJointDeltaRadians(dq);
    }

    private bool ApplyJointDeltaRadians(double[] dq)
    {
        if (dq == null || dq.Length != 7 || !AllFinite(dq)) return false;
        if (!ValidateJointState())
        {
            stepFailureStatus = IKSolveStatus.InvalidJointState;
            stepFailureMessage = jointStateMessage;
            return false;
        }
        double maxStep = maxJointStepDeg * DegToRad;
        double[] next = new double[7];
        Quaternion[] proposed = new Quaternion[7];
        for (int i = 0; i < 7; i++)
        {
            double delta = Clamp(dq[i], -maxStep, maxStep);
            stepLimited[i] |= System.Math.Abs(delta - dq[i]) > 1e-12;
            double requested = qRad[i] + delta;
            next[i] = Clamp(requested, LowerRad[i], UpperRad[i]);
          
            positionLimited[i] |= System.Math.Abs(next[i] - requested) > 1e-12;
            proposed[i] = Quaternion.AngleAxis((float)(JointSigns[i] * (next[i] - qRad[i]) * RadToDeg),
                JointAxes[i]) * joints[i].localRotation;
            if (!IsUsable(proposed[i])) return false;
        }
        // Validate all proposed values before writing any joint. Roll back an
        // exceptional write; do not leave half-updated q/Transform state.
        bool committed = false;
        try
        {
            for (int i = 0; i < 7; i++) joints[i].localRotation = proposed[i];
            committed = true;
        }
        finally
        {
            if (!committed)
                for (int i = 0; i < 7; i++)
                    if (joints[i] != null) joints[i].localRotation = expectedJointRotations[i];
        }
        for (int i = 0; i < 7; i++)
        {
            qRad[i] = next[i];
            expectedJointRotations[i] = joints[i].localRotation;
        }
        return true;
    }

    private bool HasJointReferences()
    {
        if (joints == null || joints.Length != 7) return false;
        for (int i = 0; i < 7; i++) if (joints[i] == null) return false;
        return true;
    }

    private bool HasRequiredReferences() => HasJointReferences() &&
        ikTarget != null && frankaTCP != null && robotBase != null;

    private bool ValidateJointState()
    {
        if (!jointStateInitialized || !jointStateValid) return false;
        if (!HasJointReferences()) { InvalidateJointState("Joint reference lost"); return false; }
        for (int i = 0; i < 7; i++)
        {
            if (!IsFinite(qRad[i]) || qRad[i] < LowerRad[i] || qRad[i] > UpperRad[i])
            { InvalidateJointState($"J{i + 1} outside position limits"); return false; }
            if (!IsUsable(joints[i].localRotation) ||
                QuaternionDistanceDeg(joints[i].localRotation, expectedJointRotations[i]) > RotationStateToleranceDeg)
            { InvalidateJointState($"J{i + 1} externally changed. Reset Franka before solving."); return false; }
        }
        return true;
    }

    private void InvalidateJointState(string reason)
    {
        jointStateValid = false;
        jointStateMessage = reason;
    }

    public double[] GetCurrentJointAnglesRad()
    {
        return ValidateJointState() ? (double[])qRad.Clone() : CreateUnknownAngles();
    }

    private bool ValidSolverConfiguration() => IsFinite(jacobianTestStepDeg) && jacobianTestStepDeg > 0f &&
        IsFinite(damping) && damping > 0f && IsFinite(maxJointStepDeg) && maxJointStepDeg > 0f &&
        IsFinite(positionTolerance) && positionTolerance >= 0f &&
        IsFinite(rotationToleranceDeg) && rotationToleranceDeg >= 0f && maxIterations > 0;

    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    private static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
    private static bool IsUsable(Quaternion value) => IsFinite(value.x) && IsFinite(value.y) &&
        IsFinite(value.z) && IsFinite(value.w) && QuaternionNormSquared(value) > 1e-12;
    private static double QuaternionNormSquared(Quaternion q) =>
        (double)q.x * q.x + (double)q.y * q.y + (double)q.z * q.z + (double)q.w * q.w;
    private static double QuaternionDistanceDeg(Quaternion a, Quaternion b)
    {
        if (!IsUsable(a) || !IsUsable(b)) return double.PositiveInfinity;
        double dot = (double)a.x * b.x + (double)a.y * b.y + (double)a.z * b.z + (double)a.w * b.w;
        double cosine = System.Math.Abs(dot) / System.Math.Sqrt(QuaternionNormSquared(a) * QuaternionNormSquared(b));
        return 2.0 * System.Math.Acos(Clamp(cosine, 0.0, 1.0)) * RadToDeg;
    }
    private static double Clamp(double value, double lower, double upper) =>
        System.Math.Max(lower, System.Math.Min(upper, value));
    private static bool AllFinite(double[] values)
    {
        if (values == null) return false;
        foreach (double value in values) if (!IsFinite(value)) return false;
        return true;
    }
    private static double[] CreateUnknownAngles()
    {
        double[] result = new double[7];
        for (int i = 0; i < 7; i++) result[i] = double.NaN;
        return result;
    }
    private double GetPositionErrorMagnitude(double[] e) => !AllFinite(e) ? double.NaN :
        System.Math.Sqrt(e[0] * e[0] + e[1] * e[1] + e[2] * e[2]);
    private double GetRotationErrorDegrees(double[] e) => !AllFinite(e) ? double.NaN :
        System.Math.Sqrt(e[3] * e[3] + e[4] * e[4] + e[5] * e[5]) * RadToDeg;

    [ContextMenu("RESET - Franka To Initial Pose")]
    public void ResetFrankaToInitialPose()
    {
        externalTargetReplayMode = false;
        enableRealtimeIK = false;
        ikUpdateTimer = 0f;
        realtimeReadiness = RealtimeReadiness.Disabled;
        ClearSolveResult();
        if (!initialPoseCaptured || !HasJointReferences())
        {
            InvalidateJointState("Initial pose unavailable or joint references missing");
            Debug.LogError(jointStateMessage);
            return;
        }
        for (int i = 0; i < 7; i++)
        {
            joints[i].localRotation = initialJointRotations[i];
            expectedJointRotations[i] = joints[i].localRotation;
        }
        jointStateInitialized = initialQRad != null;
        jointStateValid = jointStateInitialized;
        qRad = jointStateInitialized ? (double[])initialQRad.Clone() : CreateUnknownAngles();
        jointStateMessage = jointStateInitialized ? "Initial Scene pose and continuous angles restored" : "InitialPoseOutsideLimits or invalid zero convention";
        if (umiTargetFollower != null) umiTargetFollower.ResetForNewReference();
        Debug.Log("FRANKA RESET | Initial pose restored; realtime IK disabled. Capture a new UMI-Franka reference.");
    }

    private double[] SolveLinearSystem(
        double[,] A,
        double[] b
    )
    {
        int n =
            b.Length;


        double[,] M =
            new double[n, n];

        double[] x =
            new double[n];

        double[] rhs =
            new double[n];


        // --------------------------------------------------------
        // Copy input
        // --------------------------------------------------------

        for (int r = 0; r < n; r++)
        {
            rhs[r] =
                b[r];

            for (int c = 0; c < n; c++)
            {
                M[r, c] =
                    A[r, c];
            }
        }


        // --------------------------------------------------------
        // Forward elimination
        // --------------------------------------------------------

        for (int k = 0; k < n; k++)
        {
            int pivotRow =
                k;

            double maxValue =
                System.Math.Abs(
                    M[k, k]
                );


            for (int r = k + 1; r < n; r++)
            {
                double value =
                    System.Math.Abs(
                        M[r, k]
                    );


                if (value > maxValue)
                {
                    maxValue =
                        value;

                    pivotRow =
                        r;
                }
            }


            if (maxValue < 1e-12)
            {
                Debug.LogError(
                    "DLS linear system is singular or numerically unstable."
                );

                return null;
            }


            // ----------------------------------------------------
            // Pivot
            // ----------------------------------------------------

            if (pivotRow != k)
            {
                for (int c = 0; c < n; c++)
                {
                    double temp =
                        M[k, c];

                    M[k, c] =
                        M[pivotRow, c];

                    M[pivotRow, c] =
                        temp;
                }


                double tempB =
                    rhs[k];

                rhs[k] =
                    rhs[pivotRow];

                rhs[pivotRow] =
                    tempB;
            }


            // ----------------------------------------------------
            // Eliminate
            // ----------------------------------------------------

            for (int r = k + 1; r < n; r++)
            {
                double factor =
                    M[r, k] /
                    M[k, k];


                for (int c = k; c < n; c++)
                {
                    M[r, c] -=
                        factor *
                        M[k, c];
                }


                rhs[r] -=
                    factor *
                    rhs[k];
            }
        }


        // --------------------------------------------------------
        // Back substitution
        // --------------------------------------------------------

        for (int r = n - 1; r >= 0; r--)
        {
            double sum =
                rhs[r];


            for (int c = r + 1; c < n; c++)
            {
                sum -=
                    M[r, c] *
                    x[c];
            }


            x[r] =
                sum /
                M[r, r];
        }


        return AllFinite(x) ? x : null;
    }



    [ContextMenu("DEBUG - Test Base Coordinates")]
    private void DebugTestBaseCoordinates()
    {
        if (!HasRequiredReferences())
        {
            Debug.LogError(
                "Required IK references are missing."
            );

            return;
        }


        Vector3 targetInBase =
            robotBase.InverseTransformPoint(
                ikTarget.position
            );


        Vector3 tcpInBase =
            robotBase.InverseTransformPoint(
                frankaTCP.position
            );


        Debug.Log(
            $"IKTarget in Robot Base: {targetInBase:F4} | " +
            $"FrankaTCP in Robot Base: {tcpInBase:F4}"
        );
    }


    [ContextMenu("DEBUG - Test Numerical Jacobian 6x7")]
    private void DebugTestNumericalJacobian()
    {
        if (!HasRequiredReferences())
        {
            Debug.LogError(
                "Required IK references are missing."
            );

            return;
        }


        double[,] J =
            GetNumericalFullJacobian();


        if (J == null) return;

        Debug.Log(
            $"Numerical Jacobian created successfully: " +
            $"{J.GetLength(0)} x {J.GetLength(1)}"
        );
    }


    [ContextMenu("DEBUG - Test 6D Pose Error")]
    private void DebugTestPoseError()
    {
        if (!HasRequiredReferences())
        {
            Debug.LogError(
                "Required IK references are missing."
            );

            return;
        }


        double[] error =
            GetPoseError6D();


        if (!AllFinite(error)) { Debug.LogError("Invalid pose error."); return; }

        Debug.Log(
            $"6D Pose Error | " +
            $"Position=({error[0]:F4}, {error[1]:F4}, {error[2]:F4}) | " +
            $"Rotation=({error[3]:F4}, {error[4]:F4}, {error[5]:F4})"
        );
    }


    [ContextMenu("DEBUG - Set 6DoF Test Target")]
    private void DebugSet6DoFTestTarget()
    {
        if (!HasRequiredReferences())
        {
            Debug.LogError(
                "Required IK references are missing."
            );

            return;
        }


        Vector3 tcpInBase =
            robotBase.InverseTransformPoint(
                frankaTCP.position
            );


        Vector3 targetInBase =
            tcpInBase +
            new Vector3(
                0.02f,
                0f,
                0f
            );


        ikTarget.position =
            robotBase.TransformPoint(
                targetInBase
            );


        Quaternion rotationOffset =
            Quaternion.AngleAxis(
                10f,
                robotBase.up
            );


        ikTarget.rotation =
            rotationOffset *
            frankaTCP.rotation;


        Debug.Log(
            "6DoF validation target created: " +
            "+2 cm position, +10 deg rotation."
        );
    }


    [ContextMenu("DEBUG - Run One 6DoF DLS Step")]
    private void DebugRunOne6DoFDLSStep()
    {
        SolveSingleDebugStep();
    }


    [ContextMenu("DEBUG - Solve 6DoF IK")]
    private void DebugSolve6DoFIK()
    {
        SolveCurrentTarget(true);
    }


    [ContextMenu("DEBUG - Print Current Joint Angles")]
    private void DebugPrintCurrentJointAngles()
    {
        double[] q =
            GetCurrentJointAnglesRad();


        Debug.Log(
            $"Current FR3 Joint Angles | " +
            $"q1={q[0] * Mathf.Rad2Deg:F2} deg | " +
            $"q2={q[1] * Mathf.Rad2Deg:F2} deg | " +
            $"q3={q[2] * Mathf.Rad2Deg:F2} deg | " +
            $"q4={q[3] * Mathf.Rad2Deg:F2} deg | " +
            $"q5={q[4] * Mathf.Rad2Deg:F2} deg | " +
            $"q6={q[5] * Mathf.Rad2Deg:F2} deg | " +
            $"q7={q[6] * Mathf.Rad2Deg:F2} deg"
        );
    }

    [ContextMenu("DEBUG - Align IKTarget To FrankaTCP")]
    private void DebugAlignIKTargetToFrankaTCP()
    {
        if (!HasRequiredReferences())
        {
            Debug.LogError("Required IK references are missing.");
            return;
        }

        ikTarget.SetPositionAndRotation(
            frankaTCP.position,
            frankaTCP.rotation
        );

        Debug.Log(
            "IKTarget aligned exactly to current FrankaTCP."
        );
    }

    [ContextMenu("DEBUG - Set Position-Only Test Target")]
    private void DebugSetPositionOnlyTestTarget()
    {
        if (!HasRequiredReferences())
        {
            Debug.LogError("Required IK references are missing.");
            return;
        }

        // Current TCP position expressed in Robot Base frame
        Vector3 tcpInBase =
            robotBase.InverseTransformPoint(
                frankaTCP.position
            );

        // Move target +2 cm along Robot Base X
        Vector3 targetInBase =
            tcpInBase +
            new Vector3(
                0.02f,
                0f,
                0f
            );

        ikTarget.position =
            robotBase.TransformPoint(
                targetInBase
            );

        // Keep orientation EXACTLY unchanged
        ikTarget.rotation =
            frankaTCP.rotation;

        Debug.Log(
            "Position-only IK target created: +2 cm Robot Base X, rotation unchanged."
        );
    }

    [ContextMenu("DEBUG - Set Tool-Axis Roll Test Target")]
    private void DebugSetToolAxisRollTestTarget()
    {
        if (!HasRequiredReferences())
        {
            Debug.LogError(
                "Required IK references are missing."
            );

            return;
        }


        // Keep the target position exactly at the current TCP.
        Vector3 targetPosition =
            frankaTCP.position;


        // FrankaTCP local +Y is the gripper tool axis.
        // Post-multiplication applies the rotation in TCP local space.
        Quaternion localToolRoll =
            Quaternion.AngleAxis(
                10f,
                Vector3.up
            );


        Quaternion targetRotation =
            frankaTCP.rotation *
            localToolRoll;


        ikTarget.SetPositionAndRotation(
            targetPosition,
            targetRotation
        );


        Debug.Log(
            "TOOL-AXIS ROLL TEST TARGET CREATED | " +
            "Position unchanged | " +
            "Local TCP Y rotation=+10.00 deg"
        );
    }

    [ContextMenu("SETUP - Apply Vertical Initial Pose")]
    private void ApplyVerticalInitialPose()
    {
        if (Application.isPlaying)
        {
            Debug.LogWarning(
                "Exit Play Mode before changing the initial Franka pose."
            );

            return;
        }

        if (joint6 == null)
        {
            Debug.LogError(
                "Joint 6 reference is missing."
            );

            return;
        }

        const float verticalJoint6Deg = 91.05f;

#if UNITY_EDITOR
        UnityEditor.Undo.RecordObject(
            joint6,
            "Apply Vertical Franka Initial Pose"
        );
#endif

        joint6.localRotation =
            Quaternion.AngleAxis(
                JointSigns[5] * verticalJoint6Deg,
                JointAxes[5]
            ) *
            ZeroRotations[5];

#if UNITY_EDITOR
        UnityEditor.EditorUtility.SetDirty(joint6);

        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(
            joint6.gameObject.scene
        );
#endif

        Debug.Log(
            "FRANKA INITIAL POSE UPDATED | " +
            "q6=91.05 deg | Gripper=Vertical Down | " +
            "q1-q5 and q7 unchanged"
        );
    }

}
