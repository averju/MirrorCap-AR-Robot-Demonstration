using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Events;

namespace ARUMI.PolicyReplay
{
    [Serializable]
    public sealed class IntUnityEvent : UnityEvent<int> { }

    [Serializable]
    public sealed class StringUnityEvent : UnityEvent<string> { }

    /// <summary>
    /// Replays a start-relative GMM-GMR trajectory against a Unity Transform.
    /// Assign a harmless preview target first. After visual validation, the same
    /// component can drive the existing IKTarget so the DLS solver moves the
    /// virtual Franka.
    /// </summary>
    public sealed class GmrTrajectoryReplay : MonoBehaviour
    {
        [Header("Trajectory")]
        [SerializeField] private TextAsset trajectoryCsv;
        [SerializeField] private string trajectoryLabel = "AR segmented GMR";

        [Header("Scene References")]
        [Tooltip("The Franka base frame used by ik_target_base_* during recording.")]
        [SerializeField] private Transform frankaBase;
        [Tooltip("Use a preview cube first; later assign the existing IKTarget.")]
        [SerializeField] private Transform replayTarget;

        [Header("Stage B: Virtual Franka IK")]
        [Tooltip("Assign the existing FrankaDLSController only for virtual IK replay.")]
        [SerializeField] private global::FrankaDLSController dlsController;
        [Tooltip("Off for Cube preview. Enable only after Stage A passes.")]
        [SerializeField] private bool driveVirtualFranka;

        [Header("Playback")]
        [Range(0.05f, 1.0f)]
        [SerializeField] private float playbackSpeed = 0.25f;
        [SerializeField] private bool playOnStart;
        [SerializeField] private KeyCode playPauseKey = KeyCode.F5;
        [SerializeField] private KeyCode resetKey = KeyCode.F6;

        [Header("Preflight Safety Gates")]
        [SerializeField] private int expectedSampleCount = 341;
        [SerializeField] private int expectedGripperTransitions = 16;
        [SerializeField] private float maximumRelativeDistanceMetres = 0.80f;
        [SerializeField] private float maximumCsvPositionStepMetres = 0.10f;
        [SerializeField] private float maximumCsvRotationStepDegrees = 15.0f;

        [Header("Events")]
        public UnityEvent onReplayStarted;
        public IntUnityEvent onGripperCodeChanged;
        public UnityEvent onReplayCompleted;
        public StringUnityEvent onReplayAborted;

        public bool IsLoaded { get; private set; }
        public bool IsPlaying { get; private set; }
        public float CurrentTrajectoryTime { get; private set; }
        public float Duration => samples.Count == 0 ? 0.0f : samples[samples.Count - 1].Time;
        public string LastValidationMessage { get; private set; } = "Not loaded";

        private readonly List<TrajectorySample> samples = new List<TrajectorySample>();
        private int currentSampleIndex;
        private int lastGripperCode = int.MinValue;
        private Vector3 startPositionInBase;
        private Quaternion startRotationInBase = Quaternion.identity;
        private Vector3 capturedStartWorldPosition;
        private Quaternion capturedStartWorldRotation = Quaternion.identity;
        private bool hasCapturedStartPose;

        private readonly struct TrajectorySample
        {
            public readonly float Time;
            public readonly Vector3 RelativePosition;
            public readonly Quaternion RelativeRotation;
            public readonly int GripperCode;

            public TrajectorySample(
                float time,
                Vector3 relativePosition,
                Quaternion relativeRotation,
                int gripperCode)
            {
                Time = time;
                RelativePosition = relativePosition;
                RelativeRotation = relativeRotation;
                GripperCode = gripperCode;
            }
        }

        private void Awake()
        {
            LoadAndValidateTrajectory();
        }

        private void Start()
        {
            if (playOnStart && IsLoaded)
            {
                StartReplay();
            }
        }

        private void OnDisable()
        {
            if (driveVirtualFranka && dlsController != null &&
                dlsController.ExternalTargetReplayMode)
            {
                dlsController.EndExternalTargetReplay();
            }
        }

