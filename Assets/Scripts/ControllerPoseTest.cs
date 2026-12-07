using UnityEngine;

public class ControllerPoseTest : MonoBehaviour
{
    [Header("Controller Reference")]
    [SerializeField] private Transform rightController;

    [Header("Debug Logging")]
    [Tooltip("How often the controller pose is printed.")]
    [SerializeField] private float logInterval = 1.0f;

    private float nextLogTime = 0f;


    private void Update()
    {
        if (rightController == null)
            return;


        if (Time.unscaledTime < nextLogTime)
            return;


        nextLogTime =
            Time.unscaledTime + logInterval;


        Vector3 position =
            rightController.position;

        Vector3 rotation =
            rightController.eulerAngles;


        Debug.Log(
            $"Right Controller World Pose | " +
            $"Position=({position.x:F3}, " +
            $"{position.y:F3}, " +
            $"{position.z:F3}) | " +
            $"Rotation=({rotation.x:F1}, " +
            $"{rotation.y:F1}, " +
            $"{rotation.z:F1})"
        );
    }
}