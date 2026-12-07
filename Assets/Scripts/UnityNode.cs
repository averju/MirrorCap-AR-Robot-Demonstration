// This code initialises ROS TCP and sends computed joint data (ik) to move the real robot or Gazebo robot
// GetRobotData(JointStateMsg msg) is the function that reads the joints and stores them in readJointVals[]
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Robotics.ROSTCPConnector;
using RosMessageTypes.Franka;
using RosMessageTypes.Sensor;
using RosMessageTypes.UnityInterfaces;
using System;
using System.Linq;

public class UnityNode : MonoBehaviour
{
    ROSConnection ros;

    //public GetSafeJointValues ik; // commented out as this project does not require moving the robot from Unity

    public float[] readJointVals = new float[9]; //readJointVals are the real joint angles and positions from Gazebo/Robot

    //public double[] values_deg = {0,-45,0,135,0,-90,-45};

    //private double[] values = {0,0,0,0,0,0,0,0,0};

    public float publishMessageFrequency = 0.1f;
    // Used to determine how much time has elapsed since the last message was published
    //private float timeElapsed = 0;    

    void Start()
    {
        ros = ROSConnection.GetOrCreateInstance();
        ros.Subscribe<JointStateMsg>("/joint_states", GetRobotData);
        ros.RegisterPublisher<DesJointPosMsg>("/joints_for_tracking");
    }

    void GetRobotData(JointStateMsg msg)
    {
        //Debug.Log(msg.position[1]);
        for (int i=0; i<msg.position.Length; i++)
        {
            readJointVals[i] = (float)msg.position[i];
        }
    }

    /*private void Update()
    {
        timeElapsed += Time.deltaTime;

        if (timeElapsed > publishMessageFrequency)
        {
            values[0] = -ik.theta1 * Mathf.Deg2Rad;   
            values[1] = ik.theta2 * Mathf.Deg2Rad;
            values[2] = -ik.theta3 * Mathf.Deg2Rad;
            values[3] = -ik.theta4 * Mathf.Deg2Rad;
            values[4] = ik.theta5 * Mathf.Deg2Rad;
            values[5] = -ik.theta6 * Mathf.Deg2Rad;
            values[6] = -ik.theta7 * Mathf.Deg2Rad;

            values[7] = -ik.finger1;
            values[8] = ik.finger2;

            DesJointPosMsg _values_ = new DesJointPosMsg(values);

            // Finally, send the message to server_endpoint.py running in ROS
            ros.Publish("/joints_for_tracking", _values_);
            //Debug.Log(_values_);

            timeElapsed = 0;
        }
    }*/
}
