using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.Events;

namespace ARUMI.PolicyReplay
{
    [Serializable]
    public sealed class RawReplayIntEvent : UnityEvent<int> { }

    [Serializable]
    public sealed class RawReplayStringEvent : UnityEvent<string> { }

    /// <summary>
    /// Replays one recorded MirrorCap trial directly from trajectory.csv and
    /// events.csv. No GMM, GMR, temporal averaging, or learned trajectory is
    /// used. Recorded IK-target poses are expressed in the Franka base frame
    /// and are converted into the current scene at runtime.
    /// </summary>
    public sealed class RawTrialTrajectoryReplay : MonoBehaviour
    {
        [Header("Trial data")]
        [Tooltip("Folder containing trajectory.csv, events.csv and trial.json. " +
                 "The path may be absolute or relative to the Unity project root.")]
        [SerializeField] private string trialFolderPath = "";
        [SerializeField] private bool loadOnAwake = true;

        [Header("Scene references")]
        [Tooltip("The Franka base frame used by ik_target_base_* during recording.")]
        [SerializeField] private Transform frankaBase;
        [Tooltip("Assign the existing IKTarget.")]
        [SerializeField] private Transform replayTarget;
        [SerializeField] private global::FrankaDLSController dlsController;
        [SerializeField] private bool driveVirtualFranka = true;

        [Header("Playback")]
        [Range(0.05f, 2.0f)]
        [SerializeField] private float playbackSpeed = 1.0f;
        [Tooltip("Keeps the robot at the recorded start pose before motion begins, " +
                 "allowing the cube and physics contacts to settle.")]
        [SerializeField, Range(0f, 3f)] private float settleBeforePlaybackSeconds = 0.75f;
        [SerializeField] private bool playOnStart;
        [SerializeField] private KeyCode playPauseKey = KeyCode.F5;
        [SerializeField] private KeyCode resetKey = KeyCode.F6;

        [Header("Validation")]
        [SerializeField] private int expectedGrasps = 8;
        [SerializeField] private int expectedReleases = 8;
        [SerializeField] private float maximumTrajectoryGapSeconds = 0.25f;
        [SerializeField] private float maximumPositionStepMetres = 0.10f;
        [SerializeField] private float maximumRotationStepDegrees = 20.0f;

        [Header("Events")]
        public UnityEvent onReplayStarted;
        public RawReplayIntEvent onGripperCodeChanged;
        public UnityEvent onReplayCompleted;
        public RawReplayStringEvent onReplayAborted;

        public bool IsLoaded { get; private set; }
        public bool IsPlaying { get; private set; }
        public float CurrentTrajectoryTime { get; private set; }
        public float Duration => samples.Count == 0 ? 0f : samples[samples.Count - 1].Time;
        public string LastValidationMessage { get; private set; } = "Not loaded";
        public string Condition { get; private set; } = "Unknown";
        public string TrialId { get; private set; } = "Unknown";
        public string TrialLabel { get; private set; } = "Unknown";
        public string ResolvedTrialFolder { get; private set; } = "";
        public bool HasFirstGraspPose { get; private set; }
        public Vector3 FirstGraspWorldPosition { get; private set; }
        public Quaternion FirstGraspWorldRotation { get; private set; } = Quaternion.identity;

        private readonly List<PoseSample> samples = new List<PoseSample>();
        private readonly List<GripperEvent> gripperEvents = new List<GripperEvent>();
        private int currentSampleIndex;
        private int nextGripperEventIndex;
        private int lastGripperCode = int.MinValue;
        private float preRollRemaining;

        private readonly struct PoseSample
        {
            public readonly float Time;
            public readonly Vector3 PositionInBase;
            public readonly Quaternion RotationInBase;

            public PoseSample(float time, Vector3 positionInBase, Quaternion rotationInBase)
            {
                Time = time;
                PositionInBase = positionInBase;
                RotationInBase = rotationInBase;
            }
        }

        private readonly struct GripperEvent
        {
            public readonly float Time;
            public readonly int Code;

            public GripperEvent(float time, int code)
            {
                Time = time;
                Code = code;
            }
        }

        private void Awake()
        {
            if (loadOnAwake && !string.IsNullOrWhiteSpace(trialFolderPath))
                LoadAndValidateTrial();
        }

        private void Start()
        {
            if (playOnStart)
                StartReplay();
        }

        private void OnDisable()
        {
            IsPlaying = false;
            if (driveVirtualFranka && dlsController != null &&
                dlsController.ExternalTargetReplayMode)
                dlsController.EndExternalTargetReplay();
        }

