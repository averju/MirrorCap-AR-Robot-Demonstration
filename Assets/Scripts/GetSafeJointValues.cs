using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class GetSafeJointValues : MonoBehaviour
{
    public MapHumanArmMovement raw_mapped_values;

    public double[] values_deg = { 0, -45, 0, 135, 0, -90, -45 };

    private double[] values = { 0, 0, 0, 0, 0, 0, 0, 0, 0 };
    [HideInInspector]
    public float last_safe_theta1, last_safe_theta2, last_safe_theta3, last_safe_theta4, last_safe_theta5, last_safe_theta6, last_safe_theta7, last_safe_finger1, last_safe_finger2;
    [HideInInspector]
    public float theta1, theta2, theta3, theta4, theta5, theta6, theta7, finger1, finger2;

    public GameObject fr3_j1, fr3_j2, fr3_j3, fr3_j4, fr3_j5, fr3_j6, fr3_j7, fr3_rfinger, fr3_lfinger;

    public MeshColliderTrigger trigger1, trigger2, trigger3, trigger4, trigger5;

    void Start()
    {
        last_safe_theta1 = theta1 = Mathf.Clamp(raw_mapped_values.theta1, -164, 164); //-166,166
        last_safe_theta2 = theta2 = Mathf.Clamp(raw_mapped_values.theta2, -99, 99); //-101,101
        last_safe_theta3 = theta3 = Mathf.Clamp(raw_mapped_values.theta3, -164, 164); //-166,166
        last_safe_theta4 = theta4 = Mathf.Clamp(raw_mapped_values.theta4, 6, 174); //4,176 
        last_safe_theta5 = theta5 = Mathf.Clamp(raw_mapped_values.theta5, -164, 164); //-166,166
        last_safe_theta6 = theta6 = Mathf.Clamp(raw_mapped_values.theta6, -213, -1); //-215,1
        last_safe_theta7 = theta7 = Mathf.Clamp(raw_mapped_values.theta7, -164, 164); //-166,166

        last_safe_finger1 = finger1 = raw_mapped_values.finger1;
        last_safe_finger2 = finger2 = raw_mapped_values.finger2;

        //Maybe put directly the values of the regular start position

        fr3_j1.transform.localRotation = Quaternion.Euler(0, theta1, 0);
        fr3_j2.transform.localRotation = Quaternion.Euler(theta2, 0, 90);
        fr3_j3.transform.localRotation = Quaternion.Euler(theta3, 0, -90);
        fr3_j4.transform.localRotation = Quaternion.Euler(theta4, 0, -90);
        fr3_j5.transform.localRotation = Quaternion.Euler(theta5, 0, 90);
        fr3_j6.transform.localRotation = Quaternion.Euler(theta6, 0, -90);
        fr3_j7.transform.localRotation = Quaternion.Euler(theta7, 0, -90);

        Vector3 l_position = fr3_lfinger.transform.localPosition;
        Vector3 r_position = fr3_rfinger.transform.localPosition;

        fr3_lfinger.transform.localPosition = new Vector3(finger1, l_position.y, l_position.z);
        fr3_rfinger.transform.localPosition = new Vector3(finger2, r_position.y, r_position.z);
    }

    void Update()
    {

        if (trigger1.collision == true || trigger2.collision == true || trigger3.collision == true || trigger4.collision == true || trigger5.collision == true)
        {
            theta1 = last_safe_theta1;
            theta2 = last_safe_theta2;
            theta3 = last_safe_theta3;
            theta4 = last_safe_theta4;
            theta5 = last_safe_theta5;
            theta6 = last_safe_theta6;
            theta7 = last_safe_theta7;

            finger1 = last_safe_finger1;
            finger2 = last_safe_finger2;
        }

        else
        {
            last_safe_theta1 = theta1 = Mathf.Clamp(raw_mapped_values.theta1, -164, 164); //-166,166
            last_safe_theta2 = theta2 = Mathf.Clamp(raw_mapped_values.theta2, -99, 99); //-101,101
            last_safe_theta3 = theta3 = Mathf.Clamp(raw_mapped_values.theta3, -164, 164); //-166,166
            last_safe_theta4 = theta4 = Mathf.Clamp(raw_mapped_values.theta4, 6, 174); //4,176 
            last_safe_theta5 = theta5 = Mathf.Clamp(raw_mapped_values.theta5, -164, 164); //-166,166
            last_safe_theta6 = theta6 = Mathf.Clamp(raw_mapped_values.theta6, -213, -1); //-215,1
            last_safe_theta7 = theta7 = Mathf.Clamp(raw_mapped_values.theta7, -164, 164); //-166,166

            finger1 = raw_mapped_values.finger1;
            finger2 = raw_mapped_values.finger2;
        }

        fr3_j1.transform.localRotation = Quaternion.Euler(0, theta1, 0);
        fr3_j2.transform.localRotation = Quaternion.Euler(theta2, 0, 90);
        fr3_j3.transform.localRotation = Quaternion.Euler(theta3, 0, -90);
        fr3_j4.transform.localRotation = Quaternion.Euler(theta4, 0, -90);
        fr3_j5.transform.localRotation = Quaternion.Euler(theta5, 0, 90);
        fr3_j6.transform.localRotation = Quaternion.Euler(theta6, 0, -90);
        fr3_j7.transform.localRotation = Quaternion.Euler(theta7, 0, -90);

        Vector3 l_position = fr3_lfinger.transform.localPosition;
        Vector3 r_position = fr3_rfinger.transform.localPosition;

        fr3_lfinger.transform.localPosition = new Vector3(finger1, l_position.y, l_position.z);
        fr3_rfinger.transform.localPosition = new Vector3(finger2, r_position.y, r_position.z);

    }
}
