using System;
using UnityEditor;
using UnityEngine;

#if UNITY_EDITOR_WIN
using System.Runtime.InteropServices;
#endif

public class ARTestControlPanel : EditorWindow
{
    [SerializeField] private WorkspaceControllerCalibration calibration;
    [SerializeField] private UMITargetFollower follower;
    [SerializeField] private FrankaDLSController solver;
    [SerializeField] private FrankaTrialRecorder recorder;
    [SerializeField] private FrankaOutlineWarning outlineWarning;
    [SerializeField] private FSRSerialReceiver fsrReceiver;
    [SerializeField] private GripperStateTracker gripperStateTracker;

    [SerializeField] private bool hotkeys = true;
    [SerializeField] private bool sounds = true;
    [SerializeField] private int countdownSeconds = 0;
    [SerializeField, Min(0f)]
    private float recordingWarmupSeconds = 1.5f;
    [SerializeField, Min(0.1f)]
    private float maximumFsrAgeSeconds = 0.5f;
    [SerializeField] private string taskFailureReason = "Task not completed";
    [SerializeField] private string abortReason = "Tracking or device issue";

    private enum Phase
    {
        Idle,
        CalCountdown,
        Calibrating,
        TrialCountdown,
        Starting,
        RecordingWarmup,
        Recording,
        Ending,
        Fault
    }

    private Phase phase;
    private double deadline;
    private int lastCount = -1;
    private ulong observedSavedSequence;
    private ulong observedDiscardedSequence;
    private Vector2 scroll;
    private string message = "Calibrate once [1], then repeat [2] -> [3] or [4].";
    private readonly bool[] wasDown = new bool[7];
    private bool armed;
    private bool fsrFaultDuringTrial;
    private bool fsrFaultReported;