        private void Update()
        {
            if (Input.GetKeyDown(playPauseKey)) TogglePlayPause();
            if (Input.GetKeyDown(resetKey)) ResetReplay();
            if (!IsPlaying) return;

            if (preRollRemaining > 0f)
            {
                preRollRemaining -= Time.deltaTime;
                ApplyPoseAtTime(0f);
                return;
            }

            CurrentTrajectoryTime += Time.deltaTime * playbackSpeed;
            if (CurrentTrajectoryTime >= Duration)
            {
                CurrentTrajectoryTime = Duration;
                ApplyPoseAtTime(CurrentTrajectoryTime);
                EmitGripperEventsUpTo(CurrentTrajectoryTime);
                IsPlaying = false;
                onReplayCompleted?.Invoke();
                Debug.Log($"[RAW REPLAY] Completed {TrialLabel}.", this);
                return;
            }

            ApplyPoseAtTime(CurrentTrajectoryTime);
            EmitGripperEventsUpTo(CurrentTrajectoryTime);
        }

        public void SetTrialFolder(string folder)
        {
            trialFolderPath = folder ?? "";
            LoadAndValidateTrial();
        }

        [ContextMenu("Load And Validate Raw Trial")]
        public void LoadAndValidateTrial()
        {
            samples.Clear();
            gripperEvents.Clear();
            IsLoaded = IsPlaying = HasFirstGraspPose = false;
            Condition = "Unknown";
            TrialId = "Unknown";
            TrialLabel = "Unknown";
            ResolvedTrialFolder = "";
            LastValidationMessage = "Validation not completed";

            if (frankaBase == null || replayTarget == null)
            {
                FailValidation("Franka Base and Replay Target must be assigned.");
                return;
            }

            if (driveVirtualFranka)
            {
                if (dlsController == null)
                {
                    FailValidation("DLS Controller is required when Drive Virtual Franka is enabled.");
                    return;
                }
                if (dlsController.IkTarget != replayTarget)
                {
                    FailValidation("Replay Target must match the DLS Controller IKTarget.");
                    return;
                }
            }

            try
            {
                ResolvedTrialFolder = ResolveFolder(trialFolderPath);
                string trajectoryPath = Path.Combine(ResolvedTrialFolder, "trajectory.csv");
                string eventsPath = Path.Combine(ResolvedTrialFolder, "events.csv");
                if (!File.Exists(trajectoryPath))
                    throw new FileNotFoundException("trajectory.csv was not found", trajectoryPath);
                if (!File.Exists(eventsPath))
                    throw new FileNotFoundException("events.csv was not found", eventsPath);

                EventTiming timing = ParseEvents(eventsPath);
                ParseTrajectory(trajectoryPath, timing.MotionStartTrialSeconds,
                    timing.TaskCompleteTrialSeconds);
                ValidateSamples();
                ValidateGripperEvents();
                CalculateFirstGraspPose(timing.FirstGraspRelativeSeconds);

                string group = Directory.GetParent(ResolvedTrialFolder)?.Name ?? "UnknownGroup";
                TrialLabel = group + "/" + TrialId;
                IsLoaded = true;
                LastValidationMessage = $"PASS: {samples.Count} raw poses, " +
                    $"{Duration:F3}s, {expectedGrasps} grasps, {expectedReleases} releases; " +
                    $"first grasp at {timing.FirstGraspRelativeSeconds:F3}s";
                Debug.Log($"[RAW REPLAY] {TrialLabel}: {LastValidationMessage}", this);
            }
            catch (Exception exception)
            {
                samples.Clear();
                gripperEvents.Clear();
                FailValidation(exception.Message);
            }
        }

        public void StartReplay()
        {
            if (!IsLoaded) LoadAndValidateTrial();
            if (!IsLoaded) return;

            if (driveVirtualFranka)
            {
                if (dlsController == null || !dlsController.BeginExternalTargetReplay())
                {
                    AbortReplay("DLS Controller rejected external target replay.");
                    return;
                }
            }

            CurrentTrajectoryTime = 0f;
            currentSampleIndex = 0;
            nextGripperEventIndex = 0;
            lastGripperCode = int.MinValue;
            preRollRemaining = settleBeforePlaybackSeconds;
            ApplyPoseAtTime(0f);
            EmitGripperCode(0);
            onReplayStarted?.Invoke();
            IsPlaying = true;
            Debug.Log($"[RAW REPLAY] Started {TrialLabel} at {playbackSpeed:F2}x; " +
                      $"pre-roll={settleBeforePlaybackSeconds:F2}s.", this);
        }

