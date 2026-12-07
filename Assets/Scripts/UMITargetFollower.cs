using System;
using UnityEngine;

public class UMITargetFollower : MonoBehaviour
{
    // This reports acceptance by this script,
    // not Quest SDK tracking validity.
    public enum UmiSampleStatus
    {
        Unknown,
        Accepted,
        RejectedJump,
        InvalidPose,
        Disabled
    }

    public UmiSampleStatus SampleStatus { get; private set; }
        = UmiSampleStatus.Unknown;

    public int LastSampleFrame { get; private set; } = -1;

    public float LastSampleTime { get; private set; }
        = float.NegativeInfinity;

    public ulong SampleSequence { get; private set; }

    public ulong ReferenceVersion { get; private set; }

    public bool HasFreshAcceptedSample =>
        isActiveAndEnabled &&
        SampleStatus == UmiSampleStatus.Accepted &&
        LastSampleFrame == Time.frameCount;

    [Header("Tracking References")]
    [SerializeField] private Transform umiTCP;
    [SerializeField] private Transform ikTarget;
    [SerializeField] private Transform frankaTCP;

    [Header("Workspace References")]
    [SerializeField] private Transform userWorkspace;
    [SerializeField] private Transform frankaTargetReference;

    [Header("Motion Start Detection")]
    [Tooltip(
        "Controller must move farther than this distance from the " +
        "captured reference before translational motion can start.")]
    [SerializeField] private float positionStartThreshold = 0.02f;

    [Tooltip(
        "Controller must rotate farther than this angle from the " +
        "captured reference before rotational motion can start.")]
    [SerializeField] private float rotationStartThresholdDeg = 5f;

    [Tooltip(
        "Motion must remain above a start threshold for this time.")]
    [SerializeField] private float motionStartStableTime = 0.20f;

    [Header("Tracking Glitch Protection")]
    [Tooltip(
        "A larger single-frame position jump is rejected.")]
    [SerializeField] private float maxFrameJumpDistance = 0.10f;

    [Tooltip(
        "After a rejected jump, the new tracked pose must remain stable for " +
        "this long before tracking is recovered. This prevents a single " +
        "tracking glitch from permanently locking the follower.")]
    [Min(0f)]
    [SerializeField] private float jumpRecoveryStableTime = 0.20f;

    [Tooltip(
        "Maximum position variation while confirming recovery from a " +
        "rejected tracking jump.")]
    [Min(0.001f)]
    [SerializeField] private float jumpRecoveryTolerance = 0.02f;

    [SerializeField] private float debugLogInterval = 1f;

    [Header("Tracking Filter")]
    [SerializeField] private float positionDeadband = 0.005f;
    [SerializeField] private float rotationDeadbandDeg = 2f;
    [SerializeField] private float positionSmoothingSpeed = 8f;
    [SerializeField] private float rotationSmoothingSpeed = 8f;

    [Header("Mapping Diagnostics")]
    [SerializeField] private bool logMappingContinuously = false;
    private float nextMappingDiagnosticTime;

    [Header("Orientation Tracking")]
    [Tooltip(
        "Map the calibrated UMITCP world orientation to the Franka IK target.")]
    [SerializeField] private bool enableOrientationTracking = true;

    [Tooltip(
        "Reject capture when the calibrated UMITCP orientation differs " +
        "from the current FrankaTCP orientation by more than this angle. " +
        "This prevents a large IK twist when realtime IK starts.")]
    [Range(0f, 180f)]
    [SerializeField] private float maxInitialOrientationErrorDeg = 30f;

    public bool ReferenceCaptured => referenceCaptured;
    public bool MotionStarted => motionStarted;

    /// <summary>
    /// Absolute Unity unscaled time at which intentional motion was confirmed.
    /// NaN means motion has not yet been confirmed for the current reference.
    /// </summary>
    public double MotionStartTime { get; private set; } = double.NaN;

