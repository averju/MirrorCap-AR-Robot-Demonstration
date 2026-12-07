using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Unity.Robotics.ROSTCPConnector;
using UnityEngine.UIElements;
using Unity.VisualScripting;

public class MapHumanArmMovement : MonoBehaviour
{
    public TMP_Text displayText;
    
    private string state;
    public string State { get { return state; } set { state = value; } }

    private Quaternion base_arm_orientation = Quaternion.Euler(-15, 0, 0);
    private Quaternion base_forearm_orientation = Quaternion.Euler(90, 0, 0); 
    private Quaternion base_hand_orientation = Quaternion.Euler(90, 0, 90);

    private Transform arm_transform { get; set; }
    private Transform forearm_transform { get; set; }
    private Transform hand_transform { get; set; }
    private Transform forearm_normal_point_transform { get; set; }
    private Transform arm_normal_point_transform { get; set; }

    public GameObject fr3_j1, fr3_j2, fr3_j3, fr3_j4, fr3_j5, fr3_j6, fr3_j7, fr3_rfinger, fr3_lfinger;
    public float theta1, theta2, theta3, theta4, theta5, theta6, theta7, finger1, finger2;

    public Transform indexTip, thumbTip;

    private Vector3 v_arm;
    private Vector3 v_forearm;
    private Vector3 v_forearm_normal;
    private Vector3 v_shoulder_elbow_wrist_normal;
    private Vector3 v_arm_normal_point;
    private Vector3 v_arm_normal_side;


    public bool adjustedTracking;

    void Start()
    {
        displayText.text = "";
        state = "InitialPositioning";

        theta1 = 0;
        theta2 = -45;
        theta3 = 0;
        theta4 = 135;
        theta5 = 0;
        theta6 = -90;
        theta7 = -45;

        arm_transform = GameObject.Find("HumanArm/Right Arm").transform;
        forearm_transform = GameObject.Find("HumanArm/Right Arm/Right Forearm").transform;
        hand_transform = GameObject.Find("HumanArm/Right Arm/Right Forearm/ManusHand_R").transform;
        forearm_normal_point_transform = GameObject.Find("HumanArm/Right Arm/Right Forearm/Normal Point").transform;
        arm_normal_point_transform = GameObject.Find("HumanArm/Right Arm/Normal Point").transform;

        //base_arm_orientation = GameObject.Find("Human Arm").transform.rotation;

        /*fr3_j1 = GameObject.Find("fr3_link1");
        fr3_j2 = GameObject.Find("fr3_link2");
        fr3_j3 = GameObject.Find("fr3_link3");
        fr3_j4 = GameObject.Find("fr3_link4");
        fr3_j5 = GameObject.Find("fr3_link5");
        fr3_j6 = GameObject.Find("fr3_link6");
        fr3_j7 = GameObject.Find("fr3_link7");

        fr3_rfinger = GameObject.Find("fr3_rightfinger");
        fr3_lfinger = GameObject.Find("fr3_leftfinger");*/

        if (adjustedTracking == true)
        {
            base_arm_orientation = Quaternion.Euler(0, 0, -90) * base_arm_orientation;
            base_forearm_orientation = Quaternion.Euler(0, 0, -90) * base_forearm_orientation;
            base_hand_orientation = Quaternion.Euler(0, 0, -90) * base_hand_orientation;
        }

    }

