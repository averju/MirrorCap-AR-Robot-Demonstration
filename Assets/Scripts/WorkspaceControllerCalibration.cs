using System.Collections;
using UnityEngine;

public class WorkspaceControllerCalibration : MonoBehaviour
{
    [Header("References")]
    [Tooltip("Position source only. The assigned Transform determines what is sampled.")]
    [SerializeField] private Transform controller;

    [Tooltip("CenterEyeAnchor. Its horizontal forward direction defines workspace yaw.")]
    [SerializeField] private Transform headset;

    [SerializeField] private Transform userWorkspace;

    [Header("Workspace Calibration Offset")]
    [SerializeField]
    private Vector3 workspacePositionOffset =
        new Vector3(0f, 0f, 1.5f);

    [Header("Initial Preview Placement")]
    [SerializeField] private bool enableInitialPreview = true;
    [SerializeField] private float previewDistance = 1.5f;
    [SerializeField] private float previewHeightOffset = -0.55f;
    [SerializeField] private float previewDelay = 0.75f;

    [Header("Calibration Stability")]
    [SerializeField] private float calibrationSampleTime = 0.35f;

    [Header("Calibration State")]
    [SerializeField] private bool workspaceCalibrated;
    [SerializeField] private bool calibrationInProgress;

    public bool WorkspaceCalibrated => workspaceCalibrated;
    public bool CalibrationInProgress => calibrationInProgress;

    public bool LastCalibrationSucceeded { get; private set; }

    public string LastCalibrationMessage { get; private set; } =
        "Not calibrated.";

    public Transform PositionSource => controller;
    public Transform HeadingSource => headset;
    public float CalibrationSampleTime => calibrationSampleTime;

    private Coroutine calibrationRoutine;
    private Coroutine previewRoutine;

    private void Start()
    {
        workspaceCalibrated = false;
        calibrationInProgress = false;
        LastCalibrationSucceeded = false;

        if (enableInitialPreview)
        {
            previewRoutine =
                StartCoroutine(PlaceInitialPreviewAfterDelay());
        }
    }

    private void OnDisable()
    {
        CancelCalibration();
        CancelPreview();
    }

    private void CancelPreview()
    {
        if (previewRoutine != null)
            StopCoroutine(previewRoutine);

        previewRoutine = null;
    }

    private IEnumerator PlaceInitialPreviewAfterDelay()
    {
        yield return new WaitForSecondsRealtime(
            Mathf.Max(0f, previewDelay)
        );

        previewRoutine = null;

        if (!workspaceCalibrated && !calibrationInProgress)
            PlaceInitialPreview();
    }

    private bool TryGetHeading(out Quaternion rotation)
    {
        rotation = Quaternion.identity;

        if (headset == null)
            return false;

        Vector3 forward = Vector3.ProjectOnPlane(
            headset.forward,
            Vector3.up
        );

        if (!Finite(forward) || forward.sqrMagnitude < 0.0001f)
            return false;

        rotation = Quaternion.LookRotation(
            forward.normalized,
            Vector3.up
        );

        return true;
    }

    [ContextMenu("Place Initial Workspace Preview")]
    public void PlaceInitialPreview()
    {
        if (calibrationInProgress ||
            userWorkspace == null ||
            headset == null)
        {
            return;
        }

        if (!TryGetHeading(out Quaternion rotation) ||
            !Finite(headset.position))
        {
            return;
        }

        Vector3 position =
            headset.position +
            rotation * Vector3.forward * previewDistance +
            Vector3.up * previewHeightOffset;

        if (!Finite(position))
            return;

        userWorkspace.SetPositionAndRotation(
            position,
            rotation
        );
    }

