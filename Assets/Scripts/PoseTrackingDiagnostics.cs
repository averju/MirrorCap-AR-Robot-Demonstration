using UnityEngine;

[DefaultExecutionOrder(10000)]
public class PoseTrackingDiagnostics : MonoBehaviour
{
    [Header("Tracked References")]
    [SerializeField] private Transform umiTCP;
    [SerializeField] private Transform ikTarget;
    [SerializeField] private Transform frankaTCP;

    [Header("Logging")]
    [SerializeField] private bool logContinuously = true;
    [SerializeField] private float logIntervalSeconds = 0.25f;

    [Header("Runtime World Position")]
    [SerializeField] private Vector3 umiWorldPosition;
    [SerializeField] private Vector3 ikTargetWorldPosition;
    [SerializeField] private Vector3 frankaWorldPosition;

    [Header("Runtime World Euler Angles")]
    [SerializeField] private Vector3 umiWorldEuler;
    [SerializeField] private Vector3 ikTargetWorldEuler;
    [SerializeField] private Vector3 frankaWorldEuler;

    [Header("Runtime Local Position")]
    [SerializeField] private Vector3 umiLocalPosition;
    [SerializeField] private Vector3 ikTargetLocalPosition;
    [SerializeField] private Vector3 frankaLocalPosition;

    [Header("Runtime Local Euler Angles")]
    [SerializeField] private Vector3 umiLocalEuler;
    [SerializeField] private Vector3 ikTargetLocalEuler;
    [SerializeField] private Vector3 frankaLocalEuler;

    [Header("Tracking Errors")]
    [SerializeField] private float ikTargetToFrankaPositionError;
    [SerializeField] private float ikTargetToFrankaRotationError;
    [SerializeField] private float umiToIkTargetPositionError;
    [SerializeField] private float umiToIkTargetRotationError;

    private float nextLogTime;

    private void LateUpdate()
    {
        if (!HasValidReferences())
            return;

        UpdateRuntimeValues();

        if (logContinuously &&
            Time.unscaledTime >= nextLogTime)
        {
            nextLogTime =
                Time.unscaledTime +
                Mathf.Max(0.05f, logIntervalSeconds);

            PrintDiagnostics();
        }
    }

    private bool HasValidReferences()
    {
        return umiTCP != null &&
               ikTarget != null &&
               frankaTCP != null;
    }

    private void UpdateRuntimeValues()
    {
        umiWorldPosition = umiTCP.position;
        ikTargetWorldPosition = ikTarget.position;
        frankaWorldPosition = frankaTCP.position;

        umiWorldEuler = umiTCP.eulerAngles;
        ikTargetWorldEuler = ikTarget.eulerAngles;
        frankaWorldEuler = frankaTCP.eulerAngles;

        umiLocalPosition = umiTCP.localPosition;
        ikTargetLocalPosition = ikTarget.localPosition;
        frankaLocalPosition = frankaTCP.localPosition;

        umiLocalEuler = umiTCP.localEulerAngles;
        ikTargetLocalEuler = ikTarget.localEulerAngles;
        frankaLocalEuler = frankaTCP.localEulerAngles;

        ikTargetToFrankaPositionError =
            Vector3.Distance(
                ikTarget.position,
                frankaTCP.position);

        ikTargetToFrankaRotationError =
            Quaternion.Angle(
                ikTarget.rotation,
                frankaTCP.rotation);

        umiToIkTargetPositionError =
            Vector3.Distance(
                umiTCP.position,
                ikTarget.position);

        umiToIkTargetRotationError =
            Quaternion.Angle(
                umiTCP.rotation,
                ikTarget.rotation);
    }

    private void PrintDiagnostics()
    {
        Debug.Log(
            "POSE TRACKING DIAGNOSTICS\n" +

            $"UMITCP World Position: " +
            $"{FormatVector(umiWorldPosition)}\n" +

            $"IKTarget World Position: " +
            $"{FormatVector(ikTargetWorldPosition)}\n" +

            $"FrankaTCP World Position: " +
            $"{FormatVector(frankaWorldPosition)}\n\n" +

            $"UMITCP World Euler: " +
            $"{FormatVector(umiWorldEuler)}\n" +

            $"IKTarget World Euler: " +
            $"{FormatVector(ikTargetWorldEuler)}\n" +

            $"FrankaTCP World Euler: " +
            $"{FormatVector(frankaWorldEuler)}\n\n" +

            $"IKTarget-Franka Position Error: " +
            $"{ikTargetToFrankaPositionError:F4} m\n" +

            $"IKTarget-Franka Rotation Error: " +
            $"{ikTargetToFrankaRotationError:F2} deg\n" +

            $"UMITCP-IKTarget Position Difference: " +
            $"{umiToIkTargetPositionError:F4} m\n" +

            $"UMITCP-IKTarget Rotation Difference: " +
            $"{umiToIkTargetRotationError:F2} deg",
            this);
    }

    private static string FormatVector(Vector3 value)
    {
        return $"({value.x:F3}, {value.y:F3}, {value.z:F3})";
    }
}