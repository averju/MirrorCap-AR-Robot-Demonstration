using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.XR;

[DefaultExecutionOrder(500)]
public class DemonstrationDataRecorder : MonoBehaviour
{
    [Header("Existing System")]
    [SerializeField] private FrankaTrialRecorder trialRecorder;
    [SerializeField] private FrankaDLSController solver;
    [SerializeField] private FrankaFeasibilityEvaluator evaluator;
    [SerializeField] private UMITargetFollower follower;

    [Header("Gripper System")]
    [SerializeField] private FSRSerialReceiver fsrReceiver;
    [SerializeField] private GripperStateTracker gripperStateTracker;

    [Header("Pose References")]
    [SerializeField] private Transform rightControllerAnchor;
    [SerializeField] private Transform umiTCP;
    [SerializeField] private Transform userWorkspace;
    [SerializeField] private Transform ikTarget;
    [SerializeField] private Transform frankaTCP;
    [SerializeField] private Transform robotBase;

    [Header("Recording")]
    [Min(1f)]
    [SerializeField] private float sampleRateHz = 30f;
    [Tooltip("Record left-controller tracking-space position and quaternion rotation. " +
        "Keeps readable values even when isTracked is false; availability is recorded separately.")]
    [SerializeField] private bool recordLeftControllerPosition;

    [Min(0.1f)]
    [SerializeField] private float flushIntervalSeconds = 1f;

    [Header("Fixed Gripper Width")]
    [SerializeField] private float openWidthM = 0.08f;
    [SerializeField] private float holdingWidthM = 0.05f;

    [Header("Runtime Status")]
    [SerializeField] private bool isRecording;
    [SerializeField] private int sampleCount;
    [SerializeField] private string activeTrialId = "-";
    [SerializeField] private string trajectoryFilePath = "";
    [SerializeField] private string eventsFilePath = "";

    public bool IsRecording => isRecording;
    public int SampleCount => sampleCount;
    public string ActiveTrialId => activeTrialId;
    public string TrajectoryFilePath => trajectoryFilePath;
    public string EventsFilePath => eventsFilePath;

    public double CartesianPathLengthM { get; private set; }
    public double MaxTrajectoryGapSeconds { get; private set; }

    public int GraspCount =>
        gripperStateTracker != null
            ? gripperStateTracker.GraspEventCount
            : 0;

    public int ReleaseCount =>
        gripperStateTracker != null
            ? gripperStateTracker.ReleaseEventCount
            : 0;

    public int RegraspCount =>
        Math.Max(0, GraspCount - 1);

    public bool TaskCompleteRecorded =>
        taskCompleteEventRecorded;

    public bool TaskFailedRecorded =>
        taskFailedEventRecorded;

    private static readonly CultureInfo Inv =
        CultureInfo.InvariantCulture;

    private StreamWriter trajectoryWriter;
    private StreamWriter eventsWriter;

    private double nextSampleTime;
    private bool writeLeftControllerColumns;
    private double nextFlushTime;
    private double recordingStartTime;
    private bool motionStartEventRecorded;
    private bool taskCompleteEventRecorded;
    private bool taskFailedEventRecorded;

    private double lastTrajectorySampleTime = double.NaN;
    private bool hasPreviousPathPoint;
    private Vector3 previousFrankaTcpBasePosition;

    [Serializable]
    private class DemonstrationMetadata
    {
        public string schemaVersion;
        public string participantId;
        public string taskId;
        public string trialId;
        public string condition;
        public string startedUtc;
        public string unityVersion;
        public string platform;
        public string scene;
        public float requestedSampleRateHz;
        public float requestedIkRateHz;
        public float openWidthM;
        public float holdingWidthM;
        public string coordinateConvention;
        public string controllerPath;
        public string umiTCPPath;
        public string userWorkspacePath;
        public string ikTargetPath;
        public string frankaTCPPath;
        public string robotBasePath;
        public bool leftControllerPoseRecorded;
        public string leftControllerPoseConvention;
    }

