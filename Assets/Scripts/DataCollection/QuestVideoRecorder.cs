using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEngine;
using Debug = UnityEngine.Debug;

public class QuestVideoRecorder : MonoBehaviour
{
    public enum VideoStatus
    {
        Idle,
        Starting,
        Recording,
        Stopping,
        Saving,
        Saved,
        Discarded,
        Error
    }

    [Header("ADB")]
    [SerializeField]
    private string adbPath =
        @"C:\Program Files\Unity\Hub\Editor\6000.0.68f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe";

    [SerializeField]
    private string remoteVideoDirectory =
        "/storage/emulated/0/Oculus/VideoShots";

    [Header("Capture Settings")]
    [Min(512)]
    [SerializeField] private int captureWidth = 1024;

    [Min(512)]
    [SerializeField] private int captureHeight = 1024;

    [Range(24, 60)]
    [SerializeField] private int captureFps = 30;

    [Min(1000000)]
    [SerializeField] private int captureBitrate = 15000000;

    [Header("Output")]
    [SerializeField]
    private string outputFileName = "quest_recording.mp4";

    [SerializeField]
    private bool deleteFromQuestAfterPull = true;

    [Header("Timing")]
    [Min(0.5f)]
    [SerializeField]
    private float finalizeWaitSeconds = 4f;

    [Min(1f)]
    [SerializeField]
    private float fileDetectionTimeoutSeconds = 15f;

    [Min(0.25f)]
    [SerializeField]
    private float pollingIntervalSeconds = 1f;

    public VideoStatus Status { get; private set; } = VideoStatus.Idle;
    public bool IsRecording => Status == VideoStatus.Recording;
    public bool IsBusy =>
        Status == VideoStatus.Starting ||
        Status == VideoStatus.Stopping ||
        Status == VideoStatus.Saving;

    public string LastMessage { get; private set; } = "Quest video recorder ready.";
    public string LastSavedPath { get; private set; } = "";

    private readonly HashSet<string> filesBeforeRecording =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private Coroutine finalizationCoroutine;

    public bool StartRecording()
    {
        if (IsBusy || IsRecording)
        {
            SetError("Quest video recorder is already active.");
            return false;
        }

        if (!ValidateAdb())
            return false;

        if (!ApplyCaptureSettings())
            return false;

        Status = VideoStatus.Starting;
        LastSavedPath = "";
        filesBeforeRecording.Clear();

        try
        {
            foreach (string path in ListRemoteVideos())
                filesBeforeRecording.Add(path);

            CommandResult result = RunAdb(
                "shell am startservice " +
                "-n com.oculus.metacam/.capture.CaptureService " +
                "-a START_INTERNAL_CAPTURE_TO_DISK"
            );

            if (!result.Success)
            {
                SetError(
                    "Could not start Quest video recording. " +
                    result.CombinedOutput);
                return false;
            }

            Status = VideoStatus.Recording;
            SetMessage("Quest video recording started.");
            return true;
        }
        catch (Exception e)
        {
            SetError("Could not start Quest video recording. " + e.Message);
            return false;
        }
    }

    public void StopAndSave(string trialDirectory)
    {
        if (!IsRecording)
        {
            SetError("Quest video recording is not active.");
            return;
        }

        if (string.IsNullOrWhiteSpace(trialDirectory))
        {
            SetError("Trial directory is missing.");
            return;
        }

        StopExistingFinalization();

        finalizationCoroutine = StartCoroutine(
            FinalizeRecording(trialDirectory, true));
    }

    public void StopAndDiscard()
    {
        if (!IsRecording)
        {
            Status = VideoStatus.Discarded;
            SetMessage("No active Quest video recording to discard.");
            return;
        }

        StopExistingFinalization();

        finalizationCoroutine = StartCoroutine(
            FinalizeRecording(null, false));
    }