    /// <summary>
    /// Raised once per captured reference when intentional motion has remained
    /// above the configured threshold for motionStartStableTime.
    /// The argument is the absolute Unity unscaled timestamp.
    /// </summary>
    public event Action<double> MotionStartedConfirmed;

    public bool TryGetRelativeToolTwistRadians(
        out float twistRadians)
    {
        twistRadians = 0f;

        if (!referenceCaptured ||
            !HasUsablePoseReferences())
        {
            return false;
        }

        Quaternion currentUmiRotation =
            ConvertTrackedRotation(
                Quaternion.Inverse(userWorkspace.rotation) *
                umiTCP.rotation
            );

        Quaternion relativeRotation =
            Quaternion.Inverse(umiReferenceRotation) *
            currentUmiRotation;

        relativeRotation =
            Quaternion.Normalize(relativeRotation);

        if (relativeRotation.w < 0f)
        {
            relativeRotation = new Quaternion(
                -relativeRotation.x,
                -relativeRotation.y,
                -relativeRotation.z,
                -relativeRotation.w
            );
        }

        Vector3 rotationVector = new Vector3(
            relativeRotation.x,
            relativeRotation.y,
            relativeRotation.z
        );

        // Extract the rotation around the local tool Y axis.
        float projectedRotation =
            Vector3.Dot(rotationVector, Vector3.up);

        twistRadians =
            2f * Mathf.Atan2(
                projectedRotation,
                relativeRotation.w
            );

        if (twistRadians > Mathf.PI)
        {
            twistRadians -= 2f * Mathf.PI;
        }

        if (twistRadians < -Mathf.PI)
        {
            twistRadians += 2f * Mathf.PI;
        }

        return !float.IsNaN(twistRadians) &&
               !float.IsInfinity(twistRadians);
    }

    private static Quaternion ConvertTrackedRotation(Quaternion rotation)
    {
        return new Quaternion(
            -rotation.x,
            -rotation.y,
            rotation.z,
            rotation.w
        );
    }

    private Vector3 umiReferencePosition;
    private Quaternion umiReferenceRotation;

    private bool referenceCaptured;
    private bool motionStarted;
    private float motionStartTimer;

    private Vector3 lastValidUmiPosition;
    private bool hasLastValidUmiPosition;

    private Vector3 jumpRecoveryCandidatePosition;
    private bool hasJumpRecoveryCandidate;
    private float jumpRecoveryTimer;

    private Vector3 filteredLocalPosition = Vector3.zero;
    private Quaternion filteredLocalRotation = Quaternion.identity;
    private Quaternion capturedMappedLocalRotation =
        Quaternion.identity;

    private float nextJumpLogTime;

    private void OnDisable()
    {
        ResetJumpRecovery();
        InvalidateSample();
        SampleStatus = UmiSampleStatus.Disabled;
    }

    private void Update()
    {
        if (!referenceCaptured)
            return;

        UpdateRelativeTargetPose();

        if (logMappingContinuously &&
            Time.unscaledTime >= nextMappingDiagnosticTime)
        {
            nextMappingDiagnosticTime = Time.unscaledTime + 1f;

            Debug.Log(
                $"MAPPING FRAME | Frame={Time.frameCount} | " +
                $"Sample={SampleStatus} | " +
                $"UMI World={umiTCP.position:F4} | " +
                $"UMI World Rotation={umiTCP.eulerAngles:F2} | " +
                $"Workspace World={userWorkspace.position:F4} | " +
                $"Workspace Rotation={userWorkspace.eulerAngles:F2}",
                this);

            DebugPrintRelativeMapping();
            DebugCheckUmiMotionAxis();
        }
    }

    private void SetSampleStatus(UmiSampleStatus status)
    {
        SampleStatus = status;
        LastSampleFrame = Time.frameCount;
        LastSampleTime = Time.unscaledTime;
        SampleSequence++;
    }

    private void InvalidateSample()
    {
        SampleStatus = UmiSampleStatus.Unknown;
        LastSampleFrame = -1;
        LastSampleTime = float.NegativeInfinity;
    }