    private void Awake()
    {
        if (trialRecorder == null)
            trialRecorder = GetComponent<FrankaTrialRecorder>();

        if (solver == null)
            solver = GetComponent<FrankaDLSController>();

        if (evaluator == null)
            evaluator = GetComponent<FrankaFeasibilityEvaluator>();

        if (follower == null)
            follower = GetComponent<UMITargetFollower>();

        if (fsrReceiver == null)
            fsrReceiver = GetComponent<FSRSerialReceiver>();

        if (gripperStateTracker == null)
            gripperStateTracker = GetComponent<GripperStateTracker>();
    }

    private void OnEnable()
    {
        SubscribeToGripperEvents();
        SubscribeToFollowerEvents();
    }

    private void OnDisable()
    {
        UnsubscribeFromFollowerEvents();
        UnsubscribeFromGripperEvents();

        if (isRecording)
            StopDemonstrationRecording(
                "component_disabled"
            );
    }

    private void LateUpdate()
    {
        if (trialRecorder == null)
            return;

        if (trialRecorder.IsRecording && !isRecording)
        {
            StartDemonstrationRecording();
        }
        else if (!trialRecorder.IsRecording && isRecording)
        {
            StopDemonstrationRecording("trial_recorder_stopped");
        }

        if (!isRecording)
            return;

        double now = Time.unscaledTimeAsDouble;

        if (now >= nextSampleTime)
        {
            RecordTrajectorySample(now);

            double sampleInterval = 1.0 / sampleRateHz;
            nextSampleTime += sampleInterval;

            if (nextSampleTime <= now)
                nextSampleTime = now + sampleInterval;
        }

        if (now >= nextFlushTime)
        {
            FlushWriters();
            nextFlushTime = now + flushIntervalSeconds;
        }
    }

    private void StartDemonstrationRecording()
    {
        if (!HasRequiredReferences())
        {
            Debug.LogError(
                "DEMONSTRATION RECORDING NOT STARTED | " +
                "Required references are missing."
            );

            return;
        }

        string trialDirectory =
            trialRecorder.CurrentTrialDirectory;

        if (string.IsNullOrWhiteSpace(trialDirectory))
        {
            Debug.LogError(
                "DEMONSTRATION RECORDING NOT STARTED | " +
                "Current trial directory is unavailable."
            );

            return;
        }

        try
        {
            Directory.CreateDirectory(trialDirectory);

            trajectoryFilePath =
                Path.Combine(trialDirectory, "trajectory.csv");

            eventsFilePath =
                Path.Combine(trialDirectory, "events.csv");

            string metadataPath =
                Path.Combine(
                    trialDirectory,
                    "demonstration_metadata.json"
                );

            trajectoryWriter = NewWriter(trajectoryFilePath);
            eventsWriter = NewWriter(eventsFilePath);

            writeLeftControllerColumns = recordLeftControllerPosition;
            WriteTrajectoryHeader();
            WriteEventsHeader();

            activeTrialId = trialRecorder.CurrentTrialId;
            sampleCount = 0;

            motionStartEventRecorded = false;
            taskCompleteEventRecorded = false;
            taskFailedEventRecorded = false;

            CartesianPathLengthM = 0.0;
            MaxTrajectoryGapSeconds = 0.0;

            lastTrajectorySampleTime = double.NaN;
            hasPreviousPathPoint = false;
            previousFrankaTcpBasePosition = Vector3.zero;

            recordingStartTime =
                Time.unscaledTimeAsDouble;

            nextSampleTime = recordingStartTime;
            nextFlushTime =
                recordingStartTime + flushIntervalSeconds;

            isRecording = true;

            gripperStateTracker.BeginTrial();

            WriteMetadata(metadataPath);
            WriteEvent("trial_start", "");

            // Normally motion has not started yet. This fallback preserves
            // the event if motion was confirmed during recording startup.
            if (follower.MotionStarted &&
                !double.IsNaN(follower.MotionStartTime) &&
                !double.IsInfinity(follower.MotionStartTime))
            {
                HandleMotionStartedConfirmed(
                    follower.MotionStartTime
                );
            }

            Debug.Log(
                $"DEMONSTRATION RECORDING STARTED | " +
                $"Trial={activeTrialId} | " +
                $"Rate={sampleRateHz:F1}Hz | " +
                $"File={trajectoryFilePath}"
            );
        }
        catch (Exception exception)
        {
            Debug.LogError(
                $"DEMONSTRATION RECORDING START FAILED | " +
                $"Error={exception.Message}"
            );

            CloseWriters();

            isRecording = false;
            activeTrialId = "-";
        }
    }

