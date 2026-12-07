//#if UNITY_EDITOR
//using UnityEditor;
//#endif

//using UnityEngine;

//[ExecuteAlways]
//[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
//public class JointDialController : MonoBehaviour
//{
//    [Header("Arrow Dimensions")]
//    [Tooltip("Total length of the arrow (shaft + head).")]
//    public float arrowLength = 2f;

//    [Tooltip("Radius of the shaft.")]
//    public float shaftRadius = 0.05f;

//    [Tooltip("Length of the arrow head (tip).")]
//    public float headLength = 0.3f;

//    [Tooltip("Radius of the arrow head base.")]
//    public float headRadius = 0.15f;

//    [Header("Visual Reference")]
//    [Tooltip("Reference to a JointLimitVisualizer for alpha calculation.")]
//    public JointLimitVisualizer jointVisualizer;

//    [Header("Color Settings")]
//    public Color baseColor = Color.green;

//    [Header("Debug Info (Read-Only)")]
//    [SerializeField, Tooltip("Current dial angle from the JointLimitVisualizer.")]
//    private float displayedAngle;

//    [SerializeField, Tooltip("Current alpha applied to the arrow material.")]
//    private float displayedAlpha;

//    private MeshFilter meshFilter;
//    private MeshRenderer meshRenderer;
//    private Mesh mesh;

//    // Cache of last geometry parameters to detect changes
//    private float lastLength, lastShaft, lastHeadLen, lastHeadRad;

//    private void Awake()
//    {
//        EnsureComponents();
//        ApplyDefaultMaterial();
//    }

//    private void Update()
//    {
//        // Update alpha and vertex colors from visualizer
//        if (jointVisualizer)
//        {
//            ApplyAlphaFromVisualizer();
//            displayedAngle = jointVisualizer.currentDialAngle;
//        }

//        // Rebuild mesh if geometry changed
//        if (NeedsRebuild())
//        {
//            GenerateArrow();
//        }
//    }

//    private void OnValidate()
//    {
//        arrowLength = Mathf.Max(0.01f, arrowLength);
//        shaftRadius = Mathf.Max(0.001f, shaftRadius);
//        headLength = Mathf.Max(0.001f, headLength);
//        headRadius = Mathf.Max(0.001f, headRadius);

//        EnsureComponents();
//        ApplyDefaultMaterial();
//        GenerateArrow();
//    }

//    private void EnsureComponents()
//    {
//        if (!meshFilter)
//            meshFilter = GetComponent<MeshFilter>();
//        if (!meshRenderer)
//            meshRenderer = GetComponent<MeshRenderer>();
//    }

//    private void ApplyDefaultMaterial()
//    {
//        if (meshRenderer.sharedMaterial == null)
//        {
//            meshRenderer.sharedMaterial = new Material(Shader.Find("Unlit/VertexColorAlpha"));
//            //meshRenderer.sharedMaterial.renderQueue = 6000; // Always on top
//        }
//    }

//    private bool NeedsRebuild()
//    {
//        return !mesh ||
//               arrowLength != lastLength ||
//               shaftRadius != lastShaft ||
//               headLength != lastHeadLen ||
//               headRadius != lastHeadRad;
//    }

//    private void GenerateArrow()
//    {
//        if (mesh != null)
//            DestroyImmediate(mesh);

//        mesh = new Mesh { name = "ProceduralArrow" };
//        meshFilter.sharedMesh = mesh;

//        // --- Create geometry ---
//        Mesh shaft = CreateCylinder(shaftRadius, Mathf.Max(arrowLength - headLength, 0.001f));
//        Mesh head = CreateCone(headRadius, headLength);

//        CombineInstance[] combine = new CombineInstance[2];
//        combine[0].mesh = shaft;
//        combine[0].transform = Matrix4x4.identity;
//        combine[1].mesh = head;
//        combine[1].transform = Matrix4x4.Translate(Vector3.forward * (arrowLength - headLength));

//        mesh.CombineMeshes(combine, true, true);
//        mesh.RecalculateNormals();

//        // Apply vertex colors based on baseColor + visualizer alpha
//        ApplyVertexColors();

//        // Cache parameters
//        lastLength = arrowLength;
//        lastShaft = shaftRadius;
//        lastHeadLen = headLength;
//        lastHeadRad = headRadius;
//    }

