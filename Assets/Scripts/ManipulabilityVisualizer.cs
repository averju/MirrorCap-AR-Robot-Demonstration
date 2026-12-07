//using UnityEngine;

//#if UNITY_EDITOR
//using UnityEditor;
//#endif

//[ExecuteAlways]
//[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
//public class ManipulabilityVisualizer : MonoBehaviour
//{
//    public SingularValuesCalculator calculator;
//    public float sizeFactor = 1f;
//    public int longitudeSegments = 24;
//    public int latitudeSegments = 16;

//    [Header("Color Settings")]
//    public Color minColor = Color.red;
//    public Color maxColor = Color.blue;

//    [Tooltip("If volume ≤ minThreshold, use minColor (e.g., red).")]
//    public float minThreshold = 0.0f;

//    [Tooltip("If volume ≥ maxThreshold, use maxColor (e.g., blue).")]
//    public float maxThreshold = 0.064f;

//    private MeshFilter meshFilter;
//    private Mesh mesh;

//    void Start()
//    {
//        meshFilter = GetComponent<MeshFilter>();
//        mesh = new Mesh();
//        meshFilter.mesh = mesh;

//        if (calculator == null)
//            calculator = GetComponent<SingularValuesCalculator>();
//    }

//    void Update()
//    {
//        if (calculator == null)
//            return;

//        float[] s = calculator.SingularValues;
//        if (s == null || s.Length < 6)
//            return;

//        // Extract ellipsoid axes
//        float a = s[3] * sizeFactor;
//        float b = s[4] * sizeFactor;
//        float c = s[5] * sizeFactor;

//        // Update the ellipsoid geometry
//        GenerateEllipsoidMesh(a, b, c);

//        // Compute "volume" measure
//        float volume = a * b * c;

//        // Compute color based on thresholds
//        Color dynamicColor;
//        if (volume <= minThreshold)
//        {
//            dynamicColor = minColor;
//        }
//        else if (volume >= maxThreshold)
//        {
//            dynamicColor = maxColor;
//        }
//        else
//        {
//            float t = Mathf.InverseLerp(minThreshold, maxThreshold, volume);
//            dynamicColor = Color.Lerp(minColor, maxColor, t);
//        }

//        // Apply color to material safely
//        var renderer = GetComponent<MeshRenderer>();
//        if (renderer != null)
//        {
//            var mat = Application.isPlaying ? renderer.material : renderer.sharedMaterial;
//            mat.SetColor("_Color", dynamicColor);

//#if UNITY_EDITOR
//            if (!Application.isPlaying)
//                EditorUtility.SetDirty(mat); // Ensure changes persist in Editor
//#endif
//        }
//    }

//    void GenerateEllipsoidMesh(float a, float b, float c)
//    {
//        Vector3[] vertices = new Vector3[(longitudeSegments + 1) * (latitudeSegments + 1)];
//        Vector3[] normals = new Vector3[vertices.Length];
//        Vector2[] uv = new Vector2[vertices.Length];
//        int[] triangles = new int[longitudeSegments * latitudeSegments * 6];

//        int vert = 0, tri = 0;
//        for (int lat = 0; lat <= latitudeSegments; lat++)
//        {
//            float theta = Mathf.PI * lat / latitudeSegments;
//            float sinTheta = Mathf.Sin(theta);
//            float cosTheta = Mathf.Cos(theta);

//            for (int lon = 0; lon <= longitudeSegments; lon++)
//            {
//                float phi = 2f * Mathf.PI * lon / longitudeSegments;
//                float sinPhi = Mathf.Sin(phi);
//                float cosPhi = Mathf.Cos(phi);

//                float x = a * sinTheta * cosPhi;
//                float y = b * cosTheta;
//                float z = c * sinTheta * sinPhi;

//                vertices[vert] = new Vector3(x, y, z);
//                normals[vert] = vertices[vert].normalized;
//                uv[vert] = new Vector2((float)lon / longitudeSegments, (float)lat / latitudeSegments);