    private void StopDemonstrationRecording(string reason)
    {
        if (!isRecording)
            return;

        try
        {
            WriteEvent(
                "trial_end",
                $"reason={reason};samples={sampleCount}"
            );

            gripperStateTracker.EndTrial();

            FlushWriters();

            Debug.Log(
                $"DEMONSTRATION RECORDING SAVED | " +
                $"Trial={activeTrialId} | " +
                $"Samples={sampleCount} | " +
                $"File={trajectoryFilePath}"
            );
        }
        catch (Exception exception)
        {
            Debug.LogError(
                $"DEMONSTRATION RECORDING STOP FAILED | " +
                $"Error={exception.Message}"
            );
        }
        finally
        {
            CloseWriters();
            isRecording = false;
            activeTrialId = "-";
        }
    }

    public void DiscardActiveRecording()
    {
        if (!isRecording)
            return;

        try
        {
            gripperStateTracker.EndTrial();
            FlushWriters();

            Debug.Log(
                $"DEMONSTRATION RECORDING DISCARDED | " +
                $"Trial={activeTrialId} | " +
                $"Samples={sampleCount}"
            );
        }
        catch (Exception exception)
        {
            Debug.LogError(
                $"DEMONSTRATION RECORDING DISCARD FAILED | " +
                $"Error={exception.Message}"
            );
        }
        finally
        {
            CloseWriters();
            isRecording = false;
            activeTrialId = "-";
        }
    }