//    private void ApplyAlphaFromVisualizer()
//    {
//        if (!mesh || !jointVisualizer) return;

//        Color c = GetArrowColor();
//        ApplyVertexColors(c);
//    }

//    private void ApplyVertexColors()
//    {
//        ApplyVertexColors(baseColor);
//    }

//    private void ApplyVertexColors(Color c)
//    {
//        if (!mesh) return;

//        Color[] colors = new Color[mesh.vertexCount];
//        for (int i = 0; i < colors.Length; i++)
//            colors[i] = c;

//        mesh.colors = colors;
//    }

//    private Color GetArrowColor()
//    {
//        if (!jointVisualizer)
//            return baseColor;

//        float dialAbs = Mathf.Abs(jointVisualizer.currentDialAngle);
//        float fadeStart = jointVisualizer.fullGreenRange;
//        float fadeEnd = jointVisualizer.warningRange;

//        float alpha = Mathf.InverseLerp(fadeStart, fadeEnd, dialAbs);
//        alpha = Mathf.Clamp01(alpha);

//        Color c = baseColor;
//        c.a = alpha;

//        displayedAlpha = alpha;
//        displayedAngle = jointVisualizer.currentDialAngle;
//        return c;
//    }

//    private Mesh CreateCylinder(float radius, float height, int segments = 20)
//    {
//        Mesh m = new Mesh();

//        Vector3[] vertices = new Vector3[segments * 2];
//        int[] triangles = new int[segments * 6];
//        Vector2[] uvs = new Vector2[vertices.Length];

//        float angleStep = 2 * Mathf.PI / segments;
//        for (int i = 0; i < segments; i++)
//        {
//            float angle = i * angleStep;
//            float x = Mathf.Cos(angle) * radius;
//            float y = Mathf.Sin(angle) * radius;

//            vertices[i] = new Vector3(x, y, 0);
//            vertices[i + segments] = new Vector3(x, y, height);

//            int next = (i + 1) % segments;
//            int triStart = i * 6;

//            triangles[triStart] = i;
//            triangles[triStart + 1] = i + segments;
//            triangles[triStart + 2] = next;

//            triangles[triStart + 3] = next;
//            triangles[triStart + 4] = i + segments;
//            triangles[triStart + 5] = next + segments;
//        }

//        m.vertices = vertices;
//        m.triangles = triangles;
//        m.uv = uvs;
//        m.RecalculateNormals();
//        return m;
//    }

//    private Mesh CreateCone(float baseRadius, float height, int segments = 20)
//    {
//        Mesh m = new Mesh();

//        Vector3[] vertices = new Vector3[segments + 2];
//        int[] triangles = new int[segments * 6];

//        vertices[0] = Vector3.zero; // base center
//        vertices[vertices.Length - 1] = new Vector3(0, 0, height); // tip

//        float angleStep = 2 * Mathf.PI / segments;
//        for (int i = 0; i < segments; i++)
//        {
//            float angle = i * angleStep;
//            float x = Mathf.Cos(angle) * baseRadius;
//            float y = Mathf.Sin(angle) * baseRadius;
//            vertices[i + 1] = new Vector3(x, y, 0);
//        }

//        int tri = 0;
//        for (int i = 0; i < segments; i++)
//        {
//            int next = (i + 1) % segments;

//            // Base
//            triangles[tri++] = 0;
//            triangles[tri++] = i + 1;
//            triangles[tri++] = next + 1;

//            // Sides
//            triangles[tri++] = i + 1;
//            triangles[tri++] = vertices.Length - 1;
//            triangles[tri++] = next + 1;
//        }

//        m.vertices = vertices;
//        m.triangles = triangles;
//        m.RecalculateNormals();
//        return m;
//    }
//}


#if UNITY_EDITOR
using UnityEditor;
#endif

using UnityEngine;

