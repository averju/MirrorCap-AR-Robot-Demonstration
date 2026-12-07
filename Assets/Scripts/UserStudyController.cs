using NaughtyAttributes;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

[ExecuteAlways]
public class UserStudyController : MonoBehaviour
{
    [Header("FR3 Joints")]
    public GameObject fr3_j1, fr3_j2, fr3_j3, fr3_j4, fr3_j5, fr3_j6, fr3_j7;
    public GameObject fr3_rfinger, fr3_lfinger;

    [Header("Trajectory Settings")]
    [Tooltip("Desired total number of samples after resampling/extrapolation.")]
    [Range(50, 2000)]
    public int targetSampleCount = 200;

    [Header("Animation Settings")]
    [Tooltip("Total duration (in seconds) for the entire trajectory playback.")]
    [Range(10f, 180f)]
    public float totalPlayTime = 10f; // seconds

    [ReadOnly]
    [Tooltip("Calculated playback frequency in Hz (frames per second).")]
    public float calculatedFrequency = 0f;

    private List<float[]> jointTrajectories = new List<float[]>();
    private Coroutine playbackCoroutine;
    private bool isPlaying = false;

    [Button]
    public void PlayClip()
    {
        Debug.Log("Starting playback...");

        string filePath = Path.Combine(Application.dataPath, "UserStudyData/TestParticipant/opt_qpos_demo_0.csv");
        if (!File.Exists(filePath))
        {
            Debug.LogError($"CSV file not found at: {filePath}");
            return;
        }

        LoadCSV(filePath);

        if (jointTrajectories.Count == 0)
        {
            Debug.LogError("No trajectory data found in CSV!");
            return;
        }

        // 🔹 Resample to desired count
        jointTrajectories = ResampleTrajectory(jointTrajectories, targetSampleCount);
        Debug.Log($"Trajectory resampled to {jointTrajectories.Count} samples.");

        // 🔹 Calculate playback frequency based on total play time
        calculatedFrequency = targetSampleCount / totalPlayTime;

        if (playbackCoroutine != null)
            StopCoroutine(playbackCoroutine);

        playbackCoroutine = StartCoroutine(PlayTrajectory());
    }

    private void LoadCSV(string path)
    {
        jointTrajectories.Clear();

        var lines = File.ReadAllLines(path);
        for (int i = 0; i < lines.Length; i++)
        {
            var values = lines[i].Split(',');
            if (values.Length < 7) continue;

            float[] angles = new float[7];
            for (int j = 0; j < 7; j++)
            {
                if (float.TryParse(values[j], out float val))
                    angles[j] = val * Mathf.Rad2Deg; // convert radians → degrees
            }
            jointTrajectories.Add(angles);
        }

        Debug.Log($"Loaded {jointTrajectories.Count} frames from CSV.");
    }

    private List<float[]> ResampleTrajectory(List<float[]> source, int targetCount)
    {
        if (source.Count < 2 || targetCount <= source.Count)
            return source;

        List<float[]> resampled = new List<float[]>(targetCount);
        int originalCount = source.Count;

        for (int i = 0; i < targetCount; i++)
        {
            float t = (float)i / (targetCount - 1);
            float srcIndex = t * (originalCount - 1);
            int idx0 = Mathf.FloorToInt(srcIndex);
            int idx1 = Mathf.Min(idx0 + 1, originalCount - 1);
            float lerpT = srcIndex - idx0;

            float[] q0 = source[idx0];
            float[] q1 = source[idx1];
            float[] qInterp = new float[7];

            for (int j = 0; j < 7; j++)
                qInterp[j] = Mathf.Lerp(q0[j], q1[j], lerpT);

            resampled.Add(qInterp);
        }

        // Optional extrapolation
        int extraFrames = targetCount - source.Count;
        if (extraFrames > 0)
        {
            float[] last = source[originalCount - 1];
            float[] prev = source[originalCount - 2];
            float[] delta = new float[7];
            for (int j = 0; j < 7; j++)
                delta[j] = last[j] - prev[j];

            for (int i = 0; i < extraFrames; i++)
            {
                float[] extrap = new float[7];
                for (int j = 0; j < 7; j++)
                    extrap[j] = last[j] + delta[j] * ((float)(i + 1) / extraFrames);
                resampled.Add(extrap);
            }
        }

        return resampled;
    }

    private IEnumerator PlayTrajectory()
    {
        isPlaying = true;

        // Interval based on total play time
        float interval = totalPlayTime / targetSampleCount;

        for (int i = 0; i < jointTrajectories.Count; i++)
        {
            float[] q = jointTrajectories[i];

            fr3_j1.transform.localRotation = Quaternion.Euler(0, -q[0], 0);
            fr3_j2.transform.localRotation = Quaternion.Euler(q[1], 0, 90);
            fr3_j3.transform.localRotation = Quaternion.Euler(-q[2], 0, -90);
            fr3_j4.transform.localRotation = Quaternion.Euler(-q[3], 0, -90);
            fr3_j5.transform.localRotation = Quaternion.Euler(q[4], 0, 90);
            fr3_j6.transform.localRotation = Quaternion.Euler(-q[5], 0, -90);
            fr3_j7.transform.localRotation = Quaternion.Euler(-q[6], 0, -90);

            yield return new WaitForSeconds(interval);
        }

        Debug.Log("Trajectory playback finished.");
        isPlaying = false;
    }

    private void OnValidate()
    {
        // Update frequency dynamically in the Inspector
        if (targetSampleCount > 0 && totalPlayTime > 0)
            calculatedFrequency = targetSampleCount / totalPlayTime;
    }
}
