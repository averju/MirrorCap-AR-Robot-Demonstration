using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

public class DigitalTableReference : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Transform frankaTCP;
    [SerializeField] private Transform workspaceFrame;

    [Header("Table Placement")]
    [Tooltip("Distance from FrankaTCP to the table's top surface.")]
    [SerializeField] private float tcpToTableSurface = 0.10f;

    [Tooltip("Thickness of the table cube.")]
    [SerializeField] private float tableThickness = 0.02f;

    [ContextMenu("Place Table 10 cm Under Franka TCP")]
    public void PlaceTableUnderFrankaTCP()
    {
        if (frankaTCP == null)
        {
            Debug.LogError(
                "Assign FrankaTCP before placing the table.",
                this
            );

            return;
        }

        Vector3 upDirection = workspaceFrame != null
            ? workspaceFrame.up.normalized
            : Vector3.up;

        float centerOffset =
            tcpToTableSurface + tableThickness * 0.5f;

#if UNITY_EDITOR
        Undo.RecordObject(
            transform,
            "Place Digital Table Under Franka TCP"
        );
#endif

        // Keep the table centred below the initial FrankaTCP position.
        transform.position =
            frankaTCP.position -
            upDirection * centerOffset;

        // Keep the table horizontal and aligned with the workspace yaw.
        if (workspaceFrame != null)
        {
            Vector3 forward = Vector3.ProjectOnPlane(
                workspaceFrame.forward,
                upDirection
            );

            if (forward.sqrMagnitude > 0.0001f)
            {
                transform.rotation = Quaternion.LookRotation(
                    forward.normalized,
                    upDirection
                );
            }
        }
        else
        {
            transform.rotation = Quaternion.identity;
        }

#if UNITY_EDITOR
        EditorUtility.SetDirty(transform);
#endif

        Debug.Log(
            $"DIGITAL TABLE PLACED | " +
            $"TCP={frankaTCP.position:F3} | " +
            $"Table centre={transform.position:F3} | " +
            $"Surface clearance={tcpToTableSurface:F3} m",
            this
        );
    }
}