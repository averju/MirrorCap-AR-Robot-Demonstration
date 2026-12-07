using UnityEngine;

public class HideControllerVisual : MonoBehaviour
{
    private void Awake()
    {
        HideRenderers();
    }

    private void Start()
    {
        HideRenderers();
    }

    private void HideRenderers()
    {
        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);

        foreach (Renderer controllerRenderer in renderers)
        {
            controllerRenderer.enabled = false;
        }
    }
}