        private void Update()
        {
            if (Input.GetKeyDown(playPauseKey))
            {
                TogglePlayPause();
            }

            if (Input.GetKeyDown(resetKey))
            {
                ResetReplay();
            }

            if (!IsPlaying)
            {
                return;
            }

            CurrentTrajectoryTime += Time.deltaTime * playbackSpeed;
            if (CurrentTrajectoryTime >= Duration)
            {
                CurrentTrajectoryTime = Duration;
                ApplyTrajectoryTime(CurrentTrajectoryTime);
                IsPlaying = false;
                onReplayCompleted?.Invoke();
                Debug.Log($"[GMR REPLAY] Completed {trajectoryLabel}.", this);
                return;
            }

            ApplyTrajectoryTime(CurrentTrajectoryTime);
        }

        [ContextMenu("Reload And Validate Trajectory")]
        public void LoadAndValidateTrajectory()
        {
            samples.Clear();
            IsLoaded = false;
            IsPlaying = false;
            LastValidationMessage = "Validation not completed";

            if (trajectoryCsv == null)
            {
                FailValidation("Trajectory CSV is not assigned.");
                return;
            }

            if (frankaBase == null || replayTarget == null)
            {
                FailValidation("Franka Base and Replay Target must both be assigned.");
                return;
            }

            if (driveVirtualFranka)
            {
                if (dlsController == null)
                {
                    FailValidation(
                        "DLS Controller is required when Drive Virtual Franka is enabled.");
                    return;
                }

                if (replayTarget != dlsController.IkTarget)
                {
                    FailValidation(
                        "Replay Target must match the DLS Controller's IKTarget.");
                    return;
                }
            }

            try
            {
                ParseCsv(trajectoryCsv.text);
                ValidateSamples();
                IsLoaded = true;
                LastValidationMessage =
                    $"PASS: {samples.Count} samples, {Duration:F3} s, " +
                    $"{expectedGripperTransitions} gripper transitions";
                Debug.Log($"[GMR REPLAY] {trajectoryLabel}: {LastValidationMessage}", this);
            }
            catch (Exception exception)
            {
                samples.Clear();
                FailValidation(exception.Message);
            }
        }

        public void StartReplay()
        {
            if (!IsLoaded)
            {
                LoadAndValidateTrajectory();
            }

            if (!IsLoaded)
            {
                return;
            }

            if (driveVirtualFranka)
            {
                if (dlsController == null)
                {
                    AbortReplay(
                        "DLS Controller is not assigned for virtual Franka replay.");
                    return;
                }

                if (replayTarget != dlsController.IkTarget)
                {
                    AbortReplay(
                        "Replay Target must be the DLS Controller's IKTarget.");
                    return;
                }

                if (!dlsController.BeginExternalTargetReplay())
                {
                    AbortReplay(
                        "DLS Controller rejected external target replay.");
                    return;
                }
            }

            CaptureCurrentTargetAsStartPose();
            CurrentTrajectoryTime = 0.0f;
            currentSampleIndex = 0;
            lastGripperCode = int.MinValue;
            ApplyTrajectoryTime(0.0f);
            IsPlaying = true;
            onReplayStarted?.Invoke();
            Debug.Log(
                $"[GMR REPLAY] Started {trajectoryLabel} at {playbackSpeed:F2}x speed.",
                this);
        }

        public void PauseReplay()
        {
            IsPlaying = false;
        }

        public void TogglePlayPause()
        {
            if (!IsLoaded)
            {
                LoadAndValidateTrajectory();
            }

            if (!IsLoaded)
            {
                return;
            }

            if (!hasCapturedStartPose || CurrentTrajectoryTime >= Duration)
            {
                StartReplay();
                return;
            }

            IsPlaying = !IsPlaying;
            Debug.Log($"[GMR REPLAY] {(IsPlaying ? "Resumed" : "Paused")}.", this);
        }

        public void ResetReplay()
        {
            IsPlaying = false;
            CurrentTrajectoryTime = 0.0f;
            currentSampleIndex = 0;
            lastGripperCode = int.MinValue;

            if (hasCapturedStartPose && replayTarget != null)
            {
                replayTarget.SetPositionAndRotation(
                    capturedStartWorldPosition,
                    capturedStartWorldRotation);
            }

            Debug.Log("[GMR REPLAY] Reset to the captured start pose.", this);
        }

