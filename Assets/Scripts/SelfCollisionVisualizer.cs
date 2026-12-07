//using UnityEngine;

//[ExecuteAlways]
//[RequireComponent(typeof(LineRenderer))]
//public class SelfCollisionVisualizer : MonoBehaviour
//{
//    [Header("Reference Objects")]
//    public Transform objectA;
//    public Transform objectB;

//    [Header("Distance Settings")]
//    public float maxVisibleDistance = 0.6f;
//    public float minThickness = 0.001f;
//    public float maxThickness = 0.01f;

//    [Tooltip("Controls how dash+gap cycle size scales with distance. Typical values: 0.05 - 0.5")]
//    [Range(0.001f, 5f)]
//    public float gapScaleFactor = 0.1f;

//    [Header("Color & Danger Settings")]
//    [Tooltip("Below this distance, the line becomes solid (no dashes) and turns red.")]
//    public float dangerRange = 0.3f;
//    public float warningRange = 0.4f;
//    public float safeRange = 0.5f;
//    public float fullGreenRange = 0.6f;

//    [Header("Debug / Info")]
//    public float surfaceDistance;
//    public float centerDistance;

//    private LineRenderer lineRenderer;

//    void Awake() => SetupLineRenderer();
//    void OnValidate() { SetupLineRenderer(); UpdateLine(); }
//    void Update() => UpdateLine();

//    private void SetupLineRenderer()
//    {
//        if (lineRenderer == null)
//            lineRenderer = GetComponent<LineRenderer>();

//        lineRenderer.positionCount = 2;
//        lineRenderer.textureMode = LineTextureMode.Tile;
//        lineRenderer.numCapVertices = 0;
//        lineRenderer.numCornerVertices = 0;
//    }

//    private void UpdateLine()
//    {
//        if (objectA == null || objectB == null || lineRenderer == null) return;

//        Vector3 posA = GetGeometricCenter(objectA);
//        Vector3 posB = GetGeometricCenter(objectB);
//        centerDistance = Vector3.Distance(posA, posB);

//        surfaceDistance = CalculateSurfaceDistance(objectA, objectB, centerDistance);

//        // Set line endpoints
//        lineRenderer.SetPosition(0, posA);
//        lineRenderer.SetPosition(1, posB);

//        // --- Color and alpha ---
//        Color baseColor = EvaluateDistanceColor(centerDistance);

//        // Alpha logic: fully opaque at dangerRange, fade to 0 at maxVisibleDistance
//        float alpha = centerDistance <= dangerRange
//            ? 1f
//            : Mathf.Clamp01(1f - Mathf.InverseLerp(dangerRange, maxVisibleDistance, centerDistance));

//        Color finalColor = new Color(baseColor.r, baseColor.g, baseColor.b, alpha);
//        lineRenderer.startColor = lineRenderer.endColor = finalColor;

//        // --- Thickness ---
//        float tThickness = Mathf.InverseLerp(maxVisibleDistance, 0, centerDistance);
//        float thickness = Mathf.Lerp(minThickness, maxThickness, tThickness);
//        lineRenderer.startWidth = lineRenderer.endWidth = thickness;

//        // --- Dash / Gap handling ---
//        Material mat = Application.isPlaying ? lineRenderer.material : lineRenderer.sharedMaterial;
//        if (mat != null)
//        {
//            if (centerDistance <= dangerRange)
//            {
//                mat.mainTextureScale = Vector2.one;
//                mat.SetFloat("_DashLength", 1f);
//            }
//            else
//            {
//                float patternLength = Mathf.Max(0.0001f, centerDistance * gapScaleFactor);
//                mat.mainTextureScale = new Vector2(centerDistance / patternLength, 1f);

//                float tDash = Mathf.InverseLerp(maxVisibleDistance, dangerRange, centerDistance);
//                float dashFill = Mathf.Lerp(0.25f, 0.9f, tDash);
//                mat.SetFloat("_DashLength", Mathf.Clamp01(dashFill));
//            }

//            mat.SetFloat("_Smoothness", 0.02f);
//        }
//    }

//    private float CalculateSurfaceDistance(Transform a, Transform b, float fallbackDistance)
//    {
//        Collider colA = a.GetComponent<Collider>();
//        Collider colB = b.GetComponent<Collider>();

//        if (colA != null && colB != null)
//        {
//            Vector3 closestA = colA.ClosestPoint(colB.bounds.center);
//            Vector3 closestB = colB.ClosestPoint(colA.bounds.center);
//            return Vector3.Distance(closestA, closestB);
//        }

//        return fallbackDistance;
//    }

