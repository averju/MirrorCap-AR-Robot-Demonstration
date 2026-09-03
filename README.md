# MirrorCap

**Evaluating Real-Time AR Robot Feedback for UMI-Based Demonstration Collection and Policy Learning**

MirrorCap is an in-progress robotics research system investigating whether real-time augmented-reality feedback can help people collect more feasible and higher-quality demonstrations for robot learning.

The system combines a handheld **Universal Manipulation Interface (UMI)**, **Meta Quest 3**, **Unity**, and a virtual **Franka FR3**. UMI motion is mapped to the target robot through a calibrated relative-coordinate pipeline and a numerical Damped Least Squares inverse-kinematics solver.

> **Project status:** Active master's research project. Core tracking, calibration, relative motion mapping, virtual robot control, and IK components are implemented. User evaluation and downstream policy-learning experiments are planned and should not be interpreted as completed results.

## Research Question

> How does real-time AR visualisation of a target robot during UMI-based demonstration collection affect the kinematic feasibility and motion quality of the demonstrations and the downstream performance of policies trained from them?

## Why This Matters

UMI-style interfaces allow demonstrations to be collected without operating the physical robot. However, demonstrators cannot naturally see the target robot's reachability, joint limits, and kinematic constraints.

A trajectory that looks reasonable to a person may therefore be difficult or impossible for the robot to reproduce. MirrorCap explores whether an AR “robot mirror” can expose these constraints during demonstration collection rather than discovering them only afterwards.

## System Overview

```mermaid
flowchart TD
    A["Quest 3 controller attached to UMI"] --> B["Calibrated UserWorkspace"]
    B --> C["Relative 6-DoF motion mapping"]
    C --> D["Numerical DLS IK"]
    D --> E["Virtual Franka FR3 feedback"]
```

The physical UMI and virtual Franka are intentionally placed in separate areas. The robot does not follow the controller’s absolute world position. Instead, the system captures a reference pose and applies only the UMI’s relative movement to the Franka target.

## Current Implementation

### Completed

* Assembled the handheld UMI hardware.
* Configured Meta Quest 3 passthrough and controller-based 6-DoF tracking.
* Implemented one-shot workspace calibration using controller position and yaw.
* Created a fixed `UserWorkspace` reference frame.
* Implemented capture of the UMI-to-Franka reference pose.
* Mapped relative UMI position and orientation to a spatially separated robot target.
* Imported and configured a virtual Franka FR3 with seven controllable joints.
* Implemented a numerical 6x7 Jacobian and Damped Least Squares inverse kinematics in Unity.
* Validated smooth target following in the current Unity prototype.

### In Progress

* Safe, near-limit, and infeasible visual feedback.
* Gripper open/close mapping.
* Demonstration and robot-state logging.
* Quest 3 integration and robustness testing.
* Experimental evaluation and downstream policy learning.

## Planned Evaluation

The study will compare two matched conditions:

1. **AR Mirror:** participants see the virtual Franka and feasibility feedback.
2. **No AR:** participants collect demonstrations without target-robot visualisation.

Planned measures include IK feasibility, joint-limit proximity, trajectory smoothness, completion time, retries, and task success. Downstream policies will later be trained and evaluated under matched settings.

## My Contributions

I am responsible for the current end-to-end prototype, including:

* translating the research question into a working AR-robotics system;
* UMI assembly and tracking integration;
* Quest 3 and Unity environment setup;
* workspace calibration and coordinate-frame design;
* relative pose mapping between the UMI and virtual robot;
* numerical Jacobian and DLS IK implementation;
* experimental design and technical documentation.

This project combines my background in enterprise AI product delivery with hands-on work in robotics, XR, system integration, and human-centred evaluation.

## Technology

* Unity 6 and C#
* Meta Quest 3 and Meta XR SDK
* Universal Manipulation Interface
* Franka FR3
* Numerical Jacobian and Damped Least Squares IK
* Pose tracking and spatial calibration
* Learning from Demonstrations and policy-learning evaluation


## Research Context

Developed by **Xu Ji** as a Master of Information Technology research project at the **University of Melbourne**, supervised by **Associate Professor Wafa Johal**.

This repository contains selected project documentation and demonstration materials. Participant data, private research records, credentials, and third-party assets are not included.
