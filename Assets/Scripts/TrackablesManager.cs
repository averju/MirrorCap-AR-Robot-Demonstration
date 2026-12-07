using System;
using Meta.XR.MRUtilityKit;
using UnityEngine;

/// <summary>
/// Uses ONE specific fixed QR code as the physical reference
/// for the experiment UserWorkspace.
///
/// Accepted QR payload:
/// UMI_WORKSPACE_01
///
/// Workflow:
///
/// Physical workspace QR
///         ↓
/// MRUK detects QR
///         ↓
/// Check QR payload
///         ↓
/// Only UMI_WORKSPACE_01 is accepted
///         ↓
/// QRTrackingRoot aligns to QR pose
///         ↓
/// WorkspaceFromQR provides optional local offset
///         ↓
/// UserWorkspace copies the pose ONCE
///         ↓
/// Workspace is locked
///
/// Other QR codes are ignored completely.
///
/// The QR is NOT used for UMI tracking.
/// The Quest controller tracks the UMI separately.
/// </summary>
public class TrackablesManager : MonoBehaviour
{
    // ============================================================
    // 1. QR IDENTIFICATION
    // ============================================================

    [Header("Workspace QR Identification")]

    [Tooltip(
        "Only a QR code containing exactly this text " +
        "will be accepted as the workspace QR."
    )]
    [SerializeField]
    private string workspaceQrPayload = "UMI_WORKSPACE_01";


    // ============================================================
    // 2. WORKSPACE REFERENCES
    // ============================================================

    [Header("Workspace References")]

    [Tooltip(
        "Root object aligned with the detected workspace QR."
    )]
    [SerializeField]
    private Transform qrTrackingRoot;


    [Tooltip(
        "Child of QRTrackingRoot used to define an optional " +
        "offset between the QR centre and the actual workspace origin."
    )]
    [SerializeField]
    private Transform workspaceFromQR;


    [Tooltip(
        "Fixed experiment coordinate frame."
    )]
    [SerializeField]
    private Transform userWorkspace;


    // ============================================================
    // 3. CALIBRATION
    // ============================================================

    [Header("Workspace Calibration")]

    [Tooltip(
        "Lock UserWorkspace after the first successful calibration."
    )]
    [SerializeField]
    private bool lockAfterCalibration = true;


    [Tooltip(
        "True after the accepted workspace QR has calibrated " +
        "UserWorkspace."
    )]
    [SerializeField]
    private bool workspaceLocked = false;


    // Track the accepted workspace QR only.
    private MRUKTrackable activeWorkspaceTrackable;


    // ============================================================
    // 4. AUDIO
    // ============================================================

    [Header("Audio Settings")]

    [SerializeField]
    private AudioClip detectionSound;


    // ============================================================
    // 5. OPTIONAL VISUAL OVERLAY
    // ============================================================

    [Header("Visual Overlay")]

    [SerializeField]
    private Sprite squareImage;

    [SerializeField]
    private float squareSize = 0.1f;


    private GameObject squareOverlay;
    private SpriteRenderer overlayRenderer;


    // ============================================================
    // 6. TRACKABLE ADDED
    // ============================================================

    public void OnTrackableAdded(
        MRUKTrackable trackable
    )
    {
        if (trackable == null)
        {
            Debug.LogWarning(
                "Trackable is null."
            );

            return;
        }


        // --------------------------------------------------------
        // Read QR payload
        // --------------------------------------------------------

        string payload =
            trackable.MarkerPayloadString;


        Debug.Log(
            $"QR DETECTED | " +
            $"Type={trackable.TrackableType} | " +
            $"Payload={payload}"
        );


        // --------------------------------------------------------
        // Ignore every QR except our dedicated workspace QR.
        // --------------------------------------------------------

        if (!IsWorkspaceQR(trackable))
        {
            Debug.Log(
                $"QR IGNORED | " +
                $"Payload={payload}"
            );

            return;
        }


        Debug.Log(
            $"WORKSPACE QR ACCEPTED | " +
            $"Payload={payload}"
        );


        activeWorkspaceTrackable =
            trackable;


        PlayDetectionSound(
            trackable.transform.position
        );


        CreateOrAttachOverlay(
            trackable
        );


        // --------------------------------------------------------
        // Only calibrate if workspace is not already locked.
        // --------------------------------------------------------

        if (!workspaceLocked)
        {
            CalibrateWorkspace(
                trackable
            );
        }
    }


    // ============================================================
    // 7. TRACKABLE UPDATED
    // ============================================================

    public void OnTrackableUpdated(
        MRUKTrackable trackable
    )
    {
        if (trackable == null)
            return;


        // Ignore all unrelated QR codes.
        if (!IsWorkspaceQR(trackable))
            return;


        activeWorkspaceTrackable =
            trackable;


        // Once locked, QR jitter must NOT move UserWorkspace.
        if (workspaceLocked)
            return;


        CalibrateWorkspace(
            trackable
        );
    }