    [ContextMenu("CALIBRATE - Align UMITCP Orientation To Franka")]
    public void CalibrateUmiTcpOrientationFromCurrentPose()
    {
        if (!Application.isPlaying)
        {
            Debug.LogError(
                "UMITCP orientation calibration must be run in Play Mode.",
                this);

            return;
        }

        if (!ValidateReferences())
            return;

        if (!HasUsablePoseReferences())
        {
            Debug.LogError(
                "UMITCP orientation calibration failed because one or " +
                "more pose references are invalid.",
                this);

            return;
        }

        if (umiTCP.parent == null)
        {
            Debug.LogError(
                "UMITCP must be a child of RightControllerAnchor before " +
                "orientation calibration.",
                this);

            return;
        }

        // Hold the physical controller/tool in the orientation that should
        // correspond to the current virtual Franka gripper orientation.
        //
        // Calculate the fixed local rotation that makes:
        //
        // UMITCP world rotation == FrankaTCP world rotation
        Quaternion requiredLocalRotation =
            Quaternion.Inverse(umiTCP.parent.rotation) *
            frankaTCP.rotation;

        if (!IsUsable(requiredLocalRotation))
        {
            Debug.LogError(
                "Calculated UMITCP local rotation is invalid.",
                this);

            return;
        }

        umiTCP.localRotation = requiredLocalRotation;

        float alignmentErrorDeg = Quaternion.Angle(
            umiTCP.rotation,
            frankaTCP.rotation);

        Vector3 calibratedEuler = umiTCP.localEulerAngles;

        // Clear any old trial reference without starting IK or recording.
        ReferenceVersion++;
        InvalidateSample();

        referenceCaptured = false;
        motionStarted = false;
        motionStartTimer = 0f;
        MotionStartTime = double.NaN;
        hasLastValidUmiPosition = false;
        ResetJumpRecovery();

        filteredLocalPosition = Vector3.zero;
        filteredLocalRotation = Quaternion.identity;
        capturedMappedLocalRotation = Quaternion.identity;

        frankaTargetReference.SetPositionAndRotation(
            frankaTCP.position,
            frankaTCP.rotation);

        ikTarget.localPosition = Vector3.zero;
        ikTarget.localRotation = Quaternion.identity;

        Debug.Log(
            $"UMITCP ORIENTATION CALIBRATED | " +
            $"Local Euler=({calibratedEuler.x:F3}, " +
            $"{calibratedEuler.y:F3}, " +
            $"{calibratedEuler.z:F3}) | " +
            $"UMI-Franka Alignment Error={alignmentErrorDeg:F4} deg | " +
            "Before leaving Play Mode, copy the UMITCP Transform " +
            "component. Then exit Play Mode and paste its values back " +
            "onto UMITCP in Edit Mode.",
            this);
    }