    private void RecordTrajectorySample(double monotonicTime)
    {
        if (trajectoryWriter == null)
            return;

        try
        {
            if (!double.IsNaN(lastTrajectorySampleTime) &&
                !double.IsInfinity(lastTrajectorySampleTime))
            {
                double sampleGap =
                    monotonicTime - lastTrajectorySampleTime;

                if (sampleGap > MaxTrajectoryGapSeconds)
                    MaxTrajectoryGapSeconds = sampleGap;
            }

            lastTrajectorySampleTime = monotonicTime;

            if (follower != null &&
                follower.MotionStarted &&
                !taskCompleteEventRecorded &&
                !taskFailedEventRecorded)
            {
                AccumulateCartesianPath();
            }

            List<object> row = new List<object>(100)
            {
                trialRecorder.ParticipantId,
                trialRecorder.TaskId,
                activeTrialId,
                trialRecorder.CurrentCondition.ToString(),
                sampleCount,
                DateTime.UtcNow.ToString("O", Inv),
                monotonicTime,
                trialRecorder.Elapsed,
                Time.frameCount
            };

            AddWorldPose(row, rightControllerAnchor);
            AddWorldPose(row, umiTCP);
            AddRelativePose(row, userWorkspace, umiTCP);
            AddWorldPose(row, ikTarget);
            AddRelativePose(row, robotBase, ikTarget);
            AddWorldPose(row, frankaTCP);
            AddRelativePose(row, robotBase, frankaTCP);

            double[] jointAngles =
                solver.GetCurrentJointAnglesRad();

            for (int i = 0; i < 7; i++)
            {
                row.Add(
                    jointAngles != null &&
                    i < jointAngles.Length
                        ? (object)jointAngles[i]
                        : null
                );
            }

            row.Add(follower.SampleStatus.ToString());
            row.Add(follower.HasFreshAcceptedSample);
            row.Add(follower.SampleSequence);
            row.Add(follower.ReferenceVersion);
            row.Add(follower.ReferenceCaptured);
            row.Add(follower.MotionStarted);

            row.Add(evaluator.CurrentState.ToString());

            row.Add(solver.SolveSequence);
            row.Add(solver.LastSolveStatus.ToString());

            row.Add(
                FiniteOrNull(
                    monotonicTime - solver.LastSolveTime
                )
            );

            bool ikResultCurrent =
                solver.LastSolveWasRealtime &&
                evaluator.HasEvaluatedSnapshot &&
                evaluator.EvaluatedSolveSequence ==
                    solver.SolveSequence &&
                solver.LastReferenceVersion ==
                    follower.ReferenceVersion &&
                solver.HasCurrentRealtimeResult;

            row.Add(ikResultCurrent);

            row.Add(
                gripperStateTracker.CurrentState.ToString()
            );

            row.Add(GetGripperTargetWidth());
            row.Add(fsrReceiver.RawValue);
            row.Add(fsrReceiver.FilteredValue);
            row.Add(fsrReceiver.ContactDetected);
            row.Add(fsrReceiver.SignalValid);
            row.Add(fsrReceiver.SensorTimestampSeconds);
            row.Add(FiniteOrNull(fsrReceiver.SensorAgeSeconds));
            row.Add(fsrReceiver.SampleSequence);
            row.Add(fsrReceiver.DroppedSampleCount);

            if (writeLeftControllerColumns)
                AddLeftControllerPose(row);

            WriteRow(trajectoryWriter, row);

            sampleCount++;
        }
        catch (Exception exception)
        {
            Debug.LogError(
                $"DEMONSTRATION SAMPLE FAILED | " +
                $"Trial={activeTrialId} | " +
                $"Sample={sampleCount} | " +
                $"Error={exception.Message}"
            );
        }
    }

    private static void AddLeftControllerPose(List<object> row)
    {
        InputDevice device = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        bool hasTrackedFlag = device.TryGetFeatureValue(
            CommonUsages.isTracked, out bool isTracked);
        bool hasTrackingState = device.TryGetFeatureValue(
            CommonUsages.trackingState, out InputTrackingState trackingState);
        bool hasPosition = device.TryGetFeatureValue(
            CommonUsages.devicePosition, out Vector3 position);
        bool hasRotation = device.TryGetFeatureValue(
            CommonUsages.deviceRotation, out Quaternion rotation);

        object x = FiniteOrNull(position.x);
        object y = FiniteOrNull(position.y);
        object z = FiniteOrNull(position.z);
        bool positionAvailable = device.isValid
            && hasPosition
            && hasTrackingState
            && (trackingState & InputTrackingState.Position) != 0
            && x != null && y != null && z != null;

        // Preserve readable positions even when the runtime marks tracking false.
        row.Add(positionAvailable);
        row.Add(device.isValid && hasTrackedFlag ? (object)isTracked : null);
        row.Add(positionAvailable ? x : null);
        row.Add(positionAvailable ? y : null);
        row.Add(positionAvailable ? z : null);

        object qx = FiniteOrNull(rotation.x);
        object qy = FiniteOrNull(rotation.y);
        object qz = FiniteOrNull(rotation.z);
        object qw = FiniteOrNull(rotation.w);
        bool rotationAvailable = device.isValid
            && hasRotation
            && hasTrackingState
            && (trackingState & InputTrackingState.Rotation) != 0
            && qx != null && qy != null && qz != null && qw != null
            && Quaternion.Dot(rotation, rotation) > 1e-12f;

        // Position and rotation availability are independent. Keep the raw
        // quaternion without smoothing or replacing missing values.
        row.Add(rotationAvailable);
        row.Add(rotationAvailable ? qx : null);
        row.Add(rotationAvailable ? qy : null);
        row.Add(rotationAvailable ? qz : null);
        row.Add(rotationAvailable ? qw : null);
    }

