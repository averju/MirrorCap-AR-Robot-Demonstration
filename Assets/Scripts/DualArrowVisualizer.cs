//#if UNITY_EDITOR
//using UnityEditor;
//#endif

//using UnityEngine;
//using UnityEngine.UIElements;
//using static Unity.Mathematics.math;

//[ExecuteAlways]
//[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
//public class DualArrowVisualizer : MonoBehaviour
//{
//    [Header("Ring Slice Settings")]
//    public float thickness = 0.2f;
//    public float innerRadius = 0.5f;

//    [Header("3D Depth")]
//    public float depth = 0.01f;
//    [Range(3, 360)] public int segments = 60;

//    [Header("Arrowhead Settings")]
//    public float arrowLength = 0.15f; // along tangent (arc direction)
//    public float arrowWidth = 0.25f;  // radial width (independent from thickness)

//    [Header("Dynamic Range Settings")]
//    public SafeOffsetMode safeOffsetMode = SafeOffsetMode.Manual;
//    [Tooltip("Angle offset (deg) back toward safe range to draw the ring slice.")]
//    public float safeOffset = 45f;

//    [Header("Reference")]
//    public JointLimitVisualizer jointLimitVisualizer;

//    private MeshFilter meshFilter;
//    private MeshRenderer meshRenderer;

//    public enum SafeOffsetMode
//    {
//        Manual,
//        UseFullGreenRange
//    }

//    private void Awake()
//    {
//        meshFilter = GetComponent<MeshFilter>();
//        meshRenderer = GetComponent<MeshRenderer>();

//        if (meshRenderer.sharedMaterial == null)
//            meshRenderer.sharedMaterial = new Material(Shader.Find("Custom/VertexColorAlphaGlow"));
//    }

//    private void Update()
//    {
//        if (jointLimitVisualizer == null) return;
//        GenerateRingSlice();
//    }

//    void GenerateRingSlice()
//    {
//        if (jointLimitVisualizer == null) return;

//        float dial = jointLimitVisualizer.currentDialAngle;
//        float absDial = Mathf.Abs(dial);

//        float fadeStart = jointLimitVisualizer.fullGreenRange;
//        float fadeEnd = jointLimitVisualizer.warningRange;
//        float alpha = Mathf.Clamp01(Mathf.InverseLerp(fadeStart, fadeEnd, absDial));

//        if (alpha <= 0.001f)
//        {
//            meshFilter.sharedMesh = null;
//            return;
//        }

//        bool isPositive = dial >= 0f;
//        float danger = jointLimitVisualizer.dangerRange * (isPositive ? 1f : -1f);
//        float safeLimit = (safeOffsetMode == SafeOffsetMode.UseFullGreenRange)
//            ? jointLimitVisualizer.fullGreenRange * (isPositive ? 1f : -1f)
//            : danger - (safeOffset * (isPositive ? 1f : -1f));

//        float startAngle = Mathf.Min(safeLimit, danger);
//        float endAngle = Mathf.Max(safeLimit, danger);

//        Mesh mesh = new Mesh();
//        mesh.name = "DynamicDualArrowSlice";

//        int segmentCount = Mathf.Max(3, segments);
//        float halfDepth = depth * 0.5f;
//        float midRadius = innerRadius + thickness * 0.5f;
//        float arrowAngle = Mathf.Rad2Deg * (arrowLength / Mathf.Max(midRadius, 0.0001f));

//        float bodyStartAngle = startAngle + arrowAngle;
//        float bodyEndAngle = endAngle - arrowAngle;
//        float bodyAngleRange = bodyEndAngle - bodyStartAngle;
//        float deltaAngle = bodyAngleRange / segmentCount;

//        Vector3[] ringVertices = new Vector3[(segmentCount + 1) * 4];
//        Color[] colors = new Color[ringVertices.Length];
//        int[] ringTriangles = new int[segmentCount * 24];

//        for (int i = 0; i <= segmentCount; i++)
//        {
//            float angleDeg = bodyStartAngle + deltaAngle * i;
//            float angleRad = Mathf.Deg2Rad * angleDeg;
//            float cos = Mathf.Cos(angleRad);
//            float sin = Mathf.Sin(angleRad);

