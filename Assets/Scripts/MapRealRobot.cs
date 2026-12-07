// This script retrieves the read joint values from the real robot or Gazebo (Unity node) and renders the robot in Unity
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class MapRealRobot : MonoBehaviour
{
    public UnityNode node;

    [SerializeField] private float[] jointVals = new float[9];
    public GameObject fr3_j1, fr3_j2, fr3_j3, fr3_j4, fr3_j5, fr3_j6, fr3_j7, fr3_rfinger, fr3_lfinger;
    private float angle1, angle2, angle3, angle4, angle5, angle6, angle7, pos1, pos2;
    public float Angle1 => angle1;
    public float Angle2 => angle2;
    public float Angle3 => angle3;
    public float Angle4 => angle4;
    public float Angle5 => angle5;
    public float Angle6 => angle6;
    public float Angle7 => angle7;
    public float Pos1 => pos1;
    public float Pos2 => pos2;

    public bool controllingRealRobot = false; //working with Gazebo by default

    void Update()
    {
        this.jointVals = node.readJointVals;

        // For real robot
        if (controllingRealRobot == true)
        {
            angle1 = (float)jointVals[0] * Mathf.Rad2Deg;
            angle2 = (float)jointVals[1] * Mathf.Rad2Deg;
            angle3 = (float)jointVals[2] * Mathf.Rad2Deg;
            angle4 = (float)jointVals[3] * Mathf.Rad2Deg;
            angle5 = (float)jointVals[4] * Mathf.Rad2Deg;
            angle6 = (float)jointVals[5] * Mathf.Rad2Deg;
            angle7 = (float)jointVals[6] * Mathf.Rad2Deg;

            pos1 = (float)jointVals[7];
            pos2 = (float)jointVals[8];
        }
        else // For Gazebo
        {
            angle1 = (float)jointVals[0] * Mathf.Rad2Deg;
            angle2 = (float)jointVals[1] * Mathf.Rad2Deg;
            angle3 = (float)jointVals[7] * Mathf.Rad2Deg;
            angle4 = (float)jointVals[2] * Mathf.Rad2Deg;
            angle5 = (float)jointVals[3] * Mathf.Rad2Deg;
            angle6 = (float)jointVals[4] * Mathf.Rad2Deg;
            angle7 = (float)jointVals[5] * Mathf.Rad2Deg;

            //pos1 = (float)jointVals[6];
            //pos2 = (float)jointVals[8];
        }

        fr3_j1.transform.localRotation = Quaternion.Euler(0, -angle1, 0);
        fr3_j2.transform.localRotation = Quaternion.Euler(angle2, 0, 90);
        fr3_j3.transform.localRotation = Quaternion.Euler(-angle3, 0, -90);
        fr3_j4.transform.localRotation = Quaternion.Euler(-angle4, 0, -90);
        fr3_j5.transform.localRotation = Quaternion.Euler(angle5, 0, 90);
        fr3_j6.transform.localRotation = Quaternion.Euler(-angle6, 0, -90);
        fr3_j7.transform.localRotation = Quaternion.Euler(-angle7, 0, -90);

        /*Vector3 l_position = fr3_lfinger.transform.localPosition;
        Vector3 r_position = fr3_rfinger.transform.localPosition;
        fr3_lfinger.transform.localPosition = new Vector3(-pos1, r_position.y, r_position.z);
        fr3_rfinger.transform.localPosition = new Vector3(pos2, l_position.y, l_position.z);*/ // Commented out as Franka is not sending these values, always sending 0

        //Debug.Log($"Joint Angles: {angle1}, {angle2}, {angle3}, {angle4}, {angle5}");
    }
}