        public void PauseReplay()
        {
            IsPlaying = false;
        }

        public void TogglePlayPause()
        {
            if (!IsLoaded) LoadAndValidateTrial();
            if (!IsLoaded) return;
            if (CurrentTrajectoryTime >= Duration || !IsPlaying && CurrentTrajectoryTime <= 0f)
            {
                StartReplay();
                return;
            }
            IsPlaying = !IsPlaying;
            Debug.Log($"[RAW REPLAY] {(IsPlaying ? "Resumed" : "Paused")} {TrialLabel}.", this);
        }

        public void ResetReplay()
        {
            IsPlaying = false;
            CurrentTrajectoryTime = 0f;
            currentSampleIndex = 0;
            nextGripperEventIndex = 0;
            lastGripperCode = int.MinValue;
            preRollRemaining = 0f;
            if (samples.Count > 0) ApplyPoseAtTime(0f);
            EmitGripperCode(0);
            Debug.Log($"[RAW REPLAY] Reset {TrialLabel}.", this);
        }

        public bool TryGetFirstGraspWorldPose(out Vector3 position, out Quaternion rotation)
        {
            position = FirstGraspWorldPosition;
            rotation = FirstGraspWorldRotation;
            return IsLoaded && HasFirstGraspPose;
        }

        private void ApplyPoseAtTime(float time)
        {
            if (samples.Count == 0) return;
            while (currentSampleIndex < samples.Count - 2 &&
                   samples[currentSampleIndex + 1].Time <= time)
                currentSampleIndex++;

            PoseSample left = samples[currentSampleIndex];
            PoseSample right = samples[Mathf.Min(currentSampleIndex + 1, samples.Count - 1)];
            float interval = Mathf.Max(right.Time - left.Time, 1e-6f);
            float blend = Mathf.Clamp01((time - left.Time) / interval);
            Vector3 p = Vector3.Lerp(left.PositionInBase, right.PositionInBase, blend);
            Quaternion q = Quaternion.Slerp(left.RotationInBase, right.RotationInBase, blend);
            replayTarget.SetPositionAndRotation(
                frankaBase.TransformPoint(p),
                frankaBase.rotation * q);
        }

        private PoseSample SamplePose(float time)
        {
            if (samples.Count == 0)
                throw new InvalidOperationException("No trajectory samples are loaded.");
            int index = 0;
            while (index < samples.Count - 2 && samples[index + 1].Time <= time) index++;
            PoseSample a = samples[index];
            PoseSample b = samples[Mathf.Min(index + 1, samples.Count - 1)];
            float dt = Mathf.Max(b.Time - a.Time, 1e-6f);
            float u = Mathf.Clamp01((time - a.Time) / dt);
            return new PoseSample(time,
                Vector3.Lerp(a.PositionInBase, b.PositionInBase, u),
                Quaternion.Slerp(a.RotationInBase, b.RotationInBase, u));
        }

        private void CalculateFirstGraspPose(float firstGraspTime)
        {
            PoseSample pose = SamplePose(firstGraspTime);
            FirstGraspWorldPosition = frankaBase.TransformPoint(pose.PositionInBase);
            FirstGraspWorldRotation = frankaBase.rotation * pose.RotationInBase;
            HasFirstGraspPose = true;
        }

        private void EmitGripperEventsUpTo(float time)
        {
            while (nextGripperEventIndex < gripperEvents.Count &&
                   gripperEvents[nextGripperEventIndex].Time <= time + 1e-5f)
            {
                EmitGripperCode(gripperEvents[nextGripperEventIndex].Code);
                nextGripperEventIndex++;
            }
        }

        private void EmitGripperCode(int code)
        {
            if (code == lastGripperCode) return;
            lastGripperCode = code;
            onGripperCodeChanged?.Invoke(code);
            Debug.Log($"[RAW REPLAY] Gripper code -> {code} at t={CurrentTrajectoryTime:F3}s.", this);
        }

        private readonly struct EventTiming
        {
            public readonly float MotionStartTrialSeconds;
            public readonly float TaskCompleteTrialSeconds;
            public readonly float FirstGraspRelativeSeconds;

            public EventTiming(float motionStart, float taskComplete, float firstGraspRelative)
            {
                MotionStartTrialSeconds = motionStart;
                TaskCompleteTrialSeconds = taskComplete;
                FirstGraspRelativeSeconds = firstGraspRelative;
            }
        }

