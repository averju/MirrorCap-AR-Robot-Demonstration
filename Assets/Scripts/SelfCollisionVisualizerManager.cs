//Previous implementation with no alpha
///////////////////////////////////////////
//#if UNITY_EDITOR
//using UnityEditor;
//#endif
//using System;
//using System.Collections.Generic;
//using UnityEngine;
//using TMPro;

//[ExecuteAlways]
//public class SelfCollisionVisualizerManager : MonoBehaviour
//{
//    public enum SortMode
//    {
//        SurfaceDistance,
//        CenterDistance
//    }

//    [Header("Display Settings")]
//    [Range(1, 100)]
//    public int countToDisplay = 3;

//    [Tooltip("Choose which distance type to sort by.")]
//    public SortMode sortBy = SortMode.CenterDistance;

//    [Header("Link TextMeshPro References")]
//    public TextMeshProUGUI link0Label;
//    public TextMeshProUGUI link1Label;
//    public TextMeshProUGUI link2Label;
//    public TextMeshProUGUI link5Label;
//    public TextMeshProUGUI link6Label;
//    public TextMeshProUGUI link7Label;

//    [Header("Currently Enabled Links (read-only)")]
//    private List<int> enabledLinks = new List<int>();

//    private void Update()
//    {
//        UpdateVisibleChildren();
//    }

//    [ContextMenu("Refresh Collision Visualizers")]
//    public void UpdateVisibleChildren()
//    {
//        if (!isActiveAndEnabled)
//            return;

//        var children = GetComponentsInChildren<SelfCollisionVisualizer>(true);
//        if (children == null || children.Length == 0)
//            return;

//        // Sort manually by selected distance type
//        Array.Sort(children, (a, b) =>
//        {
//            float da = sortBy == SortMode.SurfaceDistance ? a.surfaceDistance : a.centerDistance;
//            float db = sortBy == SortMode.SurfaceDistance ? b.surfaceDistance : b.centerDistance;
//            return da.CompareTo(db);
//        });

//        // Determine which LineRenderers to enable
//        for (int i = 0; i < children.Length; i++)
//        {
//            var lr = children[i].GetComponent<LineRenderer>();
//            if (lr != null)
//            {
//                lr.enabled = i < countToDisplay;
//            }
//        }

//        // Parse enabled link indices from names
//        enabledLinks.Clear();
//        for (int i = 0; i < Mathf.Min(countToDisplay, children.Length); i++)
//        {
//            string name = children[i].name;
//            var links = ParseLinksFromName(name);
//            foreach (int link in links)
//            {
//                if (!enabledLinks.Contains(link))
//                    enabledLinks.Add(link);
//            }
//        }

//        UpdateLinkLabels();
//    }

//    private List<int> ParseLinksFromName(string name)
//    {
//        // Expect names like "LinkLine_0_5"
//        List<int> indices = new List<int>();
//        string[] parts = name.Split('_');
//        foreach (var part in parts)
//        {
//            if (int.TryParse(part, out int index))
//                indices.Add(index);
//        }
//        return indices;
//    }

//    private void UpdateLinkLabels()
//    {
//        // Disable all first
//        SetLabelActive(link0Label, enabledLinks.Contains(0));
//        SetLabelActive(link1Label, enabledLinks.Contains(1));
//        SetLabelActive(link2Label, enabledLinks.Contains(2));
//        SetLabelActive(link5Label, enabledLinks.Contains(5));
//        SetLabelActive(link6Label, enabledLinks.Contains(6));
//        SetLabelActive(link7Label, enabledLinks.Contains(7));
//    }

//    private void SetLabelActive(TextMeshProUGUI label, bool active)
//    {
//        if (label == null) return;
//#if UNITY_EDITOR
//        if (!Application.isPlaying)
//        {
//            label.gameObject.SetActive(active);
//            EditorUtility.SetDirty(label.gameObject);
//        }
//        else
//        {
//            label.gameObject.SetActive(active);
//        }
//#else
//        label.gameObject.SetActive(active);
//#endif
//    }