    private void WriteTrajectoryHeader()
    {
        var header = new List<object>
        {
            "participant_id",
            "task_id",
            "trial_id",
            "condition",
            "sample_index",
            "utc_timestamp",
            "monotonic_time_s",
            "trial_time_s",
            "unity_frame",

            "controller_world_px_m",
            "controller_world_py_m",
            "controller_world_pz_m",
            "controller_world_qx",
            "controller_world_qy",
            "controller_world_qz",
            "controller_world_qw",

            "umi_world_px_m",
            "umi_world_py_m",
            "umi_world_pz_m",
            "umi_world_qx",
            "umi_world_qy",
            "umi_world_qz",
            "umi_world_qw",

            "umi_workspace_px_m",
            "umi_workspace_py_m",
            "umi_workspace_pz_m",
            "umi_workspace_qx",
            "umi_workspace_qy",
            "umi_workspace_qz",
            "umi_workspace_qw",

            "ik_target_world_px_m",
            "ik_target_world_py_m",
            "ik_target_world_pz_m",
            "ik_target_world_qx",
            "ik_target_world_qy",
            "ik_target_world_qz",
            "ik_target_world_qw",

            "ik_target_base_px_m",
            "ik_target_base_py_m",
            "ik_target_base_pz_m",
            "ik_target_base_qx",
            "ik_target_base_qy",
            "ik_target_base_qz",
            "ik_target_base_qw",

            "franka_tcp_world_px_m",
            "franka_tcp_world_py_m",
            "franka_tcp_world_pz_m",
            "franka_tcp_world_qx",
            "franka_tcp_world_qy",
            "franka_tcp_world_qz",
            "franka_tcp_world_qw",

            "franka_tcp_base_px_m",
            "franka_tcp_base_py_m",
            "franka_tcp_base_pz_m",
            "franka_tcp_base_qx",
            "franka_tcp_base_qy",
            "franka_tcp_base_qz",
            "franka_tcp_base_qw",

            "q1_rad",
            "q2_rad",
            "q3_rad",
            "q4_rad",
            "q5_rad",
            "q6_rad",
            "q7_rad",

            "umi_sample_status",
            "umi_sample_fresh",
            "umi_sample_sequence",
            "reference_version",
            "reference_captured",
            "motion_started",

            "feasibility_state",

            "ik_solve_sequence",
            "ik_solve_status",
            "ik_result_age_s",
            "ik_result_current",

            "gripper_state",
            "gripper_target_width_m",
            "fsr_raw",
            "fsr_filtered",
            "contact_detected",
            "gripper_signal_valid",
            "gripper_sensor_timestamp_s",
            "gripper_sensor_age_s",
            "gripper_sample_sequence",
            "gripper_dropped_samples"
        };

        if (writeLeftControllerColumns)
        {
            header.Add("left_position_available");
            header.Add("left_is_tracked");
            header.Add("left_tracking_px_m");
            header.Add("left_tracking_py_m");
            header.Add("left_tracking_pz_m");
            header.Add("left_rotation_available");
            header.Add("left_tracking_qx");
            header.Add("left_tracking_qy");
            header.Add("left_tracking_qz");
            header.Add("left_tracking_qw");
        }

        WriteRow(trajectoryWriter, header);
    }

    private void WriteEventsHeader()
    {
        WriteRow(
            eventsWriter,
            new List<object>
            {
                "participant_id",
                "task_id",
                "trial_id",
                "condition",
                "event_name",
                "utc_timestamp",
                "monotonic_time_s",
                "trial_time_s",
                "unity_frame",
                "gripper_state",
                "fsr_raw",
                "fsr_filtered",
                "contact_detected",
                "gripper_signal_valid",
                "gripper_sensor_timestamp_s",
                "gripper_sample_sequence",
                "details"
            }
        );
    }