        private void CaptureCurrentTargetAsStartPose()
        {
            capturedStartWorldPosition = replayTarget.position;
            capturedStartWorldRotation = replayTarget.rotation;
            startPositionInBase = frankaBase.InverseTransformPoint(replayTarget.position);
            startRotationInBase = Quaternion.Inverse(frankaBase.rotation) * replayTarget.rotation;
            hasCapturedStartPose = true;
        }

        private void ApplyTrajectoryTime(float trajectoryTime)
        {
            while (
                currentSampleIndex < samples.Count - 2 &&
                samples[currentSampleIndex + 1].Time <= trajectoryTime)
            {
                currentSampleIndex++;
            }

            TrajectorySample left = samples[currentSampleIndex];
            TrajectorySample right = samples[Mathf.Min(currentSampleIndex + 1, samples.Count - 1)];
            float interval = Mathf.Max(right.Time - left.Time, 1e-6f);
            float blend = Mathf.Clamp01((trajectoryTime - left.Time) / interval);

            Vector3 relativePosition = Vector3.Lerp(
                left.RelativePosition,
                right.RelativePosition,
                blend);
            Quaternion relativeRotation = Quaternion.Slerp(
                left.RelativeRotation,
                right.RelativeRotation,
                blend);

            Vector3 targetPositionInBase = startPositionInBase + relativePosition;
            Quaternion targetRotationInBase = startRotationInBase * relativeRotation;
            replayTarget.SetPositionAndRotation(
                frankaBase.TransformPoint(targetPositionInBase),
                frankaBase.rotation * targetRotationInBase);

            if (left.GripperCode != lastGripperCode)
            {
                lastGripperCode = left.GripperCode;
                onGripperCodeChanged?.Invoke(lastGripperCode);
                Debug.Log(
                    $"[GMR REPLAY] Gripper code -> {lastGripperCode} " +
                    $"at t={trajectoryTime:F3}s.",
                    this);
            }
        }

        private void ParseCsv(string csvText)
        {
            string[] lines = csvText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length < 3)
            {
                throw new InvalidOperationException("CSV must contain a header and at least two samples.");
            }

            string[] headers = lines[0].Split(',');
            Dictionary<string, int> columns = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int index = 0; index < headers.Length; index++)
            {
                columns[headers[index].Trim()] = index;
            }

            string[] required =
            {
                "time_s",
                "gripper_code",
                "relative_px_m",
                "relative_py_m",
                "relative_pz_m",
                "relative_qx",
                "relative_qy",
                "relative_qz",
                "relative_qw"
            };
            foreach (string name in required)
            {
                if (!columns.ContainsKey(name))
                {
                    throw new InvalidOperationException($"CSV is missing required column '{name}'.");
                }
            }