    private static readonly int[] Keys =
    {
        0x31, 0x32, 0x33, 0x34, 0x35, 0x52, 0x1B
    };

#if UNITY_EDITOR_WIN
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(
        IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool MessageBeep(uint type);

    private static readonly uint ProcessId =
        (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
#endif

    private bool Running =>
        EditorApplication.isPlaying &&
        !EditorApplication.isPaused &&
        !EditorApplication.isCompiling;

    private bool Preparing =>
        phase == Phase.CalCountdown ||
        phase == Phase.Calibrating ||
        phase == Phase.TrialCountdown ||
        phase == Phase.Starting;

    private bool Idle =>
        phase == Phase.Idle &&
        (recorder == null || !recorder.Busy) &&
        (calibration == null || !calibration.CalibrationInProgress);

    [MenuItem("Tools/AR Test Control Panel")]
    public static void OpenWindow()
    {
        var window = GetWindow<ARTestControlPanel>("AR Test Control");
        window.minSize = new Vector2(460, 650);
        window.FindReferences();
    }

    private void OnEnable()
    {
        FindReferences();

        observedSavedSequence =
            recorder != null ? recorder.SavedSequence : 0;

        observedDiscardedSequence =
            recorder != null ? recorder.DiscardedSequence : 0;

        phase = recorder != null && recorder.IsRecording
            ? Phase.Recording
            : Phase.Idle;

        armed = false;

        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;

        EditorApplication.playModeStateChanged -= PlayChanged;
        EditorApplication.playModeStateChanged += PlayChanged;
    }

    private void OnDisable()
    {
        EditorApplication.update -= Tick;
        EditorApplication.playModeStateChanged -= PlayChanged;

        if (Preparing &&
            (recorder == null || !recorder.IsRecording))
        {
            CancelPreparation();
        }
    }

    private void PlayChanged(PlayModeStateChange state)
    {
        if (Preparing &&
            (recorder == null || !recorder.IsRecording))
        {
            CancelPreparation();
        }

        armed = false;

        if (state == PlayModeStateChange.EnteredPlayMode ||
            state == PlayModeStateChange.EnteredEditMode)
        {
            FindReferences();

            observedSavedSequence =
                recorder != null ? recorder.SavedSequence : 0;

            observedDiscardedSequence =
                recorder != null ? recorder.DiscardedSequence : 0;

            phase = recorder != null && recorder.IsRecording
                ? Phase.Recording
                : Phase.Idle;
        }

        Repaint();
    }

    private void FindReferences()
    {
        if (calibration == null)
        {
            calibration =
                UnityEngine.Object.FindFirstObjectByType<
                    WorkspaceControllerCalibration>();
        }

        if (follower == null)
        {
            follower =
                UnityEngine.Object.FindFirstObjectByType<
                    UMITargetFollower>();
        }

        if (solver == null)
        {
            solver =
                UnityEngine.Object.FindFirstObjectByType<
                    FrankaDLSController>();
        }

        if (recorder == null)
        {
            recorder =
                UnityEngine.Object.FindFirstObjectByType<
                    FrankaTrialRecorder>();
        }

        if (outlineWarning == null)
        {
            outlineWarning =
                UnityEngine.Object.FindFirstObjectByType<
                    FrankaOutlineWarning>(FindObjectsInactive.Include);
        }

        if (fsrReceiver == null)
        {
            fsrReceiver =
                UnityEngine.Object.FindFirstObjectByType<
                    FSRSerialReceiver>();
        }

        if (gripperStateTracker == null)
        {
            gripperStateTracker =
                UnityEngine.Object.FindFirstObjectByType<
                    GripperStateTracker>();
        }

        SyncConditionVisuals();
    }

    private bool TryGetFsrProblem(
        bool requireOpen,
        out string problem)
    {
        problem = "";

        if (fsrReceiver == null ||
            !fsrReceiver.isActiveAndEnabled)
        {
            problem = "Assign and enable the FSR Receiver.";
            return true;
        }

        if (gripperStateTracker == null ||
            !gripperStateTracker.isActiveAndEnabled)
        {
            problem = "Assign and enable the Gripper State Tracker.";
            return true;
        }

        if (!fsrReceiver.IsConnected)
        {
            problem = "FSR UDP receiver is not connected.";
            return true;
        }

        if (!fsrReceiver.SignalValid ||
            fsrReceiver.SampleSequence < 0)
        {
            problem =
                "No valid FSR samples are arriving. Check the BLE-to-UDP bridge.";
            return true;
        }

        if (fsrReceiver.SensorAgeSeconds > maximumFsrAgeSeconds)
        {
            problem =
                "FSR data is stale (" +
                fsrReceiver.SensorAgeSeconds.ToString("F2") + " s).";
            return true;
        }

        if (requireOpen && fsrReceiver.ContactDetected)
        {
            problem =
                "Release the object before starting; FSR contact is already active.";
            return true;
        }

        return false;
    }

    private void SyncConditionVisuals()
    {
        if (recorder == null || outlineWarning == null)
            return;

        bool noAR = recorder.CurrentCondition ==
            FrankaTrialRecorder.Condition.NoAR;

        if (!outlineWarning.gameObject.activeInHierarchy)
            return;

        if (!outlineWarning.enabled)
            outlineWarning.enabled = true;

        outlineWarning.SetNoARMode(noAR);
    }

    private bool SetIK(bool enabled)
    {
        if (solver == null)
            return false;

        var data = new SerializedObject(solver);
        var property = data.FindProperty("enableRealtimeIK");

        if (property == null)
            return false;

        property.boolValue = enabled;
        data.ApplyModifiedPropertiesWithoutUndo();
        return true;
    }

    private bool GetIK()
    {
        if (solver == null)
            return false;

        var property = new SerializedObject(solver)
            .FindProperty("enableRealtimeIK");

        return property != null && property.boolValue;
    }

    private void Tell(string text, bool error = false)
    {
        message = text;

        if (error)
            Debug.LogWarning("TRIAL PANEL | " + text);
        else
            Debug.Log("TRIAL PANEL | " + text);

        Tone(error ? 0x10u : 0x40u);
        Repaint();
    }

    private void Fault(string text)
    {
        if (recorder != null)
            recorder.CancelPendingStart();

        if (calibration != null)
            calibration.CancelCalibration();

        if (recorder == null || !recorder.IsRecording)
            SetIK(false);

        phase = Phase.Fault;
        Tell(text, true);
    }

    private bool ValidatePreparation(bool requireFsr)
    {
        FindReferences();

        if (!Running || !Idle)
        {
            Tell(
                "Use this action while Play is running and no trial is active.",
                true);
            return false;
        }

        if (calibration == null || follower == null ||
            solver == null || recorder == null ||
            !calibration.isActiveAndEnabled ||
            !follower.isActiveAndEnabled ||
            !solver.isActiveAndEnabled ||
            !recorder.isActiveAndEnabled)
        {
            Tell("Assign and enable the four core trial components.", true);
            return false;
        }

        if (requireFsr &&
            TryGetFsrProblem(true, out string fsrProblem))
        {
            Tell(fsrProblem, true);
            return false;
        }

        if (recorder.Status ==
            FrankaTrialRecorder.RecordingStatus.Error)
        {
            Fault(recorder.LastMessage);
            return false;
        }

        if (recorder.Solver != solver ||
            recorder.Follower != follower)
        {
            Tell(
                "Panel and Recorder must reference the same Solver and Follower.",
                true);
            return false;
        }

        return true;
    }

    private void Schedule(bool calibrate)
    {
        if (!ValidatePreparation(!calibrate))
            return;

        if (!calibrate && !calibration.WorkspaceCalibrated)
        {
            Tell("Calibrate workspace first [1].", true);
            return;
        }

        if (!SetIK(false))
        {
            Fault("Cannot access enableRealtimeIK on the Solver.");
            return;
        }

        phase = calibrate
            ? Phase.CalCountdown
            : Phase.TrialCountdown;

        deadline = EditorApplication.timeSinceStartup +
            Mathf.Clamp(countdownSeconds, 0, 10);

        lastCount = -1;
    }

    private void ExecutePreparation()
    {
        if (calibration == null || follower == null ||
            solver == null || recorder == null ||
            !calibration.isActiveAndEnabled ||
            !follower.isActiveAndEnabled ||
            !solver.isActiveAndEnabled ||
            !recorder.isActiveAndEnabled ||
            recorder.Busy)
        {
            Fault(
                "Preparation references changed or another trial was started.");
            return;
        }

        if (!SetIK(false))
        {
            Fault("Cannot stop IK before preparation.");
            return;
        }

        if (phase == Phase.CalCountdown)
        {
            follower.ResetForNewReference();
            calibration.CalibrateWorkspace();

            if (!calibration.CalibrationInProgress)
            {
                Fault(calibration.LastCalibrationMessage);
                return;
            }

            phase = Phase.Calibrating;
            deadline = EditorApplication.timeSinceStartup +
                calibration.CalibrationSampleTime + 5;

            message =
                "Sampling calibration. Keep still and look forward.";

            Tone(0);
            return;
        }

        if (!calibration.WorkspaceCalibrated)
        {
            Fault("Workspace calibration was cleared.");
            return;
        }

        if (TryGetFsrProblem(true, out string fsrProblem))
        {
            Fault("FSR preflight failed: " + fsrProblem);
            return;
        }

        if (recorder.Solver != solver ||
            recorder.Follower != follower)
        {
            Fault("Recorder references changed during the countdown.");
            return;
        }

        ulong before = follower.ReferenceVersion;
        follower.CaptureReference();

        if (!follower.ReferenceCaptured ||
            follower.ReferenceVersion == before)
        {
            Fault(
                "Capture failed. Recording and IK were not started.");
            return;
        }

        if (!SetIK(true))
        {
            Fault("Capture succeeded but IK could not be enabled.");
            return;
        }

        recorder.SetPreparationMetadata(BuildPreparationJson());
        recorder.StartTrial();

        fsrFaultDuringTrial = false;
        fsrFaultReported = false;

        phase = Phase.Starting;
        deadline = EditorApplication.timeSinceStartup + 5;
        message =
            "Checking recording readiness. Wait for the start sound.";
    }

    private void EndTrial(FrankaTrialRecorder.Outcome outcome)
    {
        if (!Running || recorder == null ||
            !recorder.IsRecording || phase == Phase.Ending)
        {
            Tell("No active trial to end, or Play is paused.", true);
            return;
        }

        if (outcome != FrankaTrialRecorder.Outcome.TechnicalAbort &&
            phase != Phase.Recording)
        {
            Tell(
                "Wait for the BEGIN TASK confirmation before ending the rollout.",
                true);
            return;
        }

        if (outcome == FrankaTrialRecorder.Outcome.Success)
        {
            if (fsrFaultDuringTrial)
            {
                Tell(
                    "Cannot save: the FSR signal was invalid during this trial. " +
                    "Use [5] to mark a technical abort.",
                    true);
                return;
            }

            if (TryGetFsrProblem(false, out string fsrProblem))
            {
                Tell("Cannot save: " + fsrProblem, true);
                return;
            }

            if (!gripperStateTracker.GraspDetectedThisTrial)
            {
                Tell(
                    "Cannot save: no grasp event was detected in this trial.",
                    true);
                return;
            }

            if (!gripperStateTracker.ReleaseDetectedThisTrial ||
                gripperStateTracker.CurrentState !=
                    GripperStateTracker.GripperState.Released ||
                fsrReceiver.ContactDetected)
            {
                Tell(
                    "Cannot save: a completed release is required and FSR contact " +
                    "must be inactive.",
                    true);
                return;
            }

        }

        switch (outcome)
        {
            case FrankaTrialRecorder.Outcome.Success:
                recorder.CompleteTrial();
                break;

            case FrankaTrialRecorder.Outcome.TaskFailure:
                recorder.FailTrial(taskFailureReason);
                break;

            default:
                recorder.AbortTrial(abortReason);
                break;
        }

        phase = Phase.Ending;
        message = outcome == FrankaTrialRecorder.Outcome.TechnicalAbort
            ? "Deleting technical-abort files... Robot reset will follow."
            : "Saving rollout outcome and files... Robot reset will follow.";
    }

    private bool ResetRobot()
    {
        if (!EditorApplication.isPlaying ||
            solver == null ||
            (recorder != null && recorder.Busy))
        {
            return false;
        }

        if (!SetIK(false))
            return false;

        solver.ResetFrankaToInitialPose();

        if (follower != null && follower.ReferenceCaptured)
            follower.ResetForNewReference();

        return true;
    }

    private void CancelPreparation()
    {
        if (!Preparing)
            return;

        if (recorder != null && recorder.IsRecording)
        {
            phase = Phase.RecordingWarmup;
            deadline = EditorApplication.timeSinceStartup +
                Mathf.Max(0f, recordingWarmupSeconds);
            message =
                "Recording has already started. Keep the UMI still until " +
                "the BEGIN TASK confirmation.";
            return;
        }

        if (recorder != null)
            recorder.CancelPendingStart();

        if (calibration != null)
            calibration.CancelCalibration();

        SetIK(false);
        phase = Phase.Idle;

        Tell("Preparation cancelled. No trial is recording; IK is off.");
    }

    private void Tick()
    {
        PollKeyboard();
        SyncConditionVisuals();

        if (!EditorApplication.isPlaying)
            return;

        bool trialRunning = recorder != null && recorder.IsRecording;

        if (trialRunning &&
            phase == Phase.Recording &&
            (fsrReceiver == null ||
             !fsrReceiver.SignalValid ||
             fsrReceiver.SensorAgeSeconds > maximumFsrAgeSeconds))
        {
            fsrFaultDuringTrial = true;

            if (!fsrFaultReported)
            {
                fsrFaultReported = true;
                Tell(
                    "FSR signal became invalid. This trial must be discarded.",
                    true);
            }
        }

        if (recorder != null &&
            recorder.Status ==
                FrankaTrialRecorder.RecordingStatus.Error)
        {
            if (phase != Phase.Fault)
                Fault(recorder.LastMessage);

            Repaint();
            return;
        }

        if (recorder != null &&
            recorder.SavedSequence != observedSavedSequence)
        {
            observedSavedSequence = recorder.SavedSequence;

            bool reset = ResetRobot();
            phase = reset ? Phase.Idle : Phase.Fault;

            Tell(
                recorder.LastSavedTrialId + " saved: " +
                recorder.LastSavedOutcome +
                (reset
                    ? ". Franka reset. Return the object, then press 2."
                    : ". Save succeeded, but robot reset failed; check references."),
                !reset);
        }

        if (recorder != null &&
            recorder.DiscardedSequence != observedDiscardedSequence)
        {
            observedDiscardedSequence = recorder.DiscardedSequence;

            bool reset = ResetRobot();
            phase = reset ? Phase.Idle : Phase.Fault;

            Tell(
                recorder.LastDiscardedTrialId + " discarded" +
                (reset
                    ? ". Franka reset. Return the object, then press 2."
                    : ". Files were deleted, but robot reset failed; check references."),
                !reset);
        }

        if (phase == Phase.Starting &&
            recorder != null && recorder.IsRecording)
        {
            phase = Phase.RecordingWarmup;
            deadline = EditorApplication.timeSinceStartup +
                Mathf.Max(0f, recordingWarmupSeconds);

            message =
                "RECORDING " + recorder.CurrentTrialId + " / " +
                recorder.CurrentCondition +
                ". Keep the UMI still while video recording stabilizes.";

            if (recordingWarmupSeconds <= 0f)
                ConfirmTaskStart();
        }

        if (phase == Phase.RecordingWarmup)
        {
            if (recorder == null || !recorder.IsRecording)
            {
                Fault("Recording stopped during the warm-up period.");
                return;
            }

            if (EditorApplication.timeSinceStartup >= deadline)
                ConfirmTaskStart();
        }

        if (Preparing && (!Running || !UnityForeground()))
        {
            CancelPreparation();
            return;
        }

        if (phase == Phase.CalCountdown ||
            phase == Phase.TrialCountdown)
        {
            double left = deadline - EditorApplication.timeSinceStartup;

            if (left <= 0)
            {
                try
                {
                    ExecutePreparation();
                }
                catch (Exception e)
                {
                    Fault("Preparation failed: " + e.Message);
                }
            }
            else
            {
                int count = (int)Math.Ceiling(left);

                if (count != lastCount)
                {
                    lastCount = count;
                    message =
                        (phase == Phase.CalCountdown
                            ? "Calibrate"
                            : "Capture + IK + Recording") +
                        " in " + count + "... [Esc cancels]";

                    Tone(0);
                }
            }
        }
        else if (phase == Phase.Calibrating)
        {
            if (calibration == null)
            {
                Fault("Calibration component disappeared.");
            }
            else if (!calibration.CalibrationInProgress)
            {
                if (calibration.LastCalibrationSucceeded)
                {
                    phase = Phase.Idle;
                    Tell(
                        "Workspace calibrated. Prepare the task, then press 2.");
                }
                else
                {
                    Fault(calibration.LastCalibrationMessage);
                }
            }
            else if (EditorApplication.timeSinceStartup > deadline)
            {
                Fault("Calibration timed out.");
            }
        }
        else if (phase == Phase.Starting)
        {
            if (recorder == null ||
                !recorder.isActiveAndEnabled ||
                !recorder.Busy)
            {
                Fault(
                    "Recording did not start. Check Recorder status and Console.");
            }
            else if (EditorApplication.timeSinceStartup > deadline)
            {
                Fault(
                    "Recording start timed out. IK stopped; no start was confirmed.");
            }
        }

        Repaint();
    }

    private void ConfirmTaskStart()
    {
        phase = Phase.Recording;

        if (recorder != null &&
            recorder.CurrentCondition ==
                FrankaTrialRecorder.Condition.NoAR &&
            outlineWarning != null)
        {
            outlineWarning.ShowNoARStartConfirmation(
                GetIK() && follower != null &&
                follower.ReferenceCaptured);
        }

        Tell(
            "BEGIN TASK | RECORDING " + recorder.CurrentTrialId + " / " +
            recorder.CurrentCondition + ".");
    }

    private bool KeyboardContext()
    {
        if (!hotkeys ||
            !EditorApplication.isPlaying ||
            !UnityForeground() ||
            EditorGUIUtility.editingTextField)
        {
            return false;
        }

        var window = focusedWindow;

        return window != null &&
            (window == this ||
             window is SceneView ||
             window.GetType().FullName == "UnityEditor.GameView");
    }

    private void PollKeyboard()
    {
#if UNITY_EDITOR_WIN
        if (!KeyboardContext())
        {
            armed = false;
            return;
        }

        int pressed = -1;
        bool any = false;

        for (int i = 0; i < Keys.Length; i++)
        {
            bool down = GetAsyncKeyState(Keys[i]) < 0;

            if (down && !wasDown[i])
                pressed = i;

            wasDown[i] = down;
            any |= down;
        }

        if (!armed)
        {
            if (!any)
                armed = true;

            return;
        }

        if (pressed < 0 ||
            GetAsyncKeyState(0x11) < 0 ||
            GetAsyncKeyState(0x12) < 0 ||
            GetAsyncKeyState(0x5B) < 0 ||
            GetAsyncKeyState(0x5C) < 0)
        {
            return;
        }

        bool shift = GetAsyncKeyState(0x10) < 0;

        if (pressed == 6)
        {
            CancelPreparation();
        }
        else if (!shift && pressed == 2)
        {
            EndTrial(FrankaTrialRecorder.Outcome.Success);
        }
        else if (!shift && pressed == 3)
        {
            EndTrial(FrankaTrialRecorder.Outcome.TaskFailure);
        }
        else if (!shift && pressed == 4)
        {
            EndTrial(FrankaTrialRecorder.Outcome.TechnicalAbort);
        }
        else if (shift && pressed == 5 && Idle && Running)
        {
            if (ResetRobot())
                Tell("Franka reset. Press 2 when ready.");
        }
        else if (!shift && pressed == 0)
        {
            Schedule(true);
        }
        else if (!shift && pressed == 1)
        {
            Schedule(false);
        }
#endif
    }

    private static bool UnityForeground()
    {
#if UNITY_EDITOR_WIN
        GetWindowThreadProcessId(
            GetForegroundWindow(), out uint id);

        return id == ProcessId;
#else
        return UnityEditorInternal.InternalEditorUtility
            .isApplicationActive;
#endif
    }

    private void Tone(uint type)
    {
#if UNITY_EDITOR_WIN
        if (sounds)
            MessageBeep(type);
#endif
    }

    [Serializable]
    private class Preparation
    {
        public string capturedUtc;
        public string calibrationSettingsJson;
        public string positionSource;
        public string headingSource;
        public bool hasWorkspacePose;
        public Vector3 workspaceWorldPosition;
        public Quaternion workspaceWorldRotation;
        public float recordingWarmupSeconds;
        public float maximumFsrAgeSeconds;
        public bool fsrSignalValid;
        public bool fsrContactDetected;
        public long fsrSampleSequence;
        public double fsrSensorTimestampSeconds;
        public double fsrSensorAgeSeconds;
        public string meaning =
            "Workspace pose, panel timing and FSR preflight state at trial " +
            "preparation; not raw calibration samples.";
    }

    private string BuildPreparationJson()
    {
        var property = new SerializedObject(calibration)
            .FindProperty("userWorkspace");

        var workspace = property != null
            ? property.objectReferenceValue as Transform
            : null;

        return JsonUtility.ToJson(new Preparation
        {
            capturedUtc = DateTime.UtcNow.ToString("O"),
            calibrationSettingsJson =
                JsonUtility.ToJson(calibration, true),
            positionSource = ObjectPath(calibration.PositionSource),
            headingSource = ObjectPath(calibration.HeadingSource),
            hasWorkspacePose = workspace != null,
            workspaceWorldPosition = workspace != null
                ? workspace.position
                : Vector3.zero,
            workspaceWorldRotation = workspace != null
                ? workspace.rotation
                : Quaternion.identity,
            recordingWarmupSeconds = this.recordingWarmupSeconds,
            maximumFsrAgeSeconds = this.maximumFsrAgeSeconds,
            fsrSignalValid = fsrReceiver != null &&
                fsrReceiver.SignalValid,
            fsrContactDetected = fsrReceiver != null &&
                fsrReceiver.ContactDetected,
            fsrSampleSequence = fsrReceiver != null
                ? fsrReceiver.SampleSequence
                : -1,
            fsrSensorTimestampSeconds = fsrReceiver != null
                ? fsrReceiver.SensorTimestampSeconds
                : -1.0,
            fsrSensorAgeSeconds = fsrReceiver != null
                ? fsrReceiver.SensorAgeSeconds
                : -1.0
        }, true);
    }

    private static string ObjectPath(Transform target)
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

    private void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);

        GUILayout.Label(
            "AR TRIAL CONTROL PANEL",
            EditorStyles.boldLabel);

        EditorGUILayout.HelpBox(
            message,
            phase == Phase.Fault
                ? MessageType.Warning
                : MessageType.Info);

        using (new EditorGUI.DisabledScope(
            (!Idle && phase != Phase.Fault) ||
            (recorder != null && recorder.Busy)))
        {
            calibration =
                (WorkspaceControllerCalibration)
                EditorGUILayout.ObjectField(
                    "Workspace Calibration",
                    calibration,
                    typeof(WorkspaceControllerCalibration),
                    true);

            follower =
                (UMITargetFollower)
                EditorGUILayout.ObjectField(
                    "UMI Follower",
                    follower,
                    typeof(UMITargetFollower),
                    true);

            solver =
                (FrankaDLSController)
                EditorGUILayout.ObjectField(
                    "IK Solver",
                    solver,
                    typeof(FrankaDLSController),
                    true);

            recorder =
                (FrankaTrialRecorder)
                EditorGUILayout.ObjectField(
                    "Trial Recorder",
                    recorder,
                    typeof(FrankaTrialRecorder),
                    true);

            outlineWarning =
                (FrankaOutlineWarning)
                EditorGUILayout.ObjectField(
                    "Trial Visual Feedback",
                    outlineWarning,
                    typeof(FrankaOutlineWarning),
                    true);

            fsrReceiver =
                (FSRSerialReceiver)
                EditorGUILayout.ObjectField(
                    "FSR Receiver",
                    fsrReceiver,
                    typeof(FSRSerialReceiver),
                    true);

            gripperStateTracker =
                (GripperStateTracker)
                EditorGUILayout.ObjectField(
                    "Gripper State Tracker",
                    gripperStateTracker,
                    typeof(GripperStateTracker),
                    true);

            if (GUILayout.Button("Find Missing References"))
                FindReferences();
        }

        hotkeys = EditorGUILayout.Toggle("Enable Hotkeys", hotkeys);
        sounds = EditorGUILayout.Toggle("Windows System Sounds", sounds);

        using (new EditorGUI.DisabledScope(!Idle))
        {
            countdownSeconds = EditorGUILayout.IntSlider(
                "Countdown Seconds",
                countdownSeconds,
                0,
                10);

            recordingWarmupSeconds = EditorGUILayout.Slider(
                "Recording Warm-up Seconds",
                recordingWarmupSeconds,
                0f,
                5f);

            maximumFsrAgeSeconds = EditorGUILayout.Slider(
                "Maximum FSR Age Seconds",
                maximumFsrAgeSeconds,
                0.1f,
                2f);
        }

        EditorGUILayout.HelpBox(
            "Windows Editor only. Keep this panel open and Unity focused. " +
            "Calibrate once, then repeat Start Trial -> Success or Task Failure. " +
            "Begin moving only after BEGIN TASK is confirmed.",
            MessageType.None);

        if (calibration != null)
        {
            EditorGUILayout.LabelField(
                "Position source",
                ObjectPath(calibration.PositionSource),
                EditorStyles.wordWrappedLabel);

            EditorGUILayout.LabelField(
                "Heading source",
                ObjectPath(calibration.HeadingSource),
                EditorStyles.wordWrappedLabel);
        }

        using (new EditorGUI.DisabledScope(
            !Running || !Idle || recorder == null))
        {
            EditorGUILayout.BeginHorizontal();

            if (GUILayout.Button("AR"))
            {
                recorder.SetCondition(FrankaTrialRecorder.Condition.AR);
                SyncConditionVisuals();
            }

            if (GUILayout.Button("No-AR"))
            {
                recorder.SetCondition(FrankaTrialRecorder.Condition.NoAR);
                SyncConditionVisuals();
            }

            EditorGUILayout.EndHorizontal();

            if (GUILayout.Button(
                "[1] CALIBRATE WORKSPACE",
                GUILayout.Height(36)))
            {
                Schedule(true);
            }

            if (GUILayout.Button(
                "[2] CAPTURE + START IK + RECORD",
                GUILayout.Height(46)))
            {
                Schedule(false);
            }
        }

        using (new EditorGUI.DisabledScope(
            !Running ||
            recorder == null ||
            !recorder.IsRecording ||
            phase == Phase.Ending))
        {
            if (GUILayout.Button(
                "[3] TASK SUCCESS - SAVE AND RESET",
                GUILayout.Height(42)))
            {
                EndTrial(FrankaTrialRecorder.Outcome.Success);
            }

            taskFailureReason = EditorGUILayout.TextField(
                "Task failure reason", taskFailureReason);

            if (GUILayout.Button(
                "[4] TASK FAILURE - SAVE AND RESET",
                GUILayout.Height(36)))
            {
                EndTrial(FrankaTrialRecorder.Outcome.TaskFailure);
            }

            if (GUILayout.Button(
                "[5] TECHNICAL ABORT - DELETE AND RESET"))
            {
                EndTrial(FrankaTrialRecorder.Outcome.TechnicalAbort);
            }
        }

        using (new EditorGUI.DisabledScope(phase == Phase.Ending))
        {
            abortReason = EditorGUILayout.TextField(
                "Technical abort reason", abortReason);
        }

        using (new EditorGUI.DisabledScope(!Preparing))
        {
            if (GUILayout.Button("[Esc] CANCEL PREPARATION"))
                CancelPreparation();
        }

        using (new EditorGUI.DisabledScope(!Running || !Idle))
        {
            if (GUILayout.Button("[Shift + R] RESET ROBOT ONLY"))
            {
                if (ResetRobot())
                    Tell("Franka reset. Press 2 when ready.");
            }
        }

        if (phase == Phase.Fault &&
            (recorder == null || !recorder.Busy))
        {
            EditorGUILayout.HelpBox(
                "Check Console and fix the cause first. " +
                "A recording error may leave incomplete files. " +
                "Acknowledging does not mark those files as successfully saved.",
                MessageType.Warning);

            if (GUILayout.Button("ACKNOWLEDGE ERROR + RESET ROBOT"))
            {
                if (recorder != null)
                    recorder.AcknowledgeError();

                if (ResetRobot())
                {
                    phase = Phase.Idle;
                    Tell(
                        "Ready for a new trial. Previous files preserved.");
                }
                else
                {
                    Tell(
                        "Assign a valid Solver before resetting.",
                        true);
                }
            }
        }

        GUILayout.Space(8);

        EditorGUILayout.LabelField("Panel phase", phase.ToString());

        EditorGUILayout.LabelField(
            "Workspace",
            calibration != null && calibration.WorkspaceCalibrated
                ? "CALIBRATED"
                : "NOT CALIBRATED");

        EditorGUILayout.LabelField(
            "Reference",
            follower != null && follower.ReferenceCaptured
                ? "CAPTURED"
                : "NOT CAPTURED");

        EditorGUILayout.LabelField("IK", GetIK() ? "ON" : "OFF");

        if (fsrReceiver != null)
        {
            EditorGUILayout.LabelField(
                "FSR",
                (fsrReceiver.SignalValid ? "VALID" : "INVALID") +
                " / Age " +
                (double.IsInfinity(fsrReceiver.SensorAgeSeconds)
                    ? "N/A"
                    : fsrReceiver.SensorAgeSeconds.ToString("F2") + " s") +
                " / Raw " + fsrReceiver.RawValue +
                " / Contact " +
                (fsrReceiver.ContactDetected ? "YES" : "NO"));
        }

        if (gripperStateTracker != null)
        {
            EditorGUILayout.LabelField(
                "Gripper",
                gripperStateTracker.CurrentState +
                " / Grasps " + gripperStateTracker.GraspEventCount +
                " / Releases " + gripperStateTracker.ReleaseEventCount);
        }

        if (recorder != null)
        {
            EditorGUILayout.LabelField(
                "Condition / Trial",
                recorder.CurrentCondition + " / " +
                recorder.CurrentTrialId);

            EditorGUILayout.LabelField(
                "Recording",
                recorder.IsRecording ? "YES" : "NO");

            EditorGUILayout.LabelField(
                "Elapsed",
                (recorder.IsRecording
                    ? recorder.Elapsed
                    : recorder.LastDurationSeconds).ToString("F1") + " s");

            EditorGUILayout.LabelField(
                "Safe / Near / Infeasible / Unknown",
                recorder.SafeSamples + " / " +
                recorder.NearSamples + " / " +
                recorder.InfeasibleSamples + " / " +
                recorder.UnknownSamples);

            EditorGUILayout.HelpBox(
                recorder.LastMessage,
                MessageType.None);

            EditorGUILayout.HelpBox(
                recorder.ConditionSummary(
                    FrankaTrialRecorder.Condition.AR) +
                "\n" +
                recorder.ConditionSummary(
                    FrankaTrialRecorder.Condition.NoAR),
                MessageType.None);

            if (GUILayout.Button("Reveal Data Folder"))
                recorder.RevealData();
        }

        EditorGUILayout.EndScrollView();
    }
}