    private void WriteEvent(
        string eventName,
        string details
    )
    {
        WriteEventAt(
            eventName,
            details,
            Time.unscaledTimeAsDouble
        );
    }

    private void WriteEventAt(
        string eventName,
        string details,
        double eventTime
    )
    {
        if (!isRecording || eventsWriter == null)
            return;

        if (double.IsNaN(eventTime) ||
            double.IsInfinity(eventTime))
        {
            eventTime = Time.unscaledTimeAsDouble;
        }

        double trialTime =
            eventName == "trial_start"
                ? 0.0
                : Math.Max(
                    0.0,
                    eventTime - recordingStartTime
                );

        WriteRow(
            eventsWriter,
            new List<object>
            {
            trialRecorder.ParticipantId,
            trialRecorder.TaskId,
            activeTrialId,
            trialRecorder.CurrentCondition.ToString(),
            eventName,

            // UTC is the time at which the event row is written.
            DateTime.UtcNow.ToString("O", Inv),

            // This is the authoritative event time.
            eventTime,
            trialTime,
            Time.frameCount,

            gripperStateTracker.CurrentState.ToString(),
            fsrReceiver.RawValue,
            fsrReceiver.FilteredValue,
            fsrReceiver.ContactDetected,
            fsrReceiver.SignalValid,
            fsrReceiver.SensorTimestampSeconds,
            fsrReceiver.SampleSequence,
            details ?? ""
            }
        );

        eventsWriter.Flush();
    }

    private void HandleMotionStartedConfirmed(
    double motionStartTime
)
    {
        if (!isRecording ||
            motionStartEventRecorded)
        {
            return;
        }

        motionStartEventRecorded = true;

        WriteEventAt(
            "motion_start",
            "definition=motion_confirmed_after_stable_threshold",
            motionStartTime
        );
    }

    public void RecordTaskComplete(
        double taskCompleteTime,
        string details
    )
    {
        if (!isRecording ||
            taskCompleteEventRecorded ||
            taskFailedEventRecorded)
            return;

        if (follower != null && follower.MotionStarted)
            AccumulateCartesianPath();

        taskCompleteEventRecorded = true;

        WriteEventAt(
            "task_complete",
            details ?? "",
            taskCompleteTime
        );
    }

    public void RecordTaskFailed(
        double taskFailedTime,
        string details
    )
    {
        if (!isRecording ||
            taskCompleteEventRecorded ||
            taskFailedEventRecorded)
        {
            return;
        }

        if (follower != null && follower.MotionStarted)
            AccumulateCartesianPath();

        taskFailedEventRecorded = true;

        WriteEventAt(
            "task_failed",
            details ?? "",
            taskFailedTime
        );
    }

    private void HandleGraspDetected()
    {
        WriteEvent("grasp_detected", "");
    }

    private void HandleReleaseDetected()
    {
        WriteEvent("release_detected", "");
    }

    private void HandleSignalLost()
    {
        WriteEvent("gripper_signal_lost", "");
    }

    private void HandleSignalRestored()
    {
        WriteEvent("gripper_signal_restored", "");
    }

    private void SubscribeToFollowerEvents()
    {
        if (follower != null)
        {
            follower.MotionStartedConfirmed +=
                HandleMotionStartedConfirmed;
        }
    }

    private void UnsubscribeFromFollowerEvents()
    {
        if (follower != null)
        {
            follower.MotionStartedConfirmed -=
                HandleMotionStartedConfirmed;
        }
    }