    [ContextMenu("Capture UMI-Franka Reference")]
    public void CaptureReference()
    {
        referenceCaptured = false;
        motionStarted = false;
        motionStartTimer = 0f;
        MotionStartTime = double.NaN;
        ResetJumpRecovery();

        ReferenceVersion++;
        InvalidateSample();

        if (!ValidateReferences())
            return;

        if (!HasUsablePoseReferences())
        {
            SetSampleStatus(UmiSampleStatus.InvalidPose);

            Debug.LogError(
                "UMI pose references are invalid. " +
                "Capture was not accepted.",
                this);

            return;
        }

        // Capture the current controller position relative
        // to UserWorkspace. Translation remains relative.
        umiReferencePosition =
            userWorkspace.InverseTransformPoint(umiTCP.position);

        // Rotation reference is retained for motion-start detection.
        umiReferenceRotation =
            ConvertTrackedRotation(
                Quaternion.Inverse(userWorkspace.rotation) *
                umiTCP.rotation
            );

        // Keep the reference frame attached to the current FrankaTCP.
        frankaTargetReference.SetPositionAndRotation(
            frankaTCP.position,
            frankaTCP.rotation);

        // The current UMI pose and the current Franka TCP pose define
        // the initial orientation correspondence for this trial.
        //
        // At capture:
        // IKTarget rotation = FrankaTCP rotation.
        //
        // During movement:
        // IKTarget rotation = FrankaInitial * Inverse(UMIInitial) * UMICurrent.
        capturedMappedLocalRotation = Quaternion.identity;

        filteredLocalPosition = Vector3.zero;

        filteredLocalRotation = enableOrientationTracking
            ? capturedMappedLocalRotation
            : Quaternion.identity;

        ikTarget.localPosition = Vector3.zero;
        ikTarget.localRotation = filteredLocalRotation;

        lastValidUmiPosition = umiReferencePosition;
        hasLastValidUmiPosition = true;

        referenceCaptured = true;

        float tcpTargetDistance = Vector3.Distance(
            frankaTCP.position,
            ikTarget.position);

        float tcpTargetAngle = Quaternion.Angle(
            frankaTCP.rotation,
            ikTarget.rotation);

        float umiTargetAngle = Quaternion.Angle(
            umiTCP.rotation,
            ikTarget.rotation);

        Debug.Log(
            $"CAPTURE CHECK | " +
            $"TCP-Target Distance={tcpTargetDistance:F6} m | " +
            $"TCP-Target Angle={tcpTargetAngle:F3} deg | " +
            $"UMI-Target Angle={umiTargetAngle:F3} deg",
            this);

        Debug.Log(
            $"UMI reference captured | " +
            $"Position Start Threshold=" +
            $"{positionStartThreshold:F3} m | " +
            $"Rotation Start Threshold=" +
            $"{rotationStartThresholdDeg:F1} deg | " +
            $"Stable Time={motionStartStableTime:F2} s | " +
            $"Orientation Tracking={enableOrientationTracking}",
            this);
    }