//#if UNITY_EDITOR
//    [CustomEditor(typeof(SelfCollisionVisualizerManager))]
//    public class SelfCollisionVisualizerManagerEditor : Editor
//    {
//        public override void OnInspectorGUI()
//        {
//            DrawDefaultInspector();

//            var manager = (SelfCollisionVisualizerManager)target;
//            if (manager.enabledLinks != null && manager.enabledLinks.Count > 0)
//            {
//                EditorGUILayout.Space();
//                EditorGUILayout.LabelField("Enabled Links:", string.Join(", ", manager.enabledLinks));
//            }
//        }
//    }
//#endif
//}

////////////////////Working version with alpha, no fingers included yet
//#if UNITY_EDITOR
//using UnityEditor;
//#endif
//using System;
//using System.Collections.Generic;
//using UnityEngine;
//using TMPro;

//[ExecuteAlways]
//public class SelfCollisionVisualizerManager : MonoBehaviour
//{
//    public enum SortMode
//    {
//        SurfaceDistance,
//        CenterDistance
//    }

//    [Header("Display Settings")]
//    [Range(1, 20)]
//    public int countToDisplay = 3;

//    [Tooltip("Choose which distance type to sort by.")]
//    public SortMode sortBy = SortMode.CenterDistance;

//    [Header("Link TextMeshPro References")]
//    public TextMeshProUGUI labelLink0;
//    public TextMeshProUGUI labelLink1;
//    public TextMeshProUGUI labelLink2;
//    public TextMeshProUGUI labelLink5;
//    public TextMeshProUGUI labelLink6;
//    public TextMeshProUGUI labelLink7;
//    public TextMeshProUGUI labelRightFinger;
//    public TextMeshProUGUI labelLeftFinger;

//    [Header("Currently Enabled Links (read-only)")]
//    private List<int> enabledLinks = new List<int>();

//    // [NEW] Store alpha per link index
//    private Dictionary<int, float> linkAlphas = new Dictionary<int, float>();

//    private void Update()
//    {
//        UpdateVisibleChildren();
//    }

//    [ContextMenu("Refresh Collision Visualizers")]
//    public void UpdateVisibleChildren()
//    {
//        if (!isActiveAndEnabled)
//            return;

//        var children = GetComponentsInChildren<SelfCollisionVisualizer>(true);
//        if (children == null || children.Length == 0)
//            return;

//        // Sort manually by selected distance type
//        Array.Sort(children, (a, b) =>
//        {
//            float da = sortBy == SortMode.SurfaceDistance ? a.surfaceDistance : a.centerDistance;
//            float db = sortBy == SortMode.SurfaceDistance ? b.surfaceDistance : b.centerDistance;
//            return da.CompareTo(db);
//        });

//        // Determine which LineRenderers to enable
//        for (int i = 0; i < children.Length; i++)
//        {
//            var lr = children[i].GetComponent<LineRenderer>();
//            if (lr != null)
//            {
//                lr.enabled = i < countToDisplay;
//            }
//        }

//        // Parse enabled link indices from names and collect alphas
//        enabledLinks.Clear();
//        linkAlphas.Clear();

//        for (int i = 0; i < Mathf.Min(countToDisplay, children.Length); i++)
//        {
//            string name = children[i].name;
//            float alpha = Mathf.Clamp01(children[i].currentAlpha);
//            var links = ParseLinksFromName(name);

//            foreach (int link in links)
//            {
//                if (!enabledLinks.Contains(link))
//                    enabledLinks.Add(link);

//                // Store the *maximum alpha* among visualizers affecting this link
//                if (!linkAlphas.ContainsKey(link))
//                    linkAlphas[link] = alpha;
//                else
//                    linkAlphas[link] = Mathf.Max(linkAlphas[link], alpha);
//            }
//        }

//        UpdateLinkLabels();
//    }

//    private List<int> ParseLinksFromName(string name)
//    {
//        // Expect names like "LinkLine_0_5"
//        List<int> indices = new List<int>();
//        string[] parts = name.Split('_');
//        foreach (var part in parts)
//        {
//            if (int.TryParse(part, out int index))
//                indices.Add(index);
//        }
//        return indices;
//    }