    // ============================================================
    // 8. TRACKABLE REMOVED
    // ============================================================

    public void OnTrackableRemoved(
        MRUKTrackable trackable
    )
    {
        if (trackable == null)
            return;


        // Ignore removal of unrelated QR codes.
        if (!IsWorkspaceQR(trackable))
            return;


        Debug.Log(
            "WORKSPACE QR LOST | " +
            "UserWorkspace remains fixed."
        );


        if (squareOverlay != null)
        {
            Destroy(
                squareOverlay
            );

            squareOverlay = null;
            overlayRenderer = null;
        }


        if (activeWorkspaceTrackable ==
            trackable)
        {
            activeWorkspaceTrackable =
                null;
        }


        // IMPORTANT:
        //
        // UserWorkspace is NOT moved.
        // Workspace calibration is NOT automatically reset.
    }


    // ============================================================
    // 9. CHECK WORKSPACE QR PAYLOAD
    // ============================================================

    private bool IsWorkspaceQR(
        MRUKTrackable trackable
    )
    {
        if (trackable == null)
            return false;


        string payload =
            trackable.MarkerPayloadString;


        if (string.IsNullOrEmpty(payload))
            return false;


        return string.Equals(
            payload.Trim(),
            workspaceQrPayload.Trim(),
            StringComparison.Ordinal
        );
    }


    // ============================================================
    // 10. WORKSPACE CALIBRATION
    // ============================================================

    private void CalibrateWorkspace(
        MRUKTrackable trackable
    )
    {
        if (qrTrackingRoot == null)
        {
            Debug.LogError(
                "QR Tracking Root is not assigned."
            );

            return;
        }


        if (workspaceFromQR == null)
        {
            Debug.LogError(
                "Workspace From QR is not assigned."
            );

            return;
        }


        if (userWorkspace == null)
        {
            Debug.LogError(
                "UserWorkspace is not assigned."
            );

            return;
        }


        // --------------------------------------------------------
        // A. Align QRTrackingRoot to physical QR
        // --------------------------------------------------------

        qrTrackingRoot.SetPositionAndRotation(
            trackable.transform.position,
            trackable.transform.rotation
        );


        // --------------------------------------------------------
        // B. Copy WorkspaceFromQR world pose into UserWorkspace
        // --------------------------------------------------------

        userWorkspace.SetPositionAndRotation(
            workspaceFromQR.position,
            workspaceFromQR.rotation
        );


        // --------------------------------------------------------
        // C. Lock workspace
        // --------------------------------------------------------

        if (lockAfterCalibration)
        {
            workspaceLocked = true;
        }


        Debug.Log(
            $"USER WORKSPACE CALIBRATED | " +
            $"Payload={workspaceQrPayload} | " +
            $"Position={userWorkspace.position:F3} | " +
            $"Rotation={userWorkspace.rotation.eulerAngles:F1} | " +
            $"Locked={workspaceLocked}"
        );
    }


    // ============================================================
    // 11. RESET CALIBRATION
    // ============================================================

    [ContextMenu("Reset Workspace Calibration")]
    public void ResetWorkspaceCalibration()
    {
        workspaceLocked = false;

        activeWorkspaceTrackable =
            null;


        Debug.Log(
            "Workspace calibration reset. " +
            $"Waiting for QR: {workspaceQrPayload}"
        );
    }


    // ============================================================
    // 12. OPTIONAL QR OVERLAY
    // ============================================================

    private void CreateOrAttachOverlay(
        MRUKTrackable trackable
    )
    {
        if (squareImage == null)
            return;


        if (squareOverlay == null)
        {
            squareOverlay =
                new GameObject(
                    "WorkspaceQRFrame"
                );


            overlayRenderer =
                squareOverlay.AddComponent<
                    SpriteRenderer
                >();


            overlayRenderer.sprite =
                squareImage;


            overlayRenderer.color =
                new Color(
                    0f,
                    1f,
                    1f,
                    0.8f
                );
        }


        squareOverlay.transform.SetParent(
            trackable.transform
        );


        squareOverlay.transform.localPosition =
            Vector3.zero;


        squareOverlay.transform.localRotation =
            Quaternion.identity;


        squareOverlay.transform.localScale =
            Vector3.one *
            squareSize;


        squareOverlay.SetActive(
            true
        );
    }


    // ============================================================
    // 13. AUDIO
    // ============================================================

    private void PlayDetectionSound(
        Vector3 position
    )
    {
        if (detectionSound == null)
            return;


        AudioSource.PlayClipAtPoint(
            detectionSound,
            position
        );
    }
}