    private void SubscribeToGripperEvents()
    {
        if (gripperStateTracker != null)
        {
            gripperStateTracker.GraspDetected +=
                HandleGraspDetected;

            gripperStateTracker.ReleaseDetected +=
                HandleReleaseDetected;
        }

        if (fsrReceiver != null)
        {
            fsrReceiver.SignalLost += HandleSignalLost;
            fsrReceiver.SignalRestored += HandleSignalRestored;
        }
    }

    private void UnsubscribeFromGripperEvents()
    {
        if (gripperStateTracker != null)
        {
            gripperStateTracker.GraspDetected -=
                HandleGraspDetected;

            gripperStateTracker.ReleaseDetected -=
                HandleReleaseDetected;
        }

        if (fsrReceiver != null)
        {
            fsrReceiver.SignalLost -= HandleSignalLost;
            fsrReceiver.SignalRestored -= HandleSignalRestored;
        }
    }


    private void AccumulateCartesianPath()
    {
        if (robotBase == null || frankaTCP == null)
            return;

        Vector3 currentPosition =
            robotBase.InverseTransformPoint(
                frankaTCP.position
            );

        if (hasPreviousPathPoint)
        {
            CartesianPathLengthM +=
                Vector3.Distance(
                    previousFrankaTcpBasePosition,
                    currentPosition
                );
        }

        previousFrankaTcpBasePosition = currentPosition;
        hasPreviousPathPoint = true;
    }

    private object GetGripperTargetWidth()
    {
        switch (gripperStateTracker.CurrentState)
        {
            case GripperStateTracker.GripperState.Open:
            case GripperStateTracker.GripperState.Released:
                return openWidthM;

            case GripperStateTracker.GripperState.HoldingObject:
                return holdingWidthM;

            default:
                return null;
        }
    }

    private void WriteMetadata(string metadataPath)
    {
        DemonstrationMetadata metadata =
            new DemonstrationMetadata
            {
                schemaVersion = writeLeftControllerColumns
                    ? "demonstration-v4-left-pose"
                    : "demonstration-v3",
                participantId = trialRecorder.ParticipantId,
                taskId = trialRecorder.TaskId,
                trialId = activeTrialId,
                condition =
                    trialRecorder.CurrentCondition.ToString(),
                startedUtc =
                    DateTime.UtcNow.ToString("O", Inv),
                unityVersion = Application.unityVersion,
                platform = Application.platform.ToString(),
                scene =
                    UnityEngine.SceneManagement.SceneManager
                        .GetActiveScene()
                        .path,
                requestedSampleRateHz = sampleRateHz,
                requestedIkRateHz =
                    solver.RequestedIkUpdateRateHz,
                openWidthM = openWidthM,
                holdingWidthM = holdingWidthM,
                coordinateConvention =
                    "Positions are metres. Rotations are quaternions in xyzw order. " +
                    "Base-frame positions assume robotBase lossyScale is one.",
                controllerPath =
                    GetObjectPath(rightControllerAnchor),
                umiTCPPath = GetObjectPath(umiTCP),
                userWorkspacePath =
                    GetObjectPath(userWorkspace),
                ikTargetPath = GetObjectPath(ikTarget),
                frankaTCPPath = GetObjectPath(frankaTCP),
                robotBasePath = GetObjectPath(robotBase),
                leftControllerPoseRecorded = writeLeftControllerColumns,
                leftControllerPoseConvention = writeLeftControllerColumns
                    ? "LeftHand devicePosition and deviceRotation: raw OpenXR grip pose " +
                      "in Unity XR tracking-space coordinates. Position units: metres. " +
                      "Quaternion order: xyzw. Position and rotation availability are " +
                      "independent; readable values may be retained while isTracked is false. " +
                      "No shell-centre offset or robot-frame conversion has been applied."
                    : ""
            };

        File.WriteAllText(
            metadataPath,
            JsonUtility.ToJson(metadata, true),
            new UTF8Encoding(false)
        );
    }