//    private void UpdateLinkLabels()
//    {
//        // Update each link label with its active state and alpha
//        UpdateLabel(labelLink0, 0);
//        UpdateLabel(labelLink1, 1);
//        UpdateLabel(labelLink2, 2);
//        UpdateLabel(labelLink5, 5);
//        UpdateLabel(labelLink6, 6);
//        UpdateLabel(labelLink7, 7);
//    }

//    private void UpdateLabel(TextMeshProUGUI label, int linkIndex)
//    {
//        if (label == null) return;

//        bool active = enabledLinks.Contains(linkIndex);
//        float alpha = linkAlphas.ContainsKey(linkIndex) ? linkAlphas[linkIndex] : 0f;

//        // Enable/disable label
//        SetLabelActive(label, active);

//        // [NEW] Apply alpha to label color
//        var color = label.color;
//        color.a = active ? alpha : 0f;
//        label.color = color;
//    }

//    private void SetLabelActive(TextMeshProUGUI label, bool active)
//    {
//        if (label == null) return;
//#if UNITY_EDITOR
//        if (!Application.isPlaying)
//        {
//            label.gameObject.SetActive(active);
//            EditorUtility.SetDirty(label.gameObject);
//        }
//        else
//        {
//            label.gameObject.SetActive(active);
//        }
//#else
//        label.gameObject.SetActive(active);
//#endif
//    }

//#if UNITY_EDITOR
//    [CustomEditor(typeof(SelfCollisionVisualizerManager))]
//    public class SelfCollisionVisualizerManagerEditor : Editor
//    {
//        public override void OnInspectorGUI()
//        {
//            DrawDefaultInspector();

//            var manager = (SelfCollisionVisualizerManager)target;
//            if (manager.enabledLinks != null && manager.enabledLinks.Count > 0)
//            {
//                EditorGUILayout.Space();
//                EditorGUILayout.LabelField("Enabled Links:", string.Join(", ", manager.enabledLinks));
//            }
//        }
//    }
//#endif
//}



//Functional code with alpha, working 31/10/2025, no material depth modified depth mask applied
//#if UNITY_EDITOR
//using UnityEditor;
//#endif
//using System;
//using System.Collections.Generic;
//using UnityEngine;
//using TMPro;

//[ExecuteAlways]
//public class SelfCollisionVisualizerManager : MonoBehaviour
//{
//    public enum SortMode
//    {
//        SurfaceDistance,
//        CenterDistance
//    }

//    [Header("Display Settings")]
//    [Range(1, 20)]
//    public int countToDisplay = 3;

//    [Tooltip("Choose which distance type to sort by.")]
//    public SortMode sortBy = SortMode.CenterDistance;

//    [Header("Link TextMeshPro References")]
//    public TextMeshProUGUI labelLink0;
//    public TextMeshProUGUI labelLink1;
//    public TextMeshProUGUI labelLink2;
//    public TextMeshProUGUI labelLink5;
//    public TextMeshProUGUI labelLink6;
//    public TextMeshProUGUI labelLink7;
//    public TextMeshProUGUI labelRightFinger;
//    public TextMeshProUGUI labelLeftFinger;

//    [Header("MeshRenderers References")]
//    public GameObject link0;
//    public GameObject link1;
//    public GameObject link2;
//    public GameObject link5;
//    public GameObject link6;
//    public GameObject link7;
//    public GameObject rightFinger;
//    public GameObject leftFinger;        

//    [Header("Currently Enabled Links (read-only)")]
//    private List<string> enabledLinks = new List<string>();

//    // Store alpha per link (int or named key)
//    private Dictionary<string, float> linkAlphas = new Dictionary<string, float>();

//    private void Update()
//    {
//        UpdateVisibleChildren();
//    }

//    [ContextMenu("Refresh Collision Visualizers")]
//    public void UpdateVisibleChildren()
//    {
//        if (!isActiveAndEnabled)
//            return;

//        var children = GetComponentsInChildren<SelfCollisionVisualizer>(true);
//        if (children == null || children.Length == 0)
//            return;