//    private Vector3 GetGeometricCenter(Transform obj)
//    {
//        if (obj.TryGetComponent(out Collider col))
//            return col.bounds.center;
//        if (obj.TryGetComponent(out Renderer rend))
//            return rend.bounds.center;
//        return obj.position;
//    }

//    private Color EvaluateDistanceColor(float distance)
//    {
//        if (distance <= dangerRange)
//            return Color.red;
//        else if (distance <= warningRange)
//        {
//            float t = Mathf.InverseLerp(dangerRange, warningRange, distance);
//            return Color.Lerp(Color.red, new Color(1f, 0.5f, 0f), t);
//        }
//        else if (distance <= safeRange)
//        {
//            float t = Mathf.InverseLerp(warningRange, safeRange, distance);
//            return Color.Lerp(new Color(1f, 0.5f, 0f), Color.green, t);
//        }
//        else
//        {
//            return Color.green;
//        }
//    }
//}

////////////////////////////////////////////////
//using UnityEngine;

//[ExecuteAlways]
//[RequireComponent(typeof(LineRenderer))]
//public class SelfCollisionVisualizer : MonoBehaviour
//{
//    [Header("Reference Objects")]
//    public Transform objectA;
//    public Transform objectB;

//    [Header("Distance Settings")]
//    public float maxVisibleDistance = 0.6f;
//    public float minThickness = 0.001f;
//    public float maxThickness = 0.01f;

//    [Tooltip("Controls how dash+gap cycle size scales with distance. Typical values: 0.05 - 0.5")]
//    [Range(0.001f, 5f)]
//    public float gapScaleFactor = 0.1f;

//    [Header("Color & Danger Settings")]
//    [Tooltip("Below this distance, the line becomes solid (no dashes) and turns red.")]
//    public float dangerRange = 0.3f;
//    public float warningRange = 0.4f;
//    public float safeRange = 0.5f;
//    public float fullGreenRange = 0.6f;

//    [Header("Debug / Info")]
//    public float surfaceDistance;
//    public float centerDistance;

//    [Tooltip("Current alpha value of the visualized line.")]
//    [Range(0f, 1f)]
//    public float currentAlpha;
//    private LineRenderer lineRenderer;

//    void Awake() => SetupLineRenderer();
//    void OnValidate() { SetupLineRenderer(); UpdateLine(); }
//    void Update() => UpdateLine();

//    private void SetupLineRenderer()
//    {
//        if (lineRenderer == null)
//            lineRenderer = GetComponent<LineRenderer>();

//        lineRenderer.positionCount = 2;
//        lineRenderer.textureMode = LineTextureMode.Tile;
//        lineRenderer.numCapVertices = 0;
//        lineRenderer.numCornerVertices = 0;
//    }

//    private void UpdateLine()
//    {
//        if (objectA == null || objectB == null || lineRenderer == null) return;

//        Vector3 posA = GetGeometricCenter(objectA);
//        Vector3 posB = GetGeometricCenter(objectB);
//        centerDistance = Vector3.Distance(posA, posB);

//        surfaceDistance = CalculateSurfaceDistance(objectA, objectB, centerDistance);

//        // Set line endpoints
//        lineRenderer.SetPosition(0, posA);
//        lineRenderer.SetPosition(1, posB);

//        // --- Color and alpha ---
//        Color baseColor = EvaluateDistanceColor(centerDistance);

//        // Alpha logic: fully opaque at dangerRange, fade to 0 at maxVisibleDistance
//        currentAlpha = centerDistance <= dangerRange
//            ? 1f
//            : Mathf.Clamp01(1f - Mathf.InverseLerp(dangerRange, maxVisibleDistance, centerDistance));

//        Color finalColor = new Color(baseColor.r, baseColor.g, baseColor.b, currentAlpha);
//        lineRenderer.startColor = lineRenderer.endColor = finalColor;

//        // --- Thickness ---
//        float tThickness = Mathf.InverseLerp(maxVisibleDistance, 0, centerDistance);
//        float thickness = Mathf.Lerp(minThickness, maxThickness, tThickness);
//        lineRenderer.startWidth = lineRenderer.endWidth = thickness;

//        // --- Dash / Gap handling ---
//        Material mat = Application.isPlaying ? lineRenderer.material : lineRenderer.sharedMaterial;
//        if (mat != null)
//        {
//            if (centerDistance <= dangerRange)
//            {
//                mat.mainTextureScale = Vector2.one;
//                mat.SetFloat("_DashLength", 1f);
//            }
//            else
//            {
//                float patternLength = Mathf.Max(0.0001f, centerDistance * gapScaleFactor);
//                mat.mainTextureScale = new Vector2(centerDistance / patternLength, 1f);

