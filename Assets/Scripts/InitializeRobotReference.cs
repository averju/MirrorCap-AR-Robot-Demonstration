//using Microsoft.MixedReality.OpenXR;
using UnityEngine;
//using UnityEngine.XR.ARFoundation;
//using UnityEngine.XR.ARSubsystems;
using System.Collections;

public class InitializeRobotReference : MonoBehaviour
{
    //[Tooltip("Reference to the ARMarkerManager in the scene")]
    //public ARMarkerManager markerManager;

    [Tooltip("Maximum time (seconds) to keep looking for a marker before giving up")]
    public float trackingTimeout = 10f;

    //private bool hasCompleted = false;

    //private Vector3 initialMarkerPosition;
    //private Quaternion initialMarkerRotation;

    private AudioSource audioSource;

    void Start()
    {
        audioSource = GetComponent<AudioSource>();
        StartCoroutine(TrackMarkerRoutine());
    }

    private IEnumerator TrackMarkerRoutine()
    {
        // Wait 2 seconds before starting tracking
        yield return new WaitForSeconds(2f);
        Debug.Log("Begin searching for marker...");

        float startTime = Time.time;
        /*ARMarker marker = null;

        // Wait for first valid tracked marker or timeout
        while (marker == null && Time.time - startTime < trackingTimeout)
        {
            foreach (var m in markerManager.trackables)
            {
                if (m.trackingState == TrackingState.Tracking)
                {
                    marker = m;
                    break;
                }
            }

            if (marker == null)
                yield return null; // wait one frame and check again
        }

        if (marker == null)
        {
            Debug.LogWarning("No tracked marker found within timeout.");
            yield break;
        }

        // Store initial transform
        initialMarkerPosition = marker.transform.position;
        initialMarkerRotation = marker.transform.rotation;
        Debug.Log("Initial marker transform stored.");

        // Wait for transform to change
        while (!hasCompleted)
        {
            if (marker.trackingState == TrackingState.Tracking)
            {
                if (marker.transform.position != initialMarkerPosition ||
                    marker.transform.rotation != initialMarkerRotation)
                {
                    transform.position = marker.transform.position;
                    transform.rotation = marker.transform.rotation;

                    if (audioSource != null)
                        audioSource.Play();

                    if (transform.childCount > 0)
                        transform.GetChild(0).gameObject.SetActive(true);

                    hasCompleted = true;
                    Debug.Log("Marker moved. Robot transform updated. Tracking stopped.");
                }
            }

            yield return null; // Wait one frame
        }*/
    }
}