//        // Sort manually by selected distance type
//        Array.Sort(children, (a, b) =>
//        {
//            float da = sortBy == SortMode.SurfaceDistance ? a.surfaceDistance : a.centerDistance;
//            float db = sortBy == SortMode.SurfaceDistance ? b.surfaceDistance : b.centerDistance;
//            return da.CompareTo(db);
//        });

//        // Enable only top N LineRenderers
//        for (int i = 0; i < children.Length; i++)
//        {
//            var lr = children[i].GetComponent<LineRenderer>();
//            if (lr != null)
//            {
//                lr.enabled = i < countToDisplay;
//            }
//        }

//        // Collect active links and alphas
//        enabledLinks.Clear();
//        linkAlphas.Clear();

//        for (int i = 0; i < Mathf.Min(countToDisplay, children.Length); i++)
//        {
//            string name = children[i].name;
//            float alpha = Mathf.Clamp01(children[i].currentAlpha);
//            var links = ParseLinksFromName(name);

//            foreach (string link in links)
//            {
//                if (!enabledLinks.Contains(link))
//                    enabledLinks.Add(link);

//                if (!linkAlphas.ContainsKey(link))
//                    linkAlphas[link] = alpha;
//                else
//                    linkAlphas[link] = Mathf.Max(linkAlphas[link], alpha);
//            }
//        }

//        UpdateLinkLabels();
//    }

//    private List<string> ParseLinksFromName(string name)
//    {
//        // Expected patterns:
//        // "LinkLine_0_5"
//        // "LinkLine_0_rf"
//        // "LinkLine_1_lf"
//        // "LinkLine_2_rf" etc.
//        List<string> links = new List<string>();
//        string[] parts = name.Split('_');

//        foreach (string part in parts)
//        {
//            // numeric links
//            if (int.TryParse(part, out int index))
//            {
//                links.Add(index.ToString());
//            }
//            // right finger
//            else if (part.Equals("rf", StringComparison.OrdinalIgnoreCase))
//            {
//                links.Add("RightFinger");
//            }
//            // left finger
//            else if (part.Equals("lf", StringComparison.OrdinalIgnoreCase))
//            {
//                links.Add("LeftFinger");
//            }
//        }

//        return links;
//    }

//    private void UpdateLinkLabels()
//    {
//        // Numeric links
//        UpdateLabel(labelLink0, "0");
//        UpdateLabel(labelLink1, "1");
//        UpdateLabel(labelLink2, "2");
//        UpdateLabel(labelLink5, "5");
//        UpdateLabel(labelLink6, "6");
//        UpdateLabel(labelLink7, "7");

//        // Named links
//        UpdateLabel(labelRightFinger, "RightFinger");
//        UpdateLabel(labelLeftFinger, "LeftFinger");
//    }

//    private void UpdateLabel(TextMeshProUGUI label, string linkKey)
//    {
//        if (label == null) return;

//        bool active = enabledLinks.Contains(linkKey);
//        float alpha = linkAlphas.ContainsKey(linkKey) ? linkAlphas[linkKey] : 0f;

//        // Enable/disable label visibility
//        SetLabelActive(label, active);

//        // Apply alpha fade
//        var color = label.color;
//        color.a = active ? alpha : 0f;
//        label.color = color;
//    }

//    private void SetLabelActive(TextMeshProUGUI label, bool active)
//    {
//        if (label == null) return;
//#if UNITY_EDITOR
//        if (!Application.isPlaying)
//        {
//            label.gameObject.SetActive(active);
//            EditorUtility.SetDirty(label.gameObject);
//        }
//        else
//        {
//            label.gameObject.SetActive(active);
//        }
//#else
//        label.gameObject.SetActive(active);
//#endif
//    }

//#if UNITY_EDITOR
//    [CustomEditor(typeof(SelfCollisionVisualizerManager))]
//    public class SelfCollisionVisualizerManagerEditor : Editor
//    {
//        public override void OnInspectorGUI()
//        {
//            DrawDefaultInspector();