//                float tDash = Mathf.InverseLerp(maxVisibleDistance, dangerRange, centerDistance);
//                float dashFill = Mathf.Lerp(0.25f, 0.9f, tDash);
//                mat.SetFloat("_DashLength", Mathf.Clamp01(dashFill));
//            }

//            mat.SetFloat("_Smoothness", 0.02f);
//        }
//    }

//    private float CalculateSurfaceDistance(Transform a, Transform b, float fallbackDistance)
//    {
//        Collider colA = a.GetComponent<Collider>();
//        Collider colB = b.GetComponent<Collider>();

//        if (colA != null && colB != null)
//        {
//            Vector3 closestA = colA.ClosestPoint(colB.bounds.center);
//            Vector3 closestB = colB.ClosestPoint(colA.bounds.center);
//            return Vector3.Distance(closestA, closestB);
//        }

//        return fallbackDistance;
//    }

//    private Vector3 GetGeometricCenter(Transform obj)
//    {
//        if (obj.TryGetComponent(out Collider col))
//            return col.bounds.center;
//        if (obj.TryGetComponent(out Renderer rend))
//            return rend.bounds.center;
//        return obj.position;
//    }

//    private Color EvaluateDistanceColor(float distance)
//    {
//        if (distance <= dangerRange)
//            return Color.red;
//        else if (distance <= warningRange)
//        {
//            float t = Mathf.InverseLerp(dangerRange, warningRange, distance);
//            return Color.Lerp(Color.red, new Color(1f, 0.5f, 0f), t);
//        }
//        else if (distance <= safeRange)
//        {
//            float t = Mathf.InverseLerp(warningRange, safeRange, distance);
//            return Color.Lerp(new Color(1f, 0.5f, 0f), Color.green, t);
//        }
//        else
//        {
//            return Color.green;
//        }
//    }
//}


////////////////////
//using UnityEngine;

//[ExecuteAlways]
//[RequireComponent(typeof(LineRenderer))]
//public class SelfCollisionVisualizer : MonoBehaviour
//{
//    public enum ReferencePointMode
//    {
//        GeometricCenter,
//        ChildCenter
//    }

//    [Header("Reference Objects")]
//    public Transform objectA;
//    public Transform objectB;

//    [Header("Reference Point Settings")]
//    public ReferencePointMode referenceMode = ReferencePointMode.GeometricCenter;

//    [Header("Distance Settings")]
//    public float maxVisibleDistance = 0.6f;
//    public float minThickness = 0.001f;
//    public float maxThickness = 0.01f;

//    [Tooltip("Controls how dash+gap cycle size scales with distance. Typical values: 0.05 - 0.5")]
//    [Range(0.001f, 5f)]
//    public float gapScaleFactor = 0.1f;

//    [Header("Color & Danger Settings")]
//    [Tooltip("Below this distance, the line becomes solid (no dashes) and turns red.")]
//    public float dangerRange = 0.3f;
//    public float warningRange = 0.4f;
//    public float safeRange = 0.5f;
//    public float fullGreenRange = 0.6f;

//    [Header("Debug / Info")]
//    public float surfaceDistance;
//    public float centerDistance;

//    [Tooltip("Current alpha value of the visualized line.")]
//    [Range(0f, 1f)]
//    public float currentAlpha;
//    private LineRenderer lineRenderer;

//    void Awake() => SetupLineRenderer();
//    void OnValidate() { SetupLineRenderer(); UpdateLine(); }
//    void Update() => UpdateLine();

//    private void SetupLineRenderer()
//    {
//        if (lineRenderer == null)
//            lineRenderer = GetComponent<LineRenderer>();

//        lineRenderer.positionCount = 2;
//        lineRenderer.textureMode = LineTextureMode.Tile;
//        lineRenderer.numCapVertices = 0;
//        lineRenderer.numCornerVertices = 0;
//    }

//    private void UpdateLine()
//    {
//        if (objectA == null || objectB == null || lineRenderer == null) return;

//        Vector3 posA = GetReferencePoint(objectA);
//        Vector3 posB = GetReferencePoint(objectB);
//        centerDistance = Vector3.Distance(posA, posB);

//        surfaceDistance = CalculateSurfaceDistance(objectA, objectB, centerDistance);

//        // Set line endpoints
//        lineRenderer.SetPosition(0, posA);
//        lineRenderer.SetPosition(1, posB);

//        // --- Color and alpha ---
//        Color baseColor = EvaluateDistanceColor(centerDistance);

