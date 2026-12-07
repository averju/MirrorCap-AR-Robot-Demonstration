using UnityEngine;
using UnityEngine.XR;

public class LeftControllerPoseProbe : MonoBehaviour
{
    private const InputTrackingState RequiredPose =
        InputTrackingState.Position | InputTrackingState.Rotation;

    private bool? previousValid;
    private float nextLogTime;

    private void Update()
    {
        InputDevice device = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);

        bool hasPosition = device.TryGetFeatureValue(
            CommonUsages.devicePosition, out Vector3 position);
        bool hasRotation = device.TryGetFeatureValue(
            CommonUsages.deviceRotation, out Quaternion rotation);

        bool valid = device.isValid
            && device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked)
            && tracked
            && device.TryGetFeatureValue(
                CommonUsages.trackingState, out InputTrackingState state)
            && (state & RequiredPose) == RequiredPose
            && hasPosition
            && hasRotation;

        float now = Time.unscaledTime;
        if (previousValid == valid && now < nextLogTime)
            return;

        previousValid = valid;
        nextLogTime = now + 0.5f;

        bool hasTrackedFlag =
            device.TryGetFeatureValue(CommonUsages.isTracked, out bool isTracked);

        bool hasState =
            device.TryGetFeatureValue(
                CommonUsages.trackingState, out InputTrackingState trackingState);

        string positionText = hasPosition ? position.ToString("F3") : "unavailable";
        string rotationText = hasRotation ? rotation.ToString("F3") : "unavailable";
        string trackedText = hasTrackedFlag ? isTracked.ToString() : "unavailable";
        string stateText = hasState ? trackingState.ToString() : "unavailable";

        Debug.Log(
            $"[LeftPose] t={now:F2} valid={valid} " +
            $"isTracked={trackedText} state={stateText} " +
            $"position={positionText} rotation={rotationText}",
            this);
    }
}