        private EventTiming ParseEvents(string path)
        {
            string[] lines = File.ReadAllLines(path);
            if (lines.Length < 2) throw new InvalidOperationException("events.csv is empty.");
            Dictionary<string, int> c = HeaderMap(SplitCsvLine(lines[0]));
            Require(c, "event_name", "trial_time_s");

            float motionStart = float.NaN;
            float taskComplete = float.NaN;
            float firstGrasp = float.NaN;
            var rawEvents = new List<KeyValuePair<float, int>>();

            for (int i = 1; i < lines.Length; i++)
            {
                List<string> v = SplitCsvLine(lines[i]);
                string name = Value(v, c, "event_name");
                float time = ParseFloat(Value(v, c, "trial_time_s"), "trial_time_s", i + 1);
                if (name == "motion_start") motionStart = time;
                else if (name == "task_complete") taskComplete = time;
                else if (name == "grasp_detected")
                {
                    if (float.IsNaN(firstGrasp)) firstGrasp = time;
                    rawEvents.Add(new KeyValuePair<float, int>(time, 1));
                }
                else if (name == "release_detected")
                    rawEvents.Add(new KeyValuePair<float, int>(time, 2));
            }

            if (!IsFinite(motionStart)) throw new InvalidOperationException("events.csv has no motion_start.");
            if (!IsFinite(taskComplete)) throw new InvalidOperationException("events.csv has no task_complete.");
            if (!IsFinite(firstGrasp)) throw new InvalidOperationException("events.csv has no grasp_detected.");
            if (taskComplete <= motionStart) throw new InvalidOperationException("task_complete precedes motion_start.");

            foreach (KeyValuePair<float, int> e in rawEvents)
                gripperEvents.Add(new GripperEvent(e.Key - motionStart, e.Value));
            gripperEvents.Sort((a, b) => a.Time.CompareTo(b.Time));
            return new EventTiming(motionStart, taskComplete, firstGrasp - motionStart);
        }

        private void ParseTrajectory(string path, float motionStart, float taskComplete)
        {
            string[] lines = File.ReadAllLines(path);
            if (lines.Length < 3) throw new InvalidOperationException("trajectory.csv has too few rows.");
            List<string> header = SplitCsvLine(lines[0]);
            Dictionary<string, int> c = HeaderMap(header);
            Require(c, "trial_time_s", "condition", "trial_id",
                "ik_target_base_px_m", "ik_target_base_py_m", "ik_target_base_pz_m",
                "ik_target_base_qx", "ik_target_base_qy", "ik_target_base_qz", "ik_target_base_qw");

            for (int i = 1; i < lines.Length; i++)
            {
                List<string> v = SplitCsvLine(lines[i]);
                float trialTime = ParseFloat(Value(v, c, "trial_time_s"), "trial_time_s", i + 1);
                // Replay only the recorded task interval. Earlier versions kept a
                // 50 ms margin and clamped all pre-motion samples to t=0, which
                // could create duplicate timestamps and fail validation.
                if (trialTime < motionStart || trialTime > taskComplete) continue;

                if (Condition == "Unknown") Condition = Value(v, c, "condition");
                if (TrialId == "Unknown") TrialId = Value(v, c, "trial_id");
                Vector3 p = new Vector3(
                    ParseFloat(Value(v, c, "ik_target_base_px_m"), "ik_target_base_px_m", i + 1),
                    ParseFloat(Value(v, c, "ik_target_base_py_m"), "ik_target_base_py_m", i + 1),
                    ParseFloat(Value(v, c, "ik_target_base_pz_m"), "ik_target_base_pz_m", i + 1));
                Quaternion q = new Quaternion(
                    ParseFloat(Value(v, c, "ik_target_base_qx"), "ik_target_base_qx", i + 1),
                    ParseFloat(Value(v, c, "ik_target_base_qy"), "ik_target_base_qy", i + 1),
                    ParseFloat(Value(v, c, "ik_target_base_qz"), "ik_target_base_qz", i + 1),
                    ParseFloat(Value(v, c, "ik_target_base_qw"), "ik_target_base_qw", i + 1));
                float norm = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
                if (norm < 1e-6f) throw new InvalidOperationException($"Zero quaternion at trajectory row {i + 1}.");
                q = new Quaternion(q.x / norm, q.y / norm, q.z / norm, q.w / norm);
                float relativeTime = trialTime - motionStart;
                samples.Add(new PoseSample(relativeTime, p, q));
            }

            if (samples.Count < 2) throw new InvalidOperationException("No motion samples were found.");
            if (samples[0].Time > 1e-5f)
                samples.Insert(0, new PoseSample(0f, samples[0].PositionInBase, samples[0].RotationInBase));
        }