//                if (lat < latitudeSegments && lon < longitudeSegments)
//                {
//                    int current = vert;
//                    int next = current + longitudeSegments + 1;

//                    triangles[tri++] = current;
//                    triangles[tri++] = next;
//                    triangles[tri++] = current + 1;

//                    triangles[tri++] = current + 1;
//                    triangles[tri++] = next;
//                    triangles[tri++] = next + 1;
//                }
//                vert++;
//            }
//        }

//        mesh.Clear();
//        mesh.vertices = vertices;
//        mesh.normals = normals;
//        mesh.uv = uv;
//        mesh.triangles = triangles;
//        mesh.RecalculateBounds();
//    }
//}



//////////////////////////////////////////
//using UnityEngine;

//#if UNITY_EDITOR
//using UnityEditor;
//#endif

//[ExecuteAlways]
//[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
//public class ManipulabilityVisualizer : MonoBehaviour
//{
//    public SingularValuesCalculator calculator;
//    public float sizeFactor = 1f;
//    public int longitudeSegments = 24;
//    public int latitudeSegments = 16;

//    [Header("Color Settings")]
//    public Color minColor = Color.red;
//    public Color maxColor = Color.blue;

//    [Tooltip("If volume ≤ minThreshold, use minColor (e.g., red).")]
//    public float minThreshold = 0.0f;

//    [Tooltip("If volume ≥ maxThreshold, use maxColor (e.g., blue).")]
//    public float maxThreshold = 0.064f;

//    [Header("Transparency Settings")]
//    [Tooltip("If volume ≤ solidThreshold, alpha = 1 (fully opaque).")]
//    public float solidThreshold = 0.0f;

//    [Tooltip("If volume ≥ transparentThreshold, alpha = 0 (fully transparent).")]
//    public float transparentThreshold = 0.1f;

//    private MeshFilter meshFilter;
//    private Mesh mesh;

//    void Start()
//    {
//        meshFilter = GetComponent<MeshFilter>();
//        mesh = new Mesh();
//        meshFilter.mesh = mesh;

//        if (calculator == null)
//            calculator = GetComponent<SingularValuesCalculator>();
//    }

//    void Update()
//    {
//        if (calculator == null)
//            return;

//        float[] s = calculator.SingularValues;
//        if (s == null || s.Length < 6)
//            return;

//        // Extract ellipsoid axes
//        float a = s[3] * sizeFactor;
//        float b = s[4] * sizeFactor;
//        float c = s[5] * sizeFactor;

//        // Update the ellipsoid geometry
//        GenerateEllipsoidMesh(a, b, c);

//        // Compute "volume" measure
//        float volume = a * b * c;

//        // Compute color based on thresholds
//        Color dynamicColor;
//        if (volume <= minThreshold)
//        {
//            dynamicColor = minColor;
//        }
//        else if (volume >= maxThreshold)
//        {
//            dynamicColor = maxColor;
//        }
//        else
//        {
//            float t = Mathf.InverseLerp(minThreshold, maxThreshold, volume);
//            dynamicColor = Color.Lerp(minColor, maxColor, t);
//        }

//        // --- Compute transparency (alpha) based on volume ---
//        float alpha;
//        if (volume <= solidThreshold)
//        {
//            alpha = 1f; // fully opaque
//        }
//        else if (volume >= transparentThreshold)
//        {
//            alpha = 0f; // fully transparent
//        }
//        else
//        {
//            alpha = 1f - Mathf.InverseLerp(solidThreshold, transparentThreshold, volume);
//        }

//        dynamicColor.a = alpha;

//        // Apply color + transparency to material safely
//        var renderer = GetComponent<MeshRenderer>();
//        if (renderer != null)
//        {
//            var mat = Application.isPlaying ? renderer.material : renderer.sharedMaterial;
//            if (mat != null)
//            {
//                // Ensure the material supports transparency
//                EnableMaterialTransparency(mat);
//                mat.SetColor("_Color", dynamicColor);