    private void UpdateRelativeTargetPose()
    {
        if (!referenceCaptured)
            return;

        if (!HasUsablePoseReferences())
        {
            SetSampleStatus(UmiSampleStatus.InvalidPose);
            ResetJumpRecovery();

            if (!motionStarted)
                motionStartTimer = 0f;

            return;
        }

        Vector3 currentUmiPosition =
            userWorkspace.InverseTransformPoint(umiTCP.position);

        Quaternion currentUmiRotation =
            ConvertTrackedRotation(
                Quaternion.Inverse(userWorkspace.rotation) *
                umiTCP.rotation
            );

        // Reject large single-frame tracking jumps.
        if (hasLastValidUmiPosition)
        {
            float frameJumpDistance = Vector3.Distance(
                currentUmiPosition,
                lastValidUmiPosition);

            if (frameJumpDistance > maxFrameJumpDistance)
            {
                float effectiveRecoveryTolerance =
                    Mathf.Max(0.001f, jumpRecoveryTolerance);

                float effectiveRecoveryStableTime =
                    Mathf.Max(0.05f, jumpRecoveryStableTime);

                bool sameRecoveryCandidate =
                    hasJumpRecoveryCandidate &&
                    Vector3.Distance(
                        currentUmiPosition,
                        jumpRecoveryCandidatePosition) <=
                    effectiveRecoveryTolerance;

                if (!sameRecoveryCandidate)
                {
                    jumpRecoveryCandidatePosition = currentUmiPosition;
                    hasJumpRecoveryCandidate = true;
                    jumpRecoveryTimer = 0f;
                }
                else
                {
                    jumpRecoveryTimer += Time.unscaledDeltaTime;
                }

                bool recoveryConfirmed =
                    jumpRecoveryTimer >= effectiveRecoveryStableTime;

                if (!recoveryConfirmed)
                {
                    SetSampleStatus(UmiSampleStatus.RejectedJump);

                    if (!motionStarted)
                        motionStartTimer = 0f;

                    if (Time.unscaledTime >= nextJumpLogTime)
                    {
                        Debug.LogWarning(
                            $"UMI TRACKING JUMP IGNORED | " +
                            $"Frame Jump={frameJumpDistance:F4} m | " +
                            $"Recovery Stable=" +
                            $"{jumpRecoveryTimer:F3}/" +
                            $"{effectiveRecoveryStableTime:F3} s",
                            this);

                        nextJumpLogTime =
                            Time.unscaledTime + debugLogInterval;
                    }

                    return;
                }

                // The new pose has remained stable long enough to be treated
                // as recovered tracking. Only the frame-to-frame validation
                // baseline is updated; the captured trial reference remains
                // unchanged, so motion-start timing and relative mapping are
                // still measured from the original captured pose.
                Debug.LogWarning(
                    $"UMI TRACKING RECOVERED | " +
                    $"Stable Pose Shift={frameJumpDistance:F4} m | " +
                    $"Recovery Time={jumpRecoveryTimer:F3} s",
                    this);

                lastValidUmiPosition = currentUmiPosition;
                hasLastValidUmiPosition = true;
                ResetJumpRecovery();
            }
            else
            {
                ResetJumpRecovery();
            }
        }

        SetSampleStatus(UmiSampleStatus.Accepted);

        lastValidUmiPosition = currentUmiPosition;
        hasLastValidUmiPosition = true;

        // Relative controller translation from captured position.
        Vector3 workspaceDelta =
            currentUmiPosition - umiReferencePosition;

        Vector3 worldDelta =
            userWorkspace.TransformVector(workspaceDelta);

        float controllerDisplacement = worldDelta.magnitude;

        // Relative rotation is used only to detect intentional motion.
        Quaternion relativeUmiRotation =
            Quaternion.Inverse(umiReferenceRotation) *
            currentUmiRotation;

        float controllerRotationDisplacement =
            Quaternion.Angle(
                Quaternion.identity,
                relativeUmiRotation);

        bool positionMotionDetected =
            controllerDisplacement > positionStartThreshold;

        bool rotationMotionDetected =
            enableOrientationTracking &&
            controllerRotationDisplacement >
            rotationStartThresholdDeg;

        bool intentionalMotionDetected =
            positionMotionDetected ||
            rotationMotionDetected;

        // Require stable intentional movement before releasing target.
        if (!motionStarted)
        {
            if (intentionalMotionDetected)
            {
                motionStartTimer += Time.unscaledDeltaTime;

                if (motionStartTimer < motionStartStableTime)
                {
                    ForceTargetToReference();
                    return;
                }

                motionStarted = true;
                MotionStartTime = Time.unscaledTimeAsDouble;

                Debug.Log(
                    $"UMI MOTION CONFIRMED | " +
                    $"Position Delta=" +
                    $"{controllerDisplacement:F4} m | " +
                    $"Rotation Delta=" +
                    $"{controllerRotationDisplacement:F2} deg | " +
                    $"Stable Time={motionStartTimer:F3} s | " +
                    $"Confirmed Time={MotionStartTime:F6}",
                    this);

                MotionStartedConfirmed?.Invoke(MotionStartTime);
            }
            else
            {
                motionStartTimer = 0f;
                ForceTargetToReference();
                return;
            }
        }

        // Keep position mapping relative to the captured start.
        Vector3 rawLocalPosition =
            frankaTargetReference.InverseTransformVector(worldDelta);

        // Use the calibrated physical tool orientation directly.
        //
        // IKTarget world rotation becomes equal to UMITCP world rotation:
        //
        // FrankaTargetReference.rotation * rawLocalRotation
        // = umiTCP.rotation
        Quaternion rawLocalRotation =
            relativeUmiRotation;

        float positionDifference = Vector3.Distance(
            filteredLocalPosition,
            rawLocalPosition);

        if (positionDifference > positionDeadband)
        {
            float positionAlpha =
                1f - Mathf.Exp(
                    -positionSmoothingSpeed * Time.deltaTime);

            filteredLocalPosition = Vector3.Lerp(
                filteredLocalPosition,
                rawLocalPosition,
                positionAlpha);
        }

        float rotationDifference = Quaternion.Angle(
            filteredLocalRotation,
            rawLocalRotation);

        if (rotationDifference > rotationDeadbandDeg)
        {
            float rotationAlpha =
                1f - Mathf.Exp(
                    -rotationSmoothingSpeed * Time.deltaTime);

            filteredLocalRotation = Quaternion.Slerp(
                filteredLocalRotation,
                rawLocalRotation,
                rotationAlpha);
        }

        ikTarget.localPosition = filteredLocalPosition;

        ikTarget.localRotation = enableOrientationTracking
            ? filteredLocalRotation
            : Quaternion.identity;
    }

