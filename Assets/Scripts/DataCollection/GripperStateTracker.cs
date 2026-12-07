using System;
using UnityEngine;

public class GripperStateTracker : MonoBehaviour
{
    public enum GripperState
    {
        Unknown,
        Open,
        HoldingObject,
        Released
    }

    [Header("References")]
    [SerializeField] private FSRSerialReceiver fsrReceiver;

    [Header("Runtime State")]
    [SerializeField]
    private GripperState currentState =
        GripperState.Unknown;

    [SerializeField] private bool trialActive;
    [SerializeField] private bool graspDetectedThisTrial;
    [SerializeField] private bool releaseDetectedThisTrial;
    [SerializeField] private int graspEventCount;
    [SerializeField] private int releaseEventCount;

    public GripperState CurrentState => currentState;
    public bool TrialActive => trialActive;
    public bool GraspDetectedThisTrial => graspDetectedThisTrial;
    public bool ReleaseDetectedThisTrial => releaseDetectedThisTrial;
    public int GraspEventCount => graspEventCount;
    public int ReleaseEventCount => releaseEventCount;

    public long LastGraspSequence { get; private set; } = -1;
    public long LastReleaseSequence { get; private set; } = -1;

    public double LastGraspSensorTimeSeconds { get; private set; } = -1.0;
    public double LastReleaseSensorTimeSeconds { get; private set; } = -1.0;

    public event Action<GripperState> StateChanged;
    public event Action GraspDetected;
    public event Action ReleaseDetected;

    private void Awake()
    {
        if (fsrReceiver == null)
        {
            fsrReceiver = GetComponent<FSRSerialReceiver>();
        }
    }

    private void OnEnable()
    {
        SubscribeToReceiver();
    }

    private void Start()
    {
        RefreshStateFromReceiver();
    }

    private void OnDisable()
    {
        UnsubscribeFromReceiver();
    }

    public void BeginTrial()
    {
        trialActive = true;
        graspDetectedThisTrial = false;
        releaseDetectedThisTrial = false;
        graspEventCount = 0;
        releaseEventCount = 0;

        LastGraspSequence = -1;
        LastReleaseSequence = -1;
        LastGraspSensorTimeSeconds = -1.0;
        LastReleaseSensorTimeSeconds = -1.0;

        if (fsrReceiver == null || !fsrReceiver.SignalValid)
        {
            SetState(GripperState.Unknown);

            Debug.LogWarning(
                "GRIPPER TRIAL STARTED | FSR signal is not valid."
            );

            return;
        }

        if (fsrReceiver.ContactDetected)
        {
            SetState(GripperState.HoldingObject);

            Debug.LogWarning(
                "GRIPPER TRIAL STARTED | Contact was already detected."
            );
        }
        else
        {
            SetState(GripperState.Open);

            Debug.Log(
                "GRIPPER TRIAL STARTED | InitialState=Open"
            );
        }
    }

    public void EndTrial()
    {
        trialActive = false;

        Debug.Log(
            $"GRIPPER TRIAL ENDED | " +
            $"State={currentState} | " +
            $"GraspEvents={graspEventCount} | " +
            $"ReleaseEvents={releaseEventCount}"
        );
    }

    public void ResetForNewTrial()
    {
        trialActive = false;
        graspDetectedThisTrial = false;
        releaseDetectedThisTrial = false;
        graspEventCount = 0;
        releaseEventCount = 0;

        LastGraspSequence = -1;
        LastReleaseSequence = -1;
        LastGraspSensorTimeSeconds = -1.0;
        LastReleaseSensorTimeSeconds = -1.0;

        RefreshStateFromReceiver();
    }

    private void SubscribeToReceiver()
    {
        if (fsrReceiver == null)
        {
            return;
        }

        fsrReceiver.ContactStarted += HandleContactStarted;
        fsrReceiver.ContactEnded += HandleContactEnded;
        fsrReceiver.SignalLost += HandleSignalLost;
        fsrReceiver.SignalRestored += HandleSignalRestored;
    }

    private void UnsubscribeFromReceiver()
    {
        if (fsrReceiver == null)
        {
            return;
        }

        fsrReceiver.ContactStarted -= HandleContactStarted;
        fsrReceiver.ContactEnded -= HandleContactEnded;
        fsrReceiver.SignalLost -= HandleSignalLost;
        fsrReceiver.SignalRestored -= HandleSignalRestored;
    }

    private void HandleContactStarted()
    {
        SetState(GripperState.HoldingObject);

        if (!trialActive)
        {
            return;
        }

        graspDetectedThisTrial = true;
        graspEventCount++;

        LastGraspSequence = fsrReceiver.SampleSequence;
        LastGraspSensorTimeSeconds =
            fsrReceiver.SensorTimestampSeconds;

        Debug.Log(
            $"GRIPPER GRASP DETECTED | " +
            $"Sequence={LastGraspSequence} | " +
            $"SensorTime={LastGraspSensorTimeSeconds:F3}"
        );

        GraspDetected?.Invoke();
    }

    private void HandleContactEnded()
    {
        if (!trialActive)
        {
            SetState(GripperState.Open);
            return;
        }

        if (!graspDetectedThisTrial)
        {
            SetState(GripperState.Open);
            return;
        }

        SetState(GripperState.Released);

        releaseDetectedThisTrial = true;
        releaseEventCount++;

        LastReleaseSequence = fsrReceiver.SampleSequence;
        LastReleaseSensorTimeSeconds =
            fsrReceiver.SensorTimestampSeconds;

        Debug.Log(
            $"GRIPPER RELEASE DETECTED | " +
            $"Sequence={LastReleaseSequence} | " +
            $"SensorTime={LastReleaseSensorTimeSeconds:F3}"
        );

        ReleaseDetected?.Invoke();
    }

    private void HandleSignalLost()
    {
        SetState(GripperState.Unknown);
    }

    private void HandleSignalRestored()
    {
        RefreshStateFromReceiver();
    }

    private void RefreshStateFromReceiver()
    {
        if (fsrReceiver == null || !fsrReceiver.SignalValid)
        {
            SetState(GripperState.Unknown);
            return;
        }

        if (fsrReceiver.ContactDetected)
        {
            SetState(GripperState.HoldingObject);
            return;
        }

        if (trialActive && releaseDetectedThisTrial)
        {
            SetState(GripperState.Released);
            return;
        }

        SetState(GripperState.Open);
    }

    private void SetState(GripperState newState)
    {
        if (currentState == newState)
        {
            return;
        }

        GripperState previousState = currentState;
        currentState = newState;

        Debug.Log(
            $"GRIPPER STATE CHANGED | " +
            $"Previous={previousState} | " +
            $"Current={currentState}"
        );

        StateChanged?.Invoke(currentState);
    }

    [ContextMenu("DEBUG - Begin Gripper Trial")]
    private void DebugBeginTrial()
    {
        BeginTrial();
    }

    [ContextMenu("DEBUG - End Gripper Trial")]
    private void DebugEndTrial()
    {
        EndTrial();
    }

    [ContextMenu("DEBUG - Reset Gripper State")]
    private void DebugResetState()
    {
        ResetForNewTrial();
    }
}