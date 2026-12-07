using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using State = FrankaFeasibilityEvaluator.FeasibilityState;

[DefaultExecutionOrder(400)]
public class FrankaTrialRecorder : MonoBehaviour
{
    public enum Condition { AR, NoAR }
    public enum Outcome { Success, TaskFailure, TechnicalAbort }
    public enum RecordingStatus
    {
        Idle, Starting, Recording, Ending, Saved, Discarded, Error
    }

    [Header("Core References")]
    [SerializeField] private FrankaDLSController solver;
    [SerializeField] private FrankaFeasibilityEvaluator evaluator;
    [SerializeField] private UMITargetFollower follower;
    [SerializeField] private Transform robotBase;
    [Tooltip("Current Tool Center Point of the virtual Franka.")]
    [SerializeField] private Transform frankaTCP;
    [SerializeField] private DemonstrationDataRecorder demonstrationRecorder;
    [SerializeField] private QuestVideoRecorder questVideoRecorder;

    [Header("AR Display References")]
    [Tooltip("Whole virtual robot and any separate target markers. Renderers only are toggled.")]
    [SerializeField] private Transform[] arVisualRoots = new Transform[0];

    [Tooltip("FrankaOutlineWarning / FrankaFeasibilityIndicator components only.")]
    [SerializeField] private Behaviour[] warningComponents = new Behaviour[0];

    [Header("Session - Set Before Play")]
    [SerializeField] private string participantId = "PILOT";
    [SerializeField] private string taskId = "CuboidFlip_4F4R_v1";
    [SerializeField] private string codeVersion = "local-trials-v3";
    [SerializeField] private Condition condition = Condition.AR;

    [Header("Task Layout - Set Before Play")]
    [SerializeField]
    private string taskLayoutId =
    "CuboidFlip_40cmTable_FixedStart";

    [SerializeField] private string taskLayoutVersion = "v1";



    [Tooltip("Goal region dimensions in metres, expressed in robot-base axes.")]
    [SerializeField]
    private Vector3 goalRegionSizeM =
        new Vector3(0.08f, 0.08f, 0.08f);

    [Header("Recording")]
    [Tooltip("0 disables automatic timeout.")]
    [Min(0)][SerializeField] private float maxTrialSeconds = 0;
    [Min(0.1f)][SerializeField] private float flushSeconds = 1;
    [Min(0.05f)][SerializeField] private float observationGapSeconds = 0.1f;

    public bool IsRecording { get; private set; }
    public bool Busy =>
        IsRecording ||
        pendingStart ||
        pendingVideoFinalization ||
        (questVideoRecorder != null && questVideoRecorder.IsBusy);
    public RecordingStatus Status { get; private set; } = RecordingStatus.Idle;
    public ulong SavedSequence { get; private set; }
    public ulong DiscardedSequence { get; private set; }
    public string LastSavedTrialId { get; private set; } = "";
    public string LastDiscardedTrialId { get; private set; } = "";
    public Outcome LastSavedOutcome { get; private set; }
    public double LastDurationSeconds { get; private set; }

    public FrankaDLSController Solver => solver;
    public UMITargetFollower Follower => follower;
    public Condition CurrentCondition => condition;
    public string CurrentTrialId { get; private set; } = "-";
    public string SessionDirectory { get; private set; } = "";

    public string ParticipantId => participantId;
    public string TaskId => taskId;
    public string CurrentTrialDirectory => trialDirectory;

    public string LastMessage { get; private set; } = "Ready for setup";

    public int SafeSamples { get; private set; }
    public int NearSamples { get; private set; }
    public int InfeasibleSamples { get; private set; }
    public int UnknownSamples { get; private set; }
    public int ValidSamples => SafeSamples + NearSamples + InfeasibleSamples;
    public double Elapsed => IsRecording ? Time.unscaledTimeAsDouble - started : 0;

    private string preparationJson = "";

    private const string DataRootDirectory =
        @"D:\Xu Ji\TrialData";

    private readonly Dictionary<Renderer, bool> savedRenderers =
        new Dictionary<Renderer, bool>();

    private readonly Dictionary<Behaviour, bool> savedWarnings =
        new Dictionary<Behaviour, bool>();

    private readonly List<Result> results = new List<Result>();

    private readonly List<double> convergedMargins =
    new List<double>();

    private StreamWriter samples, timeline;
    private string trialDirectory, sessionParticipant, sessionTask;
    private string startUtc, statusKey;
    private int trialCounter, gaps;
    private ulong lastSequence, firstSequence, trialReference, missed;

    private double started, observedAt, validSeconds, unobservedSeconds;
    private double nextFlush, nextHeartbeat, trialGapThreshold, trialTimeout;

    private int recordedIkSolveCount;
    private double firstRecordedIkSolveTime = double.NaN;
    private double lastRecordedIkSolveTime = double.NaN;

    private double ikTargetPathLengthM;
    private double frankaTcpValidPathLengthM;
    private Vector3 previousIkTargetInBase;
    private Vector3 previousValidTcpInBase;
    private bool hasPreviousIkTarget;
    private bool hasPreviousValidTcp;
    private ulong previousValidTcpSolveSequence;

    private State heldState = State.Unknown;
    private Condition appliedCondition, trialCondition;
    private bool visibilityReady, pendingStart, pendingEnd;
    private bool pendingVideoFinalization;
    private Coroutine videoFinalizationCoroutine;
    private Outcome requestedOutcome;
    private string requestedReason;
    private double requestedEndTime;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private class Result
    {
        public string id, reason;
        public Condition condition;
        public Outcome outcome;
        public int valid;
        public double infeasibleRate, nearRate, coverage;

        public bool Included => outcome == Outcome.Success && valid > 0;
    }

    [Serializable]
    private class Metadata
    {
        public string schema;
        public string participantId;
        public string taskId;
        public string taskLayoutId;
        public string taskLayoutVersion;
        public string trialId;
        public string condition;
        public string codeVersion;
        public string startedUtc, unityVersion, platform, scenePath;
        public double startedUnscaledSeconds;
        public double timeoutSeconds;
        public double gapThresholdSeconds;
        public float requestedIkRateHz;

        public Vector3 basePosition;
        public Vector3 baseLossyScale;

        public Vector3 goalRegionSizeM;
        public Quaternion baseRotation;
        public double[] initialQRad, lowerRad, upperRad;