    private bool HasRequiredReferences()
    {
        return
            trialRecorder != null &&
            solver != null &&
            evaluator != null &&
            follower != null &&
            fsrReceiver != null &&
            gripperStateTracker != null &&
            rightControllerAnchor != null &&
            umiTCP != null &&
            userWorkspace != null &&
            ikTarget != null &&
            frankaTCP != null &&
            robotBase != null;
    }

    private static void AddWorldPose(
        List<object> row,
        Transform target
    )
    {
        if (target == null)
        {
            AddEmptyPose(row);
            return;
        }

        AddPose(row, target.position, target.rotation);
    }

    private static void AddRelativePose(
        List<object> row,
        Transform frame,
        Transform target
    )
    {
        if (frame == null || target == null)
        {
            AddEmptyPose(row);
            return;
        }

        Vector3 position =
            frame.InverseTransformPoint(target.position);

        Quaternion rotation =
            Quaternion.Inverse(frame.rotation) *
            target.rotation;

        AddPose(row, position, rotation);
    }

    private static void AddPose(
        List<object> row,
        Vector3 position,
        Quaternion rotation
    )
    {
        row.Add(position.x);
        row.Add(position.y);
        row.Add(position.z);
        row.Add(rotation.x);
        row.Add(rotation.y);
        row.Add(rotation.z);
        row.Add(rotation.w);
    }

    private static void AddEmptyPose(List<object> row)
    {
        for (int i = 0; i < 7; i++)
            row.Add(null);
    }

    private static object FiniteOrNull(double value)
    {
        return double.IsNaN(value) ||
               double.IsInfinity(value)
            ? null
            : (object)value;
    }

    private static StreamWriter NewWriter(string path)
    {
        return new StreamWriter(
            path,
            false,
            new UTF8Encoding(false)
        );
    }

    private static void WriteRow(
        StreamWriter writer,
        List<object> values
    )
    {
        if (writer == null)
            return;

        StringBuilder line = new StringBuilder();

        for (int i = 0; i < values.Count; i++)
        {
            if (i > 0)
                line.Append(',');

            line.Append(ToCsvValue(values[i]));
        }

        writer.WriteLine(line.ToString());
    }

    private static string ToCsvValue(object value)
    {
        if (value == null)
            return "";

        string text;

        if (value is bool)
        {
            text = (bool)value ? "true" : "false";
        }
        else if (value is IFormattable)
        {
            text = ((IFormattable)value).ToString(
                null,
                Inv
            );
        }
        else
        {
            text = value.ToString();
        }

        if (text.Contains("\""))
            text = text.Replace("\"", "\"\"");

        if (text.Contains(",") ||
            text.Contains("\"") ||
            text.Contains("\n") ||
            text.Contains("\r"))
        {
            text = "\"" + text + "\"";
        }

        return text;
    }

    private void FlushWriters()
    {
        trajectoryWriter?.Flush();
        eventsWriter?.Flush();
    }

    private void CloseWriters()
    {
        if (trajectoryWriter != null)
        {
            trajectoryWriter.Flush();
            trajectoryWriter.Dispose();
            trajectoryWriter = null;
        }

        if (eventsWriter != null)
        {
            eventsWriter.Flush();
            eventsWriter.Dispose();
            eventsWriter = null;
        }
    }

    private static string GetObjectPath(Transform target)
    {
        if (target == null)
            return "Not assigned";

        string path = target.name;

        while (target.parent != null)
        {
            target = target.parent;
            path = target.name + "/" + path;
        }

        return path;
    }

    private void OnApplicationQuit()
    {
        if (isRecording)
            StopDemonstrationRecording("application_quit");
    }

    private void OnValidate()
    {
        sampleRateHz = Mathf.Max(1f, sampleRateHz);
        flushIntervalSeconds =
            Mathf.Max(0.1f, flushIntervalSeconds);
        openWidthM = Mathf.Max(0f, openWidthM);
        holdingWidthM = Mathf.Max(0f, holdingWidthM);
    }
}