    private IEnumerator FinalizeRecording(
        string trialDirectory,
        bool saveVideo)
    {
        Status = VideoStatus.Stopping;

        CommandResult stopResult = RunAdb(
            "shell am startservice " +
            "-n com.oculus.metacam/.capture.CaptureService " +
            "-a STOP_INTERNAL_CAPTURE_TO_DISK"
        );

        if (!stopResult.Success)
        {
            SetError(
                "Could not stop Quest video recording. " +
                stopResult.CombinedOutput);

            finalizationCoroutine = null;
            yield break;
        }

        yield return new WaitForSecondsRealtime(finalizeWaitSeconds);

        Status = VideoStatus.Saving;

        string newRemoteVideo = null;
        float elapsed = 0f;

        while (elapsed <= fileDetectionTimeoutSeconds)
        {
            List<string> currentFiles = ListRemoteVideos();

            newRemoteVideo = currentFiles
                .Where(path => !filesBeforeRecording.Contains(path))
                .OrderByDescending(path => path)
                .FirstOrDefault();

            if (!string.IsNullOrEmpty(newRemoteVideo))
                break;

            yield return new WaitForSecondsRealtime(
                pollingIntervalSeconds);

            elapsed += pollingIntervalSeconds;
        }

        if (string.IsNullOrEmpty(newRemoteVideo))
        {
            SetError(
                "Quest recording stopped, but no new video file was found.");

            finalizationCoroutine = null;
            yield break;
        }

        if (!saveVideo)
        {
            DeleteRemoteFile(newRemoteVideo);

            Status = VideoStatus.Discarded;
            SetMessage(
                "Quest video discarded: " +
                Path.GetFileName(newRemoteVideo));

            finalizationCoroutine = null;
            yield break;
        }

        try
        {
            Directory.CreateDirectory(trialDirectory);

            string localPath = Path.Combine(
                trialDirectory,
                outputFileName);

            if (File.Exists(localPath))
                File.Delete(localPath);

            CommandResult pullResult = RunAdb(
                "pull " +
                Quote(newRemoteVideo) + " " +
                Quote(localPath)
            );

            if (!pullResult.Success || !File.Exists(localPath))
            {
                SetError(
                    "Could not copy Quest video to the trial folder. " +
                    pullResult.CombinedOutput);

                finalizationCoroutine = null;
                yield break;
            }

            LastSavedPath = localPath;

            if (deleteFromQuestAfterPull)
                DeleteRemoteFile(newRemoteVideo);

            Status = VideoStatus.Saved;
            SetMessage("Quest video saved: " + localPath);
        }
        catch (Exception e)
        {
            SetError("Could not save Quest video. " + e.Message);
        }

        finalizationCoroutine = null;
    }

    private List<string> ListRemoteVideos()
    {
        CommandResult result = RunAdb(
            "shell find " +
            Quote(remoteVideoDirectory) +
            " -maxdepth 1 -type f -name " +
            Quote("*.mp4")
        );

        if (!result.Success)
            return new List<string>();

        return result.StandardOutput
            .Split(new[] { '\r', '\n' },
                StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line =>
                line.StartsWith(remoteVideoDirectory + "/",
                    StringComparison.OrdinalIgnoreCase) &&
                line.EndsWith(".mp4",
                    StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void DeleteRemoteFile(string remotePath)
    {
        if (string.IsNullOrWhiteSpace(remotePath))
            return;

        CommandResult result = RunAdb(
            "shell rm -f " + Quote(remotePath));

        if (!result.Success)
        {
            Debug.LogWarning(
                "Could not delete Quest video: " +
                result.CombinedOutput,
                this);
        }
    }

    private bool ApplyCaptureSettings()
    {
        CommandResult widthResult = RunAdb(
            "shell setprop debug.oculus.capture.width " +
            captureWidth);

        CommandResult heightResult = RunAdb(
            "shell setprop debug.oculus.capture.height " +
            captureHeight);

        CommandResult fpsResult = RunAdb(
            "shell setprop debug.oculus.capture.fps " +
            captureFps);

        CommandResult bitrateResult = RunAdb(
            "shell setprop debug.oculus.capture.bitrate " +
            captureBitrate);

        if (!widthResult.Success ||
            !heightResult.Success ||
            !fpsResult.Success ||
            !bitrateResult.Success)
        {
            SetError("Could not apply Quest capture settings.");
            return false;
        }

        return true;
    }
    private bool ValidateAdb()
    {
        if (string.IsNullOrWhiteSpace(adbPath))
        {
            SetError("ADB path is empty.");
            return false;
        }

        if (!File.Exists(adbPath))
        {
            SetError("ADB was not found: " + adbPath);
            return false;
        }

        CommandResult result = RunAdb("get-state");

        if (!result.Success ||
            !result.StandardOutput.Contains("device"))
        {
            SetError(
                "Quest is not available through ADB. " +
                result.CombinedOutput);

            return false;
        }

        return true;
    }

    private CommandResult RunAdb(string arguments)
    {
        using (var process = new Process())
        {
            process.StartInfo = new ProcessStartInfo
            {
                FileName = adbPath,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            process.Start();

            string output = process.StandardOutput.ReadToEnd();
            string error = process.StandardError.ReadToEnd();

            process.WaitForExit();

            return new CommandResult
            {
                ExitCode = process.ExitCode,
                StandardOutput = output ?? "",
                StandardError = error ?? ""
            };
        }
    }

    private void StopExistingFinalization()
    {
        if (finalizationCoroutine == null)
            return;

        StopCoroutine(finalizationCoroutine);
        finalizationCoroutine = null;
    }

    private void SetMessage(string message)
    {
        LastMessage = message;
        Debug.Log(message, this);
    }

    private void SetError(string message)
    {
        Status = VideoStatus.Error;
        LastMessage = message;
        Debug.LogError(message, this);
    }

    private static string Quote(string value)
    {
        return "\"" + value.Replace("\"", "\\\"") + "\"";
    }

    private class CommandResult
    {
        public int ExitCode;
        public string StandardOutput;
        public string StandardError;

        public bool Success => ExitCode == 0;

        public string CombinedOutput =>
            (StandardOutput + " " + StandardError).Trim();
    }
}