    void Update()
    {
        switch (state)
        {
            case "InitialPositioning":
                //> Send message to ROS to move robot to initial position (yet to be decided)
                //while (!robot_reached_base_position) {} // wait for ROS message notifying robot completed movement to base
                //> Notify in GUI this step is completed

                //> Track user arm orientation

                float diff_angle1 = Quaternion.Angle(arm_transform.rotation, base_arm_orientation);
                float diff_angle2 = Quaternion.Angle(forearm_transform.rotation, base_forearm_orientation);
                float diff_angle3 = Quaternion.Angle(hand_transform.rotation, base_hand_orientation);
                float sum_diff_angles = diff_angle1 + diff_angle2 + diff_angle3;
                displayText.text = sum_diff_angles.ToString("F2");

                if (sum_diff_angles < 100) { // && Robot joints reached base position
                    state = "MappingMovement"; // once the current stage is completed, change state to 'MappingMovement'
                    StartCoroutine(ShowMessage("Robot and user reached base", 3));
                }                
                break;
        
            case "MappingMovement":
                //Apply IK to map from human arm joint to robot joints
                //IMPORTANT: in Unity Y and Z are switched with each other from the typical XYZ frame

                //Inverse kinematics to get angles for J1, J2, and J3 (arm) based completely on geometry
                //Obtaining the original vectors for v_arm and v_arm_side_point
                v_arm = forearm_transform.position - arm_transform.position;
                v_arm_normal_point = arm_normal_point_transform.position - arm_transform.position;
                v_forearm = hand_transform.position - forearm_transform.position;
                v_forearm_normal = forearm_normal_point_transform.position - forearm_transform.position;

                if (adjustedTracking == true)
                {
                    //Rotate 90 degrees in axis Z
                    v_arm = Quaternion.Euler(0, 0, 90) * v_arm;
                    v_arm_normal_point = Quaternion.Euler(0, 0, 90) * v_arm_normal_point;
                    v_forearm = Quaternion.Euler(0, 0, 90) * v_forearm; 
                    v_forearm_normal = Quaternion.Euler(0, 0, 90) * v_forearm_normal;
                }

                float v_arm_x = v_arm[0];
                float v_arm_y = v_arm[1];
                float v_arm_z = v_arm[2];
                
                //Calculating the raw theta1, theta2 and theta3
                float temp_theta1 = Mathf.Atan2(v_arm_z, v_arm_x);
                float temp_theta2 = Mathf.Atan2(v_arm_y, Mathf.Sqrt(Mathf.Pow(v_arm_x, 2) + Mathf.Pow(v_arm_z, 2)));

                Vector3 v_arm_ground_projection = new Vector3(v_arm_x, 0, v_arm_z);
                v_arm_normal_side = Vector3.Cross(v_arm_ground_projection, v_arm);
                float temp_theta3 = Vector3.SignedAngle(v_arm_normal_point, v_arm_normal_side, v_arm);

                theta1 = 90-temp_theta1 * Mathf.Rad2Deg; //These odd changes are to match the joint angles for the robot model in Unity
                theta2 = 90-temp_theta2 * Mathf.Rad2Deg;
                theta3 = -temp_theta3;
                //theta3 = Mathf.Repeat(theta3 + 180, 360) - 180; //Converting the angles range from [0, 360] to [-180, +180]

                if (v_arm_z < 0) //arm is pointing to the back. This is to keep the robot's J2 in S shape from the back
                {
                    theta1 = theta1 + 180;
                    theta2 =  -theta2;
                    theta3 = theta3 + 180;

                    theta1 = Mathf.Repeat(theta1 + 180, 360) - 180; //Converting the angles range from [0, 360] to [-180, +180]
                    theta3 = Mathf.Repeat(theta3 + 180, 360) - 180;
                }

                fr3_j1.transform.localRotation = Quaternion.Euler(0, theta1, 0);
                fr3_j2.transform.localRotation = Quaternion.Euler(theta2, 0, 90);
                fr3_j3.transform.localRotation = Quaternion.Euler(theta3, 0, -90);


                ///////////////////////////////////////////////////////////////
                // Inverse kinematics to get angles for J4 and J5 (forearm)
                //1st approach for J4: Using dot product of forearm and arm vectors
                float temp_theta4 = Mathf.Acos(Vector3.Dot(v_arm, v_forearm) / (v_arm.magnitude * v_forearm.magnitude));
                theta4 = temp_theta4 * Mathf.Rad2Deg;

                fr3_j4.transform.localRotation = Quaternion.Euler(theta4, 0, -90);

                //2nd approach for J4: Using relative position of hand (wrist) with respect to arm (almost readily available from Unity engine)
                //Vector3 hand_position_wrt_arm = arm_transform.InverseTransformPoint(hand_transform.position);
                //float theta4 = Mathf.Atan2(hand_position_wrt_arm[0], hand_position_wrt_arm[1]); //wrt means "with respect to", 0 and 1 would be X and Y coordinates (?)
                //fr3_j4.transform.localRotation = Quaternion.Euler(theta4*Mathf.Rad2Deg, 0, -90);

                //Geometrical approach for J5
                v_shoulder_elbow_wrist_normal = Vector3.Cross(v_arm, v_forearm);
                //temp_theta5 = Quaternion.FromToRotation(Vector3.up, v_shoulder_elbow_wrist_normal - v_forearm_normal).eulerAngles.z; //This is similar to SignedAngle method, but provides a different range of values
                float temp_theta5 = Vector3.SignedAngle(v_shoulder_elbow_wrist_normal, v_forearm_normal, v_forearm);
                temp_theta5 = 90 - temp_theta5; //180 - temp_theta5
                theta5 = Mathf.Repeat(temp_theta5 + 180, 360) - 180; //Converting the angles range from [0, 360] to [-180, +180]

                fr3_j5.transform.localRotation = Quaternion.Euler(theta5, 0, 90);

                /////////////////////////////////////////////////////////////////////////
                /// Last two joints calculation is based on the orientation derived by the vector from thumb tip to index tip
                /// Magnitude of this vector will be proportional to the end-effector distance

                float temp_theta6 = hand_transform.localRotation.eulerAngles.z + 50;    
                theta6 = -temp_theta6;

                float temp_theta7 = hand_transform.localRotation.eulerAngles.y + 45;
                theta7 = Mathf.Repeat(temp_theta7 + 180, 360) - 180;
                //theta7 = temp_theta7;

                fr3_j6.transform.localRotation = Quaternion.Euler(theta6, 0, -90);
                fr3_j7.transform.localRotation = Quaternion.Euler(theta7, 0, -90);

                //////////////////////////////////
                /// Calculation of robot fingers distance
                
                Vector3 v_thumb_index = indexTip.position - thumbTip.position;
                float pinch_distance = v_thumb_index.magnitude - 0.02f;
                pinch_distance = Mathf.Clamp(pinch_distance, 0.0f, 0.08f);

                Vector3 l_position = fr3_lfinger.transform.localPosition;
                Vector3 r_position = fr3_rfinger.transform.localPosition;

                finger1 = -pinch_distance/2;
                finger2 = pinch_distance/2;

                fr3_lfinger.transform.localPosition = new Vector3(finger1, l_position.y, l_position.z);
                fr3_rfinger.transform.localPosition = new Vector3(finger2, r_position.y, r_position.z);
                
                break;
        }
    }

    IEnumerator ShowMessage (string message, float delay) {
	    displayText.text = message;
	    displayText.enabled = true;
	    yield return new WaitForSeconds(delay);
	    displayText.enabled = false;
    }
}