            for (int lineIndex = 1; lineIndex < lines.Length; lineIndex++)
            {
                string[] values = lines[lineIndex].Split(',');
                if (values.Length != headers.Length)
                {
                    throw new InvalidOperationException(
                        $"CSV row {lineIndex + 1} contains {values.Length} values; " +
                        $"expected {headers.Length}.");
                }

                float time = ParseFloat(values, columns, "time_s", lineIndex);
                Vector3 position = new Vector3(
                    ParseFloat(values, columns, "relative_px_m", lineIndex),
                    ParseFloat(values, columns, "relative_py_m", lineIndex),
                    ParseFloat(values, columns, "relative_pz_m", lineIndex));
                Quaternion rotation = new Quaternion(
                    ParseFloat(values, columns, "relative_qx", lineIndex),
                    ParseFloat(values, columns, "relative_qy", lineIndex),
                    ParseFloat(values, columns, "relative_qz", lineIndex),
                    ParseFloat(values, columns, "relative_qw", lineIndex));
                int gripperCode = ParseInt(values, columns, "gripper_code", lineIndex);
                samples.Add(new TrajectorySample(time, position, rotation, gripperCode));
            }
        }

        private void ValidateSamples()
        {
            if (samples.Count != expectedSampleCount)
            {
                throw new InvalidOperationException(
                    $"Expected {expectedSampleCount} samples, received {samples.Count}.");
            }

            if (Mathf.Abs(samples[0].Time) > 1e-5f)
            {
                throw new InvalidOperationException("The first trajectory time must be zero.");
            }

            if (samples[0].RelativePosition.magnitude > 1e-4f)
            {
                throw new InvalidOperationException("The first relative position is not zero.");
            }

            if (Quaternion.Angle(samples[0].RelativeRotation, Quaternion.identity) > 0.01f)
            {
                throw new InvalidOperationException("The first relative rotation is not identity.");
            }

            int gripperTransitions = 0;
            for (int index = 0; index < samples.Count; index++)
            {
                TrajectorySample current = samples[index];
                float quaternionNorm = Mathf.Sqrt(
                    current.RelativeRotation.x * current.RelativeRotation.x +
                    current.RelativeRotation.y * current.RelativeRotation.y +
                    current.RelativeRotation.z * current.RelativeRotation.z +
                    current.RelativeRotation.w * current.RelativeRotation.w);
                if (!IsFinite(current.Time) || !IsFinite(current.RelativePosition) ||
                    !IsFinite(current.RelativeRotation))
                {
                    throw new InvalidOperationException($"Non-finite value at sample {index}.");
                }

                if (Mathf.Abs(quaternionNorm - 1.0f) > 0.001f)
                {
                    throw new InvalidOperationException(
                        $"Quaternion norm error at sample {index}: {quaternionNorm:F6}.");
                }

                if (current.RelativePosition.magnitude > maximumRelativeDistanceMetres)
                {
                    throw new InvalidOperationException(
                        $"Relative distance exceeds {maximumRelativeDistanceMetres:F2} m " +
                        $"at sample {index}.");
                }

                if (current.GripperCode < 0 || current.GripperCode > 2)
                {
                    throw new InvalidOperationException(
                        $"Unsupported gripper code {current.GripperCode} at sample {index}.");
                }

                if (index == 0)
                {
                    continue;
                }

                TrajectorySample previous = samples[index - 1];
                if (current.Time <= previous.Time)
                {
                    throw new InvalidOperationException(
                        $"Trajectory time is not strictly increasing at sample {index}.");
                }

                float positionStep = Vector3.Distance(
                    previous.RelativePosition,
                    current.RelativePosition);
                if (positionStep > maximumCsvPositionStepMetres)
                {
                    throw new InvalidOperationException(
                        $"Position step {positionStep:F4} m exceeds the safety gate " +
                        $"at sample {index}.");
                }

                float rotationStep = Quaternion.Angle(
                    previous.RelativeRotation,
                    current.RelativeRotation);
                if (rotationStep > maximumCsvRotationStepDegrees)
                {
                    throw new InvalidOperationException(
                        $"Rotation step {rotationStep:F2} degrees exceeds the safety gate " +
                        $"at sample {index}.");
                }

                if (current.GripperCode != previous.GripperCode)
                {
                    gripperTransitions++;
                }
            }

            if (gripperTransitions != expectedGripperTransitions)
            {
                throw new InvalidOperationException(
                    $"Expected {expectedGripperTransitions} gripper transitions, " +
                    $"received {gripperTransitions}.");
            }
        }

        private void FailValidation(string reason)
        {
            IsLoaded = false;
            IsPlaying = false;
            LastValidationMessage = $"FAIL: {reason}";
            Debug.LogError($"[GMR REPLAY] {trajectoryLabel}: {LastValidationMessage}", this);
            onReplayAborted?.Invoke(reason);
        }

        private void AbortReplay(string reason)
        {
            IsPlaying = false;
            Debug.LogError(
                $"[GMR REPLAY] {trajectoryLabel}: ABORTED: {reason}",
                this);
            onReplayAborted?.Invoke(reason);
        }

        private static float ParseFloat(
            string[] values,
            IReadOnlyDictionary<string, int> columns,
            string name,
            int lineIndex)
        {
            if (!float.TryParse(
                    values[columns[name]],
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out float result))
            {
                throw new InvalidOperationException(
                    $"Invalid float in column '{name}' at CSV row {lineIndex + 2}.");
            }
            return result;
        }

        private static int ParseInt(
            string[] values,
            IReadOnlyDictionary<string, int> columns,
            string name,
            int lineIndex)
        {
            if (!int.TryParse(
                    values[columns[name]],
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int result))
            {
                throw new InvalidOperationException(
                    $"Invalid integer in column '{name}' at CSV row {lineIndex + 2}.");
            }
            return result;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(Quaternion value)
        {
            return IsFinite(value.x) && IsFinite(value.y) &&
                   IsFinite(value.z) && IsFinite(value.w);
        }
    }
}
