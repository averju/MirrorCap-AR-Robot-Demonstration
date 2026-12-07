using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

public class FSRSerialReceiver : MonoBehaviour
{
    [Header("UDP Connection")]
    [SerializeField] private int udpPort = 5055;
    [SerializeField] private bool connectOnStart = true;

    [Header("Contact Detection")]
    [SerializeField] private float contactOnThreshold = 200f;
    [SerializeField] private float contactOffThreshold = 100f;
    [SerializeField] private float debounceSeconds = 0.10f;

    [Header("Signal Filtering")]
    [Range(0.01f, 1f)]
    [SerializeField] private float filterAlpha = 0.25f;

    [Header("Signal Validation")]
    [SerializeField] private float signalTimeoutSeconds = 0.50f;

    [Header("Debug")]
    [SerializeField] private bool logConnectionEvents = true;
    [SerializeField] private bool logContactEvents = true;
    [SerializeField] private bool logEverySample = false;

    public bool IsConnected { get; private set; }
    public bool SignalValid { get; private set; }
    public bool ContactDetected { get; private set; }

    public int RawValue { get; private set; }
    public float FilteredValue { get; private set; }

    public long SampleSequence { get; private set; } = -1;
    public long DroppedSampleCount { get; private set; }

    public double SensorTimestampSeconds { get; private set; }
    public double LastReceiveUnityTimeSeconds { get; private set; } = -1.0;

    public double SensorAgeSeconds
    {
        get
        {
            if (LastReceiveUnityTimeSeconds < 0.0)
            {
                return double.PositiveInfinity;
            }

            return Time.realtimeSinceStartupAsDouble -
                   LastReceiveUnityTimeSeconds;
        }
    }

    public event Action ContactStarted;
    public event Action ContactEnded;
    public event Action SignalLost;
    public event Action SignalRestored;

    private readonly ConcurrentQueue<SensorSample> sampleQueue =
        new ConcurrentQueue<SensorSample>();

    private readonly ConcurrentQueue<string> errorQueue =
        new ConcurrentQueue<string>();

    private UdpClient udpClient;
    private Thread udpThread;
    private volatile bool keepReading;

    private bool filterInitialized;
    private bool pendingStateActive;
    private bool pendingContactState;
    private double pendingStateStartSensorTime;

    private struct SensorSample
    {
        public long Sequence;
        public double SensorTimestampSeconds;
        public int RawValue;
    }

    private void Start()
    {
        if (connectOnStart)
        {
            Connect();
        }
    }

    private void Update()
    {
        ProcessErrors();
        ProcessSamples();
        UpdateSignalValidity();
    }

    public void Connect()
    {
        if (IsConnected || keepReading)
        {
            return;
        }

        ResetRuntimeState();

        try
        {
            IPEndPoint localEndPoint =
                new IPEndPoint(IPAddress.Loopback, udpPort);

            udpClient = new UdpClient(localEndPoint);
            udpClient.Client.ReceiveTimeout = 250;

            keepReading = true;

            udpThread = new Thread(ReadUdpLoop)
            {
                IsBackground = true,
                Name = "FSRUdpReceiver"
            };

            udpThread.Start();

            IsConnected = true;

            if (logConnectionEvents)
            {
                Debug.Log(
                    $"FSR UDP RECEIVER STARTED | " +
                    $"Address=127.0.0.1 | Port={udpPort}"
                );
            }
        }
        catch (Exception exception)
        {
            IsConnected = false;
            keepReading = false;

            Debug.LogError(
                $"FSR UDP START FAILED | " +
                $"Port={udpPort} | Error={exception.Message}"
            );

            CloseUdpClient();
        }
    }

    public void Disconnect()
    {
        bool wasConnected = IsConnected || keepReading;

        keepReading = false;
        CloseUdpClient();

        if (udpThread != null && udpThread.IsAlive)
        {
            udpThread.Join(500);
        }

        udpThread = null;
        IsConnected = false;

        SetSignalValid(false);

        if (wasConnected && logConnectionEvents)
        {
            Debug.Log("FSR UDP RECEIVER STOPPED");
        }
    }