//            Vector3 inner = new Vector3(cos * innerRadius, sin * innerRadius, halfDepth);
//            Vector3 outer = new Vector3(cos * (innerRadius + thickness), sin * (innerRadius + thickness), halfDepth);

//            ringVertices[i * 4] = inner;
//            ringVertices[i * 4 + 1] = outer;
//            ringVertices[i * 4 + 2] = inner + Vector3.back * depth;
//            ringVertices[i * 4 + 3] = outer + Vector3.back * depth;

//            // --- Conditional gradient flip
//            float t = Mathf.InverseLerp(startAngle, endAngle, angleDeg);
//            if (isPositive) t = 1f - t;

//            Color vertexColor;
//            if (t < 0.33f)
//                vertexColor = Color.red;
//            else if (t < 0.66f)
//            {
//                float tt = Mathf.InverseLerp(0.33f, 0.66f, t);
//                vertexColor = Color.Lerp(Color.red, Color.green, tt);
//            }
//            else
//                vertexColor = Color.green;

//            vertexColor.a = alpha;
//            colors[i * 4] = colors[i * 4 + 1] = colors[i * 4 + 2] = colors[i * 4 + 3] = vertexColor;
//        }

//        int triIndex = 0;
//        for (int i = 0; i < segmentCount; i++)
//        {
//            int v = i * 4;

//            ringTriangles[triIndex++] = v;
//            ringTriangles[triIndex++] = v + 1;
//            ringTriangles[triIndex++] = v + 4;
//            ringTriangles[triIndex++] = v + 1;
//            ringTriangles[triIndex++] = v + 5;
//            ringTriangles[triIndex++] = v + 4;

//            ringTriangles[triIndex++] = v + 6;
//            ringTriangles[triIndex++] = v + 3;
//            ringTriangles[triIndex++] = v + 2;
//            ringTriangles[triIndex++] = v + 6;
//            ringTriangles[triIndex++] = v + 7;
//            ringTriangles[triIndex++] = v + 3;

//            ringTriangles[triIndex++] = v + 2;
//            ringTriangles[triIndex++] = v;
//            ringTriangles[triIndex++] = v + 6;
//            ringTriangles[triIndex++] = v;
//            ringTriangles[triIndex++] = v + 4;
//            ringTriangles[triIndex++] = v + 6;

//            ringTriangles[triIndex++] = v + 1;
//            ringTriangles[triIndex++] = v + 3;
//            ringTriangles[triIndex++] = v + 5;
//            ringTriangles[triIndex++] = v + 3;
//            ringTriangles[triIndex++] = v + 7;
//            ringTriangles[triIndex++] = v + 5;
//        }

//        BuildMeshWithArrowheads(mesh, ringVertices, colors, ringTriangles, startAngle, endAngle, arrowAngle, alpha, isPositive);

//        mesh.RecalculateNormals();
//        meshFilter.sharedMesh = mesh;
//    }

//    void BuildMeshWithArrowheads(Mesh mesh, Vector3[] baseVerts, Color[] baseColors, int[] baseTris,
//                                 float startAngle, float endAngle, float arrowAngle, float alpha, bool isPositive)
//    {
//        float halfDepth = depth * 0.5f;

//        var verts = new System.Collections.Generic.List<Vector3>(baseVerts);
//        var cols = new System.Collections.Generic.List<Color>(baseColors);
//        var tris = new System.Collections.Generic.List<int>(baseTris);

//        float sweepSign = Mathf.Sign(endAngle - startAngle);
//        if (sweepSign == 0f) sweepSign = 1f;

//        void AddArrowAt(float angleDeg, bool isEnd)
//        {
//            float angleRad = Mathf.Deg2Rad * angleDeg;
//            Vector3 radial = new Vector3(Mathf.Cos(angleRad), Mathf.Sin(angleRad), 0f).normalized;
//            Vector3 tangentCCW = new Vector3(-Mathf.Sin(angleRad), Mathf.Cos(angleRad), 0f).normalized;
//            Vector3 tangent = tangentCCW * sweepSign;
//            Vector3 tipDir = isEnd ? tangent.normalized : -tangent.normalized;

//            float midRadius = innerRadius + thickness * 0.5f;
//            Vector3 baseCenter = radial * midRadius;

