using System.Collections.Generic;
using UnityEngine;

public class MeshColliderTrigger : MonoBehaviour
{
    private List<string> stringList = new List<string>();

    //[HideInInspector]
    public bool collision = false;

    private void Start()
    {
        //Retrieve the parent and children names of the gameObject to ignore
        stringList.Add(transform.parent.name);
        foreach (Transform child in transform)
        {
            stringList.Add(child.name);
        }
    }

    private void OnTriggerStay(Collider other)
    {
        // If there was a collision (not with parent or children), set the trigger variable true
        if (!stringList.Contains(other.name))
        {
            Debug.Log("Collision on: " + this.name + "by: " + other.name);
            collision = true;
        }
    }

    private void OnTriggerExit(Collider other)
    {
        if (!stringList.Contains(other.name))
        {
            Debug.Log("Collision FREE on: " + this.name + "by: " + other.name);
            collision = false;
        }
    }
}