//            var manager = (SelfCollisionVisualizerManager)target;
//            if (manager.enabledLinks != null && manager.enabledLinks.Count > 0)
//            {
//                EditorGUILayout.Space();
//                EditorGUILayout.LabelField("Enabled Links:", string.Join(", ", manager.enabledLinks));
//            }
//        }
//    }
//#endif
//}







///////////////////Attempt to update meshes as the same os lineRenderers colors
#if UNITY_EDITOR
using UnityEditor;
#endif
using System;
using System.Collections.Generic;
using UnityEngine;
using TMPro;

[ExecuteAlways]
public class SelfCollisionVisualizerManager : MonoBehaviour
{
    public enum SortMode
    {
        SurfaceDistance,
        CenterDistance
    }

    [Header("Display Settings")]
    [Range(1, 20)]
    public int countToDisplay = 3;

    [Tooltip("Choose which distance type to sort by.")]
    public SortMode sortBy = SortMode.CenterDistance;

    [Header("Link TextMeshPro References")]
    public TextMeshProUGUI labelLink0;
    public TextMeshProUGUI labelLink1;
    public TextMeshProUGUI labelLink2;
    public TextMeshProUGUI labelLink5;
    public TextMeshProUGUI labelLink6;
    public TextMeshProUGUI labelLink7;
    public TextMeshProUGUI labelRightFinger;
    public TextMeshProUGUI labelLeftFinger;

    [Header("MeshRenderers References")]
    public GameObject link0;
    public GameObject link1;
    public GameObject link2;
    public GameObject link5;
    public GameObject link6;
    public GameObject link7;
    public GameObject rightFinger;
    public GameObject leftFinger;

    [Header("Currently Enabled Links (read-only)")]
    [SerializeField, Tooltip("Links currently visible (auto-updated)")]
    private List<string> enabledLinks = new List<string>();

    // Store alpha per link
    private Dictionary<string, float> linkAlphas = new Dictionary<string, float>();

    private void Update()
    {
        UpdateVisibleChildren();
    }

    [ContextMenu("Refresh Collision Visualizers")]
    public void UpdateVisibleChildren()
    {
        if (!isActiveAndEnabled)
            return;

        var children = GetComponentsInChildren<SelfCollisionVisualizer>(true);
        if (children == null || children.Length == 0)
            return;

        // Sort manually by selected distance type
        Array.Sort(children, (a, b) =>
        {
            float da = sortBy == SortMode.SurfaceDistance ? a.surfaceDistance : a.centerDistance;
            float db = sortBy == SortMode.SurfaceDistance ? b.surfaceDistance : b.centerDistance;
            return da.CompareTo(db);
        });

        // Enable only top N LineRenderers
        for (int i = 0; i < children.Length; i++)
        {
            var lr = children[i].GetComponent<LineRenderer>();
            if (lr != null)
            {
                lr.enabled = i < countToDisplay;
            }
        }

        // Collect active links and alphas
        enabledLinks.Clear();
        linkAlphas.Clear();

        for (int i = 0; i < Mathf.Min(countToDisplay, children.Length); i++)
        {
            string name = children[i].name;
            float alpha = Mathf.Clamp01(children[i].currentAlpha);
            var links = ParseLinksFromName(name);

            foreach (string link in links)
            {
                if (!enabledLinks.Contains(link))
                    enabledLinks.Add(link);

                if (!linkAlphas.ContainsKey(link))
                    linkAlphas[link] = alpha;
                else
                    linkAlphas[link] = Mathf.Max(linkAlphas[link], alpha);
            }
        }

        UpdateLinkLabels();
        UpdateLinkMeshes();
    }

    private List<string> ParseLinksFromName(string name)
    {
        // Expected patterns:
        // "LinkLine_0_5", "LinkLine_0_rf", "LinkLine_1_lf", etc.
        List<string> links = new List<string>();
        string[] parts = name.Split('_');

        foreach (string part in parts)
        {
            // numeric links
            if (int.TryParse(part, out int index))
            {
                links.Add(index.ToString());
            }
            // right finger
            else if (part.Equals("rf", StringComparison.OrdinalIgnoreCase))
            {
                links.Add("RightFinger");
            }
            // left finger
            else if (part.Equals("lf", StringComparison.OrdinalIgnoreCase))
            {
                links.Add("LeftFinger");
            }
        }

        return links;
    }