//            float baseHalfWidth = arrowWidth * 0.5f;
//            Vector3 baseLeft = baseCenter - radial * baseHalfWidth;
//            Vector3 baseRight = baseCenter + radial * baseHalfWidth;

//            Vector3 tip = baseCenter + tipDir * arrowLength;

//            Vector3 f0 = new Vector3(baseLeft.x, baseLeft.y, halfDepth);
//            Vector3 f1 = new Vector3(baseRight.x, baseRight.y, halfDepth);
//            Vector3 f2 = new Vector3(tip.x, tip.y, halfDepth);
//            Vector3 b0 = f0 + Vector3.back * depth;
//            Vector3 b1 = f1 + Vector3.back * depth;
//            Vector3 b2 = f2 + Vector3.back * depth;

//            int vStart = verts.Count;
//            verts.AddRange(new Vector3[] { f0, f1, f2, b0, b1, b2 });

//            float t = Mathf.InverseLerp(startAngle, endAngle, angleDeg);
//            if (isPositive) t = 1f - t;

//            Color c;
//            if (t < 0.33f)
//                c = Color.red;
//            else if (t < 0.66f)
//            {
//                float tt = Mathf.InverseLerp(0.33f, 0.66f, t);
//                c = Color.Lerp(Color.red, Color.green, tt);
//            }
//            else
//                c = Color.green;

//            c.a = alpha;

//            for (int i = 0; i < 6; i++) cols.Add(c);

//            tris.AddRange(new int[]
//            {
//                vStart, vStart + 1, vStart + 2,
//                vStart + 5, vStart + 4, vStart + 3,
//                vStart + 0, vStart + 3, vStart + 1, vStart + 1, vStart + 3, vStart + 4,
//                vStart + 1, vStart + 4, vStart + 2, vStart + 2, vStart + 4, vStart + 5,
//                vStart + 2, vStart + 5, vStart + 0, vStart + 0, vStart + 5, vStart + 3
//            });
//        }

//        float bodyStartAngle = startAngle + arrowAngle;
//        float bodyEndAngle = endAngle - arrowAngle;

//        AddArrowAt(bodyStartAngle, false);
//        AddArrowAt(bodyEndAngle, true);

//        mesh.SetVertices(verts);
//        mesh.SetTriangles(tris, 0);
//        mesh.SetColors(cols);
//    }
//}


#if UNITY_EDITOR
using UnityEditor;
#endif

using UnityEngine;
using UnityEngine.UIElements;
using static Unity.Mathematics.math;