    private void ResetJumpRecovery()
    {
        hasJumpRecoveryCandidate = false;
        jumpRecoveryCandidatePosition = Vector3.zero;
        jumpRecoveryTimer = 0f;
    }

    private void ForceTargetToReference()
    {
        filteredLocalPosition = Vector3.zero;

        filteredLocalRotation = enableOrientationTracking
            ? capturedMappedLocalRotation
            : Quaternion.identity;

        if (ikTarget != null)
        {
            ikTarget.localPosition = Vector3.zero;
            ikTarget.localRotation = filteredLocalRotation;
        }
    }

    public void ResetForNewReference()
    {
        ReferenceVersion++;
        InvalidateSample();

        referenceCaptured = false;
        motionStarted = false;
        motionStartTimer = 0f;
        MotionStartTime = double.NaN;


        hasLastValidUmiPosition = false;
        ResetJumpRecovery();

        filteredLocalPosition = Vector3.zero;
        filteredLocalRotation = Quaternion.identity;
        capturedMappedLocalRotation = Quaternion.identity;

        if (frankaTCP != null &&
            frankaTargetReference != null)
        {
            frankaTargetReference.SetPositionAndRotation(
                frankaTCP.position,
                frankaTCP.rotation);
        }

        if (ikTarget != null)
        {
            ikTarget.localPosition = Vector3.zero;
            ikTarget.localRotation = Quaternion.identity;
        }

        Debug.Log(
            "UMI reference reset | " +
            "Please capture a new UMI-Franka reference.",
            this);
    }