//#if UNITY_EDITOR
//                if (!Application.isPlaying)
//                    EditorUtility.SetDirty(mat); // Ensure changes persist in Editor
//#endif
//            }
//        }
//    }

//    void GenerateEllipsoidMesh(float a, float b, float c)
//    {
//        Vector3[] vertices = new Vector3[(longitudeSegments + 1) * (latitudeSegments + 1)];
//        Vector3[] normals = new Vector3[vertices.Length];
//        Vector2[] uv = new Vector2[vertices.Length];
//        int[] triangles = new int[longitudeSegments * latitudeSegments * 6];

//        int vert = 0, tri = 0;
//        for (int lat = 0; lat <= latitudeSegments; lat++)
//        {
//            float theta = Mathf.PI * lat / latitudeSegments;
//            float sinTheta = Mathf.Sin(theta);
//            float cosTheta = Mathf.Cos(theta);

//            for (int lon = 0; lon <= longitudeSegments; lon++)
//            {
//                float phi = 2f * Mathf.PI * lon / longitudeSegments;
//                float sinPhi = Mathf.Sin(phi);
//                float cosPhi = Mathf.Cos(phi);

//                float x = a * sinTheta * cosPhi;
//                float y = b * cosTheta;
//                float z = c * sinTheta * sinPhi;

//                vertices[vert] = new Vector3(x, y, z);
//                normals[vert] = vertices[vert].normalized;
//                uv[vert] = new Vector2((float)lon / longitudeSegments, (float)lat / latitudeSegments);

//                if (lat < latitudeSegments && lon < longitudeSegments)
//                {
//                    int current = vert;
//                    int next = current + longitudeSegments + 1;

//                    triangles[tri++] = current;
//                    triangles[tri++] = next;
//                    triangles[tri++] = current + 1;

//                    triangles[tri++] = current + 1;
//                    triangles[tri++] = next;
//                    triangles[tri++] = next + 1;
//                }
//                vert++;
//            }
//        }

//        mesh.Clear();
//        mesh.vertices = vertices;
//        mesh.normals = normals;
//        mesh.uv = uv;
//        mesh.triangles = triangles;
//        mesh.RecalculateBounds();
//    }

//    // Helper: Make sure material supports alpha blending
//    void EnableMaterialTransparency(Material mat)
//    {
//        if (mat == null) return;

//        // Switch to Transparent mode if using Standard Shader
//        if (mat.shader.name == "Standard")
//        {
//            mat.SetFloat("_Mode", 3); // 3 = Transparent
//            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
//            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
//            mat.SetInt("_ZWrite", 0);
//            mat.DisableKeyword("_ALPHATEST_ON");
//            mat.EnableKeyword("_ALPHABLEND_ON");
//            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
//            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
//        }
//    }
//}


using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

