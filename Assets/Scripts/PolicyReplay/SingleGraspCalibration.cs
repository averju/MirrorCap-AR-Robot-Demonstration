using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace ARUMI.PolicyReplay
{
    /// <summary>
    /// Manual calibration only. Uses known cube pose, geometric grasp gates and
    /// ideal kinematic holding. Never produces AR/NoAR policy success rates.
    /// Grip frame: X across fingers, Y toward wrist/above table, Z finger depth.
    /// </summary>
    public sealed class SingleGraspCalibration : MonoBehaviour
    {
        [Header("References (setup menu fills these)")]
        public global::FrankaDLSController solver;
        public Transform gripFrame;
        public Rigidbody cuboid;
        public BoxCollider cuboidBox;
        public BoxCollider table;

        [Header("Geometric grasp gate - metres")]
        public float openGap = 0.08f;
        public float graspWidth = 0.05f;
        public float surfaceTolerance = 0.003f;
        public float centerToleranceY = 0.012f;
        public float centerToleranceZ = 0.020f;
        public float alignmentToleranceDeg = 10f;
        public Vector3 cubeClosingAxisLocal = Vector3.right;

        [Header("Calibration motion only")]
        public float approachHeight = 0.12f;
        public float liftHeight = 0.08f;
        public float translationSpeed = 0.035f;
        public float rotationSpeedDeg = 20f;

        [Header("Object outcome - fixed before Play")]
        public Vector3 flipAxisInTable = Vector3.forward;
        public Vector3 referenceFaceLocal = Vector3.up;
        [Range(-1, 1)] public int expectedDirection = 1;
        public float angleToleranceDeg = 20f;
        public float settleSeconds = 0.5f;
        public float settleTimeout = 5f;
        public float maximumSettledSpeed = 0.015f;
        public float maximumSettledAngularSpeedDeg = 5f;
        public float supportTolerance = 0.006f;
        public float maximumHoldPositionError = 0.015f;
        public float maximumHoldRotationErrorDeg = 15f;

        [Header("Read-only diagnostics")]
        [SerializeField] private string status = "Enter Play; use calibration panel.";
        [SerializeField] private string geometry = "Not checked";
        [SerializeField] private string outputDirectory = "";
        [SerializeField] private float measuredSignedAngle;
        [SerializeField] private float measuredPoseError;
        [SerializeField] private float bottomAboveTable;
        [SerializeField] private bool insideTable;

        Rigidbody handle;
        CollisionDetectionMode savedCollisionMode;
        Vector3 releaseLinearVelocity, releaseAngularVelocity;
        bool attachRequested;
        Vector3 heldHandleLocalPosition;
        Quaternion heldHandleLocalRotation;
        float holdLogElapsed;
        Vector3 cubeStartPosition, gripLocalPosition, goalPosition, commandedPosition, expectedCubeLocalPosition;
        Quaternion cubeStartRotation, gripLocalRotation, goalRotation, commandedRotation, graspRotation, expectedCubeLocalRotation;
        Vector3 initialBasePosition, initialBaseScale, trialAxis, trialFace;
        Quaternion initialBaseRotation;
        Vector3 capturedFrameLocalPosition;
        Quaternion capturedFrameLocalRotation;
        string solverSettings, calibrationSettings;
        bool ready, moving, holding, awaitingSettle, trialActive, reachedAbove, reachedGrip;
        float elapsedRelease, stableFor, expectedAngle, peakPositionError, peakRotationError;
        string motionName;
        int trial;
        readonly List<Behaviour> pausedFollowers = new List<Behaviour>();
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string N(double v) => v.ToString("R", Inv);
        public string Status => status;
        public bool IsHolding => holding;
        public string OutputDirectory => outputDirectory;

        Vector3 CubeCenter => cuboidBox.transform.TransformPoint(cuboidBox.center);
        Vector3 Up => table.transform.up;
        Vector3 TableTop => table.transform.TransformPoint(table.center + Vector3.up * table.size.y * .5f);

        void Start()
        {
            try
            {
                ValidateSetup();
                foreach (MonoBehaviour b in FindObjectsOfType<MonoBehaviour>())
                {
                    if (!b.isActiveAndEnabled || b == this) continue;
                    string name = b.GetType().Name;
                    if (name == "GmrTrajectoryReplay" || name == "UnifiedKinematicEvaluation" ||
                        name == "PhysicsGripperTaskEvaluator" || name == "CuboidFlipSimulationEvaluator")
                        throw new InvalidOperationException("Remove/disable conflicting driver: " + name);
                    if (name == "UMITargetFollower") { pausedFollowers.Add(b); b.enabled = false; }
                }
                solver.ResetFrankaToInitialPose();
                if (!solver.JointLimitsValid) throw new InvalidOperationException(solver.JointStateMessage);
                cubeStartPosition = cuboid.position; cubeStartRotation = cuboid.rotation;
                initialBasePosition = solver.KinematicBase.position;
                initialBaseRotation = solver.KinematicBase.rotation;
                initialBaseScale = solver.KinematicBase.lossyScale;
                if ((initialBaseScale-Vector3.one).sqrMagnitude > 1e-8f)
                    throw new InvalidOperationException("Robot base must have unit world scale.");
                capturedFrameLocalPosition = gripFrame.localPosition;
                capturedFrameLocalRotation = gripFrame.localRotation;
                gripLocalPosition = solver.KinematicTCP.InverseTransformPoint(gripFrame.position);
                gripLocalRotation = Quaternion.Inverse(solver.KinematicTCP.rotation) * gripFrame.rotation;
                solverSettings = solver.KinematicConfigurationSignature;
                calibrationSettings = SettingsKey();
                var go = new GameObject("CALIB Ideal Grasp Handle (not a contact pad)");
                handle = go.AddComponent<Rigidbody>();
                handle.isKinematic = true; handle.useGravity = false;
                handle.position = gripFrame.position; handle.rotation = gripFrame.rotation;
                outputDirectory = Path.Combine(Application.persistentDataPath, "SingleGraspCalibration",
                    DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N").Substring(0,6));
                Directory.CreateDirectory(outputDirectory);
                File.WriteAllText(Path.Combine(outputDirectory, "settings.json"), JsonUtility.ToJson(this, true));
                File.WriteAllText(Path.Combine(outputDirectory, "solver_settings.json"), JsonUtility.ToJson(solver, true));
                File.WriteAllText(Path.Combine(outputDirectory, "calibration_trials.csv"),
                    "utc,calibration_trial,result,reason,expected_signed_deg,actual_signed_deg,actual_pose_error_deg,bottom_above_table_m,inside_table,peak_hold_position_error_m,peak_hold_rotation_error_deg\n");
                File.WriteAllText(Path.Combine(outputDirectory, "protocol.txt"),
                    "Calibration version V1.3; KINEMATIC ideal attachment, dynamic release; no friction or deformable-body simulation.\nCALIBRATION ONLY; no policy input; known object pose used for approach.\n" +
                    "Two-sided geometric surface checks; ideal kinematic hold; not physical friction grasping.\n" +
                    "Grip frame: X across fingers, Y toward wrist, Z depth. No actual gripper visual actuation.\n" +
                    "Outcome: expected object rotation +/-90deg, footprint inside table, stable support.\n" +
                    "No robot-link collision, speed, torque or physical grasp validation.\n" +
                    "Unity=" + Application.unityVersion + "\nScene=" + gameObject.scene.name +
                    "\nInitial cube world position="+cubeStartPosition.ToString("F6")+
                    "\nInitial cube world rotation="+cubeStartRotation.ToString("F6")+
                    "\nCube collider size="+cuboidBox.size.ToString("F6")+
                    "\nCube world scale="+cuboid.transform.lossyScale.ToString("F6")+
                    "\nGrip frame local position="+gripFrame.localPosition.ToString("F6")+
                    "\nGrip frame local rotation="+gripFrame.localRotation.ToString("F6")+
                    "\nTable world position="+table.transform.position.ToString("F6")+
                    "\nTable world rotation="+table.transform.rotation.ToString("F6")+
                    "\nTable collider size="+table.size.ToString("F6")+
                    "\nTable world scale="+table.transform.lossyScale.ToString("F6")+
                    "\nInitial joints rad=" + string.Join(",", Array.ConvertAll(solver.GetCurrentJointAnglesRad(), N)));
                ready = true;
                Say("READY. Calibration only. Output: " + outputDirectory);
            }
            catch (Exception e) { Block(e.Message); }
        }

        void ValidateSetup()
        {
            if (solver == null || !solver.isActiveAndEnabled || solver.KinematicTCP == null || solver.KinematicBase == null ||
                gripFrame == null || cuboid == null || cuboidBox == null || table == null)
                throw new InvalidOperationException("Assign Solver, Grip Frame, Cuboid, Cuboid Box and Table.");
            if (gripFrame.parent != solver.KinematicTCP)
                throw new InvalidOperationException("Grip Frame must be a direct child of FrankaTCP.");
            if ((gripFrame.lossyScale-Vector3.one).sqrMagnitude>1e-8f)
                throw new InvalidOperationException("Grip Frame must have unit world scale.");
            if (cuboidBox.gameObject != cuboid.gameObject || cuboid.isKinematic || !cuboid.useGravity ||
                cuboid.constraints != RigidbodyConstraints.None || cuboidBox.isTrigger || !cuboidBox.enabled ||
                table.isTrigger || !table.enabled || !table.gameObject.activeInHierarchy || !cuboid.gameObject.activeInHierarchy)
                throw new InvalidOperationException("Cube: dynamic Rigidbody + gravity + no frozen axes + solid BoxCollider on same object. Table: enabled solid BoxCollider.");
            if (cuboid.GetComponent<Joint>() != null || Vector3.Dot(table.transform.up, Vector3.up) < .999f)
                throw new InvalidOperationException("Remove pre-existing cube joints; tabletop must be horizontal.");
            float[] sizes = { cuboidBox.transform.TransformVector(Vector3.right*cuboidBox.size.x).magnitude,
                cuboidBox.transform.TransformVector(Vector3.up*cuboidBox.size.y).magnitude,
                cuboidBox.transform.TransformVector(Vector3.forward*cuboidBox.size.z).magnitude };
            Array.Sort(sizes);
            if (Mathf.Abs(sizes[0]-.05f)>.002f || Mathf.Abs(sizes[1]-.05f)>.002f || Mathf.Abs(sizes[2]-.10f)>.002f)
                throw new InvalidOperationException("Cube world collider dimensions must be 0.05 x 0.05 x 0.10 m; check parent scales.");
            float[] positive = {openGap,graspWidth,surfaceTolerance,centerToleranceY,centerToleranceZ,alignmentToleranceDeg,
                approachHeight,liftHeight,translationSpeed,rotationSpeedDeg,angleToleranceDeg,settleSeconds,settleTimeout,
                maximumSettledSpeed,maximumSettledAngularSpeedDeg,supportTolerance,maximumHoldPositionError,maximumHoldRotationErrorDeg};
            foreach(float x in positive) if(float.IsNaN(x)||float.IsInfinity(x)||x<=0) throw new InvalidOperationException("All numeric calibration settings must be finite and positive.");
            if (expectedDirection != 1 && expectedDirection != -1) throw new InvalidOperationException("Expected Direction must be +1 or -1.");
            if (openGap<=graspWidth || surfaceTolerance>=.01f || alignmentToleranceDeg>=45 || angleToleranceDeg>=45 ||
                settleTimeout<=settleSeconds || cubeClosingAxisLocal.sqrMagnitude<.5f || referenceFaceLocal.sqrMagnitude<.5f || flipAxisInTable.sqrMagnitude<.5f)
                throw new InvalidOperationException("Invalid gap, angle, settling or axis configuration.");
            Vector3 axis=table.transform.TransformDirection(flipAxisInTable.normalized);
            if(Mathf.Abs(Vector3.Dot(axis,Up))>.01f || Mathf.Abs(Vector3.Dot(axis,cuboid.rotation*referenceFaceLocal.normalized))>.05f)
                throw new InvalidOperationException("Flip axis must be horizontal and perpendicular to the reference face normal.");
        }

        string SettingsKey() => string.Join("|",new string[] { N(openGap),N(graspWidth),N(surfaceTolerance),N(centerToleranceY),N(centerToleranceZ),N(alignmentToleranceDeg),
            N(approachHeight),N(liftHeight),N(translationSpeed),N(rotationSpeedDeg),N(angleToleranceDeg),N(settleSeconds),N(settleTimeout),N(maximumSettledSpeed),
            N(maximumSettledAngularSpeedDeg),N(supportTolerance),N(maximumHoldPositionError),N(maximumHoldRotationErrorDeg),expectedDirection.ToString(),
            cubeClosingAxisLocal.ToString("F6"),referenceFaceLocal.ToString("F6"),flipAxisInTable.ToString("F6")});

        void FixedUpdate()
        {
            if (!ready) return;
            try
            {
                if (solver.KinematicConfigurationSignature != solverSettings || SettingsKey()!=calibrationSettings ||
                    (solver.KinematicBase.position-initialBasePosition).sqrMagnitude>1e-10f ||
                    Quaternion.Angle(solver.KinematicBase.rotation,initialBaseRotation)>.01f ||
                    (solver.KinematicBase.lossyScale-initialBaseScale).sqrMagnitude>1e-10f ||
                    (gripFrame.localPosition-capturedFrameLocalPosition).sqrMagnitude>1e-10f ||
                    Quaternion.Angle(gripFrame.localRotation,capturedFrameLocalRotation)>.01f)
                    throw new InvalidOperationException("Settings or frame changed in Play. Exit Play to edit and restart.");
                if(attachRequested){attachRequested=false;CreateGraspConnection();}
                if (holding)
                {
                    if (!cuboid.isKinematic) throw new InvalidOperationException("Kinematic hold was externally disabled.");
                    peakPositionError=Mathf.Max(peakPositionError,Vector3.Distance(cuboid.position,handle.position+handle.rotation*expectedCubeLocalPosition));
                    peakRotationError=Mathf.Max(peakRotationError,Quaternion.Angle(cuboid.rotation,handle.rotation*expectedCubeLocalRotation));
                    if (peakPositionError>maximumHoldPositionError || peakRotationError>maximumHoldRotationErrorDeg)
                        throw new InvalidOperationException("Ideal grasp constraint exceeded its tracking tolerance; peak position mm="+
                            N(peakPositionError*1000.0)+"; peak rotation deg="+N(peakRotationError)+
                            "; cube world="+cuboid.position.ToString("F6")+"; handle world="+handle.position.ToString("F6"));
                    holdLogElapsed+=Time.fixedDeltaTime;
                    if(holdLogElapsed>=.5f){holdLogElapsed=0;AppendDiagnostic("HOLD peak position mm="+N(peakPositionError*1000.0)+
                        "; peak rotation deg="+N(peakRotationError));}
                }
                if (moving) AdvanceMotion();
                if(holding)
                {
                    Vector3 nextP=gripFrame.position+gripFrame.rotation*heldHandleLocalPosition;
                    Quaternion nextR=gripFrame.rotation*heldHandleLocalRotation;
                    releaseLinearVelocity=(nextP-cuboid.position)/Time.fixedDeltaTime;
                    Quaternion delta=nextR*Quaternion.Inverse(cuboid.rotation);
                    if(delta.w<0)delta=new Quaternion(-delta.x,-delta.y,-delta.z,-delta.w);
                    delta.ToAngleAxis(out float degrees,out Vector3 axis);
                    releaseAngularVelocity=degrees<.001f?Vector3.zero:axis*(degrees*Mathf.Deg2Rad/Time.fixedDeltaTime);
                    handle.MovePosition(nextP);handle.MoveRotation(nextR);
                    cuboid.MovePosition(nextP);cuboid.MoveRotation(nextR);
                }
                ReadObjectOutcome();
                if (holding && bottomAboveTable < -supportTolerance)
                    throw new InvalidOperationException("Held cube penetrates tabletop. Check grip frame / collider alignment.");
                if (awaitingSettle) ObserveReleasedCube();
            }
            catch(Exception e) { Block(e.Message); }
        }

        void AdvanceMotion()
        {
            // Integrate the command, not the current pose: sub-tolerance steps
            // otherwise cause a permanent stall when IK returns without moving.
            Vector3 p=Vector3.MoveTowards(commandedPosition,goalPosition,translationSpeed*Time.fixedDeltaTime);
            Quaternion q=Quaternion.RotateTowards(commandedRotation,goalRotation,rotationSpeedDeg*Time.fixedDeltaTime);
            commandedPosition=p;commandedRotation=q;
            Quaternion tcpQ=q*Quaternion.Inverse(gripLocalRotation);
            Vector3 tcpP=p-tcpQ*gripLocalPosition;
            solver.SolveKinematicEvaluationTarget(tcpP,tcpQ);
            if(solver.LastSolveStatus!=global::FrankaDLSController.IKSolveStatus.Converged)
                throw new InvalidOperationException("IK stopped: "+solver.LastSolveStatus+
                    "; stage="+motionName+
                    "; candidate position error mm="+N(solver.LastPositionError*1000.0)+
                    "; candidate rotation error deg="+N(solver.LastRotationErrorDeg)+
                    "; commanded TCP world="+tcpP.ToString("F6")+
                    "; actual TCP world after solver="+solver.KinematicTCP.position.ToString("F6")+
                    "; actual TCP rotation error deg="+N(Quaternion.Angle(solver.KinematicTCP.rotation,tcpQ))+
                    ". Failed candidate is rolled back; no extra IK retry.");
            if(Vector3.Distance(commandedPosition,goalPosition)<1e-6f && Quaternion.Angle(commandedRotation,goalRotation)<.01f &&
                Vector3.Distance(gripFrame.position,goalPosition)<.0015f && Quaternion.Angle(gripFrame.rotation,goalRotation)<1.1f)
            {
                moving=false;
                if(motionName=="Above cube") reachedAbove=true;
                if(motionName=="At grasp height") reachedGrip=true;
                Say(motionName+" reached. Ready for next button.");
            }
        }

        void MoveGrip(Vector3 p,Quaternion q,string name)
        {
            if(!ready || moving || awaitingSettle || attachRequested) return;
            commandedPosition=gripFrame.position;commandedRotation=gripFrame.rotation;
            goalPosition=p;goalRotation=q;motionName=name;moving=true;Say("Moving: "+name);
        }

        [ContextMenu("1 Move above cube (Play only)")]
        public void MoveAboveCube()
        {
            if(!ready || holding || moving || awaitingSettle) return;
            Vector3 x=Vector3.ProjectOnPlane(cuboid.rotation*cubeClosingAxisLocal.normalized,Up).normalized;
            if(x.sqrMagnitude<.5f){Say("Closing axis is vertical; check Cube Closing Axis Local.");return;}
            Quaternion q=Quaternion.LookRotation(Vector3.Cross(x,Up).normalized,Up);
            // Parallel jaws have two equivalent approach headings. Prefer the one
            // nearest the current frame; do not change the object flip direction.
            Quaternion alternative=Quaternion.AngleAxis(180f,Up)*q;
            if(Quaternion.Angle(gripFrame.rotation,alternative)<Quaternion.Angle(gripFrame.rotation,q))
                q=alternative;
            Say("Approach selected: turn deg="+N(Quaternion.Angle(gripFrame.rotation,q))+
                "; grip target world="+(CubeCenter+Up*approachHeight).ToString("F6"));
            reachedAbove=reachedGrip=false;
            MoveGrip(CubeCenter+Up*approachHeight,q,"Above cube");
        }

        [ContextMenu("2 Lower to grasp (Play only)")]
        public void LowerToGrasp()
        {
            if(!reachedAbove || holding) return;
            MoveGrip(CubeCenter,gripFrame.rotation,"At grasp height");
        }

        public bool CheckGeometry(out string reason)
        {
            reason="Not ready";if(!ready) return false;
            Vector3 center=gripFrame.InverseTransformPoint(CubeCenter);
            RaycastHit left,right;
            bool l=cuboidBox.Raycast(new Ray(gripFrame.position-gripFrame.right*openGap*.5f,gripFrame.right),out left,openGap);
            bool r=cuboidBox.Raycast(new Ray(gripFrame.position+gripFrame.right*openGap*.5f,-gripFrame.right),out right,openGap);
            if(!l||!r){reason="FAIL: surface rays do not hit both cube sides. Approach first or adjust Grip Frame.";return false;}
            float lx=Vector3.Dot(left.point-gripFrame.position,gripFrame.right),rx=Vector3.Dot(right.point-gripFrame.position,gripFrame.right);
            float width=rx-lx;
            bool normals=Vector3.Dot(left.normal,-gripFrame.right)>=Mathf.Cos(alignmentToleranceDeg*Mathf.Deg2Rad) &&
                Vector3.Dot(right.normal,gripFrame.right)>=Mathf.Cos(alignmentToleranceDeg*Mathf.Deg2Rad);
            bool ok=lx<0 && rx>0 && Mathf.Abs(lx+graspWidth*.5f)<=surfaceTolerance && Mathf.Abs(rx-graspWidth*.5f)<=surfaceTolerance &&
                Mathf.Abs(center.y)<=centerToleranceY && Mathf.Abs(center.z)<=centerToleranceZ && normals;
            reason=(ok?"PASS":"FAIL")+": width="+N(width*1000)+" mm; center in grip="+center.ToString("F4")+" m; aligned="+normals;
            return ok;
        }

        [ContextMenu("3 Check grasp geometry (Play only)")]
        public void DiagnoseGeometry(){CheckGeometry(out geometry);Debug.Log("[GRASP CAL] "+geometry,this);}

        [ContextMenu("4 Attach if geometry passes (Play only)")]
        public void AttachIfValid()
        {
            if(!ready||moving||holding||awaitingSettle||attachRequested) return;
            attachRequested=true;
            Say("ATTACH REQUESTED. Creating connection on next physics step.");
        }

        void CreateGraspConnection()
        {
            if(!ready||moving||holding||awaitingSettle)return;
            Physics.SyncTransforms();
            bool ok=CheckGeometry(out geometry);trial++;trialActive=true;
            graspRotation=cuboid.rotation;trialFace=graspRotation*referenceFaceLocal.normalized;
            trialAxis=table.transform.TransformDirection(flipAxisInTable.normalized);
            expectedAngle=expectedDirection*90f;peakPositionError=peakRotationError=0;
            if(!ok){ReadObjectOutcome();Finish("FAIL","geometry_rejected");return;}
            heldHandleLocalPosition=Quaternion.Inverse(gripFrame.rotation)*(cuboid.position-gripFrame.position);
            heldHandleLocalRotation=Quaternion.Inverse(gripFrame.rotation)*cuboid.rotation;
            handle.position=cuboid.position;handle.rotation=cuboid.rotation;
            expectedCubeLocalPosition=Vector3.zero;expectedCubeLocalRotation=Quaternion.identity;
            savedCollisionMode=cuboid.collisionDetectionMode;
            cuboid.collisionDetectionMode=CollisionDetectionMode.Discrete;
            cuboid.isKinematic=true;
            cuboid.collisionDetectionMode=CollisionDetectionMode.ContinuousSpeculative;
            releaseLinearVelocity=releaseAngularVelocity=Vector3.zero;
            holdLogElapsed=0;holding=true;
            AppendDiagnostic("ATTACH V1.3: KINEMATIC ideal hold, pose preserved; no force/slip evaluation. mass kg="+N(cuboid.mass));
            Say("ATTACHED V1.3: kinematic ideal hold. Cube pose preserved; no FixedJoint.");
        }

        [ContextMenu("5 Lift (Play only)")]
        public void Lift(){if(holding) MoveGrip(gripFrame.position+Up*liftHeight,gripFrame.rotation,"Lift");}

        [ContextMenu("6 Rotate expected 90 degrees (Play only)")]
        public void RotateExpected()
        {
            if(!holding||moving) return;
            ReadObjectOutcome();
            if(bottomAboveTable<.035f){Say("Lift first: cube bottom needs at least 35 mm clearance for this calibration.");return;}
            MoveGrip(gripFrame.position,Quaternion.AngleAxis(expectedAngle,trialAxis)*gripFrame.rotation,"Quarter turn");
        }

        [ContextMenu("7 Lower cube to support (Play only)")]
        public void LowerToSupport()
        {
            if(!holding||moving) return;
            ReadObjectOutcome();
            MoveGrip(gripFrame.position-Up*(bottomAboveTable-.002f),gripFrame.rotation,"2 mm above tabletop");
        }

        [ContextMenu("8 Release and evaluate (Play only)")]
        public void ReleaseAndEvaluate()
        {
            if(!ready||moving||!holding)return;
            RemoveJoint();awaitingSettle=true;elapsedRelease=stableFor=0;
            Say("RELEASED. Waiting for real cube settling; no snapping or pose reset.");
        }

        void ObserveReleasedCube()
        {
            elapsedRelease+=Time.fixedDeltaTime;
            bool supported=insideTable && bottomAboveTable>=-supportTolerance && bottomAboveTable<=supportTolerance;
            bool slow=cuboid.linearVelocity.magnitude<=maximumSettledSpeed && cuboid.angularVelocity.magnitude*Mathf.Rad2Deg<=maximumSettledAngularSpeedDeg;
            stableFor=elapsedRelease>.1f && supported && slow ? stableFor+Time.fixedDeltaTime : 0;
            if(stableFor>=settleSeconds)
            {
                bool correct=measuredPoseError<=angleToleranceDeg && Mathf.Abs(Mathf.DeltaAngle(expectedAngle,measuredSignedAngle))<=angleToleranceDeg;
                Finish(correct?"PASS":"FAIL",correct?"supported_expected_quarter_turn":"wrong_object_rotation");
            }
            else if(elapsedRelease>=settleTimeout) Finish("FAIL",insideTable?"settling_or_support_timeout":"outside_table");
        }

        void ReadObjectOutcome()
        {
            bottomAboveTable=float.PositiveInfinity;insideTable=true;
            for(int x=-1;x<=1;x+=2) for(int y=-1;y<=1;y+=2) for(int z=-1;z<=1;z+=2)
            {
                Vector3 local=cuboidBox.center+Vector3.Scale(cuboidBox.size*.5f,new Vector3(x,y,z));
                Vector3 world=cuboidBox.transform.TransformPoint(local);
                bottomAboveTable=Mathf.Min(bottomAboveTable,Vector3.Dot(world-TableTop,Up));
                Vector3 t=table.transform.InverseTransformPoint(world)-table.center;
                if(Mathf.Abs(t.x)>table.size.x*.5f || Mathf.Abs(t.z)>table.size.z*.5f) insideTable=false;
            }
            if(!trialActive) return;
            Vector3 a=Vector3.ProjectOnPlane(trialFace,trialAxis),b=Vector3.ProjectOnPlane(cuboid.rotation*referenceFaceLocal.normalized,trialAxis);
            measuredSignedAngle=Vector3.SignedAngle(a,b,trialAxis);
            measuredPoseError=Quaternion.Angle(Quaternion.AngleAxis(expectedAngle,trialAxis)*graspRotation,cuboid.rotation);
        }

        void Finish(string result,string reason)
        {
            moving=awaitingSettle=false;
            if(trialActive)
            {
                File.AppendAllText(Path.Combine(outputDirectory,"calibration_trials.csv"),DateTime.UtcNow.ToString("o")+","+trial+","+result+","+reason.Replace(',',';').Replace('\n',' ')+","+
                    N(expectedAngle)+","+N(measuredSignedAngle)+","+N(measuredPoseError)+","+N(bottomAboveTable)+","+(insideTable?1:0)+","+N(peakPositionError)+","+N(peakRotationError)+"\n");
                trialActive=false;
            }
            Say("CALIBRATION "+result+": "+reason+"; object signed angle="+N(measuredSignedAngle)+" deg; pose error="+N(measuredPoseError)+" deg.");
        }

        [ContextMenu("Reset calibration (Play only)")]
        public void ResetCalibration()
        {
            if(!ready)return;
            // Destroy is deferred. Reset is blocked while held; release first.
            if(holding){Say("Release first, then Reset after the joint is destroyed.");return;}
            if(trialActive) Finish("ABORT","manual_reset");
            attachRequested=false;moving=awaitingSettle=reachedAbove=reachedGrip=false;
            solver.ResetFrankaToInitialPose();
            cuboid.position=cubeStartPosition;cuboid.rotation=cubeStartRotation;
            cuboid.linearVelocity=Vector3.zero;cuboid.angularVelocity=Vector3.zero;
            handle.position=gripFrame.position;handle.rotation=gripFrame.rotation;
            measuredSignedAngle=measuredPoseError=0;
            Physics.SyncTransforms();Say("RESET. Initial robot and cube poses restored; no model evaluated.");
        }

        public void StopMotion(){attachRequested=false;moving=false;Say("Motion stopped. Held object remains held; Release is available.");}
        void RemoveJoint()
        {
            if(holding && cuboid!=null)
            {
                cuboid.isKinematic=false;
                cuboid.collisionDetectionMode=savedCollisionMode;
                cuboid.linearVelocity=releaseLinearVelocity;
                cuboid.angularVelocity=releaseAngularVelocity;
                cuboid.WakeUp();
            }
            holding=false;
        }
        void Block(string reason)
        {
            attachRequested=false;moving=false;
            if(trialActive)Finish("ABORT",reason);
            if(holding)RemoveJoint();
            ready=false;status="BLOCKED: "+reason;
            AppendDiagnostic(status);
            Debug.LogError("[GRASP CAL] "+status+". Exit Play, fix configuration, restart.",this);
        }
        void AppendDiagnostic(string text)
        {
            if(string.IsNullOrEmpty(outputDirectory) || !Directory.Exists(outputDirectory))return;
            try{File.AppendAllText(Path.Combine(outputDirectory,"diagnostics.txt"),
                DateTime.UtcNow.ToString("O",Inv)+" "+text+Environment.NewLine);}
            catch(Exception ex){Debug.LogWarning("[GRASP CAL] Could not write diagnostics: "+ex.Message,this);}
        }
        void Say(string text){status=text;AppendDiagnostic(text);Debug.Log("[GRASP CAL] "+text,this);}
        void OnDisable()
        {
            attachRequested=false;moving=false;
            if(trialActive)Finish("ABORT","play_stopped_or_component_disabled");
            if(holding)RemoveJoint();
            if(solver!=null)solver.EndExternalTargetReplay();
            foreach(Behaviour b in pausedFollowers)if(b!=null)b.enabled=true;
            pausedFollowers.Clear();ready=false;
        }
        void OnDestroy(){if(handle!=null)Destroy(handle.gameObject);}

        void OnGUI()
        {
            GUILayout.BeginArea(new Rect(12,12,530,540),GUI.skin.box);
            GUILayout.Label("SINGLE GRASP CALIBRATION - NOT MODEL SUCCESS RATE");
            GUILayout.Label(status);
            GUI.enabled=ready&&!moving&&!holding&&!awaitingSettle;
            if(GUILayout.Button("1  Move above cube"))MoveAboveCube();
            GUI.enabled=ready&&!moving&&!holding&&!awaitingSettle&&reachedAbove;
            if(GUILayout.Button("2  Lower to grasp height"))LowerToGrasp();
            GUI.enabled=ready&&!moving&&!awaitingSettle;
            if(GUILayout.Button("3  Check geometry (no attachment)"))DiagnoseGeometry();
            GUI.enabled=ready&&!moving&&!holding&&!awaitingSettle&&reachedGrip;
            if(GUILayout.Button("4  Attach ONLY if geometry passes"))AttachIfValid();
            GUI.enabled=ready&&!moving&&holding;
            if(GUILayout.Button("5  Lift 8 cm"))Lift();
            if(GUILayout.Button("6  Rotate expected signed 90 degrees"))RotateExpected();
            if(GUILayout.Button("7  Lower cube to tabletop"))LowerToSupport();
            if(GUILayout.Button("8  Release and evaluate actual object"))ReleaseAndEvaluate();
            GUI.enabled=ready;
            if(GUILayout.Button("STOP motion"))StopMotion();
            GUI.enabled=ready&&!holding&&!moving;
            if(GUILayout.Button("RESET robot + cube (calibration only)"))ResetCalibration();
            GUI.enabled=true;
            GUILayout.Label(geometry);
            GUILayout.Label("Object signed angle: "+measuredSignedAngle.ToString("F1")+" deg; pose error: "+measuredPoseError.ToString("F1")+" deg");
            GUILayout.Label("No policy input. Geometry rays + KINEMATIC hold. Outputs: "+outputDirectory);
            GUILayout.EndArea();
        }

        void OnDrawGizmos()
        {
            if(gripFrame==null)return;
            Gizmos.matrix=Matrix4x4.TRS(gripFrame.position,gripFrame.rotation,Vector3.one);
            Gizmos.color=Color.yellow;Gizmos.DrawWireCube(Vector3.zero,new Vector3(openGap,.025f,.04f));
            Gizmos.color=Color.cyan;
            Gizmos.DrawWireCube(Vector3.left*(graspWidth*.5f+.003f),new Vector3(.006f,.025f,.04f));
            Gizmos.DrawWireCube(Vector3.right*(graspWidth*.5f+.003f),new Vector3(.006f,.025f,.04f));
            Gizmos.color=Color.red;Gizmos.DrawLine(Vector3.zero,Vector3.right*.06f);
            Gizmos.color=Color.green;Gizmos.DrawLine(Vector3.zero,Vector3.up*.06f);
            Gizmos.color=Color.blue;Gizmos.DrawLine(Vector3.zero,Vector3.forward*.06f);
            Gizmos.matrix=Matrix4x4.identity;
        }
    }
}
