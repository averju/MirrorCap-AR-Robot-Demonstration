using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// End-effector feasibility visualization.
///
/// SAFE / UNKNOWN: original appearance.
/// NEAR LIMIT: yellow.
/// INFEASIBLE: red.
///
/// Only changes rendering. Does not modify IK, joint angles,
/// transforms, or feasibility classification.
/// </summary>
[DefaultExecutionOrder(300)]
public class FrankaFeasibilityIndicator : MonoBehaviour
{
    [Header("References")]

    [SerializeField]
    private FrankaFeasibilityEvaluator evaluator;

    [Tooltip(
        "Assign the hand/gripper root, normally fr3_hand. " +
        "Do not assign the entire robot."
    )]
    [SerializeField]
    private Transform endEffectorRoot;

    [Tooltip("Optional TextMesh. Leave empty for color-only feedback.")]
    [SerializeField]
    private TextMesh statusText;


    [Header("Optional Renderer Selection")]

    [Tooltip(
        "Leave empty to automatically collect meshes under End Effector Root. " +
        "If assigned, only these renderers will change color."
    )]
    [SerializeField]
    private Renderer[] targetRenderers = new Renderer[0];

    [Tooltip(
        "Optional renderers to exclude, such as TCP markers or debug objects."
    )]
    [SerializeField]
    private Renderer[] excludedRenderers = new Renderer[0];


    [Header("Warning Colors")]

    [SerializeField]
    private Color nearLimitColor =
        new Color(1f, 0.75f, 0.05f, 1f);

    [SerializeField]
    private Color infeasibleColor =
        new Color(0.95f, 0.12f, 0.12f, 1f);


    [Header("Runtime Diagnostics")]

    [SerializeField]
    private int controlledRendererCount;

    [SerializeField]
    private int supportedMaterialSlotCount;

    [SerializeField]
    private bool visualTestActive;


    private static readonly int BaseColorId =
        Shader.PropertyToID("_BaseColor");

    private static readonly int ColorId =
        Shader.PropertyToID("_Color");


    private sealed class MaterialSlot
    {
        public Renderer Renderer;
        public int Index;

        public bool HasBaseColor;
        public bool HasColor;
        public bool HadOriginalBlock;

        public readonly MaterialPropertyBlock Original =
            new MaterialPropertyBlock();

        public readonly MaterialPropertyBlock Warning =
            new MaterialPropertyBlock();
    }


    private readonly List<MaterialSlot> slots =
        new List<MaterialSlot>();

    private bool warningApplied;
    private Color appliedColor;

    private bool savedText;
    private string originalText;
    private Color originalTextColor;

    private float testUntil = float.NegativeInfinity;

    private FrankaFeasibilityEvaluator.FeasibilityState testState;

    public bool IsVisualTestActive => visualTestActive;


    private void OnEnable()
    {
        warningApplied = false;
        visualTestActive = false;
        testUntil = float.NegativeInfinity;

        CollectMaterialSlots();

        savedText = statusText != null;

        if (savedText)
        {
            originalText = statusText.text;
            originalTextColor = statusText.color;
        }

        if (evaluator == null)
        {
            Debug.LogWarning(
                "End-effector indicator: assign the feasibility evaluator."
            );
        }

        ApplyState(
            FrankaFeasibilityEvaluator.FeasibilityState.Unknown
        );
    }


    private void CollectMaterialSlots()
    {
        slots.Clear();

        controlledRendererCount = 0;
        supportedMaterialSlotCount = 0;

        Renderer[] candidates;

        if (targetRenderers != null && targetRenderers.Length > 0)
        {
            candidates = targetRenderers;
        }
        else if (endEffectorRoot != null)
        {
            candidates =
                endEffectorRoot.GetComponentsInChildren<Renderer>(true);
        }
        else
        {
            Debug.LogWarning(
                "End-effector indicator: assign End Effector Root " +
                "(for example fr3_hand), or explicit Target Renderers."
            );

            return;
        }

        HashSet<Renderer> seen = new HashSet<Renderer>();

        foreach (Renderer renderer in candidates)
        {
            if (renderer == null)
                continue;

            if (!seen.Add(renderer))
                continue;

            if (IsExcluded(renderer))
                continue;

            if (!(renderer is MeshRenderer) &&
                !(renderer is SkinnedMeshRenderer))
            {
                continue;
            }

            // Do not recolor a TextMesh as part of the robot geometry.
            if (renderer.GetComponent<TextMesh>() != null)
                continue;

            int previousSlotCount = slots.Count;

            // Read material information without modifying shared materials.
            Material[] materials = renderer.sharedMaterials;

            for (int i = 0; i < materials.Length; i++)
            {
                Material material = materials[i];

                if (material == null)
                    continue;

                bool hasBaseColor =
                    material.HasProperty(BaseColorId);

                bool hasColor =
                    material.HasProperty(ColorId);

                if (!hasBaseColor && !hasColor)
                {
                    Debug.LogWarning(
                        $"End-effector indicator: {renderer.name}, " +
                        $"material slot {i} has no _BaseColor or _Color. " +
                        "This slot will be skipped."
                    );

                    continue;
                }

                slots.Add(new MaterialSlot
                {
                    Renderer = renderer,
                    Index = i,
                    HasBaseColor = hasBaseColor,
                    HasColor = hasColor
                });
            }

            if (slots.Count > previousSlotCount)
                controlledRendererCount++;
        }

        supportedMaterialSlotCount = slots.Count;

        if (slots.Count == 0)
        {
            Debug.LogWarning(
                "End-effector indicator found no supported mesh materials. " +
                "Check End Effector Root and its child renderers."
            );
        }
    }


