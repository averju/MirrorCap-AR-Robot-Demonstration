//using UnityEngine;

//[ExecuteAlways]
//public class BillboardText : MonoBehaviour
//{
//    [Header("Target Settings")]
//    [Tooltip("The camera (VR headset) to face. If left empty, will auto-find the main camera.")]
//    public Camera targetCamera;

//    [Header("Position Settings")]
//    [Tooltip("How far the text should move toward the viewer to avoid clipping.")]
//    public float forwardOffset = 0.05f;

//    [Tooltip("Keep text upright (ignore roll)? Recommended true for readability.")]
//    public bool lockUpright = true;

//    private Transform _t;
//    private Vector3 _baseLocalPosition;

//    void Awake()
//    {
//        _t = transform;
//        _baseLocalPosition = _t.localPosition;

//        if (targetCamera == null)
//        {
//            targetCamera = Camera.main;
//        }
//    }

//    void LateUpdate()
//    {
//        if (targetCamera == null) return;

//        // Always start from the original local position (so it doesn’t drift)
//        _t.localPosition = _baseLocalPosition;

//        // Compute direction from object to camera
//        Vector3 dirToCamera = (targetCamera.transform.position - _t.position).normalized;

//        // Fix flip: text should face camera, so look opposite to direction vector
//        Vector3 lookDir = -dirToCamera;

//        // Rotate toward camera
//        if (lockUpright)
//        {
//            // Keep upright, no roll
//            Vector3 flatDir = new Vector3(lookDir.x, 0f, lookDir.z).normalized;
//            _t.rotation = Quaternion.LookRotation(flatDir, Vector3.up);
//        }
//        else
//        {
//            _t.rotation = Quaternion.LookRotation(lookDir);
//        }

//        // Apply small forward offset (toward camera)
//        _t.position += dirToCamera * forwardOffset;
//    }

//    void OnValidate()
//    {
//        if (forwardOffset < 0f) forwardOffset = 0f;
//    }
//}

using UnityEngine;

[ExecuteAlways]
public class BillboardText : MonoBehaviour
{
    [Header("Target Settings")]
    [Tooltip("The camera (VR headset) to face. If left empty, will auto-find the main camera.")]
    public Camera targetCamera;

    [Header("Position Settings")]
    [Tooltip("How far the text should move toward the viewer to avoid clipping.")]
    public float forwardOffset = 0.05f;

    [Tooltip("Keep text upright (ignore roll)? Recommended true for readability.")]
    public bool lockUpright = true;

    private Transform _t;

    void Awake()
    {
        _t = transform;

        if (targetCamera == null)
            targetCamera = Camera.main;
    }

    void LateUpdate()
    {
        if (targetCamera == null) return;

        Transform parent = _t.parent != null ? _t.parent : _t;

        // Direction from parent to camera
        Vector3 dirToCamera = (targetCamera.transform.position - parent.position).normalized;

        // Move slightly toward the camera (to avoid clipping)
        Vector3 offsetPos = parent.position + dirToCamera * forwardOffset;

        // Face the camera (so text front faces viewer)
        Quaternion targetRot;
        if (lockUpright)
        {
            // Flatten Y to keep text upright
            Vector3 flatDir = new Vector3(-dirToCamera.x, 0f, -dirToCamera.z);
            if (flatDir.sqrMagnitude < 0.0001f)
                flatDir = parent.forward;
            targetRot = Quaternion.LookRotation(flatDir, Vector3.up);
        }
        else
        {
            targetRot = Quaternion.LookRotation(-dirToCamera, Vector3.up);
        }

        _t.SetPositionAndRotation(offsetPos, targetRot);
    }

    void OnValidate()
    {
        if (forwardOffset < 0f) forwardOffset = 0f;
    }
}