[ExecuteAlways]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class DualArrowVisualizer : MonoBehaviour
{
    [Header("Ring Slice Settings")]
    public float thickness = 0.2f;
    public float innerRadius = 0.5f;

    [Header("3D Depth")]
    public float depth = 0.01f;
    [Range(3, 360)] public int segments = 60;

    [Header("Arrowhead Settings")]
    public float arrowLength = 0.15f; // along tangent (arc direction)
    public float arrowWidth = 0.25f;  // radial width (independent from thickness)

    [Header("Dynamic Range Settings")]
    public SafeOffsetMode safeOffsetMode = SafeOffsetMode.Manual;
    [Tooltip("Angle offset (deg) back toward safe range to draw the ring slice.")]
    public float safeOffset = 45f;

    [Header("Color Gradient Control")]
    [Range(0f, 0.49f)]
    public float gradientSharpness = 0.25f;

    [Header("Reference")]
    public JointLimitVisualizer jointLimitVisualizer;

    private MeshFilter meshFilter;
    private MeshRenderer meshRenderer;

    public enum SafeOffsetMode
    {
        Manual,
        UseFullGreenRange
    }

    private void Awake()
    {
        meshFilter = GetComponent<MeshFilter>();
        meshRenderer = GetComponent<MeshRenderer>();

        if (meshRenderer.sharedMaterial == null)
            meshRenderer.sharedMaterial = new Material(Shader.Find("Custom/VertexColorAlphaGlow"));
    }

    private void Update()
    {
        if (jointLimitVisualizer == null) return;
        GenerateRingSlice();
    }

    void GenerateRingSlice()
    {
        if (jointLimitVisualizer == null) return;

        float dial = jointLimitVisualizer.currentDialAngle;
        float absDial = Mathf.Abs(dial);

        float fadeStart = jointLimitVisualizer.fullGreenRange;
        float fadeEnd = jointLimitVisualizer.warningRange;
        float alpha = Mathf.Clamp01(Mathf.InverseLerp(fadeStart, fadeEnd, absDial));

        if (alpha <= 0.001f)
        {
            meshFilter.sharedMesh = null;
            return;
        }

        bool isPositive = dial >= 0f;
        float danger = jointLimitVisualizer.dangerRange * (isPositive ? 1f : -1f);
        float safeLimit = (safeOffsetMode == SafeOffsetMode.UseFullGreenRange)
            ? jointLimitVisualizer.fullGreenRange * (isPositive ? 1f : -1f)
            : danger - (safeOffset * (isPositive ? 1f : -1f));

        float startAngle = Mathf.Min(safeLimit, danger);
        float endAngle = Mathf.Max(safeLimit, danger);

        Mesh mesh = new Mesh();
        mesh.name = "DynamicDualArrowSlice";

        int segmentCount = Mathf.Max(3, segments);
        float halfDepth = depth * 0.5f;
        float midRadius = innerRadius + thickness * 0.5f;
        float arrowAngle = Mathf.Rad2Deg * (arrowLength / Mathf.Max(midRadius, 0.0001f));

        float bodyStartAngle = startAngle + arrowAngle;
        float bodyEndAngle = endAngle - arrowAngle;
        float bodyAngleRange = bodyEndAngle - bodyStartAngle;
        float deltaAngle = bodyAngleRange / segmentCount;

        Vector3[] ringVertices = new Vector3[(segmentCount + 1) * 4];
        Color[] colors = new Color[ringVertices.Length];
        int[] ringTriangles = new int[segmentCount * 24];

        for (int i = 0; i <= segmentCount; i++)
        {
            float angleDeg = bodyStartAngle + deltaAngle * i;
            float angleRad = Mathf.Deg2Rad * angleDeg;
            float cos = Mathf.Cos(angleRad);
            float sin = Mathf.Sin(angleRad);

            Vector3 inner = new Vector3(cos * innerRadius, sin * innerRadius, halfDepth);
            Vector3 outer = new Vector3(cos * (innerRadius + thickness), sin * (innerRadius + thickness), halfDepth);

            ringVertices[i * 4] = inner;
            ringVertices[i * 4 + 1] = outer;
            ringVertices[i * 4 + 2] = inner + Vector3.back * depth;
            ringVertices[i * 4 + 3] = outer + Vector3.back * depth;

            // --- Gradient coloring
            float t = Mathf.InverseLerp(startAngle, endAngle, angleDeg);
            if (isPositive) t = 1f - t;

            float redEnd = gradientSharpness;
            float greenStart = 1f - gradientSharpness;
            float midStart = redEnd;
            float midEnd = greenStart;

            Color vertexColor;
            if (t < redEnd)
                vertexColor = Color.red;
            else if (t < midEnd)
            {
                float tt = Mathf.InverseLerp(midStart, midEnd, t);
                vertexColor = Color.Lerp(Color.red, Color.green, tt);
            }
            else
                vertexColor = Color.green;

            vertexColor.a = alpha;
            colors[i * 4] = colors[i * 4 + 1] = colors[i * 4 + 2] = colors[i * 4 + 3] = vertexColor;
        }

        int triIndex = 0;
        for (int i = 0; i < segmentCount; i++)
        {
            int v = i * 4;

            ringTriangles[triIndex++] = v;
            ringTriangles[triIndex++] = v + 1;
            ringTriangles[triIndex++] = v + 4;
            ringTriangles[triIndex++] = v + 1;
            ringTriangles[triIndex++] = v + 5;
            ringTriangles[triIndex++] = v + 4;

            ringTriangles[triIndex++] = v + 6;
            ringTriangles[triIndex++] = v + 3;
            ringTriangles[triIndex++] = v + 2;
            ringTriangles[triIndex++] = v + 6;
            ringTriangles[triIndex++] = v + 7;
            ringTriangles[triIndex++] = v + 3;

            ringTriangles[triIndex++] = v + 2;
            ringTriangles[triIndex++] = v;
            ringTriangles[triIndex++] = v + 6;
            ringTriangles[triIndex++] = v;
            ringTriangles[triIndex++] = v + 4;
            ringTriangles[triIndex++] = v + 6;

            ringTriangles[triIndex++] = v + 1;
            ringTriangles[triIndex++] = v + 3;
            ringTriangles[triIndex++] = v + 5;
            ringTriangles[triIndex++] = v + 3;
            ringTriangles[triIndex++] = v + 7;
            ringTriangles[triIndex++] = v + 5;
        }

        BuildMeshWithArrowheads(mesh, ringVertices, colors, ringTriangles, startAngle, endAngle, arrowAngle, alpha, isPositive);

        mesh.RecalculateNormals();
        meshFilter.sharedMesh = mesh;
    }

    void BuildMeshWithArrowheads(Mesh mesh, Vector3[] baseVerts, Color[] baseColors, int[] baseTris,
                                 float startAngle, float endAngle, float arrowAngle, float alpha, bool isPositive)
    {
        float halfDepth = depth * 0.5f;

        var verts = new System.Collections.Generic.List<Vector3>(baseVerts);
        var cols = new System.Collections.Generic.List<Color>(baseColors);
        var tris = new System.Collections.Generic.List<int>(baseTris);

        float sweepSign = Mathf.Sign(endAngle - startAngle);
        if (sweepSign == 0f) sweepSign = 1f;

        void AddArrowAt(float angleDeg, bool isEnd)
        {
            float angleRad = Mathf.Deg2Rad * angleDeg;
            Vector3 radial = new Vector3(Mathf.Cos(angleRad), Mathf.Sin(angleRad), 0f).normalized;
            Vector3 tangentCCW = new Vector3(-Mathf.Sin(angleRad), Mathf.Cos(angleRad), 0f).normalized;
            Vector3 tangent = tangentCCW * sweepSign;
            Vector3 tipDir = isEnd ? tangent.normalized : -tangent.normalized;

            float midRadius = innerRadius + thickness * 0.5f;
            Vector3 baseCenter = radial * midRadius;

            float baseHalfWidth = arrowWidth * 0.5f;
            Vector3 baseLeft = baseCenter - radial * baseHalfWidth;
            Vector3 baseRight = baseCenter + radial * baseHalfWidth;

            Vector3 tip = baseCenter + tipDir * arrowLength;

            Vector3 f0 = new Vector3(baseLeft.x, baseLeft.y, halfDepth);
            Vector3 f1 = new Vector3(baseRight.x, baseRight.y, halfDepth);
            Vector3 f2 = new Vector3(tip.x, tip.y, halfDepth);
            Vector3 b0 = f0 + Vector3.back * depth;
            Vector3 b1 = f1 + Vector3.back * depth;
            Vector3 b2 = f2 + Vector3.back * depth;

            int vStart = verts.Count;
            verts.AddRange(new Vector3[] { f0, f1, f2, b0, b1, b2 });

            float t = Mathf.InverseLerp(startAngle, endAngle, angleDeg);
            if (isPositive) t = 1f - t;

            float redEnd = gradientSharpness;
            float greenStart = 1f - gradientSharpness;
            float midStart = redEnd;
            float midEnd = greenStart;

            Color c;
            if (t < redEnd)
                c = Color.red;
            else if (t < midEnd)
            {
                float tt = Mathf.InverseLerp(midStart, midEnd, t);
                c = Color.Lerp(Color.red, Color.green, tt);
            }
            else
                c = Color.green;

            c.a = alpha;

            for (int i = 0; i < 6; i++) cols.Add(c);

            tris.AddRange(new int[]
            {
                vStart, vStart + 1, vStart + 2,
                vStart + 5, vStart + 4, vStart + 3,
                vStart + 0, vStart + 3, vStart + 1, vStart + 1, vStart + 3, vStart + 4,
                vStart + 1, vStart + 4, vStart + 2, vStart + 2, vStart + 4, vStart + 5,
                vStart + 2, vStart + 5, vStart + 0, vStart + 0, vStart + 5, vStart + 3
            });
        }

        float bodyStartAngle = startAngle + arrowAngle;
        float bodyEndAngle = endAngle - arrowAngle;

        AddArrowAt(bodyStartAngle, false);
        AddArrowAt(bodyEndAngle, true);

        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.SetColors(cols);
    }
}