        private void ValidateSamples()
        {
            for (int i = 0; i < samples.Count; i++)
            {
                PoseSample current = samples[i];
                if (!IsFinite(current.Time) || !IsFinite(current.PositionInBase) ||
                    !IsFinite(current.RotationInBase))
                    throw new InvalidOperationException($"Non-finite trajectory value at sample {i}.");
                if (i == 0) continue;
                PoseSample previous = samples[i - 1];
                float gap = current.Time - previous.Time;
                if (gap <= 0f) throw new InvalidOperationException($"Trajectory time is not increasing at sample {i}.");
                if (gap > maximumTrajectoryGapSeconds)
                    throw new InvalidOperationException($"Trajectory gap {gap:F3}s exceeds the limit at sample {i}.");
                float positionStep = Vector3.Distance(previous.PositionInBase, current.PositionInBase);
                if (positionStep > maximumPositionStepMetres)
                    throw new InvalidOperationException($"Position step {positionStep:F3}m exceeds the limit at sample {i}.");
                float rotationStep = Quaternion.Angle(previous.RotationInBase, current.RotationInBase);
                if (rotationStep > maximumRotationStepDegrees)
                    throw new InvalidOperationException($"Rotation step {rotationStep:F2}deg exceeds the limit at sample {i}.");
            }
        }

        private void ValidateGripperEvents()
        {
            int grasps = 0, releases = 0;
            bool expectingGrasp = true;
            foreach (GripperEvent e in gripperEvents)
            {
                if (e.Time < 0f || e.Time > Duration + 0.10f)
                    throw new InvalidOperationException("A gripper event lies outside the replay interval.");
                if (expectingGrasp && e.Code != 1)
                    throw new InvalidOperationException("Expected grasp_detected before release_detected.");
                if (!expectingGrasp && e.Code != 2)
                    throw new InvalidOperationException("Expected release_detected after grasp_detected.");
                if (e.Code == 1) grasps++; else releases++;
                expectingGrasp = !expectingGrasp;
            }
            if (grasps != expectedGrasps || releases != expectedReleases)
                throw new InvalidOperationException(
                    $"Expected {expectedGrasps} grasps and {expectedReleases} releases; " +
                    $"received {grasps} and {releases}.");
        }

        private static string ResolveFolder(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
                throw new InvalidOperationException("Trial Folder Path is empty.");
            string resolved = folder;
            if (!Path.IsPathRooted(resolved))
            {
                string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
                resolved = Path.Combine(projectRoot, resolved);
            }
            resolved = Path.GetFullPath(resolved);
            if (!Directory.Exists(resolved))
                throw new DirectoryNotFoundException("Trial folder does not exist: " + resolved);
            return resolved;
        }

        private static Dictionary<string, int> HeaderMap(IReadOnlyList<string> header)
        {
            var result = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < header.Count; i++) result[header[i].Trim().TrimStart('\ufeff')] = i;
            return result;
        }

        private static void Require(IReadOnlyDictionary<string, int> c, params string[] names)
        {
            foreach (string name in names)
                if (!c.ContainsKey(name))
                    throw new InvalidOperationException($"CSV is missing required column '{name}'.");
        }

        private static string Value(IReadOnlyList<string> values,
            IReadOnlyDictionary<string, int> columns, string name)
        {
            int index = columns[name];
            if (index < 0 || index >= values.Count)
                throw new InvalidOperationException($"CSV row is missing column '{name}'.");
            return values[index];
        }

        private static List<string> SplitCsvLine(string line)
        {
            var values = new List<string>();
            var current = new System.Text.StringBuilder();
            bool quoted = false;
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (ch == '"')
                {
                    if (quoted && i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else quoted = !quoted;
                }
                else if (ch == ',' && !quoted)
                {
                    values.Add(current.ToString());
                    current.Length = 0;
                }
                else current.Append(ch);
            }
            values.Add(current.ToString());
            return values;
        }

        private static float ParseFloat(string value, string name, int row)
        {
            if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float result))
                throw new InvalidOperationException($"Invalid float in '{name}' at CSV row {row}.");
            return result;
        }

        private void FailValidation(string reason)
        {
            IsLoaded = IsPlaying = false;
            LastValidationMessage = "FAIL: " + reason;
            Debug.LogError("[RAW REPLAY] " + LastValidationMessage, this);
            onReplayAborted?.Invoke(reason);
        }

        private void AbortReplay(string reason)
        {
            IsPlaying = false;
            Debug.LogError("[RAW REPLAY] ABORTED: " + reason, this);
            onReplayAborted?.Invoke(reason);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        private static bool IsFinite(Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);
    }
}