[ExecuteAlways]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class ManipulabilityVisualizer : MonoBehaviour
{
    public SingularValuesCalculator calculator;
    public float sizeFactor = 1f;
    public int longitudeSegments = 24;
    public int latitudeSegments = 16;

    [Header("Color Settings")]
    public Color minColor = Color.red;
    public Color maxColor = Color.blue;

    [Tooltip("If volume ≤ minThreshold, use minColor (e.g., red).")]
    public float minThreshold = 0.0f;

    [Tooltip("If volume ≥ maxThreshold, use maxColor (e.g., blue).")]
    public float maxThreshold = 0.064f;

    [Header("Visibility Simulation (instead of real transparency)")]
    [Tooltip("If volume ≤ solidThreshold, visible = 1 (fully bright).")]
    public float solidThreshold = 0.0f;

    [Tooltip("If volume ≥ transparentThreshold, visible = 0 (dark).")]
    public float transparentThreshold = 0.1f;

    private MeshFilter meshFilter;
    private Mesh mesh;

    void Start()
    {
        meshFilter = GetComponent<MeshFilter>();
        mesh = new Mesh();
        meshFilter.mesh = mesh;

        if (calculator == null)
            calculator = GetComponent<SingularValuesCalculator>();
    }

    void Update()
    {
        if (calculator == null)
            return;

        float[] s = calculator.SingularValues;
        if (s == null || s.Length < 6)
            return;

        // Extract ellipsoid axes
        float a = s[3] * sizeFactor;
        float b = s[4] * sizeFactor;
        float c = s[5] * sizeFactor;

        // Update geometry
        GenerateEllipsoidMesh(a, b, c);

        // Compute "volume" proxy
        float volume = a * b * c;

        // Compute dynamic color
        Color dynamicColor;
        if (volume <= minThreshold)
            dynamicColor = minColor;
        else if (volume >= maxThreshold)
            dynamicColor = maxColor;
        else
            dynamicColor = Color.Lerp(minColor, maxColor,
                                      Mathf.InverseLerp(minThreshold, maxThreshold, volume));

        // Compute visibility factor (0 = invisible, 1 = bright)
        float visibility;
        if (volume <= solidThreshold)
            visibility = 1f;
        else if (volume >= transparentThreshold)
            visibility = 0f;
        else
            visibility = 1f - Mathf.InverseLerp(solidThreshold, transparentThreshold, volume);

        // Apply a non-linear fade for a smoother “transparency” effect
        visibility = Mathf.Pow(visibility, 1.5f);

        // Modify material color brightness instead of alpha
        dynamicColor *= visibility;

        var renderer = GetComponent<MeshRenderer>();
        if (renderer != null)
        {
            var mat = Application.isPlaying ? renderer.material : renderer.sharedMaterial;
            if (mat != null)
            {
                // Set base tint color
                mat.SetColor("_Color", dynamicColor);

                // If shader supports emission, scale it too for glow
                if (mat.HasProperty("_EmissionColor"))
                {
                    mat.SetColor("_EmissionColor", dynamicColor * 0.5f);
                }

#if UNITY_EDITOR
                if (!Application.isPlaying)
                    EditorUtility.SetDirty(mat);
#endif
            }
        }
    }

    void GenerateEllipsoidMesh(float a, float b, float c)
    {
        Vector3[] vertices = new Vector3[(longitudeSegments + 1) * (latitudeSegments + 1)];
        Vector3[] normals = new Vector3[vertices.Length];
        Vector2[] uv = new Vector2[vertices.Length];
        int[] triangles = new int[longitudeSegments * latitudeSegments * 6];

        int vert = 0, tri = 0;
        for (int lat = 0; lat <= latitudeSegments; lat++)
        {
            float theta = Mathf.PI * lat / latitudeSegments;
            float sinTheta = Mathf.Sin(theta);
            float cosTheta = Mathf.Cos(theta);

            for (int lon = 0; lon <= longitudeSegments; lon++)
            {
                float phi = 2f * Mathf.PI * lon / longitudeSegments;
                float sinPhi = Mathf.Sin(phi);
                float cosPhi = Mathf.Cos(phi);

                float x = a * sinTheta * cosPhi;
                float y = b * cosTheta;
                float z = c * sinTheta * sinPhi;

                vertices[vert] = new Vector3(x, y, z);
                normals[vert] = vertices[vert].normalized;
                uv[vert] = new Vector2((float)lon / longitudeSegments, (float)lat / latitudeSegments);

                if (lat < latitudeSegments && lon < longitudeSegments)
                {
                    int current = vert;
                    int next = current + longitudeSegments + 1;

                    triangles[tri++] = current;
                    triangles[tri++] = next;
                    triangles[tri++] = current + 1;

                    triangles[tri++] = current + 1;
                    triangles[tri++] = next;
                    triangles[tri++] = next + 1;
                }
                vert++;
            }
        }

        mesh.Clear();
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uv;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
    }
}
