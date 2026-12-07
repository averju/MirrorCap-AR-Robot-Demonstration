using UnityEngine;

public class FrankaARPlacement : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Transform head;
    [SerializeField] private Transform frankaRoot;

    [Header("Placement")]
    [SerializeField] private float forwardDistance = 1.2f;
    [SerializeField] private float rightOffset = 0.5f;
    [SerializeField] private float baseHeight = 1.2f;

    [ContextMenu("Place Franka In Front")]
    public void PlaceFrankaInFront()
    {
        if (head == null || frankaRoot == null)
        {
            Debug.LogError(
                "Head or Franka Root is not assigned."
            );
            return;
        }

        // Head forward direction projected onto the horizontal plane
        Vector3 forward = head.forward;
        forward.y = 0f;
        forward.Normalize();

        Vector3 right = head.right;
        right.y = 0f;
        right.Normalize();

        // Position Franka in front and slightly to the right
        Vector3 targetPosition =
            head.position +
            forward * forwardDistance +
            right * rightOffset;

        // Use a fixed table-height base
        targetPosition.y = baseHeight;

        frankaRoot.position = targetPosition;

        Debug.Log(
            $"Franka placed | Position={targetPosition:F3}"
        );
    }
}