//        currentAlpha = centerDistance <= dangerRange
//            ? 1f
//            : Mathf.Clamp01(1f - Mathf.InverseLerp(dangerRange, maxVisibleDistance, centerDistance));

//        Color finalColor = new Color(baseColor.r, baseColor.g, baseColor.b, currentAlpha);
//        lineRenderer.startColor = lineRenderer.endColor = finalColor;

//        // --- Thickness ---
//        float tThickness = Mathf.InverseLerp(maxVisibleDistance, 0, centerDistance);
//        float thickness = Mathf.Lerp(minThickness, maxThickness, tThickness);
//        lineRenderer.startWidth = lineRenderer.endWidth = thickness;

//        // --- Dash / Gap handling ---
//        Material mat = Application.isPlaying ? lineRenderer.material : lineRenderer.sharedMaterial;
//        if (mat != null)
//        {
//            if (centerDistance <= dangerRange)
//            {
//                mat.mainTextureScale = Vector2.one;
//                mat.SetFloat("_DashLength", 1f);
//            }
//            else
//            {
//                float patternLength = Mathf.Max(0.0001f, centerDistance * gapScaleFactor);
//                mat.mainTextureScale = new Vector2(centerDistance / patternLength, 1f);

//                float tDash = Mathf.InverseLerp(maxVisibleDistance, dangerRange, centerDistance);
//                float dashFill = Mathf.Lerp(0.25f, 0.9f, tDash);
//                mat.SetFloat("_DashLength", Mathf.Clamp01(dashFill));
//            }

//            mat.SetFloat("_Smoothness", 0.02f);
//        }
//    }

//    private float CalculateSurfaceDistance(Transform a, Transform b, float fallbackDistance)
//    {
//        Collider colA = a.GetComponent<Collider>();
//        Collider colB = b.GetComponent<Collider>();

//        if (colA != null && colB != null)
//        {
//            Vector3 closestA = colA.ClosestPoint(colB.bounds.center);
//            Vector3 closestB = colB.ClosestPoint(colA.bounds.center);
//            return Vector3.Distance(closestA, closestB);
//        }

//        return fallbackDistance;
//    }

//    private Vector3 GetReferencePoint(Transform obj)
//    {
//        if (referenceMode == ReferencePointMode.ChildCenter)
//        {
//            Transform centerChild = obj.Find("Center");
//            if (centerChild != null)
//                return centerChild.position;
//        }

//        // Fallback: geometric center
//        if (obj.TryGetComponent(out Collider col))
//            return col.bounds.center;
//        if (obj.TryGetComponent(out Renderer rend))
//            return rend.bounds.center;

//        return obj.position;
//    }

//    private Color EvaluateDistanceColor(float distance)
//    {
//        if (distance <= dangerRange)
//            return Color.red;
//        else if (distance <= warningRange)
//        {
//            float t = Mathf.InverseLerp(dangerRange, warningRange, distance);
//            return Color.Lerp(Color.red, new Color(1f, 0.5f, 0f), t);
//        }
//        else if (distance <= safeRange)
//        {
//            float t = Mathf.InverseLerp(warningRange, safeRange, distance);
//            return Color.Lerp(new Color(1f, 0.5f, 0f), Color.green, t);
//        }
//        else
//        {
//            return Color.green;
//        }
//    }
//}


using UnityEngine;

[ExecuteAlways]
[RequireComponent(typeof(LineRenderer))]
public class SelfCollisionVisualizer : MonoBehaviour
{
    public enum ReferencePointMode
    {
        GeometricCenter,
        ChildCenter
    }

    public enum ColorDistanceMode
    {
        CenterToCenter,
        SurfaceDistance
    }

    [Header("Reference Objects")]
    public Transform objectA;
    public Transform objectB;

    [Header("Reference Point Settings")]
    public ReferencePointMode referenceMode = ReferencePointMode.GeometricCenter;

    [Header("Distance Settings")]
    public ColorDistanceMode colorMode = ColorDistanceMode.CenterToCenter; // New option

    public float maxVisibleDistance = 0.6f;
    public float minThickness = 0.001f;
    public float maxThickness = 0.01f;

    [Tooltip("Controls how dash+gap cycle size scales with distance. Typical values: 0.05 - 0.5")]
    [Range(0.001f, 5f)]
    public float gapScaleFactor = 0.1f;

    [Header("Color & Danger Settings")]
    [Tooltip("Below this distance, the line becomes solid (no dashes) and turns red.")]
    public float dangerRange = 0.3f;
    public float warningRange = 0.4f;
    public float safeRange = 0.5f;
    public float fullGreenRange = 0.6f;

