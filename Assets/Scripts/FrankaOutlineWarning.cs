using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

using State = FrankaFeasibilityEvaluator.FeasibilityState;

[DefaultExecutionOrder(300)]
public class FrankaOutlineWarning : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private FrankaFeasibilityEvaluator evaluator;
    [SerializeField] private Transform endEffectorRoot;
    [SerializeField] private Material outlineMaterial;
    [SerializeField] private Camera viewCamera;

    [Header("Optional Renderer Selection")]
    [Tooltip("Leave empty to collect rigid meshes under End Effector Root.")]
    [SerializeField] private Renderer[] targetRenderers = new Renderer[0];

    [SerializeField] private Renderer[] excludedRenderers = new Renderer[0];

    [Header("Outline Appearance")]
    [SerializeField]
    private Color nearLimitColor = new Color(1f, 0.72f, 0.08f, 1f);

    [SerializeField]
    private Color infeasibleColor = new Color(1f, 0.16f, 0.12f, 1f);

    [SerializeField]
    private Color selfCollisionColor = new Color(0.72f, 0.28f, 1f, 1f);

    [Tooltip("Base width in world units, before Outline Width Multiplier.")]
    [Min(0.0001f)]
    [SerializeField] private float nearLimitWidth = 0.002f;

    [Min(0.0001f)]
    [SerializeField] private float infeasibleWidth = 0.003f;

    [Tooltip("Multiplies the existing widths. Default: three times thicker.")]
    [Min(1f)]
    [SerializeField] private float outlineWidthMultiplier = 3f;

    [Min(0.01f)]
    [SerializeField] private float fadeSeconds = 0.15f;

    [Tooltip("One brief thickness emphasis when entering red.")]
    [Min(0.01f)]
    [SerializeField] private float redEmphasisSeconds = 0.45f;

    [Header("Label")]
    [SerializeField] private bool showLabel = true;

    [Tooltip("Leave empty to use the default TextMesh Pro font.")]
    [SerializeField] private TMP_FontAsset labelFont;

    [Tooltip(
        "X: gap to the LEFT of the visible gripper; either sign is accepted. " +
        "Y: vertical offset in camera space. Both are in world units.")]
    [SerializeField] private Vector2 labelOffset = new Vector2(0.12f, 0.07f);

    [Min(0.001f)]
    [SerializeField] private float labelScale = 0.01f;

    [Min(1f)]
    [SerializeField] private float labelFontSize = 24f;

    [Tooltip("Multiplies the original font size. Minimum: three times larger.")]
    [Min(3f)]
    [SerializeField] private float labelSizeMultiplier = 3f;

    [Header("Warning Card")]
    [SerializeField]
    private Color cardBackgroundColor =
        new Color(0.025f, 0.032f, 0.045f, 0.97f);

    [Tooltip("Horizontal and vertical padding, in world units.")]
    [SerializeField] private Vector2 cardPadding = new Vector2(0.025f, 0.018f);

    [Min(0.001f)]
    [SerializeField] private float cardCornerRadius = 0.015f;

    [Min(0.0005f)]
    [SerializeField] private float cardBorderWidth = 0.0025f;

    [Tooltip("Vertical gap between two warning cards, in world units.")]
    [Min(0.005f)]
    [SerializeField] private float warningCardGap = 0.025f;

    [Header("Runtime Diagnostics")]
    [SerializeField] private int outlinedMeshCount;
    [SerializeField] private bool visualTestActive;

    [Header("No-AR Confirmation")]
    [Min(0.5f)]
    [SerializeField] private float noARConfirmationSeconds = 3f;

    [SerializeField]
    private Color noARConfirmationColor =
        new Color(0.25f, 0.9f, 0.55f, 1f);

    [Tooltip("Screen position used by the temporary No-AR status card.")]
    [SerializeField]
    private Vector2 noARViewportPosition = new Vector2(0.5f, 0.78f);

    [Min(0.1f)]
    [SerializeField] private float noARDisplayDistance = 1.2f;

    [SerializeField] private bool noARMode;

    private sealed class OutlinePart
    {
        public Renderer Source;
        public MeshRenderer Outline;
        public GameObject Object;
    }

    private readonly List<OutlinePart> parts = new List<OutlinePart>();

    private readonly Dictionary<Mesh, Mesh> meshCopies =
        new Dictionary<Mesh, Mesh>();

    private Material runtimeOutlineMaterial;
    // Both cards use the same creation, layout and colour code.
    private sealed class WarningCard
    {
        public GameObject Object;
        public TextMeshPro Text;
        public Material TextMaterial, BackgroundMaterial, BorderMaterial;
        public MeshFilter BackgroundFilter, BorderFilter;
        public Mesh BackgroundMesh, BorderMesh;
        public Vector2 Size;
        public bool LayoutDirty = true;
    }

    private WarningCard primaryCard;
    private WarningCard selfCollisionCard;
    private bool layoutDirty = true;
    private bool testSelfCollision;
    private bool previousSelfCollision;
    private float selfCollisionStartedAt = float.NegativeInfinity;
    private float selfCollisionOpacity;

    private State previousState = State.Unknown;
    private State testState = State.Unknown;

    private float testUntil = float.NegativeInfinity;
    private float redStartedAt = float.NegativeInfinity;
    private float opacity;
    private float currentWidth;
    private Color currentColor;
    private float noARConfirmationUntil = float.NegativeInfinity;
    private bool noARConfirmationReady;

    private static readonly int OutlineColorId =
        Shader.PropertyToID("_OutlineColor");

    private static readonly int OutlineWidthId =
        Shader.PropertyToID("_OutlineWidth");

    private static readonly int CullModeId =
        Shader.PropertyToID("_CullMode");

    private void OnValidate()
    {
        layoutDirty = true;
    }

    private void OnEnable()
    {
        previousState = State.Unknown;
        opacity = 0f;
        selfCollisionOpacity = 0f;
        previousSelfCollision = false;
        testUntil = float.NegativeInfinity;
        redStartedAt = float.NegativeInfinity;
        visualTestActive = false;
        layoutDirty = true;
        noARConfirmationUntil = float.NegativeInfinity;

        if (evaluator == null)
            evaluator = GetComponent<FrankaFeasibilityEvaluator>();

        if (viewCamera == null)
            viewCamera = Camera.main;

        if (outlineMaterial == null ||
            !outlineMaterial.HasProperty(OutlineColorId) ||
            !outlineMaterial.HasProperty(OutlineWidthId) ||
            !outlineMaterial.HasProperty(CullModeId))
        {
            Debug.LogError(
                "FrankaOutlineWarning: assign a material using the updated " +
                "MirrorCap/FrankaWarningOutline shader. " +
                "The shader must contain _OutlineColor, _OutlineWidth " +
                "and _CullMode.", this);

            return;
        }

        runtimeOutlineMaterial = new Material(outlineMaterial)
        {
            name = "Franka Outline Runtime",
            hideFlags = HideFlags.DontSave,
            renderQueue = 3000
        };

        runtimeOutlineMaterial.SetFloat(CullModeId, (float)CullMode.Front);

        BuildOutlines();
        primaryCard = BuildLabel("__FrankaOutlineLabel");
        selfCollisionCard = BuildLabel("__FrankaSelfCollisionLabel");

        if (evaluator == null)
        {
            Debug.LogWarning(
                "FrankaOutlineWarning: assign the evaluator. " +
                "Visual tests remain available.", this);
        }
    }

    public void SetNoARMode(bool enabled)
    {
        if (noARMode == enabled)
            return;

        noARMode = enabled;
        previousState = State.Unknown;
        opacity = 0f;
        selfCollisionOpacity = 0f;
        previousSelfCollision = false;

        if (!enabled)
            noARConfirmationUntil = float.NegativeInfinity;
    }

    public void ShowNoARStartConfirmation(bool ready)
    {
        if (!noARMode)
            return;

        noARConfirmationReady = ready;
        noARConfirmationUntil =
            Time.unscaledTime + Mathf.Max(0.5f, noARConfirmationSeconds);
        layoutDirty = true;
    }

    private void BuildOutlines()
    {
        Renderer[] candidates;

        if (targetRenderers != null && targetRenderers.Length > 0)
        {
            candidates = targetRenderers;
        }
        else if (endEffectorRoot != null)
        {
            candidates = endEffectorRoot.GetComponentsInChildren<Renderer>(true);
        }
        else
        {
            Debug.LogError(
                "FrankaOutlineWarning: assign End Effector Root " +
                "or Target Renderers.", this);
            return;
        }

        HashSet<Renderer> seen = new HashSet<Renderer>();

        foreach (Renderer source in candidates)
        {
            if (source == null || !seen.Add(source) || IsExcluded(source))
                continue;

            if (source.name.StartsWith("__FrankaOutline"))
                continue;

            if (source.GetComponent<TMP_Text>() != null ||
                source.GetComponent<TextMesh>() != null)
                continue;

            // FR3 meshes are rigid meshes moved by joint Transforms.
            if (!(source is MeshRenderer))
            {
                if (source is SkinnedMeshRenderer)
                {
                    Debug.LogWarning(
                        "FrankaOutlineWarning: skinned mesh skipped: " +
                        source.name, source);
                }

                continue;
            }

            MeshFilter sourceFilter = source.GetComponent<MeshFilter>();

            if (sourceFilter == null || sourceFilter.sharedMesh == null)
                continue;

            Mesh mesh = GetOutlineMesh(sourceFilter.sharedMesh);

            if (mesh.subMeshCount == 0)
                continue;

            GameObject shell = new GameObject("__FrankaOutline_" + source.name);
            shell.hideFlags = HideFlags.DontSave;
            shell.layer = source.gameObject.layer;
            shell.transform.SetParent(source.transform, false);

            shell.AddComponent<MeshFilter>().sharedMesh = mesh;

            MeshRenderer renderer = shell.AddComponent<MeshRenderer>();
            Material[] materials = new Material[mesh.subMeshCount];

            for (int i = 0; i < materials.Length; i++)
                materials[i] = runtimeOutlineMaterial;

            renderer.sharedMaterials = materials;
            ConfigureRenderer(renderer);
            renderer.renderingLayerMask = source.renderingLayerMask;
            renderer.enabled = false;

            parts.Add(new OutlinePart
            {
                Source = source,
                Outline = renderer,
                Object = shell
            });
        }

        outlinedMeshCount = parts.Count;

        if (outlinedMeshCount == 0)
        {
            Debug.LogWarning(
                "FrankaOutlineWarning: no rigid meshes found. " +
                "Check End Effector Root / Target Renderers.", this);
        }
    }

    private static void ConfigureRenderer(Renderer renderer)
    {
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    private bool IsExcluded(Renderer source)
    {
        if (excludedRenderers == null)
            return false;

        foreach (Renderer excluded in excludedRenderers)
        {
            if (source == excluded)
                return true;
        }

        return false;
    }

    private Mesh GetOutlineMesh(Mesh original)
    {
        if (meshCopies.TryGetValue(original, out Mesh cached))
            return cached;

        if (!original.isReadable)
        {
            meshCopies.Add(original, original);

            Debug.LogWarning(
                "FrankaOutlineWarning: " + original.name +
                " is not readable. Using original normals. " +
                "If outlines have gaps, enable Read/Write on the model.",
                this);

            return original;
        }

        Mesh copy = Instantiate(original);
        copy.name = original.name + "_Outline";
        copy.hideFlags = HideFlags.DontSave;

        Vector3[] vertices = copy.vertices;
        Vector3[] normals = copy.normals;

        if (normals.Length != vertices.Length)
        {
            copy.RecalculateNormals();
            normals = copy.normals;
        }

        // Smooth only the outline copy; preserve the robot's original mesh.
        Dictionary<Vector3, Vector3> sums = new Dictionary<Vector3, Vector3>();

        for (int i = 0; i < vertices.Length; i++)
        {
            sums.TryGetValue(vertices[i], out Vector3 sum);
            sums[vertices[i]] = sum + normals[i];
        }

        for (int i = 0; i < normals.Length; i++)
        {
            Vector3 sum = sums[vertices[i]];

            if (sum.sqrMagnitude > 0.000001f)
                normals[i] = sum.normalized;
        }

        copy.normals = normals;
        meshCopies.Add(original, copy);
        return copy;
    }

    private Material CreateCardMaterial(string materialName, int queue)
    {
        Material material = new Material(outlineMaterial)
        {
            name = materialName,
            hideFlags = HideFlags.DontSave,
            renderQueue = queue
        };

        // The same unlit shader draws flat cards without extrusion.
        material.SetFloat(OutlineWidthId, 0f);
        material.SetFloat(CullModeId, (float)CullMode.Off);

        return material;
    }

    private MeshFilter CreateCardPart(
        WarningCard card, string objectName, Material material, float depth)
    {
        GameObject part = new GameObject(objectName);
        part.hideFlags = HideFlags.DontSave;
        part.layer = card.Object.layer;
        part.transform.SetParent(card.Object.transform, false);
        part.transform.localPosition = new Vector3(0f, 0f, depth);
        MeshFilter filter = part.AddComponent<MeshFilter>();
        MeshRenderer renderer = part.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        ConfigureRenderer(renderer);
        return filter;
    }

    private WarningCard BuildLabel(string objectName)
    {
        if (!showLabel)
            return null;
        TMP_FontAsset font = labelFont != null ? labelFont : TMP_Settings.defaultFontAsset;
        if (font == null)
        {
            Debug.LogWarning(
                "FrankaOutlineWarning: assign Label Font or import " +
                "TMP Essential Resources. Outlines can still run.", this);
            return null;
        }

        WarningCard card = new WarningCard();
        card.Object = new GameObject(objectName);
        card.Object.hideFlags = HideFlags.DontSave;
        card.Object.layer = endEffectorRoot != null
            ? endEffectorRoot.gameObject.layer : gameObject.layer;
        card.Object.SetActive(false);
        card.BorderMaterial = CreateCardMaterial(objectName + " Border Runtime", 3001);
        card.BackgroundMaterial = CreateCardMaterial(objectName + " Background Runtime", 3002);
        card.BorderFilter = CreateCardPart(
            card, "__FrankaOutlineBorder", card.BorderMaterial, 0.004f);
        card.BackgroundFilter = CreateCardPart(
            card, "__FrankaOutlineBackground", card.BackgroundMaterial, 0.002f);
        GameObject textObject = new GameObject("__FrankaOutlineText");
        textObject.hideFlags = HideFlags.DontSave;
        textObject.layer = card.Object.layer;
        textObject.transform.SetParent(card.Object.transform, false);
        card.Text = textObject.AddComponent<TextMeshPro>();
        card.Text.font = font;
        card.Text.fontStyle = FontStyles.Bold;
        card.Text.alignment = TextAlignmentOptions.Midline;
        card.Text.enableAutoSizing = false;
        card.Text.enableWordWrapping = false;
        card.Text.overflowMode = TextOverflowModes.Overflow;
        card.Text.richText = false;
        card.Text.text = "";
        card.Text.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        card.TextMaterial = new Material(font.material)
        {
            name = objectName + " Text Runtime",
            hideFlags = HideFlags.DontSave,
            renderQueue = 3003
        };
        card.Text.fontSharedMaterial = card.TextMaterial;
        card.Text.outlineColor = new Color32(5, 7, 10, 255);
        card.Text.outlineWidth = 0.08f;
        ConfigureRenderer(card.Text.GetComponent<MeshRenderer>());
        return card;
    }

    private static void SetCardText(WarningCard card, string message)
    {
        if (card == null || card.Text.text == message)
            return;
        card.Text.text = message;
        card.LayoutDirty = true;
    }

    private void RefreshLabelLayout(WarningCard card)
    {
        if (card == null || !card.LayoutDirty)
            return;
        float scale = Mathf.Max(0.001f, labelScale);
        card.Text.fontSize = Mathf.Max(1f, labelFontSize) * Mathf.Max(3f, labelSizeMultiplier);
        card.Text.transform.localScale = Vector3.one * scale;
        Vector2 preferred = card.Text.GetPreferredValues(card.Text.text);
        preferred.x = Mathf.Max(0.1f, preferred.x);
        preferred.y = Mathf.Max(0.1f, preferred.y);
        card.Text.rectTransform.sizeDelta = preferred;
        Vector2 padding = new Vector2(
            Mathf.Max(0.005f, cardPadding.x), Mathf.Max(0.005f, cardPadding.y));
        card.Size = preferred * scale + padding * 2f;
        float border = Mathf.Max(0.0005f, cardBorderWidth);
        float radius = Mathf.Max(0.001f, cardCornerRadius);
        if (card.BackgroundMesh != null) Destroy(card.BackgroundMesh);
        if (card.BorderMesh != null) Destroy(card.BorderMesh);
        card.BackgroundMesh = CreateRoundedRectangle(card.Size, radius);
        card.BorderMesh = CreateRoundedRectangle(
            card.Size + Vector2.one * (border * 2f), radius + border);
        card.BackgroundFilter.sharedMesh = card.BackgroundMesh;
        card.BorderFilter.sharedMesh = card.BorderMesh;
        card.LayoutDirty = false;
    }

    private static Mesh CreateRoundedRectangle(Vector2 size, float radius)
    {
        const int stepsPerCorner = 8;
        const int pointsPerCorner = stepsPerCorner + 1;
        const int perimeterCount = pointsPerCorner * 4;

        float halfWidth = size.x * 0.5f;
        float halfHeight = size.y * 0.5f;

        radius = Mathf.Clamp(
            radius, 0f, Mathf.Min(halfWidth, halfHeight));

        Vector3[] vertices = new Vector3[perimeterCount + 1];
        Vector3[] normals = new Vector3[vertices.Length];
        int[] triangles = new int[perimeterCount * 3];

        vertices[0] = Vector3.zero;

        for (int corner = 0; corner < 4; corner++)
        {
            Vector2 center;

            switch (corner)
            {
                case 0:
                    center = new Vector2(
                        halfWidth - radius, halfHeight - radius);
                    break;

                case 1:
                    center = new Vector2(
                        -halfWidth + radius, halfHeight - radius);
                    break;

                case 2:
                    center = new Vector2(
                        -halfWidth + radius, -halfHeight + radius);
                    break;

                default:
                    center = new Vector2(
                        halfWidth - radius, -halfHeight + radius);
                    break;
            }

            for (int step = 0; step <= stepsPerCorner; step++)
            {
                float angle =
                    (corner * 90f + step * 90f / stepsPerCorner) *
                    Mathf.Deg2Rad;

                int index = 1 + corner * pointsPerCorner + step;

                vertices[index] = new Vector3(
                    center.x + Mathf.Cos(angle) * radius,
                    center.y + Mathf.Sin(angle) * radius,
                    0f);
            }
        }

        for (int i = 0; i < normals.Length; i++)
            normals[i] = Vector3.back;

        for (int i = 0; i < perimeterCount; i++)
        {
            triangles[i * 3] = 0;
            triangles[i * 3 + 1] = 1 + (i + 1) % perimeterCount;
            triangles[i * 3 + 2] = 1 + i;
        }

        Mesh mesh = new Mesh
        {
            name = "__FrankaOutlineRoundedCard",
            hideFlags = HideFlags.DontSave
        };

        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();

        return mesh;
    }

    private void LateUpdate()
    {
        if (runtimeOutlineMaterial == null)
            return;
        visualTestActive = Time.unscaledTime < testUntil;
        bool showingNoARConfirmation =
            noARMode && Time.unscaledTime < noARConfirmationUntil;
        bool evaluatorReady = evaluator != null && evaluator.isActiveAndEnabled;
        State state = noARMode ? State.Safe
            : visualTestActive ? testState
            : evaluatorReady ? evaluator.CurrentKinematicState : State.Unknown;
        bool collision = !noARMode && (visualTestActive ? testSelfCollision
            : evaluatorReady && evaluator.HasCurrentSelfCollision);
        bool near = state == State.NearLimit;
        bool red = state == State.Infeasible;
        bool primaryWarning = near || red;
        bool anyWarning = primaryWarning || collision;

        if (layoutDirty)
        {
            if (primaryCard != null) primaryCard.LayoutDirty = true;
            if (selfCollisionCard != null) selfCollisionCard.LayoutDirty = true;
            layoutDirty = false;
        }
        if (red && previousState != State.Infeasible)
            redStartedAt = Time.unscaledTime;
        if (collision && !previousSelfCollision)
            selfCollisionStartedAt = Time.unscaledTime;

        if (primaryWarning)
            SetCardText(primaryCard, (visualTestActive ? "TEST: " : "") +
                (near ? "NEAR JOINT LIMIT" : "IK INFEASIBLE"));
        if (collision)
            SetCardText(selfCollisionCard,
                (visualTestActive ? "TEST: " : "") + "SELF COLLISION");
        if (showingNoARConfirmation)
            SetCardText(primaryCard, noARConfirmationReady
                ? "NO-AR: TRACKING + IK ACTIVE" : "NO-AR: START CHECK FAILED");

        float fadeStep = Time.unscaledDeltaTime / Mathf.Max(0.01f, fadeSeconds);
        // Unknown must hide historical warnings immediately.
        opacity = showingNoARConfirmation ? 1f : state == State.Unknown ? 0f
            : Mathf.MoveTowards(opacity, primaryWarning ? 1f : 0f, fadeStep);
        selfCollisionOpacity = noARMode || state == State.Unknown ? 0f
            : Mathf.MoveTowards(selfCollisionOpacity, collision ? 1f : 0f, fadeStep);

        // The two cards keep their own colours. Only the single gripper outline
        // needs a priority when multiple independent warnings are present.
        currentColor = red ? infeasibleColor : collision ? selfCollisionColor : nearLimitColor;
        currentWidth = (red || collision ? infeasibleWidth : nearLimitWidth) *
            Mathf.Max(1f, outlineWidthMultiplier);
        float outlineOpacity = Mathf.Max(opacity, selfCollisionOpacity);
        float width = currentWidth;
        if (red || collision)
        {
            float elapsed = Time.unscaledTime - (red ? redStartedAt : selfCollisionStartedAt);
            float duration = Mathf.Max(0.01f, redEmphasisSeconds);
            if (elapsed >= 0f && elapsed < duration)
                width *= 1f + 0.3f * Mathf.Sin(Mathf.PI * elapsed / duration);
        }
        Color outlineColor = currentColor;
        outlineColor.a = outlineOpacity;
        runtimeOutlineMaterial.SetColor(OutlineColorId, outlineColor);
        runtimeOutlineMaterial.SetFloat(OutlineWidthId, Mathf.Max(0.0001f, width));

        bool hasVisibleSource = false;
        Bounds visibleBounds = new Bounds();
        foreach (OutlinePart part in parts)
        {
            if (part.Source == null || part.Outline == null)
                continue;
            bool sourceVisible = part.Source.enabled &&
                part.Source.gameObject.activeInHierarchy && !part.Source.forceRenderingOff;
            part.Outline.enabled = sourceVisible && anyWarning && !noARMode && outlineOpacity > 0.001f;
            if (!sourceVisible) continue;
            if (!hasVisibleSource)
            {
                visibleBounds = part.Source.bounds;
                hasVisibleSource = true;
            }
            else visibleBounds.Encapsulate(part.Source.bounds);
        }
        RefreshLabelLayout(primaryCard);
        RefreshLabelLayout(selfCollisionCard);
        Color primaryColor = showingNoARConfirmation
            ? (noARConfirmationReady ? noARConfirmationColor : infeasibleColor)
            : near ? nearLimitColor : infeasibleColor;
        UpdateLabel(primaryCard, hasVisibleSource, visibleBounds,
            primaryWarning || showingNoARConfirmation,
            showingNoARConfirmation, primaryColor, opacity, 0f);

        // Stack the purple card below a visible kinematic card; otherwise it
        // occupies the same anchor as a standalone existing warning card.
        float lowerBy = primaryWarning && primaryCard != null && selfCollisionCard != null
            ? (primaryCard.Size.y + selfCollisionCard.Size.y) * 0.5f +
                2f * Mathf.Max(0.0005f, cardBorderWidth) + Mathf.Max(0.005f, warningCardGap)
            : 0f;
        UpdateLabel(selfCollisionCard, hasVisibleSource, visibleBounds,
            collision, false, selfCollisionColor, selfCollisionOpacity, lowerBy);
        previousState = state;
        previousSelfCollision = collision;
    }

    private bool TryGetLeftEdge(Bounds bounds, out Vector3 leftEdge)
    {
        leftEdge = bounds.center;

        Vector3 centerViewport =
            viewCamera.WorldToViewportPoint(bounds.center);

        if (centerViewport.z <= viewCamera.nearClipPlane)
            return false;

        float leftViewportX = float.PositiveInfinity;
        Vector3 min = bounds.min;
        Vector3 max = bounds.max;

        // Project all corners so the card clears the complete gripper.
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = new Vector3(
                (i & 1) == 0 ? min.x : max.x,
                (i & 2) == 0 ? min.y : max.y,
                (i & 4) == 0 ? min.z : max.z);

            Vector3 projected = viewCamera.WorldToViewportPoint(corner);

            if (projected.z <= viewCamera.nearClipPlane)
                return false;

            leftViewportX = Mathf.Min(leftViewportX, projected.x);
        }

        leftEdge = viewCamera.ViewportToWorldPoint(new Vector3(
            leftViewportX, centerViewport.y, centerViewport.z));

        return true;
    }

    private void UpdateLabel(
        WarningCard card, bool hasVisibleSource, Bounds bounds,
        bool shouldShow, bool useViewportPosition, Color color,
        float cardOpacity, float lowerBy)
    {
        if (card == null)
            return;
        if (viewCamera == null) viewCamera = Camera.main;
        if (!showLabel || !shouldShow || cardOpacity <= 0.001f || viewCamera == null)
        {
            card.Object.SetActive(false);
            return;
        }
        Vector3 anchor;
        if (useViewportPosition)
        {
            float distance = Mathf.Max(noARDisplayDistance, viewCamera.nearClipPlane + 0.05f);
            anchor = viewCamera.ViewportToWorldPoint(new Vector3(
                Mathf.Clamp01(noARViewportPosition.x), Mathf.Clamp01(noARViewportPosition.y), distance));
        }
        else if (!hasVisibleSource || !TryGetLeftEdge(bounds, out anchor))
        {
            card.Object.SetActive(false);
            return;
        }
        card.Object.SetActive(true);
        Transform cameraTransform = viewCamera.transform;
        Vector3 position = anchor;
        if (!useViewportPosition)
        {
            float gap = Mathf.Max(0.06f, Mathf.Abs(labelOffset.x));
            float halfWidth = card.Size.x * 0.5f + Mathf.Max(0.0005f, cardBorderWidth);
            position = anchor - cameraTransform.right * (gap + halfWidth) +
                cameraTransform.up * (labelOffset.y - lowerBy);
        }
        card.Object.transform.SetPositionAndRotation(position, cameraTransform.rotation);
        card.Object.transform.localScale = Vector3.one;
        color.a = cardOpacity;
        card.Text.color = color;
        card.BorderMaterial.SetColor(OutlineColorId, color);
        Color backgroundColor = cardBackgroundColor;
        backgroundColor.a *= cardOpacity;
        card.BackgroundMaterial.SetColor(OutlineColorId, backgroundColor);
    }

    [ContextMenu("TEST - Yellow For 5 Seconds")]
    private void TestYellow()
    {
        StartTest(State.NearLimit);
    }

    [ContextMenu("TEST - Red For 5 Seconds")]
    private void TestRed()
    {
        StartTest(State.Infeasible);
    }

    [ContextMenu("TEST - Normal For 5 Seconds")]
    private void TestNormal()
    {
        StartTest(State.Safe);
    }

    [ContextMenu("TEST - Purple Self Collision For 5 Seconds")]
    private void TestPurple() { StartTest(State.Safe, true); }

    [ContextMenu("TEST - Red And Purple For 5 Seconds")]
    private void TestRedAndPurple() { StartTest(State.Infeasible, true); }

    [ContextMenu("TEST - Yellow And Purple For 5 Seconds")]
    private void TestYellowAndPurple() { StartTest(State.NearLimit, true); }

    private void StartTest(State state, bool selfCollision = false)
    {
        if (!Application.isPlaying || !isActiveAndEnabled)
        {
            Debug.Log(
                "Enter Play Mode and enable this component before testing.",
                this);
            return;
        }

        testState = state;
        testSelfCollision = selfCollision;
        testUntil = Time.unscaledTime + 5f;

        if (state == State.Infeasible)
            redStartedAt = Time.unscaledTime;

        Debug.Log(
            "Franka outline VISUAL TEST: " + state + " | SelfCollision=" + selfCollision +
            ". Evaluator and IK results are unchanged.", this);
    }

    private void OnDisable()
    {
        // Hide immediately, including when the recorder switches to No-AR.
        DestroyCard(primaryCard);
        DestroyCard(selfCollisionCard);
        primaryCard = null;
        selfCollisionCard = null;

        foreach (OutlinePart part in parts)
        {
            if (part.Object == null)
                continue;

            part.Object.SetActive(false);
            Destroy(part.Object);
        }

        parts.Clear();

        foreach (KeyValuePair<Mesh, Mesh> pair in meshCopies)
        {
            if (pair.Value != null && pair.Value != pair.Key)
                Destroy(pair.Value);
        }

        meshCopies.Clear();

        if (runtimeOutlineMaterial != null) Destroy(runtimeOutlineMaterial);
        runtimeOutlineMaterial = null;
        selfCollisionOpacity = 0f;
        previousSelfCollision = false;
        testSelfCollision = false;
        selfCollisionStartedAt = float.NegativeInfinity;

        outlinedMeshCount = 0;
        visualTestActive = false;
        opacity = 0f;
        testUntil = float.NegativeInfinity;
        noARConfirmationUntil = float.NegativeInfinity;
        layoutDirty = true;
    }

    private void DestroyCard(WarningCard card)
    {
        if (card == null) return;
        if (card.Object != null)
        {
            card.Object.SetActive(false);
            Destroy(card.Object);
        }
        if (card.BackgroundMesh != null) Destroy(card.BackgroundMesh);
        if (card.BorderMesh != null) Destroy(card.BorderMesh);
        if (card.TextMaterial != null) Destroy(card.TextMaterial);
        if (card.BackgroundMaterial != null) Destroy(card.BackgroundMaterial);
        if (card.BorderMaterial != null) Destroy(card.BorderMaterial);
    }

}