    [ContextMenu("DEBUG - Check UMI Motion Axis")]
    private void DebugCheckUmiMotionAxis()
    {
        if (!referenceCaptured)
        {
            Debug.LogError(
                "Capture the UMI-Franka reference before checking motion.",
                this
            );

            return;
        }


        if (!ValidateReferences())
        {
            return;
        }


        // --------------------------------------------------------
        // Current UMITCP pose in UserWorkspace coordinates
        // --------------------------------------------------------

        Vector3 currentUmiPosition =
            userWorkspace.InverseTransformPoint(
                umiTCP.position
            );

        Quaternion currentUmiRotation =
            ConvertTrackedRotation(
                Quaternion.Inverse(
                    userWorkspace.rotation
                ) *
                umiTCP.rotation
            );


        // --------------------------------------------------------
        // Translation from the captured UMITCP reference
        // --------------------------------------------------------

        Vector3 workspacePositionDelta =
            currentUmiPosition -
            umiReferencePosition;

        Vector3 worldPositionDelta =
            userWorkspace.TransformVector(
                workspacePositionDelta
            );

        float translationDistance =
            worldPositionDelta.magnitude;


        // --------------------------------------------------------
        // Relative UMITCP rotation from the captured reference
        //
        // The resulting axis is expressed in the captured
        // UMITCP local coordinate frame.
        // --------------------------------------------------------

        Quaternion relativeRotation =
            Quaternion.Inverse(
                umiReferenceRotation
            ) *
            currentUmiRotation;


        // Use the shortest quaternion representation.
        if (relativeRotation.w < 0f)
        {
            relativeRotation =
                new Quaternion(
                    -relativeRotation.x,
                    -relativeRotation.y,
                    -relativeRotation.z,
                    -relativeRotation.w
                );
        }


        relativeRotation.ToAngleAxis(
            out float rotationAngleDeg,
            out Vector3 relativeRotationAxis
        );


        if (rotationAngleDeg > 180f)
        {
            rotationAngleDeg =
                360f - rotationAngleDeg;

            relativeRotationAxis =
                -relativeRotationAxis;
        }


        bool hasMeaningfulRotation =
            rotationAngleDeg > 0.1f &&
            relativeRotationAxis.sqrMagnitude > 0.000001f;


        float axisErrorToLocalToolYDeg =
            0f;


        if (hasMeaningfulRotation)
        {
            relativeRotationAxis.Normalize();

            // FrankaTCP local Y is the tool direction.
            // Either +Y or -Y represents the same rotation line;
            // the sign only changes rotation direction.
            axisErrorToLocalToolYDeg =
                Mathf.Min(
                    Vector3.Angle(
                        relativeRotationAxis,
                        Vector3.up
                    ),
                    Vector3.Angle(
                        relativeRotationAxis,
                        Vector3.down
                    )
                );
        }


        // --------------------------------------------------------
        // Check whether UMITCP and FrankaTCP tool axes were
        // aligned at reference capture.
        // --------------------------------------------------------

        Vector3 referenceUmiToolAxisWorld =
            userWorkspace.rotation *
            (
                umiReferenceRotation *
                Vector3.up
            );

        Vector3 referenceFrankaToolAxisWorld =
            frankaTargetReference.up;

        float referenceToolAxisErrorDeg =
            Vector3.Angle(
                referenceUmiToolAxisWorld,
                referenceFrankaToolAxisWorld
            );


        Debug.Log(
            $"UMI MOTION AXIS CHECK | " +
            $"Translation={translationDistance:F4} m | " +
            $"Rotation={rotationAngleDeg:F2} deg | " +
            $"Relative Axis=(" +
            $"{relativeRotationAxis.x:F3}, " +
            $"{relativeRotationAxis.y:F3}, " +
            $"{relativeRotationAxis.z:F3}) | " +
            $"Axis Error To Tool Y=" +
            $"{axisErrorToLocalToolYDeg:F2} deg | " +
            $"Reference Tool-Axis Error=" +
            $"{referenceToolAxisErrorDeg:F2} deg",
            this
        );
    }

    [ContextMenu("DEBUG - Capture Reference After 5 Seconds")]
    private void DebugCaptureAfterDelay()
    {
        if (!Application.isPlaying || !isActiveAndEnabled)
        {
            Debug.LogWarning("Enter Play Mode and enable UMITargetFollower.");
            return;
        }

        StartCoroutine(DebugDelayedCapture());
    }

    private System.Collections.IEnumerator DebugDelayedCapture()
    {
        Debug.Log("Capture in 5 seconds. Wear the headset and hold UMI still.");

        yield return new WaitForSecondsRealtime(5f);

        if (!isActiveAndEnabled || !ValidateReferences())
            yield break;

        CaptureReference();

        Debug.Log(
            $"DELAYED CAPTURE | UMI World={umiTCP.position:F4} | " +
            $"UMI Rotation={umiTCP.eulerAngles:F2}",
            this);
    }