    private bool IsExcluded(Renderer renderer)
    {
        if (excludedRenderers == null)
            return false;

        foreach (Renderer excluded in excludedRenderers)
        {
            if (excluded == renderer)
                return true;
        }

        return false;
    }


    private void LateUpdate()
    {
        visualTestActive = Time.unscaledTime < testUntil;

        FrankaFeasibilityEvaluator.FeasibilityState state;

        if (visualTestActive)
        {
            state = testState;
        }
        else if (evaluator != null && evaluator.isActiveAndEnabled)
        {
            state = evaluator.CurrentState;
        }
        else
        {
            state =
                FrankaFeasibilityEvaluator.FeasibilityState.Unknown;
        }

        ApplyState(state);
    }


    private void ApplyState(
        FrankaFeasibilityEvaluator.FeasibilityState state)
    {
        bool nearLimit =
            state ==
            FrankaFeasibilityEvaluator.FeasibilityState.NearLimit;

        bool infeasible =
            state ==
            FrankaFeasibilityEvaluator.FeasibilityState.Infeasible;

        if (nearLimit)
        {
            ApplyWarning(nearLimitColor);
        }
        else if (infeasible)
        {
            ApplyWarning(infeasibleColor);
        }
        else
        {
            // SAFE and UNKNOWN both show the original appearance.
            // UNKNOWN is still a separate evaluator state.
            RestoreAppearance();
        }

        if (statusText == null)
            return;

        string label;

        if (visualTestActive)
        {
            label = "VISUAL TEST ONLY";
        }
        else if (nearLimit)
        {
            label = "LAST IK: NEAR LIMIT";
        }
        else if (infeasible)
        {
            label =
                "LAST IK: INFEASIBLE\nNo solution within IK budget";
        }
        else if (
            state ==
            FrankaFeasibilityEvaluator.FeasibilityState.Safe)
        {
            label = "LAST IK: SAFE";
        }
        else
        {
            label = "NO VALID IK FEEDBACK";
        }

        if (statusText.text != label)
            statusText.text = label;

        statusText.color =
            nearLimit ? nearLimitColor :
            infeasible ? infeasibleColor :
            originalTextColor;
    }


    private void ApplyWarning(Color color)
    {
        if (warningApplied && appliedColor.Equals(color))
            return;

        foreach (MaterialSlot slot in slots)
        {
            if (slot.Renderer == null)
                continue;

            if (!warningApplied)
            {
                // Save the original per-material property block at the
                // beginning of each warning period.
                slot.Renderer.GetPropertyBlock(
                    slot.Original,
                    slot.Index
                );

                slot.HadOriginalBlock = !slot.Original.isEmpty;

                slot.Renderer.GetPropertyBlock(
                    slot.Warning,
                    slot.Index
                );

                // If there is no per-material block, preserve any
                // renderer-wide properties while applying the tint.
                if (!slot.HadOriginalBlock)
                {
                    slot.Renderer.GetPropertyBlock(slot.Warning);
                }
            }

            if (slot.HasBaseColor)
                slot.Warning.SetColor(BaseColorId, color);

            if (slot.HasColor)
                slot.Warning.SetColor(ColorId, color);

            slot.Renderer.SetPropertyBlock(
                slot.Warning,
                slot.Index
            );
        }

        appliedColor = color;
        warningApplied = true;
    }


    private void RestoreAppearance()
    {
        if (!warningApplied)
            return;

        foreach (MaterialSlot slot in slots)
        {
            if (slot.Renderer == null)
                continue;

            // Restore the exact previous override, or remove our
            // override so the original material appears again.
            slot.Renderer.SetPropertyBlock(
                slot.HadOriginalBlock ? slot.Original : null,
                slot.Index
            );
        }

        warningApplied = false;
    }


    private void OnDisable()
    {
        testUntil = float.NegativeInfinity;
        visualTestActive = false;

        RestoreAppearance();

        if (savedText && statusText != null)
        {
            statusText.text = originalText;
            statusText.color = originalTextColor;
        }
    }


    [ContextMenu("TEST - Yellow For 3 Seconds (Play Mode Only)")]
    private void TestYellow()
    {
        StartVisualTest(
            FrankaFeasibilityEvaluator.FeasibilityState.NearLimit
        );
    }


    [ContextMenu("TEST - Red For 3 Seconds (Play Mode Only)")]
    private void TestRed()
    {
        StartVisualTest(
            FrankaFeasibilityEvaluator.FeasibilityState.Infeasible
        );
    }


    private void StartVisualTest(
        FrankaFeasibilityEvaluator.FeasibilityState state)
    {
        if (!Application.isPlaying || !isActiveAndEnabled)
        {
            Debug.LogWarning(
                "Enter Play Mode and enable this component " +
                "before testing its colors."
            );

            return;
        }

        testState = state;
        testUntil = Time.unscaledTime + 3f;
        visualTestActive = true;

        ApplyState(state);

        Debug.Log(
            "VISUAL TEST ONLY: temporary end-effector color for 3 seconds. " +
            "IK and feasibility state are unchanged. " +
            "Do not use this preview during data collection."
        );
    }
}