    public void Reconnect()
    {
        Disconnect();
        Connect();
    }

    private void ReadUdpLoop()
    {
        IPEndPoint remoteEndPoint =
            new IPEndPoint(IPAddress.Any, 0);

        while (keepReading)
        {
            try
            {
                UdpClient activeClient = udpClient;

                if (activeClient == null)
                {
                    break;
                }

                byte[] data =
                    activeClient.Receive(ref remoteEndPoint);

                if (data == null || data.Length == 0)
                {
                    continue;
                }

                string payload =
                    Encoding.UTF8.GetString(data);

                string[] lines = payload.Split(
                    new[] { '\r', '\n' },
                    StringSplitOptions.RemoveEmptyEntries
                );

                foreach (string line in lines)
                {
                    SensorSample sample;

                    if (TryParseSample(line, out sample))
                    {
                        sampleQueue.Enqueue(sample);
                    }
                }
            }
            catch (SocketException exception)
            {
                if (exception.SocketErrorCode ==
                    SocketError.TimedOut)
                {
                    continue;
                }

                if (keepReading)
                {
                    errorQueue.Enqueue(exception.Message);
                }

                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (Exception exception)
            {
                if (keepReading)
                {
                    errorQueue.Enqueue(exception.Message);
                }

                break;
            }
        }

        keepReading = false;
    }

    private void CloseUdpClient()
    {
        UdpClient activeClient = udpClient;
        udpClient = null;

        if (activeClient == null)
        {
            return;
        }

        try
        {
            activeClient.Close();
        }
        catch (Exception exception)
        {
            if (keepReading)
            {
                errorQueue.Enqueue(exception.Message);
            }
        }
        finally
        {
            activeClient.Dispose();
        }
    }

    private static bool TryParseSample(
        string line,
        out SensorSample sample
    )
    {
        sample = default;

        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        string[] fields = line.Trim().Split(',');

        if (fields.Length != 4)
        {
            return false;
        }

        if (!string.Equals(
                fields[0].Trim(),
                "FSR",
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        long sequence;
        double timestampMilliseconds;
        int rawValue;

        bool sequenceValid = long.TryParse(
            fields[1].Trim(),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out sequence
        );

        bool timestampValid = double.TryParse(
            fields[2].Trim(),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out timestampMilliseconds
        );

        bool rawValueValid = int.TryParse(
            fields[3].Trim(),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out rawValue
        );

        if (!sequenceValid ||
            !timestampValid ||
            !rawValueValid)
        {
            return false;
        }

        sample.Sequence = sequence;
        sample.SensorTimestampSeconds =
            timestampMilliseconds / 1000.0;
        sample.RawValue = rawValue;

        return true;
    }

    private void ProcessSamples()
    {
        SensorSample sample;

        while (sampleQueue.TryDequeue(out sample))
        {
            if (SampleSequence >= 0 &&
                sample.Sequence > SampleSequence + 1)
            {
                DroppedSampleCount +=
                    sample.Sequence - SampleSequence - 1;
            }

            SampleSequence = sample.Sequence;
            SensorTimestampSeconds =
                sample.SensorTimestampSeconds;
            RawValue = sample.RawValue;

            LastReceiveUnityTimeSeconds =
                Time.realtimeSinceStartupAsDouble;

            if (!filterInitialized)
            {
                FilteredValue = RawValue;
                filterInitialized = true;
            }
            else
            {
                FilteredValue = Mathf.Lerp(
                    FilteredValue,
                    RawValue,
                    filterAlpha
                );
            }

            if (!SignalValid)
            {
                SetSignalValid(true);
            }

            UpdateContactState(
                sample.SensorTimestampSeconds
            );

            if (logEverySample)
            {
                Debug.Log(
                    $"FSR SAMPLE | " +
                    $"Sequence={SampleSequence} | " +
                    $"SensorTime={SensorTimestampSeconds:F3} | " +
                    $"Raw={RawValue} | " +
                    $"Filtered={FilteredValue:F1} | " +
                    $"Contact={ContactDetected} | " +
                    $"Dropped={DroppedSampleCount}"
                );
            }
        }
    }

    private void UpdateContactState(
        double currentSensorTime
    )
    {
        bool candidateState;

        if (ContactDetected)
        {
            candidateState =
                FilteredValue > contactOffThreshold;
        }
        else
        {
            candidateState =
                FilteredValue >= contactOnThreshold;
        }

        if (candidateState == ContactDetected)
        {
            pendingStateActive = false;
            return;
        }

        if (!pendingStateActive ||
            pendingContactState != candidateState)
        {
            pendingContactState = candidateState;
            pendingStateStartSensorTime =
                currentSensorTime;
            pendingStateActive = true;
            return;
        }

        double pendingDuration =
            currentSensorTime -
            pendingStateStartSensorTime;

        if (pendingDuration < 0.0)
        {
            pendingStateStartSensorTime =
                currentSensorTime;
            return;
        }

        if (pendingDuration < debounceSeconds)
        {
            return;
        }

        ContactDetected = pendingContactState;
        pendingStateActive = false;

        if (ContactDetected)
        {
            if (logContactEvents)
            {
                Debug.Log(
                    $"FSR CONTACT STARTED | " +
                    $"Sequence={SampleSequence} | " +
                    $"SensorTime={SensorTimestampSeconds:F3} | " +
                    $"Raw={RawValue} | " +
                    $"Filtered={FilteredValue:F1}"
                );
            }

            ContactStarted?.Invoke();
        }
        else
        {
            if (logContactEvents)
            {
                Debug.Log(
                    $"FSR CONTACT ENDED | " +
                    $"Sequence={SampleSequence} | " +
                    $"SensorTime={SensorTimestampSeconds:F3} | " +
                    $"Raw={RawValue} | " +
                    $"Filtered={FilteredValue:F1}"
                );
            }

            ContactEnded?.Invoke();
        }
    }

    private void UpdateSignalValidity()
    {
        if (!SignalValid ||
            LastReceiveUnityTimeSeconds < 0.0)
        {
            return;
        }

        if (SensorAgeSeconds > signalTimeoutSeconds)
        {
            SetSignalValid(false);
        }
    }

    private void SetSignalValid(bool valid)
    {
        if (SignalValid == valid)
        {
            return;
        }

        SignalValid = valid;

        if (valid)
        {
            if (logConnectionEvents)
            {
                Debug.Log("FSR SIGNAL RESTORED");
            }

            SignalRestored?.Invoke();
            return;
        }

        pendingStateActive = false;
        ContactDetected = false;

        if (logConnectionEvents)
        {
            Debug.LogWarning("FSR SIGNAL LOST");
        }

        SignalLost?.Invoke();
    }

    private void ProcessErrors()
    {
        string error;

        while (errorQueue.TryDequeue(out error))
        {
            IsConnected = false;
            SetSignalValid(false);

            Debug.LogError(
                $"FSR UDP ERROR | Error={error}"
            );
        }
    }

    private void ResetRuntimeState()
    {
        IsConnected = false;
        SignalValid = false;
        ContactDetected = false;

        RawValue = 0;
        FilteredValue = 0f;

        SampleSequence = -1;
        DroppedSampleCount = 0;

        SensorTimestampSeconds = 0.0;
        LastReceiveUnityTimeSeconds = -1.0;

        filterInitialized = false;
        pendingStateActive = false;
        pendingContactState = false;
        pendingStateStartSensorTime = 0.0;

        while (sampleQueue.TryDequeue(out _))
        {
        }

        while (errorQueue.TryDequeue(out _))
        {
        }
    }

    private void OnValidate()
    {
        udpPort = Mathf.Clamp(udpPort, 1, 65535);

        contactOnThreshold =
            Mathf.Max(0f, contactOnThreshold);

        contactOffThreshold =
            Mathf.Clamp(
                contactOffThreshold,
                0f,
                contactOnThreshold
            );

        debounceSeconds =
            Mathf.Max(0f, debounceSeconds);

        signalTimeoutSeconds =
            Mathf.Max(0.1f, signalTimeoutSeconds);
    }

    private void OnDisable()
    {
        Disconnect();
    }

    private void OnApplicationQuit()
    {
        Disconnect();
    }
}