[ExecuteAlways]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class JointDialController : MonoBehaviour
{
    [Header("Arrow Dimensions")]
    [Tooltip("Total length of the arrow (shaft + head).")]
    public float arrowLength = 2f;

    [Tooltip("Radius of the shaft.")]
    public float shaftRadius = 0.05f;

    [Tooltip("Length of the arrow head (tip).")]
    public float headLength = 0.3f;

    [Tooltip("Radius of the arrow head base.")]
    public float headRadius = 0.15f;

    [Header("Visual Reference")]
    [Tooltip("Reference to a JointLimitVisualizer for alpha calculation.")]
    public JointLimitVisualizer jointVisualizer;

    [Header("Color Settings")]
    public Color baseColor = Color.green;

    [Header("Debug Info (Read-Only)")]
    [SerializeField, Tooltip("Current dial angle from the JointLimitVisualizer.")]
    private float displayedAngle;

    [SerializeField, Tooltip("Current alpha applied to the arrow material.")]
    private float displayedAlpha;

    private MeshFilter meshFilter;
    private MeshRenderer meshRenderer;
    private Mesh mesh;

    // Cache of last geometry parameters to detect changes
    private float lastLength, lastShaft, lastHeadLen, lastHeadRad;

#if UNITY_EDITOR
    private bool editorNeedsRebuild;
#endif

    // ------------------------ Unity Lifecycle ------------------------

    private void OnEnable()
    {
        EnsureComponents();
        ApplyDefaultMaterial();

#if UNITY_EDITOR
        // Delay mesh assignment to avoid SendMessage warnings in edit mode
        if (!Application.isPlaying)
        {
            EditorApplication.delayCall -= SafeGenerateArrow;
            EditorApplication.delayCall += SafeGenerateArrow;
            return;
        }
#endif
        SafeGenerateArrow();
    }

    private void OnDisable()
    {
#if UNITY_EDITOR
        // Cleanup any delayed calls when disabled
        EditorApplication.delayCall -= SafeGenerateArrow;
#endif
    }

    private void Update()
    {
        // Update alpha and vertex colors from visualizer
        if (jointVisualizer)
        {
            ApplyAlphaFromVisualizer();
            displayedAngle = jointVisualizer.currentDialAngle;
        }

        // Rebuild mesh if geometry changed
        if (NeedsRebuild())
        {
            SafeGenerateArrow();
        }

#if UNITY_EDITOR
        // Handle delayed rebuild requests from OnValidate
        if (!Application.isPlaying && editorNeedsRebuild)
        {
            SafeGenerateArrow();
            editorNeedsRebuild = false;
        }
#endif
    }

    private void OnValidate()
    {
        arrowLength = Mathf.Max(0.01f, arrowLength);
        shaftRadius = Mathf.Max(0.001f, shaftRadius);
        headLength = Mathf.Max(0.001f, headLength);
        headRadius = Mathf.Max(0.001f, headRadius);

        EnsureComponents();
        ApplyDefaultMaterial();

#if UNITY_EDITOR
        // Mark for rebuild instead of generating immediately
        editorNeedsRebuild = true;
        return;
#endif

        SafeGenerateArrow();
    }

    // ------------------------ Core Methods ------------------------

    private void EnsureComponents()
    {
        if (!meshFilter)
            meshFilter = GetComponent<MeshFilter>();
        if (!meshRenderer)
            meshRenderer = GetComponent<MeshRenderer>();
    }

    private void ApplyDefaultMaterial()
    {
        if (meshRenderer.sharedMaterial == null)
        {
            var shader = Shader.Find("Unlit/VertexColorAlpha");
            meshRenderer.sharedMaterial = new Material(shader);
        }
    }

    private bool NeedsRebuild()
    {
        return !mesh ||
               !meshFilter.sharedMesh ||
               arrowLength != lastLength ||
               shaftRadius != lastShaft ||
               headLength != lastHeadLen ||
               headRadius != lastHeadRad;
    }

    private void SafeGenerateArrow()
    {
#if UNITY_EDITOR
        if (!this || EditorApplication.isCompiling || EditorApplication.isUpdating)
            return; // skip unsafe editor states
#endif
        GenerateArrow();
    }

    private void GenerateArrow()
    {
        if (mesh != null)
            DestroyImmediate(mesh);

        mesh = new Mesh { name = "ProceduralArrow" };

        // Use instance mesh to avoid shared asset editing issues
        meshFilter.mesh = mesh;

        // --- Create geometry ---
        Mesh shaft = CreateCylinder(shaftRadius, Mathf.Max(arrowLength - headLength, 0.001f));
        Mesh head = CreateCone(headRadius, headLength);

        CombineInstance[] combine = new CombineInstance[2];
        combine[0].mesh = shaft;
        combine[0].transform = Matrix4x4.identity;
        combine[1].mesh = head;
        combine[1].transform = Matrix4x4.Translate(Vector3.forward * (arrowLength - headLength));

        mesh.CombineMeshes(combine, true, true);
        mesh.RecalculateNormals();

        ApplyVertexColors();

        // Cache parameters
        lastLength = arrowLength;
        lastShaft = shaftRadius;
        lastHeadLen = headLength;
        lastHeadRad = headRadius;
    }

    private void ApplyAlphaFromVisualizer()
    {
        if (!mesh || !jointVisualizer) return;

        Color c = GetArrowColor();
        ApplyVertexColors(c);
    }

    private void ApplyVertexColors()
    {
        ApplyVertexColors(baseColor);
    }

    private void ApplyVertexColors(Color c)
    {
        if (!mesh) return;

        Color[] colors = new Color[mesh.vertexCount];
        for (int i = 0; i < colors.Length; i++)
            colors[i] = c;

        mesh.colors = colors;
    }

    private Color GetArrowColor()
    {
        if (!jointVisualizer)
            return baseColor;

        float dialAbs = Mathf.Abs(jointVisualizer.currentDialAngle);
        float fadeStart = jointVisualizer.fullGreenRange;
        float fadeEnd = jointVisualizer.warningRange;

        float alpha = Mathf.InverseLerp(fadeStart, fadeEnd, dialAbs);
        alpha = Mathf.Clamp01(alpha);

        Color c = baseColor;
        c.a = alpha;

        displayedAlpha = alpha;
        displayedAngle = jointVisualizer.currentDialAngle;
        return c;
    }

    // ------------------------ Mesh Generation ------------------------

    private Mesh CreateCylinder(float radius, float height, int segments = 20)
    {
        Mesh m = new Mesh();

        Vector3[] vertices = new Vector3[segments * 2];
        int[] triangles = new int[segments * 6];
        Vector2[] uvs = new Vector2[vertices.Length];

        float angleStep = 2 * Mathf.PI / segments;
        for (int i = 0; i < segments; i++)
        {
            float angle = i * angleStep;
            float x = Mathf.Cos(angle) * radius;
            float y = Mathf.Sin(angle) * radius;

            vertices[i] = new Vector3(x, y, 0);
            vertices[i + segments] = new Vector3(x, y, height);

            int next = (i + 1) % segments;
            int triStart = i * 6;

            triangles[triStart] = i;
            triangles[triStart + 1] = i + segments;
            triangles[triStart + 2] = next;

            triangles[triStart + 3] = next;
            triangles[triStart + 4] = i + segments;
            triangles[triStart + 5] = next + segments;
        }

        m.vertices = vertices;
        m.triangles = triangles;
        m.uv = uvs;
        m.RecalculateNormals();
        return m;
    }

    private Mesh CreateCone(float baseRadius, float height, int segments = 20)
    {
        Mesh m = new Mesh();

        Vector3[] vertices = new Vector3[segments + 2];
        int[] triangles = new int[segments * 6];

        vertices[0] = Vector3.zero; // base center
        vertices[vertices.Length - 1] = new Vector3(0, 0, height); // tip

        float angleStep = 2 * Mathf.PI / segments;
        for (int i = 0; i < segments; i++)
        {
            float angle = i * angleStep;
            float x = Mathf.Cos(angle) * baseRadius;
            float y = Mathf.Sin(angle) * baseRadius;
            vertices[i + 1] = new Vector3(x, y, 0);
        }

        int tri = 0;
        for (int i = 0; i < segments; i++)
        {
            int next = (i + 1) % segments;

            // Base
            triangles[tri++] = 0;
            triangles[tri++] = i + 1;
            triangles[tri++] = next + 1;

            // Sides
            triangles[tri++] = i + 1;
            triangles[tri++] = vertices.Length - 1;
            triangles[tri++] = next + 1;
        }

        m.vertices = vertices;
        m.triangles = triangles;
        m.RecalculateNormals();
        return m;
    }
}

