#if UNITY_EDITOR
using UnityEditor;
#endif

using UnityEngine;
using UnityEngine.UIElements;
using static Unity.Mathematics.math;

[ExecuteAlways]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class JointLimitVisualizer : MonoBehaviour
{
    [Header("Ring Slice Settings")]
    [Range(-270f, 270f)] public float startAngle = -90f;
    [Range(-270f, 270f)] public float endAngle = 90f;
    public float thickness = 0.2f;
    public float innerRadius = 0.5f;

    [Header("3D Depth")]
    public float depth = 0.01f;
    [Range(3, 360)] public int segments = 60;

    [Header("Dial Settings")]
    public Transform target;
    public enum Axis { X, Y, Z }
    public Axis dialAxis = Axis.Z;

    public float currentDialAngle;
    public bool flipDialDirection = false;

    [Header("Color Settings")]
    public float fullGreenRange = 20f;
    public float safeRange = 30f;
    public float warningRange = 60f;
    public float dangerRange = 90f;

    private MeshFilter meshFilter;
    private MeshRenderer meshRenderer;

    private MeshFilter dialMeshFilter;
    private MeshRenderer dialRenderer;

    private void Awake()
    {
        meshFilter = GetComponent<MeshFilter>();
        meshRenderer = GetComponent<MeshRenderer>();

        if (meshRenderer.sharedMaterial == null)
            meshRenderer.sharedMaterial = new Material(Shader.Find("Unlit/VertexColorAlpha"));
    }

    private void Update()
    {
        UpdateDial();
        GenerateRingSlice();
    }

    void GenerateRingSlice()
    {
        Mesh mesh = new Mesh();

        int segmentCount = Mathf.Max(3, segments);
        float angleRange = endAngle - startAngle;
        float deltaAngle = angleRange / segmentCount;
        float halfDepth = depth * 0.5f;

        // Midpoint for symmetry
        float midAngle = (startAngle + endAngle) * 0.5f;

        Vector3[] vertices = new Vector3[(segmentCount + 1) * 4];
        Color[] colors = new Color[vertices.Length];
        int[] triangles = new int[segmentCount * 24];

        for (int i = 0; i <= segmentCount; i++)
        {
            float angleDeg = startAngle + deltaAngle * i;
            float angleRad = Mathf.Deg2Rad * angleDeg;
            float cos = Mathf.Cos(angleRad);
            float sin = Mathf.Sin(angleRad);

            Vector3 inner = new Vector3(cos * innerRadius, sin * innerRadius, halfDepth);
            Vector3 outer = new Vector3(cos * (innerRadius + thickness), sin * (innerRadius + thickness), halfDepth);

            vertices[i * 4] = inner;
            vertices[i * 4 + 1] = outer;
            vertices[i * 4 + 2] = inner + Vector3.back * depth;
            vertices[i * 4 + 3] = outer + Vector3.back * depth;

            // Symmetrical mapping
            float relativeAngle = angleDeg - midAngle;
            Color c = EvaluateAngleColor(relativeAngle);
            colors[i * 4] = c;
            colors[i * 4 + 1] = c;
            colors[i * 4 + 2] = c;
            colors[i * 4 + 3] = c;
        }

        int triIndex = 0;
        for (int i = 0; i < segmentCount; i++)
        {
            int v = i * 4;

            // Front
            triangles[triIndex++] = v;
            triangles[triIndex++] = v + 1;
            triangles[triIndex++] = v + 4;
            triangles[triIndex++] = v + 1;
            triangles[triIndex++] = v + 5;
            triangles[triIndex++] = v + 4;

            // Back
            triangles[triIndex++] = v + 6;
            triangles[triIndex++] = v + 3;
            triangles[triIndex++] = v + 2;
            triangles[triIndex++] = v + 6;
            triangles[triIndex++] = v + 7;
            triangles[triIndex++] = v + 3;

            // Inner rim
            triangles[triIndex++] = v + 2;
            triangles[triIndex++] = v;
            triangles[triIndex++] = v + 6;
            triangles[triIndex++] = v;
            triangles[triIndex++] = v + 4;
            triangles[triIndex++] = v + 6;

            // Outer rim
            triangles[triIndex++] = v + 1;
            triangles[triIndex++] = v + 3;
            triangles[triIndex++] = v + 5;
            triangles[triIndex++] = v + 3;
            triangles[triIndex++] = v + 7;
            triangles[triIndex++] = v + 5;
        }

        mesh.vertices = vertices;
        mesh.triangles = triangles;
        mesh.colors = colors;
        mesh.RecalculateNormals();

        meshFilter.mesh = mesh;
    }

    private Color EvaluateAngleColor(float relativeAngle)
    {
        float a = Mathf.Abs(relativeAngle);
        Color baseColor;

        if (a <= fullGreenRange)
        {
            baseColor = Color.green;
        }
        else if (a <= safeRange)
        {
            float t = Mathf.InverseLerp(fullGreenRange, safeRange, a);
            baseColor = Color.Lerp(Color.green, new Color(1f, 0.5f, 0f), t);
        }
        else if (a <= warningRange)
        {
            float t = Mathf.InverseLerp(safeRange, warningRange, a);
            baseColor = Color.Lerp(new Color(1f, 0.5f, 0f), Color.red, t);
        }
        else
        {
            baseColor = Color.red;
        }

        // Alpha based on dial offset
        float dialAbs = Mathf.Abs(currentDialAngle);
        float fadeStart = fullGreenRange;
        float fadeEnd = warningRange;

        float alpha = Mathf.InverseLerp(fadeStart, fadeEnd, dialAbs);
        alpha = Mathf.Clamp01(alpha);

        baseColor.a = alpha;
        return baseColor;
    }

    void UpdateDial()
    {
        if (target == null) return;

        float angle = GetSignedAngle(target, dialAxis);
        if (flipDialDirection) angle = -angle;

        // Symmetry about arc midpoint
        float midAngle = (startAngle + endAngle) * 0.5f;
        currentDialAngle = angle - midAngle;
    }

    float GetSignedAngle(Transform target, Axis axis)
    {
#if UNITY_EDITOR
        // Get the "Inspector" local rotation (same as what Unity shows in the editor)
        Vector3 euler = TransformUtils.GetInspectorRotation(target);

        // Return the selected component
        switch (axis)
        {
            case Axis.X: return euler.x;
            case Axis.Y: return euler.y;
            case Axis.Z: return euler.z;
            default: return 0f;
        }
#else
            Debug.LogWarning("GetSignedAngle using TransformUtils only works in the Unity Editor.");
            return 0f;
#endif
    }
}