    [Header("Debug / Info")]
    public float surfaceDistance;
    public float centerDistance;

    [Tooltip("Current alpha value of the visualized line.")]
    [Range(0f, 1f)]
    public float currentAlpha;

    private LineRenderer lineRenderer;

    void Awake() => SetupLineRenderer();
    void OnValidate() { SetupLineRenderer(); UpdateLine(); }
    void Update() => UpdateLine();

    private void SetupLineRenderer()
    {
        if (lineRenderer == null)
            lineRenderer = GetComponent<LineRenderer>();

        lineRenderer.positionCount = 2;
        lineRenderer.textureMode = LineTextureMode.Tile;
        lineRenderer.numCapVertices = 0;
        lineRenderer.numCornerVertices = 0;
    }

    private void UpdateLine()
    {
        if (objectA == null || objectB == null || lineRenderer == null) return;

        Vector3 posA = GetReferencePoint(objectA);
        Vector3 posB = GetReferencePoint(objectB);
        centerDistance = Vector3.Distance(posA, posB);

        surfaceDistance = CalculateSurfaceDistance(objectA, objectB, centerDistance);

        // Set line endpoints
        lineRenderer.SetPosition(0, posA);
        lineRenderer.SetPosition(1, posB);

        // --- Choose distance for color evaluation ---
        float distanceForColor = colorMode == ColorDistanceMode.SurfaceDistance ? surfaceDistance : centerDistance;

        // --- Color and alpha ---
        Color baseColor = EvaluateDistanceColor(distanceForColor);

        currentAlpha = distanceForColor <= dangerRange
            ? 1f
            : Mathf.Clamp01(1f - Mathf.InverseLerp(dangerRange, maxVisibleDistance, distanceForColor));

        Color finalColor = new Color(baseColor.r, baseColor.g, baseColor.b, currentAlpha);
        lineRenderer.startColor = lineRenderer.endColor = finalColor;

        // --- Thickness ---
        float tThickness = Mathf.InverseLerp(maxVisibleDistance, 0, centerDistance);
        float thickness = Mathf.Lerp(minThickness, maxThickness, tThickness);
        lineRenderer.startWidth = lineRenderer.endWidth = thickness;

        // --- Dash / Gap handling ---
        Material mat = Application.isPlaying ? lineRenderer.material : lineRenderer.sharedMaterial;
        if (mat != null)
        {
            if (centerDistance <= dangerRange)
            {
                mat.mainTextureScale = Vector2.one;
                mat.SetFloat("_DashLength", 1f);
            }
            else
            {
                float patternLength = Mathf.Max(0.0001f, centerDistance * gapScaleFactor);
                mat.mainTextureScale = new Vector2(centerDistance / patternLength, 1f);

                float tDash = Mathf.InverseLerp(maxVisibleDistance, dangerRange, centerDistance);
                float dashFill = Mathf.Lerp(0.25f, 0.9f, tDash);
                mat.SetFloat("_DashLength", Mathf.Clamp01(dashFill));
            }

            mat.SetFloat("_Smoothness", 0.02f);
        }
    }

    private float CalculateSurfaceDistance(Transform a, Transform b, float fallbackDistance)
    {
        Collider colA = a.GetComponent<Collider>();
        Collider colB = b.GetComponent<Collider>();

        if (colA != null && colB != null)
        {
            Vector3 closestA = colA.ClosestPoint(colB.bounds.center);
            Vector3 closestB = colB.ClosestPoint(colA.bounds.center);
            return Vector3.Distance(closestA, closestB);
        }

        return fallbackDistance;
    }

    private Vector3 GetReferencePoint(Transform obj)
    {
        if (referenceMode == ReferencePointMode.ChildCenter)
        {
            Transform centerChild = obj.Find("Center");
            if (centerChild != null)
                return centerChild.position;
        }

        // Fallback: geometric center
        if (obj.TryGetComponent(out Collider col))
            return col.bounds.center;
        if (obj.TryGetComponent(out Renderer rend))
            return rend.bounds.center;

        return obj.position;
    }

    private Color EvaluateDistanceColor(float distance)
    {
        if (distance <= dangerRange)
            return Color.red;
        else if (distance <= warningRange)
        {
            float t = Mathf.InverseLerp(dangerRange, warningRange, distance);
            return Color.Lerp(Color.red, new Color(1f, 0.5f, 0f), t);
        }
        else if (distance <= safeRange)
        {
            float t = Mathf.InverseLerp(warningRange, safeRange, distance);
            return Color.Lerp(new Color(1f, 0.5f, 0f), Color.green, t);
        }
        else
        {
            return Color.green;
        }
    }
}
