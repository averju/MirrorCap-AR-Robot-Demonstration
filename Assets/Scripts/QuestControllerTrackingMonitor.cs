using UnityEngine;
using UnityEngine.XR;

public class QuestControllerTrackingMonitor : MonoBehaviour
{
    [SerializeField]
    private XRNode controllerNode = XRNode.RightHand;

    [SerializeField]
    private float stableTrackingSeconds = 0.5f;

    private InputDevice controllerDevice;

    private bool previousFullyTracked;
    private bool hasPreviousState;

    private float trackingRestoredTime = -1f;

    public bool IsFullyTracked { get; private set; }

    public bool IsStableTracked =>
        IsFullyTracked &&
        trackingRestoredTime >= 0f &&
        Time.unscaledTime - trackingRestoredTime >=
        stableTrackingSeconds;

    private void OnEnable()
    {
        InputDevices.deviceConnected += OnDeviceConnected;
        InputDevices.deviceDisconnected += OnDeviceDisconnected;

        RefreshDevice();
    }

    private void OnDisable()
    {
        InputDevices.deviceConnected -= OnDeviceConnected;
        InputDevices.deviceDisconnected -= OnDeviceDisconnected;
    }

    private void Update()
    {
        if (!controllerDevice.isValid)
        {
            RefreshDevice();
        }

        bool hasIsTracked =
            controllerDevice.TryGetFeatureValue(
                CommonUsages.isTracked,
                out bool isTracked
            );

        bool hasTrackingState =
            controllerDevice.TryGetFeatureValue(
                CommonUsages.trackingState,
                out InputTrackingState trackingState
            );

        bool hasPosition =
            hasTrackingState &&
            (trackingState & InputTrackingState.Position) != 0;

        bool hasRotation =
            hasTrackingState &&
            (trackingState & InputTrackingState.Rotation) != 0;

        IsFullyTracked =
            controllerDevice.isValid &&
            hasIsTracked &&
            isTracked &&
            hasPosition &&
            hasRotation;

        if (!hasPreviousState ||
            IsFullyTracked != previousFullyTracked)
        {
            if (IsFullyTracked)
            {
                trackingRestoredTime = Time.unscaledTime;

                Debug.Log(
                    $"CONTROLLER TRACKING RESTORED | " +
                    $"Device={controllerDevice.name} | " +
                    $"State={trackingState}",
                    this
                );
            }
            else
            {
                trackingRestoredTime = -1f;

                Debug.LogWarning(
                    $"CONTROLLER TRACKING LOST | " +
                    $"DeviceValid={controllerDevice.isValid} | " +
                    $"IsTracked={isTracked} | " +
                    $"HasTrackingState={hasTrackingState} | " +
                    $"State={trackingState}",
                    this
                );
            }

            previousFullyTracked = IsFullyTracked;
            hasPreviousState = true;
        }
    }

    private void RefreshDevice()
    {
        controllerDevice =
            InputDevices.GetDeviceAtXRNode(
                controllerNode
            );
	/*
        Debug.Log(
            $"CONTROLLER DEVICE REFRESHED | " +
            $"Node={controllerNode} | " +
            $"Valid={controllerDevice.isValid} | " +
            $"Name={controllerDevice.name}",
            this
        );
	*/
    }

    private void OnDeviceConnected(InputDevice device)
    {
        if ((device.characteristics &
             InputDeviceCharacteristics.Right) != 0 &&
            (device.characteristics &
             InputDeviceCharacteristics.Controller) != 0)
        {
            RefreshDevice();
        }
    }

    private void OnDeviceDisconnected(InputDevice device)
    {
        if (device == controllerDevice)
        {
            IsFullyTracked = false;
            trackingRestoredTime = -1f;

            Debug.LogWarning(
                "RIGHT CONTROLLER DISCONNECTED.",
                this
            );
        }
    }
}