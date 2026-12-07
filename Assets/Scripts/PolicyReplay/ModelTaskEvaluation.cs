using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace ARUMI.PolicyReplay
{
    // Phase-indexed trajectory evaluation. Ideal attachment; dynamic free object.
    // No online correction, pose snapping, force grasp, or robot collision evaluation.
    public sealed class ModelTaskEvaluation : MonoBehaviour
    {
        public global::FrankaDLSController solver;
        public Transform gripFrame;
        public Rigidbody cuboid;
        public BoxCollider cuboidBox, table;
        public TextAsset arCsv, noarCsv;
        public float openGap=.08f, graspWidth=.05f, surfaceTolerance=.003f;
        public float centerToleranceY=.012f, centerToleranceZ=.020f, alignmentToleranceDeg=10;
        public Vector3 flipAxisInTable=Vector3.forward, referenceFaceLocal=Vector3.up;
        public int firstDirection=1;
        public float angleToleranceDeg=20, supportTolerance=.006f;
        public float settleSeconds=.5f, settleTimeout=5, maximumSettledSpeed=.015f, maximumSettledAngularSpeedDeg=5;
        [Tooltip("Fixed physics steps per CSV sample. Phase-indexed; not source-time replay.")]
        public int physicsStepsPerSample=2;
        [Tooltip("Exploratory robustness grid: same nine table-plane offsets for both models.")]
        public float gridSpacing=.005f;
        [SerializeField] string status="Ready: run nominal comparison first", outputDirectory="";
        struct Sample {public float t; public int grip; public Vector3 p; public Quaternion q;}
        List<Sample>[] paths;
        StreamWriter trace, trials, steps;
        bool running, holding, pending, prefix, allIk, grid, baselineCaptured, nominalFirstGraspsVerified;
        int condition, caseIndex, sampleIndex, tick, closeCount, releaseCount, prefixCount, priorGrip;
        int[] wins=new int[2], counts=new int[2], firstGraspWins=new int[2];
        int[,] cumulative=new int[2,8];
        bool firstGrasp;
        string graspReason, firstFailure;
        float settleElapsed, stableFor, endElapsed, bottom, unwrapped, previousAngle, graspAngle;
        bool inside;
        Vector3 initialCubeP, initialTcpP, localHoldP, baseP, tableP, frameP, releaseV, releaseW;
        Quaternion initialCubeQ, initialTcpQ, localHoldQ, baseQ, tableQ, frameQ;
        Vector3 axis, initialFace, baseScale, tableScale, cubeScale;
        CollisionDetectionMode cubeMode;
        string signature, sceneSignature;
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        static string N(double x)=>x.ToString("R",Inv);
        static string V(Vector3 x)=>N(x.x)+","+N(x.y)+","+N(x.z);
        static string Q(Quaternion x)=>N(x.x)+","+N(x.y)+","+N(x.z)+","+N(x.w);
        string Label=>condition==0?"AR":"NoAR";
        Vector3 Up=>table.transform.up;
        Vector3 Top=>table.transform.TransformPoint(table.center+Vector3.up*table.size.y*.5f);
        Vector3 Offset=>!grid?Vector3.zero:table.transform.right*((caseIndex%3-1)*gridSpacing)+table.transform.forward*((caseIndex/3-1)*gridSpacing);
        readonly List<Behaviour> paused=new List<Behaviour>();
        string Settings()=>string.Join("|",new[]{N(openGap),N(graspWidth),N(surfaceTolerance),N(centerToleranceY),N(centerToleranceZ),N(alignmentToleranceDeg),V(flipAxisInTable),V(referenceFaceLocal),firstDirection.ToString(),N(angleToleranceDeg),N(supportTolerance),N(settleSeconds),N(settleTimeout),N(maximumSettledSpeed),N(maximumSettledAngularSpeedDeg),physicsStepsPerSample.ToString(),N(gridSpacing),N(Time.fixedDeltaTime),V(cuboidBox.center),V(cuboidBox.size),V(table.center),V(table.size),N(cuboid.mass)});

        public void RunNominal()=>Begin(false);
        public void RunGrid()=>Begin(true);
        void Begin(bool useGrid)
        {
            if(!Application.isPlaying||running)return;
            if(useGrid&&!nominalFirstGraspsVerified){Say("Run nominal first. Both first grasps must be accepted before grid evaluation.");return;}
            try
            {
                Validate(); paths=new[]{Parse(arCsv),Parse(noarCsv)};
                if(Hash(arCsv.text)==Hash(noarCsv.text))throw new Exception("AR and NoAR CSV are identical.");
                foreach(MonoBehaviour b in FindObjectsOfType<MonoBehaviour>())
                {
                    if(!b.isActiveAndEnabled||b==this)continue;
                    string n=b.GetType().Name;
                    if(n=="SingleGraspCalibration"||n=="UnifiedKinematicEvaluation"||n=="GmrTrajectoryReplay"||n=="PhysicsGripperTaskEvaluator"||n=="CuboidFlipSimulationEvaluator")throw new Exception("Disable competing driver: "+n);
                    if(n=="UMITargetFollower"){paused.Add(b);b.enabled=false;}
                }
                solver.ResetFrankaToInitialPose();
                initialTcpP=solver.KinematicTCP.position;initialTcpQ=solver.KinematicTCP.rotation;
                if(!baselineCaptured){initialCubeP=cuboid.position;initialCubeQ=cuboid.rotation;baselineCaptured=true;}
                baseP=solver.KinematicBase.position;baseQ=solver.KinematicBase.rotation;baseScale=solver.KinematicBase.lossyScale;
                tableP=table.transform.position;tableQ=table.transform.rotation;tableScale=table.transform.lossyScale;
                cubeScale=cuboid.transform.lossyScale;frameP=gripFrame.localPosition;frameQ=gripFrame.localRotation;
                axis=table.transform.TransformDirection(flipAxisInTable.normalized);initialFace=initialCubeQ*referenceFaceLocal.normalized;
                if(Mathf.Abs(Vector3.Dot(axis,Up))>.01f||Mathf.Abs(Vector3.Dot(axis,initialFace))>.05f)throw new Exception("Flip axis must be horizontal and perpendicular to initial reference face.");
                cubeMode=cuboid.collisionDetectionMode;signature=solver.KinematicConfigurationSignature;sceneSignature=Settings();
                grid=useGrid;condition=caseIndex=0;wins=new int[2];counts=new int[2];firstGraspWins=new int[2];cumulative=new int[2,8];
                outputDirectory=Path.Combine(Application.persistentDataPath,"ModelTaskEval",DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff")+"_"+Guid.NewGuid().ToString("N").Substring(0,6));
                Directory.CreateDirectory(outputDirectory);
                File.WriteAllText(Path.Combine(outputDirectory,"INCOMPLETE.txt"),"Incomplete comparison: do not report as completed batch.");
                File.WriteAllText(Path.Combine(outputDirectory,"settings.json"),JsonUtility.ToJson(this,true));
                File.WriteAllText(Path.Combine(outputDirectory,"solver_settings.json"),JsonUtility.ToJson(solver,true));
                File.WriteAllText(Path.Combine(outputDirectory,"protocol.txt"),
                    "V1 phase-indexed geometric-gate ideal-grasp evaluation; NOT physical friction grasp or real-robot success.\n"+
                    "CSV code 0 initial open; 1 close; 2 release. Strict one-shot gate at close transition, no retries.\n"+
                    "Mapping identical to UnifiedKinematicEvaluation: p=startTCPworld + baseRotation*CSVrelativeP; q=startTCPworldQ*CSVrelativeQ.\n"+
                    "No per-model registration, no auto approach, no object snapping, no online corrections.\n"+
                    "One fixed-budget IK solve per CSV sample; failed solve terminates task as FAIL.\n"+
                    "Each sample lasts physicsStepsPerSample*fixedDeltaTime; source timestamps logged only. Not real-time dynamics.\n"+
                    "At release object becomes dynamic. No extra wait inserted between segments. Support must settle before next close (or within timeout after final trajectory).\n"+
                    "Substep requires accepted grasp, correct signed increment, correct cumulative face rotation, supported stable release. Full task requires all eight in order.\n"+
                    "Grid is exploratory paired robustness, not independent human trials or generalization estimate. Nominal is one rollout per model.\n"+
                    "Mode="+(grid?"grid9":"nominal")+"\nbaseP="+V(baseP)+"\nbaseQ="+Q(baseQ)+"\nstartTCP="+V(initialTcpP)+"\nstartTCPQ="+Q(initialTcpQ)+"\ncubeP="+V(initialCubeP)+"\ncubeQ="+Q(initialCubeQ)+"\naxis="+V(axis)+"\nfixedDeltaTime="+N(Time.fixedDeltaTime)+"\nsettings="+sceneSignature+"\nAR_sha256="+Hash(arCsv.text)+"\nNoAR_sha256="+Hash(noarCsv.text));
                trace=Writer("samples.csv","condition,case_id,sample,source_time_s,gripper_code,ik_status,target_x,target_y,target_z,grip_x,grip_y,grip_z,cube_x,cube_y,cube_z,center_grip_x,center_grip_y,center_grip_z,holding,unwrapped_angle_deg,bottom_m,cube_qx,cube_qy,cube_qz,cube_qw,grip_qx,grip_qy,grip_qz,grip_qw");
                steps=Writer("substeps.csv","condition,case_id,substep,grasp_accepted,result,reason,expected_increment_deg,actual_increment_deg,expected_cumulative_deg,actual_cumulative_deg,pose_error_deg,bottom_m,inside_table,cumulative_success");
                trials=Writer("trials.csv","condition,case_id,offset_world_x,offset_world_y,offset_world_z,result,first_failure,first_grasp_accepted,successful_prefix,out_of_substeps,ik_all_converged");
                running=true;StartCase();Say("OUTPUT: "+outputDirectory);
            }
            catch(Exception e){Abort(e.Message);}
        }
        StreamWriter Writer(string name,string header){var w=new StreamWriter(Path.Combine(outputDirectory,name),false,Encoding.UTF8);w.WriteLine(header);return w;}
        void Validate()
        {
            if(solver==null||!solver.isActiveAndEnabled||solver.KinematicTCP==null||solver.KinematicBase==null||solver.IkTarget==null||gripFrame==null||cuboid==null||cuboidBox==null||table==null||arCsv==null||noarCsv==null)throw new Exception("Missing references. Run editor setup.");
            if(gripFrame.parent!=solver.KinematicTCP||(gripFrame.lossyScale-Vector3.one).sqrMagnitude>1e-8f||(solver.KinematicBase.lossyScale-Vector3.one).sqrMagnitude>1e-8f)throw new Exception("Invalid frame parent or non-unit robot/frame scale.");
            if(cuboid.isKinematic||!cuboid.useGravity||cuboid.constraints!=RigidbodyConstraints.None||cuboid.GetComponent<Joint>()!=null||cuboidBox.gameObject!=cuboid.gameObject||cuboidBox.isTrigger||!cuboidBox.enabled||!table.enabled||table.isTrigger||!cuboid.gameObject.activeInHierarchy||!table.gameObject.activeInHierarchy)throw new Exception("Invalid cube/table physics configuration.");
            if(Vector3.Dot(Up,Vector3.up)<.999f||Mathf.Abs(firstDirection)!=1||physicsStepsPerSample<1||physicsStepsPerSample>10||angleToleranceDeg<=0||angleToleranceDeg>=45||settleTimeout<=settleSeconds||settleSeconds<=0||gridSpacing<0)throw new Exception("Invalid evaluation settings.");
            foreach(float f in new[]{openGap,graspWidth,surfaceTolerance,centerToleranceY,centerToleranceZ,alignmentToleranceDeg,supportTolerance,maximumSettledSpeed,maximumSettledAngularSpeedDeg})if(float.IsNaN(f)||float.IsInfinity(f)||f<=0)throw new Exception("Invalid threshold.");
            foreach(Collider c in FindObjectsOfType<Collider>())
                if(c.enabled&&!c.isTrigger&&(c.name=="IKTargetMarker"||c.name=="TCPMarker"||c.name=="UMITCPMarker"))throw new Exception("Disable marker collider: "+c.name);
        }
        void StartCase()
        {
            holding=pending=false;solver.ResetFrankaToInitialPose();
            cuboid.isKinematic=false;cuboid.collisionDetectionMode=cubeMode;
            cuboid.position=initialCubeP+Offset;cuboid.rotation=initialCubeQ;cuboid.linearVelocity=Vector3.zero;cuboid.angularVelocity=Vector3.zero;cuboid.WakeUp();
            Physics.SyncTransforms();
            sampleIndex=closeCount=releaseCount=prefixCount=priorGrip=0;tick=-25;
            allIk=prefix=true;firstGrasp=false;firstFailure="";graspReason="not_attempted";
            unwrapped=previousAngle=graspAngle=settleElapsed=stableFor=endElapsed=0;
            Say(Label+" case "+(caseIndex+1)+" reset; offset m="+Offset.ToString("F4"));
        }
        void FixedUpdate()
        {
            if(!running)return;
            try
            {
                if(signature!=solver.KinematicConfigurationSignature||sceneSignature!=Settings()||Vector3.Distance(baseP,solver.KinematicBase.position)>1e-5f||Quaternion.Angle(baseQ,solver.KinematicBase.rotation)>.01f||Vector3.Distance(tableP,table.transform.position)>1e-5f||Quaternion.Angle(tableQ,table.transform.rotation)>.01f||Vector3.Distance(frameP,gripFrame.localPosition)>1e-6f||Quaternion.Angle(frameQ,gripFrame.localRotation)>.01f||Vector3.Distance(baseScale,solver.KinematicBase.lossyScale)>1e-6f||Vector3.Distance(tableScale,table.transform.lossyScale)>1e-6f||Vector3.Distance(cubeScale,cuboid.transform.lossyScale)>1e-6f)throw new Exception("Evaluation configuration changed during batch.");
                ReadOutcome();
                if(tick<0){tick++;return;}
                if(pending)
                {
                    settleElapsed+=Time.fixedDeltaTime;
                    bool slow=cuboid.linearVelocity.magnitude<=maximumSettledSpeed&&cuboid.angularVelocity.magnitude*Mathf.Rad2Deg<=maximumSettledAngularSpeedDeg;
                    stableFor=inside&&Mathf.Abs(bottom)<=supportTolerance&&slow?stableFor+Time.fixedDeltaTime:0;
                    if(stableFor>=settleSeconds)FinishStep(null);
                }
                if(holding&&bottom < -supportTolerance){FailCase("held_object_table_penetration");return;}
                if(sampleIndex>=paths[condition].Count)
                {
                    endElapsed+=Time.fixedDeltaTime;
                    if(!pending){EndCase();return;}
                    if(endElapsed>=settleTimeout){FinishStep("settling_or_support_timeout");EndCase();}return;
                }
                if(tick++%physicsStepsPerSample!=0)return;
                Sample s=paths[condition][sampleIndex];
                Vector3 tp=initialTcpP+baseQ*s.p;Quaternion tq=initialTcpQ*s.q;
                solver.SolveKinematicEvaluationTarget(tp,tq);
                if(solver.LastSolveStatus!=global::FrankaDLSController.IKSolveStatus.Converged)
                {
                    if(solver.LastSolveStatus!=global::FrankaDLSController.IKSolveStatus.MaxIterations)throw new Exception("Solver invalid: "+solver.LastSolveMessage);
                    allIk=false;FailCase("ik_max_iterations_at_"+sampleIndex);return;
                }
                Physics.SyncTransforms();
                if(holding)
                {
                    Vector3 p=gripFrame.position+gripFrame.rotation*localHoldP;Quaternion q=gripFrame.rotation*localHoldQ;
                    releaseV=(p-cuboid.position)/(physicsStepsPerSample*Time.fixedDeltaTime);
                    Quaternion dq=q*Quaternion.Inverse(cuboid.rotation);if(dq.w<0)dq=new Quaternion(-dq.x,-dq.y,-dq.z,-dq.w);
                    dq.ToAngleAxis(out float a,out Vector3 ax);releaseW=a<.001f?Vector3.zero:ax*a*Mathf.Deg2Rad/(physicsStepsPerSample*Time.fixedDeltaTime);
                    // Explicit ideal pose transport, preserving captured relative pose.
                    cuboid.position=p;cuboid.rotation=q;Physics.SyncTransforms();ReadOutcome();
                    if(bottom < -supportTolerance){FailCase("held_object_table_penetration");return;}
                }
                if(s.grip!=priorGrip)
                {
                    if(s.grip==1)
                    {
                        if(pending)FinishStep("not_settled_before_next_close");
                        closeCount++;graspAngle=unwrapped;
                        bool accepted=Geometry(out graspReason);
                        if(closeCount==1)firstGrasp=accepted;
                        Say(Label+" close "+closeCount+": "+graspReason);
                        if(accepted)
                        {
                            localHoldP=Quaternion.Inverse(gripFrame.rotation)*(cuboid.position-gripFrame.position);localHoldQ=Quaternion.Inverse(gripFrame.rotation)*cuboid.rotation;
                            cuboid.collisionDetectionMode=CollisionDetectionMode.Discrete;cuboid.isKinematic=true;holding=true;releaseV=releaseW=Vector3.zero;
                        }
                    }
                    else if(s.grip==2)
                    {
                        bool accepted=holding;Release();releaseCount++;pending=true;settleElapsed=stableFor=0;
                        lastAccepted=accepted;
                        if(!accepted)FinishStep("grasp_rejected");
                    }
                    priorGrip=s.grip;
                }
                trace.WriteLine(Label+","+(caseIndex+1)+","+sampleIndex+","+N(s.t)+","+s.grip+","+solver.LastSolveStatus+","+V(tp)+","+V(gripFrame.position)+","+V(cuboid.position)+","+V(gripFrame.InverseTransformPoint(cuboidBox.transform.TransformPoint(cuboidBox.center)))+","+(holding?1:0)+","+N(unwrapped)+","+N(bottom)+","+Q(cuboid.rotation)+","+Q(gripFrame.rotation));
                sampleIndex++;
                status=Label+" case "+(caseIndex+1)+" sample "+sampleIndex+"/341; prefix "+prefixCount+"/8";
            }
            catch(Exception e){Abort(e.Message);}
        }
        bool lastAccepted;
        bool Geometry(out string reason)
        {
            Vector3 c=gripFrame.InverseTransformPoint(cuboidBox.transform.TransformPoint(cuboidBox.center));
            bool l=cuboidBox.Raycast(new Ray(gripFrame.position-gripFrame.right*openGap*.5f,gripFrame.right),out RaycastHit lh,openGap);
            bool r=cuboidBox.Raycast(new Ray(gripFrame.position+gripFrame.right*openGap*.5f,-gripFrame.right),out RaycastHit rh,openGap);
            if(!l||!r){reason="REJECT rays_miss; center_in_grip_m="+c.ToString("F4");return false;}
            float lx=Vector3.Dot(lh.point-gripFrame.position,gripFrame.right),rx=Vector3.Dot(rh.point-gripFrame.position,gripFrame.right);
            bool aligned=Vector3.Dot(lh.normal,-gripFrame.right)>=Mathf.Cos(alignmentToleranceDeg*Mathf.Deg2Rad)&&Vector3.Dot(rh.normal,gripFrame.right)>=Mathf.Cos(alignmentToleranceDeg*Mathf.Deg2Rad);
            bool ok=lx<0&&rx>0&&Mathf.Abs(lx+graspWidth*.5f)<=surfaceTolerance&&Mathf.Abs(rx-graspWidth*.5f)<=surfaceTolerance&&Mathf.Abs(c.y)<=centerToleranceY&&Mathf.Abs(c.z)<=centerToleranceZ&&aligned;
            reason=(ok?"ACCEPT":"REJECT")+" width_mm="+N((rx-lx)*1000)+"; center_in_grip_m="+c.ToString("F4")+"; aligned="+aligned;return ok;
        }
        void ReadOutcome()
        {
            bottom=float.PositiveInfinity;inside=true;
            for(int x=-1;x<=1;x+=2)for(int y=-1;y<=1;y+=2)for(int z=-1;z<=1;z+=2)
            {
                Vector3 p=cuboidBox.transform.TransformPoint(cuboidBox.center+Vector3.Scale(cuboidBox.size*.5f,new Vector3(x,y,z)));
                bottom=Mathf.Min(bottom,Vector3.Dot(p-Top,Up));Vector3 t=table.transform.InverseTransformPoint(p)-table.center;
                if(Mathf.Abs(t.x)>table.size.x*.5f||Mathf.Abs(t.z)>table.size.z*.5f)inside=false;
            }
            Vector3 f=Vector3.ProjectOnPlane(cuboid.rotation*referenceFaceLocal.normalized,axis);
            if(f.sqrMagnitude<1e-8f)return;
            float angle=Vector3.SignedAngle(initialFace,f,axis);unwrapped+=Mathf.DeltaAngle(previousAngle,angle);previousAngle=angle;
        }
        void FinishStep(string failure)
        {
            int k=releaseCount;float increment=(k<=4?90:-90)*firstDirection;
            float target=(k<=4?k:8-k)*90*firstDirection;
            float err=Quaternion.Angle(Quaternion.AngleAxis(target,axis)*initialCubeQ,cuboid.rotation);
            if(failure==null && (Mathf.Abs(unwrapped-graspAngle-increment)>angleToleranceDeg||Mathf.Abs(unwrapped-target)>angleToleranceDeg||err>angleToleranceDeg))failure="wrong_object_rotation";
            bool ok=failure==null&&lastAccepted;
            if(!ok&&firstFailure=="")firstFailure="substep_"+k+"_"+(failure??"grasp_rejected");
            prefix=prefix&&ok;if(prefix)prefixCount=k;
            steps.WriteLine(Label+","+(caseIndex+1)+","+k+","+(lastAccepted?1:0)+","+(ok?"PASS":"FAIL")+","+(failure??"supported_expected_rotation")+","+N(increment)+","+N(unwrapped-graspAngle)+","+N(target)+","+N(unwrapped)+","+N(err)+","+N(bottom)+","+(inside?1:0)+","+(prefix?1:0));steps.Flush();
            Say(Label+" substep "+k+" "+(ok?"PASS":"FAIL")+": "+(failure??"supported_expected_rotation"));pending=false;
        }
        void Release(){if(holding){cuboid.isKinematic=false;cuboid.collisionDetectionMode=cubeMode;cuboid.linearVelocity=releaseV;cuboid.angularVelocity=releaseW;cuboid.WakeUp();}holding=false;}
        void FailCase(string reason){if(firstFailure=="")firstFailure=reason;prefix=false;pending=false;Release();EndCase();}
        void EndCase()
        {
            bool ok=prefix&&prefixCount==8&&closeCount==8&&releaseCount==8&&allIk;
            if(!ok&&firstFailure=="")firstFailure="incomplete_event_sequence";
            trials.WriteLine(Label+","+(caseIndex+1)+","+V(Offset)+","+(ok?"PASS":"FAIL")+","+(ok?"none":firstFailure)+","+(firstGrasp?1:0)+","+prefixCount+",8,"+(allIk?1:0));trials.Flush();trace.Flush();
            counts[condition]++;if(ok)wins[condition]++;if(firstGrasp)firstGraspWins[condition]++;
            for(int i=0;i<prefixCount;i++)cumulative[condition,i]++;
            Say(Label+" CASE "+(caseIndex+1)+" "+(ok?"PASS":"FAIL")+"; prefix="+prefixCount+"/8; "+firstFailure);
            Release();condition++;
            if(condition==2){condition=0;caseIndex++;}
            if(caseIndex<(grid?9:1)){StartCase();return;}
            using(var w=Writer("summary.csv","condition,test_set,n_rollouts,full_task_successes,full_task_success_rate,first_grasp_successes,first_grasp_rate,cumulative_step1,cumulative_step2,cumulative_step3,cumulative_step4,cumulative_step5,cumulative_step6,cumulative_step7,cumulative_step8"))
                for(int c=0;c<2;c++){string row=(c==0?"AR":"NoAR")+","+(grid?"exploratory_grid9":"nominal_single")+","+counts[c]+","+wins[c]+","+N((double)wins[c]/counts[c])+","+firstGraspWins[c]+","+N((double)firstGraspWins[c]/counts[c]);for(int k=0;k<8;k++)row+=","+N((double)cumulative[c,k]/counts[c]);w.WriteLine(row);}
            if(!grid)nominalFirstGraspsVerified=firstGraspWins[0]==1&&firstGraspWins[1]==1;
            if(!nominalFirstGraspsVerified)File.WriteAllText(Path.Combine(outputDirectory,"LAYOUT_CHECK_REQUIRED.txt"),"At least one nominal first grasp was rejected. Check frame registration and layout before interpreting model differences. Do not tune each condition separately.");
            File.Delete(Path.Combine(outputDirectory,"INCOMPLETE.txt"));Close();Say("COMPLETE. AR="+wins[0]+"/"+counts[0]+"; NoAR="+wins[1]+"/"+counts[1]+". Output: "+outputDirectory);
        }
        public void Stop()=>Abort("manual_stop");
        void Abort(string why){Close();status="ABORT: "+why;Debug.LogError("[MODEL TASK] "+status+"; partial batch is not a completed success-rate comparison.",this);}
        void Close(){running=false;Release();trace?.Dispose();steps?.Dispose();trials?.Dispose();trace=steps=trials=null;if(solver!=null)solver.EndExternalTargetReplay();foreach(Behaviour b in paused)if(b!=null)b.enabled=true;paused.Clear();}
        void OnDisable(){if(running)Abort("disabled_or_play_stopped");}
        void Say(string s){status=s;Debug.Log("[MODEL TASK] "+s,this);}
        void OnGUI(){GUILayout.BeginArea(new Rect(15,15,620,180),GUI.skin.box);GUILayout.Label("First20 model task evaluation - ideal grasp / phase-indexed");GUILayout.Label(status);if(!running){if(GUILayout.Button("1  Run nominal AR + NoAR"))RunNominal();GUI.enabled=nominalFirstGraspsVerified;if(GUILayout.Button("2  Run exploratory 9-position grid (18 rollouts)"))RunGrid();GUI.enabled=true;if(!nominalFirstGraspsVerified)GUILayout.Label("Grid locked until both nominal first grasps are accepted.");}else if(GUILayout.Button("Stop (incomplete batch)"))Stop();GUILayout.EndArea();}
        static string Hash(string t){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(t))).Replace("-","").ToLowerInvariant();}
        static List<Sample> Parse(TextAsset a)
        {
            var list=new List<Sample>();using(var r=new StringReader(a.text.TrimStart('\uFEFF')))
            {
                var map=new Dictionary<string,int>();string first=r.ReadLine();if(first==null)throw new Exception("Empty CSV");string[] h=first.Split(',');for(int i=0;i<h.Length;i++)map.Add(h[i].Trim(),i);
                string line;while((line=r.ReadLine())!=null){if(string.IsNullOrWhiteSpace(line))continue;string[] c=line.Split(',');Func<string,float> f=k=>{float x=float.Parse(c[map[k]],Inv);if(float.IsNaN(x)||float.IsInfinity(x))throw new Exception("Non-finite CSV");return x;};float g=f("gripper_code");if(g!=(int)g||g<0||g>2)throw new Exception("Invalid gripper code");var s=new Sample{t=f("time_s"),grip=(int)g,p=new Vector3(f("relative_px_m"),f("relative_py_m"),f("relative_pz_m")),q=new Quaternion(f("relative_qx"),f("relative_qy"),f("relative_qz"),f("relative_qw"))};float n=Mathf.Sqrt(s.q.x*s.q.x+s.q.y*s.q.y+s.q.z*s.q.z+s.q.w*s.q.w);if(Mathf.Abs(n-1)>.001f||s.p.magnitude>.8f)throw new Exception("Invalid CSV pose");s.q=Quaternion.Normalize(s.q);if(list.Count>0&&s.t<=list[list.Count-1].t)throw new Exception("CSV time not increasing");list.Add(s);}
            }
            if(list.Count!=341||list[0].grip!=0||list[0].p.magnitude>1e-5f||Quaternion.Angle(list[0].q,Quaternion.identity)>.01f)throw new Exception("Expected first20 341-sample identity-start trajectory.");
            int transitions=0,prev=0;for(int i=1;i<list.Count;i++)if(list[i].grip!=prev){transitions++;int expected=transitions%2==1?1:2;if(list[i].grip!=expected)throw new Exception("Expected alternating close/release");prev=list[i].grip;}if(transitions!=16)throw new Exception("Expected eight close/release pairs");return list;
        }
    }
}