    [ContextMenu("Calibrate Workspace From Controller")]
    public void CalibrateWorkspace()
    {
        if (calibrationInProgress)
            return;

        LastCalibrationSucceeded = false;

        if (!Application.isPlaying || !isActiveAndEnabled)
        {
            Fail(
                "Calibration requires an active component in Play mode."
            );
            return;
        }

        if (controller == null ||
            headset == null ||
            userWorkspace == null)
        {
            Fail("Assign Controller, Headset and User Workspace.");
            return;
        }

        if (!Finite(calibrationSampleTime) ||
            calibrationSampleTime <= 0f ||
            !Finite(workspacePositionOffset))
        {
            Fail(
                "Sample time must be positive and offsets must be finite."
            );
            return;
        }

        CancelPreview();

        calibrationInProgress = true;
        LastCalibrationMessage =
            "Sampling " + controller.name + " position...";

        calibrationRoutine =
            StartCoroutine(CalibrateWorkspaceRoutine());
    }

    private IEnumerator CalibrateWorkspaceRoutine()
    {
        // Keep this operation bound to its original references.
        Transform source = controller;
        Transform heading = headset;
        Transform workspace = userWorkspace;

        Vector3 offset = workspacePositionOffset;
        float duration = calibrationSampleTime;

        Vector3 sum = Vector3.zero;
        int count = 0;
        float elapsed = 0f;

        while (elapsed < duration)
        {
            if (source == null ||
                heading == null ||
                workspace == null ||
                controller != source ||
                headset != heading ||
                userWorkspace != workspace ||
                !source.gameObject.activeInHierarchy ||
                !Finite(source.position))
            {
                Fail(
                    "Calibration source became unavailable or changed."
                );
                yield break;
            }

            sum += source.position;
            count++;

            elapsed += Time.unscaledDeltaTime;

            yield return null;
        }

        if (source == null ||
            heading == null ||
            workspace == null ||
            controller != source ||
            headset != heading ||
            userWorkspace != workspace ||
            !source.gameObject.activeInHierarchy ||
            count == 0 ||
            !Finite(sum) ||
            !TryGetHeading(out Quaternion rotation))
        {
            Fail(
                "Calibration failed: invalid samples, references or headset heading."
            );
            yield break;
        }

        Vector3 average = sum / count;
        Vector3 position = average + rotation * offset;

        if (!Finite(position))
        {
            Fail("Calibration produced a non-finite position.");
            yield break;
        }

        workspace.SetPositionAndRotation(
            position,
            rotation
        );

        workspaceCalibrated = true;
        calibrationInProgress = false;
        calibrationRoutine = null;

        LastCalibrationSucceeded = true;
        LastCalibrationMessage =
            "Workspace calibrated from " + source.name + ".";

        Debug.Log(
            $"WORKSPACE CALIBRATED | Source={source.name} | " +
            $"Position={average:F3} | Workspace={position:F3} | " +
            $"Headset yaw={rotation.eulerAngles.y:F1} | Samples={count}",
            this
        );
    }

    public void CancelCalibration()
    {
        bool wasRunning = calibrationInProgress;

        if (calibrationRoutine != null)
            StopCoroutine(calibrationRoutine);

        calibrationRoutine = null;
        calibrationInProgress = false;

        if (wasRunning)
        {
            LastCalibrationSucceeded = false;
            LastCalibrationMessage =
                "Calibration cancelled; workspace pose preserved.";
        }
    }

    [ContextMenu("Reset Workspace Calibration")]
    public void ResetCalibration()
    {
        CancelCalibration();
        CancelPreview();

        workspaceCalibrated = false;
        LastCalibrationSucceeded = false;
        LastCalibrationMessage = "Calibration state reset.";

        if (enableInitialPreview)
            PlaceInitialPreview();
    }

    private void Fail(string message)
    {
        calibrationInProgress = false;
        calibrationRoutine = null;
        LastCalibrationSucceeded = false;
        LastCalibrationMessage = message;

        Debug.LogError(message, this);
    }

    private static bool Finite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    private static bool Finite(Vector3 value)
    {
        return Finite(value.x) &&
               Finite(value.y) &&
               Finite(value.z);
    }
}