    [ContextMenu("DEBUG - Print Relative Mapping")]
    private void DebugPrintRelativeMapping()
    {
        if (!referenceCaptured)
        {
            Debug.LogError(
                "Reference has not been captured.",
                this);

            return;
        }

        if (!ValidateReferences())
            return;

        Vector3 currentUmiPosition =
            userWorkspace.InverseTransformPoint(umiTCP.position);

        Vector3 workspaceDelta =
            currentUmiPosition - umiReferencePosition;

        Vector3 controllerWorldDelta =
            userWorkspace.TransformVector(workspaceDelta);

        Vector3 ikTargetWorldDelta =
            ikTarget.position -
            frankaTargetReference.position;

        Quaternion currentUmiRotation =
            Quaternion.Inverse(userWorkspace.rotation) *
            umiTCP.rotation;

        Quaternion workspaceDeltaRotation =
            currentUmiRotation *
            Quaternion.Inverse(umiReferenceRotation);

        float controllerRotationDelta =
            Quaternion.Angle(
                Quaternion.identity,
                workspaceDeltaRotation);

        float ikTargetRotationDelta =
            Quaternion.Angle(
                frankaTargetReference.rotation,
                ikTarget.rotation);

        float umiTargetAbsoluteAngle =
            Quaternion.Angle(
                umiTCP.rotation,
                ikTarget.rotation);

        Debug.Log(
            $"MAPPING CHECK | " +
            $"Controller Distance=" +
            $"{controllerWorldDelta.magnitude:F4} m | " +
            $"IKTarget Distance=" +
            $"{ikTargetWorldDelta.magnitude:F4} m | " +
            $"Controller Rotation=" +
            $"{controllerRotationDelta:F2} deg | " +
            $"IKTarget Rotation=" +
            $"{ikTargetRotationDelta:F2} deg | " +
            $"UMI-Target Angle=" +
            $"{umiTargetAbsoluteAngle:F2} deg | " +
            $"Orientation Enabled={enableOrientationTracking} | " +
            $"Motion Started={motionStarted} | " +
            $"Start Timer={motionStartTimer:F3} s",
            this);
    }

    private bool ValidateReferences()
    {
        if (umiTCP == null)
        {
            Debug.LogError("UMI TCP is not assigned.", this);
            return false;
        }

        if (ikTarget == null)
        {
            Debug.LogError("IK Target is not assigned.", this);
            return false;
        }

        if (frankaTCP == null)
        {
            Debug.LogError("Franka TCP is not assigned.", this);
            return false;
        }

        if (userWorkspace == null)
        {
            Debug.LogError(
                "UserWorkspace is not assigned.",
                this);

            return false;
        }

        if (frankaTargetReference == null)
        {
            Debug.LogError(
                "FrankaTargetReference is not assigned.",
                this);

            return false;
        }

        if (ikTarget.parent != frankaTargetReference)
        {
            Debug.LogError(
                "IKTarget must be a child of " +
                "FrankaTargetReference.",
                this);

            return false;
        }

        return true;
    }

    private bool HasUsablePoseReferences()
    {
        Transform[] references =
        {
            umiTCP,
            ikTarget,
            frankaTCP,
            userWorkspace,
            frankaTargetReference
        };

        foreach (Transform reference in references)
        {
            if (reference == null ||
                !IsFinite(reference.position) ||
                !IsUsable(reference.rotation) ||
                !IsFinite(reference.lossyScale) ||
                Mathf.Abs(reference.lossyScale.x) < 1e-8f ||
                Mathf.Abs(reference.lossyScale.y) < 1e-8f ||
                Mathf.Abs(reference.lossyScale.z) < 1e-8f)
            {
                return false;
            }
        }

        return ikTarget.parent == frankaTargetReference;
    }

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) &&
               !float.IsInfinity(value);
    }

    private static bool IsFinite(Vector3 value)
    {
        return IsFinite(value.x) &&
               IsFinite(value.y) &&
               IsFinite(value.z);
    }

    private static bool IsUsable(Quaternion value)
    {
        if (!IsFinite(value.x) ||
            !IsFinite(value.y) ||
            !IsFinite(value.z) ||
            !IsFinite(value.w))
        {
            return false;
        }

        double magnitudeSquared =
            (double)value.x * value.x +
            (double)value.y * value.y +
            (double)value.z * value.z +
            (double)value.w * value.w;

        return magnitudeSquared > 1e-12;
    }
}