        public string conventions, metricRules;
        public string solverJson, evaluatorJson, followerJson;
        public string preparationJson;
    }

    private void Start()
    {
        Resolve();

        try
        {
            ApplyVisibility();
        }
        catch (Exception e)
        {
            Message(e.Message, true);
        }
    }

    private void Resolve()
    {
        if (solver == null)
            solver = GetComponent<FrankaDLSController>();

        if (evaluator == null)
            evaluator = GetComponent<FrankaFeasibilityEvaluator>();

        if (follower == null)
            follower = GetComponent<UMITargetFollower>();

        if (demonstrationRecorder == null)
            demonstrationRecorder = GetComponent<DemonstrationDataRecorder>();
        if (questVideoRecorder == null)
            questVideoRecorder = GetComponent<QuestVideoRecorder>();
    }

    private void ApplyVisibility()
    {
        if (arVisualRoots == null || arVisualRoots.Length == 0)
            throw new InvalidOperationException("Assign AR Visual Roots first.");

        if (warningComponents == null || warningComponents.Length == 0)
            throw new InvalidOperationException("Assign the warning component first.");

        foreach (Behaviour b in warningComponents)
        {
            if (b == null)
                throw new InvalidOperationException(
                    "An assigned warning component is missing.");

            string type = b.GetType().Name;

            if (type != "FrankaOutlineWarning" &&
                type != "FrankaFeasibilityIndicator")
            {
                throw new InvalidOperationException(
                    "Warning Components accepts only the two warning scripts.");
            }

            if (!savedWarnings.ContainsKey(b))
                savedWarnings.Add(b, b.enabled);
        }

        foreach (Transform root in arVisualRoots)
        {
            if (root == null)
                throw new InvalidOperationException("An AR Visual Root is missing.");

            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!savedRenderers.ContainsKey(r))
                    savedRenderers.Add(r, r.enabled);
            }
        }

        if (savedRenderers.Count == 0)
        {
            throw new InvalidOperationException(
                "No renderers found under AR Visual Roots.");
        }

        bool show = condition == Condition.AR;

        foreach (var pair in savedWarnings)
        {
            if (pair.Key == null)
                continue;

            if (pair.Key is FrankaOutlineWarning outline)
            {
                pair.Key.enabled = pair.Value;

                if (pair.Key.enabled)
                    outline.SetNoARMode(!show);
            }
            else
            {
                pair.Key.enabled = show && pair.Value;
            }
        }

        foreach (var pair in savedRenderers)
        {
            if (pair.Key != null)
                pair.Key.enabled = show && pair.Value;
        }

        appliedCondition = condition;
        visibilityReady = true;
    }

    public void SetCondition(Condition value)
    {
        if (!Application.isPlaying || Busy)
            return;

        condition = value;

        try
        {
            ApplyVisibility();
            Message("Condition: " + value);
        }
        catch (Exception e)
        {
            Message(e.Message, true);
        }
    }

    [ContextMenu("Trial - START")]
    public void StartTrial()
    {
        if (!Application.isPlaying || !isActiveAndEnabled || Busy)
            return;

        if (Status == RecordingStatus.Error)
            return;

        // Validate after tracking and evaluation have updated.
        pendingStart = true;
        Status = RecordingStatus.Starting;
        Message("Start requested; checking readiness...");
    }

    public void SetPreparationMetadata(string json)
    {
        if (!Busy)
            preparationJson = json ?? "";
    }

    public void CancelPendingStart()
    {
        if (!pendingStart)
            return;

        pendingStart = false;
        Status = RecordingStatus.Idle;
        Message("Pending trial start cancelled.");
    }

    public void AcknowledgeError()
    {
        if (!Busy && Status == RecordingStatus.Error)
        {
            Status = RecordingStatus.Idle;
            Message(
                "Error acknowledged. Existing files preserved; next trial uses a new ID.");
        }
    }

    public void CompleteTrial()
    {
        if (follower == null ||
            !follower.MotionStarted ||
            double.IsNaN(follower.MotionStartTime) ||
            double.IsInfinity(follower.MotionStartTime))
        {
            Message(
                "Cannot complete trial: intentional motion " +
                "has not been confirmed.",
                true
            );

            return;
        }

        RequestEnd(
            Outcome.Success,
            "Task completed by demonstrator"
        );
    }

    public void FailTrial(string reason)
    {
        RequestEnd(Outcome.TaskFailure, reason);
    }

    public void AbortTrial(string reason)
    {
        RequestEnd(Outcome.TechnicalAbort, reason);
    }

    private void RequestEnd(Outcome outcome, string reason)
    {
        if (!IsRecording || pendingEnd)
            return;

        pendingEnd = true;
        Status = RecordingStatus.Ending;
        requestedOutcome = outcome;
        requestedReason = string.IsNullOrWhiteSpace(reason)
            ? "Unspecified"
            : reason;

        requestedEndTime = Time.unscaledTimeAsDouble;

        if (outcome == Outcome.Success)
        {
            demonstrationRecorder?.RecordTaskComplete(
                requestedEndTime,
                requestedReason
            );
        }
        else if (outcome == Outcome.TaskFailure)
        {
            demonstrationRecorder?.RecordTaskFailed(
                requestedEndTime,
                requestedReason
            );
        }
    }

    private void BeginNow()
    {
        Resolve();

        if (solver == null ||
            evaluator == null ||
            follower == null ||
            robotBase == null ||
            frankaTCP == null ||
            demonstrationRecorder == null)
        {
            throw new InvalidOperationException(
                "Assign Solver, Evaluator, Follower, Robot Base, Franka TCP " +
                "and Demonstration Data Recorder."
            );
        }


        if (string.IsNullOrWhiteSpace(taskId) ||
            string.IsNullOrWhiteSpace(taskLayoutId) ||
            string.IsNullOrWhiteSpace(taskLayoutVersion))
        {
            throw new InvalidOperationException(
                "Task ID, Task Layout ID and Task Layout Version are required."
            );
        }


        if (goalRegionSizeM.x <= 0f ||
            goalRegionSizeM.y <= 0f ||
            goalRegionSizeM.z <= 0f)
        {
            throw new InvalidOperationException(
                "Goal Region Size must be positive on all axes."
            );
        }

        if (!solver.isActiveAndEnabled ||
            !evaluator.isActiveAndEnabled ||
            !follower.isActiveAndEnabled)
        {
            throw new InvalidOperationException(
                "Tracking, solver and evaluator must stay enabled.");
        }

        var ready = solver.CurrentRealtimeReadiness;

        if (!follower.ReferenceCaptured ||
            !follower.HasFreshAcceptedSample ||
            !solver.JointLimitsValid ||
            (ready != FrankaDLSController.RealtimeReadiness.Ready &&
             ready != FrankaDLSController.RealtimeReadiness.WaitingForMotion))
        {
            throw new InvalidOperationException(
                "Prepare reference and Start IK first. Readiness: " + ready);
        }

        if (Time.timeScale != 1f)
        {
            throw new InvalidOperationException(
                "Use Time Scale = 1 for recording."
            );
        }

        Vector3 baseScale = robotBase.lossyScale;

        bool scaleFinite =
            !float.IsNaN(baseScale.x) &&
            !float.IsNaN(baseScale.y) &&
            !float.IsNaN(baseScale.z) &&
            !float.IsInfinity(baseScale.x) &&
            !float.IsInfinity(baseScale.y) &&
            !float.IsInfinity(baseScale.z);

        const float scaleTolerance = 0.001f;

        if (!scaleFinite ||
            Mathf.Abs(baseScale.x - 1f) > scaleTolerance ||
            Mathf.Abs(baseScale.y - 1f) > scaleTolerance ||
            Mathf.Abs(baseScale.z - 1f) > scaleTolerance)
        {
            throw new InvalidOperationException(
                $"Robot Base lossyScale must be approximately " +
                $"(1, 1, 1). Current scale={baseScale}."
            );
        }

        ApplyVisibility();

        if (string.IsNullOrEmpty(SessionDirectory))
        {
            sessionParticipant = participantId;
            sessionTask = taskId;

            SessionDirectory = Path.Combine(
                DataRootDirectory,
                DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", Inv) + "_" +
                Guid.NewGuid().ToString("N").Substring(0, 8));

            Directory.CreateDirectory(SessionDirectory);
        }

        if (participantId != sessionParticipant || taskId != sessionTask)
        {
            throw new InvalidOperationException(
                "One participant/task per session. Restart Play for a new session.");
        }

        CurrentTrialId = "T" + (++trialCounter).ToString("D3", Inv);
        trialDirectory = Path.Combine(SessionDirectory, CurrentTrialId);
        Directory.CreateDirectory(trialDirectory);

        if (questVideoRecorder == null)
        {
            Directory.Delete(trialDirectory, true);

            throw new InvalidOperationException(
                "QuestVideoRecorder is missing.");
        }

        if (!questVideoRecorder.StartRecording())
        {
            Directory.Delete(trialDirectory, true);

            throw new InvalidOperationException(
                questVideoRecorder.LastMessage);
        }

        trialCondition = condition;
        trialReference = follower.ReferenceVersion;
        firstSequence = lastSequence = solver.SolveSequence;

        started = observedAt = Time.unscaledTimeAsDouble;
        startUtc = Utc();

        trialGapThreshold = Mathf.Max(0.1f, observationGapSeconds);
        trialTimeout = Mathf.Max(0, maxTrialSeconds);

        SafeSamples =
            NearSamples =
            InfeasibleSamples =
            UnknownSamples =
            gaps = 0;

        missed = 0;
        validSeconds = 0;
        unobservedSeconds = 0;

        recordedIkSolveCount = 0;
        firstRecordedIkSolveTime = double.NaN;
        lastRecordedIkSolveTime = double.NaN;
        ikTargetPathLengthM = 0;
        frankaTcpValidPathLengthM = 0;
        hasPreviousIkTarget = false;
        hasPreviousValidTcp = false;
        previousValidTcpSolveSequence = 0;
        convergedMargins.Clear();

        heldState = State.Unknown;
        statusKey = null;
        nextFlush = started + Mathf.Max(0.1f, flushSeconds);
        nextHeartbeat = started;
        pendingEnd = false;

        var meta = new Metadata
        {
            schema = "mirrorcap-trial-v6",
            participantId = sessionParticipant,
            taskId = sessionTask,
            taskLayoutId = taskLayoutId,
            taskLayoutVersion = taskLayoutVersion,
            trialId = CurrentTrialId,
            condition = trialCondition.ToString(),
            codeVersion = codeVersion,

            startedUtc = startUtc,
            startedUnscaledSeconds = started,
            unityVersion = Application.unityVersion,
            platform = Application.platform.ToString(),
            scenePath = gameObject.scene.path,
            timeoutSeconds = trialTimeout,
            gapThresholdSeconds = trialGapThreshold,
            requestedIkRateHz =
                solver.RequestedIkUpdateRateHz,

            basePosition = robotBase.position,
            baseRotation = robotBase.rotation,
            baseLossyScale = robotBase.lossyScale,


            goalRegionSizeM = goalRegionSizeM,

            initialQRad = solver.GetCurrentJointAnglesRad(),
            lowerRad = solver.GetJointLowerLimitsRad(),
            upperRad = solver.GetJointUpperLimitsRad(),

            conventions =
                "Joint positions q are in radians. Positions are in metres. " +
                "Rotations are quaternions in xyzw order. " +
                "Robot-base position units are metres because robotBase " +
                "lossyScale is validated as approximately one. " +
                "Rotation error is in degrees. UTC is observation time. " +
                "Solve time is a Unity unscaled timestamp, not solve duration.",

            metricRules =
                "Feasibility rates use unique realtime " +
                "Safe/NearLimit/Infeasible IK solves. " +
                "Unknown states are excluded; zero evaluable solves produce " +
                "a blank rate. The 5th-percentile normalized joint-limit " +
                "margin must be calculated from Converged solves only. " +
                "Task duration is trial outcome time minus confirmed motion_start. " +
                "Cartesian path length is the IKTarget path in robot-base " +
                "coordinates and is retained as a backward-compatible alias. " +
                "Franka TCP valid path includes only consecutive realtime " +
                "Converged solves for the current reference and target. " +
                "Invalid or non-converged solves break the TCP path segment " +
                "and are never bridged. " +
                "Coverage is an observed sample-and-hold time estimate; " +
                "long frame gaps are entirely Unknown. " +
                "Successful and task-failed rollouts are retained. " +
                "Task failures count in Task Success Rate but are excluded " +
                "from policy training. Technical aborts are deleted and " +
                "excluded from Task Success Rate. " +
                "Missing trial_end indicates an incomplete recording. " +
                "Settings snapshots contain nonportable Unity instance IDs.",

            solverJson = JsonUtility.ToJson(solver, true),
            evaluatorJson = JsonUtility.ToJson(evaluator, true),
            followerJson = JsonUtility.ToJson(follower, true),
            preparationJson = preparationJson
        };

        File.WriteAllText(
            Path.Combine(trialDirectory, "trial.json"),
            JsonUtility.ToJson(meta, true),
            new UTF8Encoding(false));

        samples = NewCsv(Path.Combine(trialDirectory, "ik_samples.csv"));
        timeline = NewCsv(Path.Combine(trialDirectory, "state_timeline.csv"));

        var header = new List<object>
        {
            "utc_observed", "trial_s", "unity_frame", "solve_sequence",
            "solve_trial_s", "is_realtime", "reference_version",
            "solve_status", "state", "iterations",
            "position_error_base_units", "rotation_error_deg",
            "min_margin_fraction", "closest_joint", "reason",
            "target_world_x", "target_world_y", "target_world_z",
            "target_qx", "target_qy", "target_qz", "target_qw"
        };

        for (int i = 1; i <= 7; i++)
            header.Add("q" + i + "_rad");

        foreach (string suffix in new[]
        {
            "step_limited", "position_limited", "perturbation_blocked"
        })
        {
            for (int i = 1; i <= 7; i++)
                header.Add("j" + i + "_" + suffix);
        }

        Row(samples, header);

        Row(timeline, new object[]
        {
            "utc_observed", "trial_s", "event", "state", "readiness",
            "sample_status", "reference_version", "solve_sequence",
            "gap_s", "detail"
        });

        IsRecording = true;
        Event("trial_start", "Begin task", State.Unknown, started);
        Flush();

        Status = RecordingStatus.Recording;

        Message(
            "RECORDING " + CurrentTrialId + " / " + trialCondition +
            "\n" + trialDirectory);
    }

    private void LateUpdate()
    {
        try
        {
            if (IsRecording && condition != trialCondition)
            {
                DiscardNow(
                    "Condition changed during trial",
                    Time.unscaledTimeAsDouble);
            }

            if (visibilityReady && condition != appliedCondition)
                ApplyVisibility();

            if (visibilityReady && appliedCondition == Condition.NoAR)
            {
                foreach (var p in savedRenderers)
                {
                    if (p.Key != null)
                        p.Key.enabled = false;
                }

                foreach (var p in savedWarnings)
                {
                    if (p.Key == null)
                        continue;

                    if (p.Key is FrankaOutlineWarning outline)
                    {
                        p.Key.enabled = p.Value;

                        if (p.Key.enabled)
                            outline.SetNoARMode(true);
                    }
                    else if (p.Key.enabled)
                    {
                        p.Key.enabled = false;
                    }
                }
            }

            if (pendingStart)
            {
                pendingStart = false;
                BeginNow();
                return;
            }

            if (!IsRecording)
                return;

            if (pendingEnd)
            {
                pendingEnd = false;
                if (requestedOutcome != Outcome.TechnicalAbort)
                    Finish(requestedOutcome, requestedReason, requestedEndTime);
                else
                    DiscardNow(requestedReason, requestedEndTime);
                return;
            }

            double now = Time.unscaledTimeAsDouble;

            if (solver == null || evaluator == null || follower == null ||
                !solver.isActiveAndEnabled ||
                !evaluator.isActiveAndEnabled ||
                !follower.isActiveAndEnabled)
            {
                DiscardNow("Core component unavailable", now);
                return;
            }

            if (follower.ReferenceVersion != trialReference)
            {
                DiscardNow(
                    "Reference changed or reset during trial",
                    now);
                return;
            }

            if (solver.CurrentRealtimeReadiness ==
                    FrankaDLSController.RealtimeReadiness.Disabled ||
                Time.timeScale != 1f)
            {
                DiscardNow(
                    "IK stopped or Time Scale changed",
                    now);
                return;
            }

            if (trialTimeout > 0 && now - started >= trialTimeout)
            {
                double timeoutTime = started + trialTimeout;

                demonstrationRecorder?.RecordTaskFailed(
                    timeoutTime,
                    "Time limit exceeded");

                Finish(
                    Outcome.TaskFailure,
                    "Time limit exceeded",
                    timeoutTime);
                return;
            }

            Integrate(now);

            if (solver.SolveSequence != lastSequence)
            {
                if (solver.SolveSequence > lastSequence + 1)
                {
                    ulong count = solver.SolveSequence - lastSequence - 1;
                    missed += count;

                    Event(
                        "missed_solves",
                        "Unobserved solver results: " + count,
                        State.Unknown,
                        now);
                }

                lastSequence = solver.SolveSequence;

                if (solver.LastSolveStatus !=
                    FrankaDLSController.IKSolveStatus.NotSolved)
                {
                    WriteSample(now);
                }

                if (!solver.LastSolveWasRealtime)
                {
                    DiscardNow(
                        "Manual/debug solve during trial",
                        now);
                    return;
                }
            }

            heldState = ReadState();

            string key = heldState + "|" +
                solver.CurrentRealtimeReadiness + "|" +
                follower.SampleStatus + "|" + evaluator.Reason;

            if (key != statusKey || now >= nextHeartbeat)
            {
                Event(
                    key != statusKey ? "state_change" : "heartbeat",
                    evaluator.Reason,
                    heldState,
                    now);

                statusKey = key;
                nextHeartbeat = now + 1;
            }

            if (now >= nextFlush)
            {
                Flush();
                nextFlush = now + Mathf.Max(0.1f, flushSeconds);
            }
        }
        catch (Exception e)
        {
            FailIO(e);
        }
    }

    private State ReadState()
    {
        if (solver == null || evaluator == null ||
            !evaluator.isActiveAndEnabled ||
            !solver.LastSolveWasRealtime ||
            solver.SolveSequence == firstSequence ||
            !evaluator.HasEvaluatedSnapshot ||
            evaluator.EvaluatedSolveSequence != solver.SolveSequence ||
            solver.LastReferenceVersion != trialReference)
        {
            return State.Unknown;
        }

        return evaluator.CurrentState;
    }

    private void Integrate(double now)
    {
        double dt = Math.Max(0, now - observedAt);

        if (dt > trialGapThreshold)
        {
            unobservedSeconds += dt;
            gaps++;

            Event(
                "frame_gap",
                "Preceding interval is unobserved",
                State.Unknown,
                now,
                dt);
        }
        else if (heldState != State.Unknown)
        {
            validSeconds += dt;
        }

        observedAt = Math.Max(observedAt, now);
    }

    private void WriteSample(double now)
    {
        State state = ReadState();

        UpdatePathMetrics();

        if (state == State.Safe)
            SafeSamples++;
        else if (state == State.NearLimit)
            NearSamples++;
        else if (state == State.Infeasible)
            InfeasibleSamples++;
        else
            UnknownSamples++;

        bool valid = state != State.Unknown;

        double margin =
            evaluator.MinimumNormalizedMargin;

        if (valid &&
            solver.LastSolveStatus ==
                FrankaDLSController.IKSolveStatus.Converged &&
            !double.IsNaN(margin) &&
            !double.IsInfinity(margin))
        {
            convergedMargins.Add(margin);
        }

        var row = new List<object>
        {
            Utc(), now - started, Time.frameCount, solver.SolveSequence,
            (double)solver.LastSolveTime - started,
            solver.LastSolveWasRealtime,
            solver.LastReferenceVersion,
            solver.LastSolveStatus,
            state,
            solver.LastIterations,
            solver.LastPositionError,
            solver.LastRotationErrorDeg,

            valid ? (object)evaluator.MinimumNormalizedMargin : null,
            valid ? (object)evaluator.ClosestJointNumber : null,

            valid
                ? evaluator.Reason
                : evaluator.Reason + " | " + solver.LastSolveMessage
        };

        Vector3 p = solver.LastTargetPosition;
        Quaternion r = solver.LastTargetRotation;

        foreach (float value in new[]
        {
            p.x, p.y, p.z, r.x, r.y, r.z, r.w
        })
        {
            row.Add(solver.HasSolveTarget ? (object)value : null);
        }

        double[] q = solver.GetLastSolvedJointAnglesRad();

        for (int i = 0; i < 7; i++)
            row.Add(q != null && i < q.Length ? (object)q[i] : null);

        foreach (bool[] flags in new[]
        {
            solver.GetLastStepLimitedFlags(),
            solver.GetLastPositionLimitedFlags(),
            solver.GetLastPerturbationBlockedFlags()
        })
        {
            for (int i = 0; i < 7; i++)
            {
                row.Add(
                    flags != null && i < flags.Length
                        ? (object)flags[i]
                        : null);
            }
        }

        Row(samples, row);

        double solveTime = solver.LastSolveTime;

        if (!double.IsNaN(solveTime) &&
            !double.IsInfinity(solveTime))
        {
            if (recordedIkSolveCount == 0)
            {
                firstRecordedIkSolveTime =
                    solveTime;
            }

            lastRecordedIkSolveTime =
                solveTime;

            recordedIkSolveCount++;
        }
    }

    private void UpdatePathMetrics()
    {
        if (follower == null || !follower.MotionStarted ||
            robotBase == null || solver == null)
        {
            hasPreviousIkTarget = false;
            hasPreviousValidTcp = false;
            return;
        }

        bool currentRealtimeTarget =
            solver.LastSolveWasRealtime &&
            solver.HasSolveTarget &&
            solver.LastReferenceVersion == trialReference;

        if (currentRealtimeTarget)
        {
            Vector3 targetInBase =
                robotBase.InverseTransformPoint(solver.LastTargetPosition);

            if (IsFinite(targetInBase))
            {
                if (hasPreviousIkTarget)
                {
                    ikTargetPathLengthM += Vector3.Distance(
                        previousIkTargetInBase,
                        targetInBase);
                }

                previousIkTargetInBase = targetInBase;
                hasPreviousIkTarget = true;
            }
            else
            {
                hasPreviousIkTarget = false;
            }
        }
        else
        {
            hasPreviousIkTarget = false;
        }

        bool validTcpSample =
            currentRealtimeTarget &&
            frankaTCP != null &&
            solver.HasCurrentRealtimeResult &&
            solver.LastSolveStatus ==
                FrankaDLSController.IKSolveStatus.Converged;

        if (!validTcpSample)
        {
            hasPreviousValidTcp = false;
            return;
        }

        Vector3 tcpInBase =
            robotBase.InverseTransformPoint(frankaTCP.position);

        if (!IsFinite(tcpInBase))
        {
            hasPreviousValidTcp = false;
            return;
        }

        if (hasPreviousValidTcp &&
            solver.SolveSequence == previousValidTcpSolveSequence + 1)
        {
            frankaTcpValidPathLengthM += Vector3.Distance(
                previousValidTcpInBase,
                tcpInBase);
        }

        previousValidTcpInBase = tcpInBase;
        previousValidTcpSolveSequence = solver.SolveSequence;
        hasPreviousValidTcp = true;
    }

    private static bool IsFinite(Vector3 value)
    {
        return !float.IsNaN(value.x) &&
            !float.IsNaN(value.y) &&
            !float.IsNaN(value.z) &&
            !float.IsInfinity(value.x) &&
            !float.IsInfinity(value.y) &&
            !float.IsInfinity(value.z);
    }
    private void Event(
        string kind,
        string detail,
        State state,
        double now,
        double gap = 0)
    {
        Row(timeline, new object[]
        {
            Utc(), now - started, kind, state,

            solver != null
                ? solver.CurrentRealtimeReadiness.ToString()
                : "MissingSolver",

            follower != null
                ? follower.SampleStatus.ToString()
                : "MissingFollower",

            follower != null ? (object)follower.ReferenceVersion : null,
            solver != null ? (object)solver.SolveSequence : null,

            gap, detail
        });
    }

    private void Finish(Outcome outcome, string reason, double now)
    {
        if (!IsRecording)
            return;

        Integrate(now);
        Event("trial_end", outcome + ": " + reason, State.Unknown, now);
        Flush();

        samples.Dispose();
        samples = null;
        timeline.Dispose();
        timeline = null;

        double recordingDuration =
            Math.Max(0, now - started);

        double motionStartS = double.NaN;

        if (follower != null &&
            follower.MotionStarted &&
            !double.IsNaN(follower.MotionStartTime) &&
            !double.IsInfinity(follower.MotionStartTime))
        {
            motionStartS =
                follower.MotionStartTime - started;

            if (motionStartS < 0)
                motionStartS = 0;
        }

        double taskEndS = recordingDuration;

        double taskCompleteS =
            outcome == Outcome.Success
                ? recordingDuration
                : double.NaN;

        double taskDuration = double.NaN;

        if (!double.IsNaN(motionStartS) &&
            taskEndS >= motionStartS)
        {
            taskDuration =
                taskEndS - motionStartS;
        }

        double achievedIkRateHz = double.NaN;

        if (recordedIkSolveCount > 1 &&
            !double.IsNaN(firstRecordedIkSolveTime) &&
            !double.IsNaN(lastRecordedIkSolveTime) &&
            lastRecordedIkSolveTime >
                firstRecordedIkSolveTime)
        {
            achievedIkRateHz =
                (recordedIkSolveCount - 1.0) /
                (lastRecordedIkSolveTime -
                 firstRecordedIkSolveTime);
        }

        double coverage =
            recordingDuration > 0
                ? 100 *
                  Math.Min(
                      validSeconds,
                      recordingDuration
                  ) /
                  recordingDuration
                : 0;

        double p05JointLimitMargin =
            Percentile(convergedMargins, 0.05);

        double minimumJointLimitMargin =
            GetMinimum(convergedMargins);

        // Keep the historical column name as an alias for downstream scripts.
        // It now represents the demonstrator-requested IKTarget path, not the
        // Franka TCP transform path.
        double cartesianPathLengthM = ikTargetPathLengthM;

        double maxTrajectoryGapS =
            demonstrationRecorder != null
                ? demonstrationRecorder.MaxTrajectoryGapSeconds
                : double.NaN;

        int graspCount =
            demonstrationRecorder != null
                ? demonstrationRecorder.GraspCount
                : 0;

        int releaseCount =
            demonstrationRecorder != null
                ? demonstrationRecorder.ReleaseCount
                : 0;

        int regraspCount =
            demonstrationRecorder != null
                ? demonstrationRecorder.RegraspCount
                : 0;

        var trainingExclusions = new List<string>();

        if (outcome != Outcome.Success)
            trainingExclusions.Add("not_successful");

        if (double.IsNaN(motionStartS))
            trainingExclusions.Add("missing_motion_start");

        if (ValidSamples <= 0)
            trainingExclusions.Add("no_evaluable_ik_samples");

        if (demonstrationRecorder == null ||
            demonstrationRecorder.SampleCount < 2)
        {
            trainingExclusions.Add(
                "insufficient_trajectory_samples");
        }

        if (outcome == Outcome.Success &&
            (demonstrationRecorder == null ||
             !demonstrationRecorder.TaskCompleteRecorded))
        {
            trainingExclusions.Add(
                "missing_task_complete_event");
        }

        if (outcome == Outcome.TaskFailure &&
            (demonstrationRecorder == null ||
             !demonstrationRecorder.TaskFailedRecorded))
        {
            trainingExclusions.Add(
                "missing_task_failed_event");
        }

        bool trainingEligible =
            trainingExclusions.Count == 0;

        string trainingExclusionReason =
            string.Join(";", trainingExclusions);

        var result = new Result
        {
            id = CurrentTrialId,
            condition = trialCondition,
            outcome = outcome,
            reason = reason,
            valid = ValidSamples,
            infeasibleRate = Percent(InfeasibleSamples, ValidSamples),
            nearRate = Percent(NearSamples, ValidSamples),
            coverage = coverage
        };

        string summaryPath =
            Path.Combine(SessionDirectory, "trial_summary.csv");

        bool newFile = !File.Exists(summaryPath);

        using (var writer = new StreamWriter(
            summaryPath, true, new UTF8Encoding(true)))
        {
            if (newFile)
            {
                Row(writer, new object[]
                {
                    "participant_id", "task_id",
                    "task_layout_id", "task_layout_version",
                    "trial_id", "condition",
                    "outcome", "task_success", "reason", "started_utc",
                    "recording_duration_s",
                    "motion_start_s",
                    "task_end_s",
                    "task_complete_s",
                    "task_duration_s",
                    "requested_ik_rate_hz",
                    "achieved_ik_rate_hz",
                    "recorded_ik_solves",
                    "safe_samples", "near_samples", "infeasible_samples",
                    "unknown_solve_samples", "evaluable_ik_samples",
                    "infeasible_rate_pct",
                    "near_limit_rate_pct",
                    "p05_joint_limit_margin_fraction",
                    "min_joint_limit_margin_fraction",
                    "cartesian_path_length_m",
                    "ik_target_path_length_m",
                    "franka_tcp_valid_path_length_m",
                    "grasp_count",
                    "release_count",
                    "regrasp_count",
                    "max_trajectory_gap_s",
                    "training_eligible",
                    "training_exclusion_reason",
                    "valid_coverage_pct", "unknown_duration_s",
                    "unobserved_duration_s", "frame_gaps",
                    "missed_solve_results", "included_in_condition_mean",
                    "trial_folder"
                });
            }

            Row(writer, new object[]
            {
                sessionParticipant,
                sessionTask,
                taskLayoutId,
                taskLayoutVersion,
                result.id,
                result.condition,
                result.outcome,
                result.outcome == Outcome.Success ? 1 : 0,
                reason,
                startUtc,

                recordingDuration,
                motionStartS,
                taskEndS,
                taskCompleteS,
                taskDuration,

                solver.RequestedIkUpdateRateHz,
                achievedIkRateHz,
                recordedIkSolveCount,

                SafeSamples,
                NearSamples,
                InfeasibleSamples,
                UnknownSamples,
                ValidSamples,

                result.infeasibleRate,
                result.nearRate,

                p05JointLimitMargin,
                minimumJointLimitMargin,
                cartesianPathLengthM,
                ikTargetPathLengthM,
                frankaTcpValidPathLengthM,

                graspCount,
                releaseCount,
                regraspCount,

                maxTrajectoryGapS,
                trainingEligible,
                trainingExclusionReason,

                coverage,

                Math.Max(
                    0,
                    recordingDuration - validSeconds
                ),

                unobservedSeconds,
                gaps,
                missed,
                result.Included,
                trialDirectory
            });
        }

        results.Add(result);

        // Keep the result consistent with the already-written trial summary,
        // even if refreshing the derived condition summary fails.
        WriteConditionSummary();

        IsRecording = false;
        pendingEnd = false;

        LastSavedTrialId = result.id;
        LastSavedOutcome = outcome;
        LastDurationSeconds = recordingDuration;

        string completionMessage =
            "SAVED " + result.id + " / " + outcome +
            "\nInfeasible: " + Display(result.infeasibleRate) +
            " | Near: " + Display(result.nearRate) +
            " | Coverage: " + coverage.ToString("F1", Inv) + "%" +
            "\n" + trialDirectory;

        BeginVideoFinalization(
            true,
            trialDirectory,
            completionMessage);
    }

    private void DiscardNow(string reason, double now)
    {
        if (!IsRecording)
            return;

        Integrate(now);
        demonstrationRecorder?.DiscardActiveRecording();

        samples?.Dispose();
        samples = null;
        timeline?.Dispose();
        timeline = null;

        IsRecording = false;
        pendingEnd = false;

        string discardedId = CurrentTrialId;
        string discardedDirectory = trialDirectory;

        try
        {
            AppendAttemptLog(
                discardedId,
                reason,
                now);
        }
        catch (Exception exception)
        {
            Debug.LogError(
                "ATTEMPT LOG WRITE FAILED | " +
                exception.Message,
                this);
        }

        if (!string.IsNullOrWhiteSpace(discardedDirectory) &&
            Directory.Exists(discardedDirectory))
        {
            Directory.Delete(discardedDirectory, true);
        }

        LastDiscardedTrialId = discardedId;
        LastDurationSeconds = Math.Max(0, now - started);
        BeginVideoFinalization(
            false,
            null,
            "DISCARDED " + discardedId +
            "\nReason: " + reason);
    }

    private void BeginVideoFinalization(
        bool saveVideo,
        string destinationDirectory,
        string completionMessage)
    {
        if (questVideoRecorder == null)
        {
            Status = RecordingStatus.Error;
            Message(
                "Trial data finished, but QuestVideoRecorder is missing.",
                true);
            return;
        }

        if (videoFinalizationCoroutine != null)
        {
            StopCoroutine(videoFinalizationCoroutine);
            videoFinalizationCoroutine = null;
        }

        pendingVideoFinalization = true;
        Status = RecordingStatus.Ending;

        if (saveVideo)
            questVideoRecorder.StopAndSave(destinationDirectory);
        else
            questVideoRecorder.StopAndDiscard();

        videoFinalizationCoroutine = StartCoroutine(
            WaitForVideoFinalization(saveVideo, completionMessage));

        Message(
            saveVideo
                ? "Trial data saved. Finalizing Quest video..."
                : "Trial discarded. Finalizing Quest video cleanup...");
    }

    private IEnumerator WaitForVideoFinalization(
        bool saveVideo,
        string completionMessage)
    {
        // Ensure StartCoroutine has returned and the field assignment above is
        // complete before this coroutine can clear its own handle.
        yield return null;

        while (questVideoRecorder != null && questVideoRecorder.IsBusy)
            yield return null;

        pendingVideoFinalization = false;
        videoFinalizationCoroutine = null;

        if (questVideoRecorder == null)
        {
            Status = RecordingStatus.Error;
            Message(
                "QuestVideoRecorder disappeared during finalization.",
                true);
            yield break;
        }

        QuestVideoRecorder.VideoStatus expectedStatus =
            saveVideo
                ? QuestVideoRecorder.VideoStatus.Saved
                : QuestVideoRecorder.VideoStatus.Discarded;

        if (questVideoRecorder.Status != expectedStatus)
        {
            Status = RecordingStatus.Error;
            Message(
                "Quest video finalization failed: " +
                questVideoRecorder.LastMessage,
                true);
            yield break;
        }

        if (saveVideo)
        {
            Status = RecordingStatus.Saved;
            SavedSequence++;
        }
        else
        {
            Status = RecordingStatus.Discarded;
            DiscardedSequence++;
        }

        Message(completionMessage);
    }

    private void AppendAttemptLog(
        string discardedTrialId,
        string reason,
        double now)
    {
        if (string.IsNullOrWhiteSpace(SessionDirectory))
            return;

        string path = Path.Combine(
            SessionDirectory,
            "attempt_log.csv");

        bool newFile = !File.Exists(path);

        using (var writer = new StreamWriter(
            path,
            true,
            new UTF8Encoding(true)))
        {
            if (newFile)
            {
                Row(writer, new object[]
                {
                    "participant_id",
                    "task_id",
                    "task_layout_id",
                    "task_layout_version",
                    "condition",
                    "attempt_id",
                    "trial_id",
                    "reason",
                    "utc_timestamp",
                    "elapsed_s"
                });
            }

            Row(writer, new object[]
            {
                sessionParticipant,
                sessionTask,
                taskLayoutId,
                taskLayoutVersion,
                trialCondition,
                "A" + trialCounter.ToString("D3", Inv),
                discardedTrialId,
                reason,
                Utc(),
                Math.Max(0, now - started)
            });
        }
    }

    public string ConditionSummary(Condition mode)
    {
        int attempts = 0;
        int successes = 0;

        foreach (Result r in results)
        {
            if (r.condition != mode)
                continue;

            attempts++;

            if (r.outcome == Outcome.Success)
                successes++;
        }

        double successRate =
            attempts > 0
                ? 100.0 * successes / attempts
                : double.NaN;

        return mode + ": " + attempts + " attempts, " +
            successes + " success | TSR " +
            Display(successRate);
    }

    private void WriteConditionSummary()
    {
        using (var writer = new StreamWriter(
            Path.Combine(SessionDirectory, "condition_summary.csv"),
            false,
            new UTF8Encoding(true)))
        {
            Row(writer, new object[]
            {
                "participant_id", "task_id", "condition", "attempted_trials",
                "successful_trials", "failed_trials",
                "task_success_rate_pct",
                "training_eligible_trials", "mean_infeasible_rate_pct",
                "mean_near_limit_rate_pct", "mean_valid_coverage_pct"
            });

            foreach (Condition mode in new[] { Condition.AR, Condition.NoAR })
            {
                int total = 0;
                int success = 0;
                int n = 0;

                double ir = 0;
                double nr = 0;
                double coverage = 0;

                foreach (Result r in results)
                {
                    if (r.condition != mode)
                        continue;

                    total++;

                    if (r.outcome == Outcome.Success)
                        success++;

                    if (r.Included)
                    {
                        n++;
                        ir += r.infeasibleRate;
                        nr += r.nearRate;
                        coverage += r.coverage;
                    }
                }

                Row(writer, new object[]
                {
                    sessionParticipant, sessionTask, mode,
                    total, success, total - success,
                    total > 0 ? 100.0 * success / total : double.NaN,
                    n,
                    n > 0 ? ir / n : double.NaN,
                    n > 0 ? nr / n : double.NaN,
                    n > 0 ? coverage / n : double.NaN
                });
            }
        }
    }

    private void FailIO(Exception e)
    {
        bool wasRecording = IsRecording;

        IsRecording = pendingStart = pendingEnd = false;
        pendingVideoFinalization = false;

        if (videoFinalizationCoroutine != null)
        {
            StopCoroutine(videoFinalizationCoroutine);
            videoFinalizationCoroutine = null;
        }

        try
        {
            if (questVideoRecorder != null &&
                questVideoRecorder.IsRecording)
            {
                questVideoRecorder.StopAndDiscard();
            }
        }
        catch (Exception videoException)
        {
            Debug.LogError(
                "QUEST VIDEO CLEANUP FAILED | " + videoException.Message,
                this);
        }

        Status = RecordingStatus.Error;

        try { samples?.Dispose(); } catch { }
        try { timeline?.Dispose(); } catch { }

        samples = timeline = null;

        Message(
            (wasRecording
                ? "RECORDING ERROR; files may be incomplete. "
                : "Cannot proceed: ") + e.Message,
            true);
    }

    private void AutoAbort(string reason)
    {
        CancelPendingStart();

        if (!IsRecording)
            return;

        try
        {
            DiscardNow(
                reason,
                Time.unscaledTimeAsDouble);
        }
        catch (Exception e)
        {
            FailIO(e);
        }
    }

    private void OnApplicationPause(bool paused)
    {
        if (paused)
            AutoAbort("Application paused");
    }

    private void OnApplicationQuit()
    {
        AutoAbort("Application quit");
    }

    private void OnDisable()
    {
        AutoAbort("Recorder disabled or Play ended");

        foreach (var p in savedRenderers)
        {
            if (p.Key != null)
                p.Key.enabled = p.Value;
        }

        foreach (var p in savedWarnings)
        {
            if (p.Key != null)
                p.Key.enabled = p.Value;
        }

        visibilityReady = false;
    }

    public void RevealData()
    {
        string path = string.IsNullOrEmpty(SessionDirectory)
            ? DataRootDirectory
            : SessionDirectory;

        Directory.CreateDirectory(path);

#if UNITY_EDITOR
        UnityEditor.EditorUtility.RevealInFinder(path);
#else
        Debug.Log(path, this);
#endif
    }

    private void Message(string text, bool error = false)
    {
        LastMessage = text;

        if (error)
            Debug.LogError(text, this);
        else
            Debug.Log(text, this);
    }

    private void Flush()
    {
        samples?.Flush();
        timeline?.Flush();
    }

    private static StreamWriter NewCsv(string path)
    {
        return new StreamWriter(
            new FileStream(
                path,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.Read),
            new UTF8Encoding(true));
    }

    private static string Utc()
    {
        return DateTime.UtcNow.ToString("O", Inv);
    }

    private static double Percentile(
    List<double> values,
    double quantile
)
    {
        if (values == null || values.Count == 0)
            return double.NaN;

        var sorted = new List<double>(values);
        sorted.Sort();

        quantile = Math.Max(0.0, Math.Min(1.0, quantile));

        double index =
            (sorted.Count - 1) * quantile;

        int lower = (int)Math.Floor(index);
        int upper = (int)Math.Ceiling(index);

        if (lower == upper)
            return sorted[lower];

        double weight = index - lower;

        return sorted[lower] * (1.0 - weight) +
               sorted[upper] * weight;
    }

    private static double GetMinimum(
        List<double> values
    )
    {
        if (values == null || values.Count == 0)
            return double.NaN;

        double minimum = double.PositiveInfinity;

        foreach (double value in values)
        {
            if (!double.IsNaN(value) &&
                !double.IsInfinity(value) &&
                value < minimum)
            {
                minimum = value;
            }
        }

        return double.IsPositiveInfinity(minimum)
            ? double.NaN
            : minimum;
    }

    private static double Percent(int count, int total)
    {
        return total > 0 ? 100.0 * count / total : double.NaN;
    }

    private static string Display(double x)
    {
        return double.IsNaN(x) ? "N/A" : x.ToString("F1", Inv) + "%";
    }

    private static void Row(StreamWriter writer, IEnumerable<object> values)
    {
        var line = new StringBuilder();
        bool first = true;

        foreach (object value in values)
        {
            if (!first)
                line.Append(',');

            first = false;

            string text;

            if (value == null)
                text = "";
            else if (value is bool b)
                text = b ? "1" : "0";
            else if (value is double d)
                text = double.IsNaN(d) || double.IsInfinity(d)
                    ? ""
                    : d.ToString("R", Inv);
            else if (value is float f)
                text = float.IsNaN(f) || float.IsInfinity(f)
                    ? ""
                    : f.ToString("R", Inv);
            else
                text = value is IFormattable v
                    ? v.ToString(null, Inv)
                    : value.ToString();

            line.Append('"')
                .Append(text.Replace("\"", "\"\""))
                .Append('"');
        }

        writer.WriteLine(line.ToString());
    }

    private void OnValidate()
    {
        // Migrate the previous serialized pilot defaults when this script is
        // imported into the existing Unity scene.
        if (taskId == "PickPlace_A")
            taskId = "CuboidFlip_4F4R_v1";

        if (taskLayoutId == "PickPlace_A_FixedLayout")
            taskLayoutId = "CuboidFlip_40cmTable_FixedStart";

        taskLayoutVersion = string.IsNullOrWhiteSpace(taskLayoutVersion)
            ? "v1"
            : taskLayoutVersion.Trim();
    }
}