    private void UpdateLinkLabels()
    {
        // Numeric links
        UpdateLabel(labelLink0, "0");
        UpdateLabel(labelLink1, "1");
        UpdateLabel(labelLink2, "2");
        UpdateLabel(labelLink5, "5");
        UpdateLabel(labelLink6, "6");
        UpdateLabel(labelLink7, "7");

        // Named links
        UpdateLabel(labelRightFinger, "RightFinger");
        UpdateLabel(labelLeftFinger, "LeftFinger");
    }

    private void UpdateLabel(TextMeshProUGUI label, string linkKey)
    {
        if (label == null) return;

        bool active = enabledLinks.Contains(linkKey);
        float alpha = linkAlphas.ContainsKey(linkKey) ? linkAlphas[linkKey] : 0f;

        // Enable/disable label visibility
        SetLabelActive(label, active);

        // Apply alpha fade
        var color = label.color;
        color.a = active ? alpha : 0f;
        label.color = color;
    }

    private void SetLabelActive(TextMeshProUGUI label, bool active)
    {
        if (label == null) return;
#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            label.gameObject.SetActive(active);
            EditorUtility.SetDirty(label.gameObject);
        }
        else
        {
            label.gameObject.SetActive(active);
        }
#else
        label.gameObject.SetActive(active);
#endif
    }

    // ---------------------------------------------------------
    // FIXED SECTION: Mesh Color + Alpha Update (no material leaks)
    // ---------------------------------------------------------
    private void UpdateLinkMeshes()
    {
        UpdateMeshColor(link0, "0");
        UpdateMeshColor(link1, "1");
        UpdateMeshColor(link2, "2");
        UpdateMeshColor(link5, "5");
        UpdateMeshColor(link6, "6");
        UpdateMeshColor(link7, "7");
        UpdateMeshColor(rightFinger, "RightFinger");
        UpdateMeshColor(leftFinger, "LeftFinger");
    }

    private void UpdateMeshColor(GameObject linkObj, string linkKey)
    {
        if (linkObj == null) return;

        bool active = enabledLinks.Contains(linkKey);
        float alpha = linkAlphas.ContainsKey(linkKey) ? linkAlphas[linkKey] : 0f;

        var lineRenderers = GetComponentsInChildren<LineRenderer>(true);
        Color targetColor = Color.white;
        bool foundColor = false;

        foreach (var lr in lineRenderers)
        {
            if (!lr.enabled) continue;
            string n = lr.gameObject.name.ToLower();

            bool matches = n.Contains($"_{linkKey.ToLower()}_") || n.EndsWith($"_{linkKey.ToLower()}");

            if (linkKey.Equals("RightFinger", StringComparison.OrdinalIgnoreCase))
                matches |= n.Contains("_rf") || n.EndsWith("_rf");
            else if (linkKey.Equals("LeftFinger", StringComparison.OrdinalIgnoreCase))
                matches |= n.Contains("_lf") || n.EndsWith("_lf");

            if (matches)
            {
                targetColor = (lr.startColor + lr.endColor) * 0.5f;
                foundColor = true;
                break;
            }
        }

        if (!foundColor)
            targetColor = Color.white;

        targetColor.a = active ? alpha : 0f;

        // ✅ Use sharedMaterials to avoid creating material instances
        var renderers = linkObj.GetComponentsInChildren<MeshRenderer>(true);
        foreach (var r in renderers)
        {
            var mats = r.sharedMaterials;
            foreach (var mat in mats)
            {
                if (mat != null && mat.HasProperty("_Color"))
                {
                    mat.color = targetColor;
                }
            }
        }
    }

#if UNITY_EDITOR
    [CustomEditor(typeof(SelfCollisionVisualizerManager))]
    public class SelfCollisionVisualizerManagerEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var manager = (SelfCollisionVisualizerManager)target;
            if (manager.enabledLinks != null && manager.enabledLinks.Count > 0)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Enabled Links:", string.Join(", ", manager.enabledLinks));
            }
        }
    }
#endif
}


