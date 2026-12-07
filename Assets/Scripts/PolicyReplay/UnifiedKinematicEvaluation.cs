using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace ARUMI.PolicyReplay
{
    // Phase-indexed kinematics, not timed dynamics or grasp/task success.
    public sealed class UnifiedKinematicEvaluation : MonoBehaviour
    {
        public global::FrankaDLSController solver;
        public TextAsset arFirst20Csv;
        public TextAsset noarFirst20Csv;
        [Tooltip("Visual delay only. Every target receives exactly one fixed-budget IK solve.")]
        [Min(0.01f)] public float secondsBetweenSamples = 0.05f;
        [Tooltip("Diagnostic threshold; unchanged between conditions.")]
        [Min(0f)] public float nearLimitDegrees = 5f;
        public bool runOnStart = false;
        [SerializeField] private string status = "Ready - enter Play and click Run AR + NoAR";
        [SerializeField] private string outputDirectory = "";

        struct Sample { public float time, phase; public int grip; public Vector3 p; public Quaternion q; }
        readonly List<Behaviour> followers = new List<Behaviour>();
        List<Sample>[] paths;
        StreamWriter samples, summaries;
        bool running;
        int condition, index, converged, nearCount;
        double posSq, rotSum, minMargin;
        float nextTime, fixedNearLimit;
        Vector3 baseP, baseScale, startP;
        Quaternion baseQ, startQ;
        double[] initialJoints, lower, upper;
        string settings;
        string Label => condition == 0 ? "AR" : "NoAR";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string N(double value) => value.ToString("R", Inv);

        void Start() { if (runOnStart) StartComparison(); }

        [ContextMenu("Run AR + NoAR (Play mode only)")]
        public void StartComparison()
        {
            if (!Application.isPlaying || running) return;
            try
            {
                if (solver == null || !solver.isActiveAndEnabled || solver.KinematicBase == null ||
                    solver.KinematicTCP == null || solver.IkTarget == null)
                    throw new InvalidOperationException("Assign an enabled Solver with valid base, TCP and target references.");
                if (arFirst20Csv == null || noarFirst20Csv == null || arFirst20Csv == noarFirst20Csv)
                    throw new InvalidOperationException("Assign two different first20 CSV assets.");
                if (!Finite(nearLimitDegrees) || nearLimitDegrees < 0 ||
                    !Finite(secondsBetweenSamples) || secondsBetweenSamples < .01f)
                    throw new InvalidOperationException("Invalid timing or near-limit setting.");
                // Block conflicting old drivers instead of silently evaluating a mixed setup.
                foreach (MonoBehaviour b in FindObjectsOfType<MonoBehaviour>())
                {
                    if (!b.isActiveAndEnabled) continue;
                    string name = b.GetType().Name;
                    if (name == "GmrTrajectoryReplay" || name == "PhysicsGripperTaskEvaluator" ||
                        name == "CuboidFlipSimulationEvaluator")
                        throw new InvalidOperationException("Disable component " + name + " before this evaluation.");
                }
                paths = new[] { Parse(arFirst20Csv), Parse(noarFirst20Csv) };
                if (Hash(arFirst20Csv.text) == Hash(noarFirst20Csv.text))
                    throw new InvalidOperationException("AR and NoAR CSV contents are identical.");
                for (int i = 0; i < paths[0].Count; i++)
                    if (Mathf.Abs(paths[0][i].phase - paths[1][i].phase) > 1e-6f)
                        throw new InvalidOperationException("CSV phase grids differ.");
                foreach (MonoBehaviour b in FindObjectsOfType<MonoBehaviour>())
                    if (b.isActiveAndEnabled && b.GetType().Name == "UMITargetFollower")
                    { followers.Add(b); b.enabled = false; }
                solver.ResetFrankaToInitialPose();
                if (!solver.JointLimitsValid) throw new InvalidOperationException(solver.JointStateMessage);
                initialJoints = solver.GetCurrentJointAnglesRad();
                lower = solver.GetJointLowerLimitsRad(); upper = solver.GetJointUpperLimitsRad();
                baseP = solver.KinematicBase.position; baseQ = solver.KinematicBase.rotation;
                baseScale = solver.KinematicBase.lossyScale;
                if ((baseScale - Vector3.one).sqrMagnitude > 1e-8f)
                    throw new InvalidOperationException("Robot base world scale must be (1,1,1) for metre trajectories.");
                startP = solver.KinematicBase.InverseTransformPoint(solver.KinematicTCP.position);
                startQ = Quaternion.Inverse(baseQ) * solver.KinematicTCP.rotation;
                settings = solver.KinematicConfigurationSignature;
                fixedNearLimit = nearLimitDegrees;
                outputDirectory = Path.Combine(Application.persistentDataPath, "KinematicEval",
                    DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N").Substring(0,6));
                Directory.CreateDirectory(outputDirectory);
                File.WriteAllText(Path.Combine(outputDirectory, "INCOMPLETE.txt"), "Run has not completed both conditions.");
                File.WriteAllText(Path.Combine(outputDirectory, "solver_initial.json"), JsonUtility.ToJson(solver, true));
                File.WriteAllText(Path.Combine(outputDirectory, "protocol.txt"),
                    "phase-indexed, one fixed-budget solve per target; failed solves roll back; no collision or dynamics evaluation\n" +
                    "Unity=" + Application.unityVersion + "\nscene=" + gameObject.scene.name +
                    "\nsettings_order=jacobianStepDeg|damping|maxJointStepDeg|postureEnabled|postureGain|posToleranceM|rotToleranceDeg|maxIterations\nsettings=" + settings +
                    "\ninitial_joints_rad=" + Join(initialJoints) + "\nbase_world_p=" + Vec(baseP) +
                    "\nbase_world_q=" + Quat(baseQ) + "\nstart_tcp_base_p=" + Vec(startP) + "\nstart_tcp_base_q=" + Quat(startQ) +
                    "\nnear_limit_deg=" + N(fixedNearLimit) + "\nAR_sha256=" + Hash(arFirst20Csv.text) +
                    "\nNoAR_sha256=" + Hash(noarFirst20Csv.text));
                samples = new StreamWriter(Path.Combine(outputDirectory, "kinematic_samples.csv"), false, Encoding.UTF8);
                samples.WriteLine("condition,sample_index,phase,source_time_s,gripper_code,status,iterations,actual_tcp_error_m,actual_rotation_error_deg,candidate_error_m,candidate_rotation_error_deg,joint_margin_deg,target_x,target_y,target_z,actual_x,actual_y,actual_z,target_qx,target_qy,target_qz,target_qw,actual_qx,actual_qy,actual_qz,actual_qw,q1_rad,q2_rad,q3_rad,q4_rad,q5_rad,q6_rad,q7_rad");
                summaries = new StreamWriter(Path.Combine(outputDirectory, "kinematic_summary.csv"), false, Encoding.UTF8);
                summaries.WriteLine("condition,sample_count,converged_count,ik_convergence_ratio,actual_tcp_rmse_m,actual_rotation_mean_deg,near_limit_count_converged,near_limit_ratio_converged,min_joint_margin_deg_converged");
                condition = 0; running = true;
                BeginCondition();
                Debug.Log("[KIN EVAL] Started. Output: " + outputDirectory, this);
            }
            catch (Exception e) { Abort(e.Message); }
        }

        void BeginCondition()
        {
            solver.ResetFrankaToInitialPose();
            double[] q = solver.GetCurrentJointAnglesRad();
            for (int j = 0; j < 7; j++)
                if (!Finite(q[j]) || Math.Abs(q[j] - initialJoints[j]) > 1e-6)
                    throw new InvalidOperationException("Initial joint reset mismatch.");
            if (Vector3.Distance(solver.KinematicBase.InverseTransformPoint(solver.KinematicTCP.position), startP) > 1e-5f ||
                Quaternion.Angle(Quaternion.Inverse(solver.KinematicBase.rotation) * solver.KinematicTCP.rotation, startQ) > .01f)
                throw new InvalidOperationException("Initial TCP reset mismatch.");
            index = converged = nearCount = 0; posSq = rotSum = 0; minMargin = double.PositiveInfinity;
            nextTime = Time.unscaledTime;
            status = Label + " 0/341";
            Debug.Log("[KIN EVAL] " + Label + " restored identical start; 341 fixed-budget targets.", this);
        }

        void Update()
        {
            if (!running || Time.unscaledTime < nextTime) return;
            try
            {
                if (solver.KinematicConfigurationSignature != settings || nearLimitDegrees != fixedNearLimit ||
                    (solver.KinematicBase.position - baseP).sqrMagnitude > 1e-10f ||
                    Quaternion.Angle(solver.KinematicBase.rotation, baseQ) > .01f ||
                    (solver.KinematicBase.lossyScale - baseScale).sqrMagnitude > 1e-10f)
                    throw new InvalidOperationException("Base or evaluation parameters changed during comparison.");
                Sample s = paths[condition][index];
                Vector3 targetP = solver.KinematicBase.TransformPoint(startP + s.p);
                Quaternion targetQ = baseQ * startQ * s.q;
                solver.SolveKinematicEvaluationTarget(targetP, targetQ);
                var code = solver.LastSolveStatus;
                if (code != global::FrankaDLSController.IKSolveStatus.Converged &&
                    code != global::FrankaDLSController.IKSolveStatus.MaxIterations)
                    throw new InvalidOperationException("Invalid evaluation: " + code + " " + solver.LastSolveMessage);
                Vector3 actualP = solver.KinematicTCP.position;
                Quaternion actualQ = solver.KinematicTCP.rotation;
                double pe = Vector3.Distance(actualP, targetP), re = Quaternion.Angle(actualQ, targetQ);
                double[] q = solver.GetCurrentJointAnglesRad();
                double margin = double.PositiveInfinity;
                for (int j = 0; j < 7; j++)
                {
                    if (!Finite(q[j])) throw new InvalidOperationException("Invalid actual joint state.");
                    margin = Math.Min(margin, Math.Min(q[j] - lower[j], upper[j] - q[j]) * 180 / Math.PI);
                }
                bool ok = code == global::FrankaDLSController.IKSolveStatus.Converged;
                if (ok) { converged++; minMargin = Math.Min(minMargin, margin); if (margin <= fixedNearLimit) nearCount++; }
                posSq += pe * pe; rotSum += re;
                samples.WriteLine(Label + "," + index + "," + N(s.phase) + "," + N(s.time) + "," + s.grip + "," + code + "," + solver.LastIterations + "," +
                    N(pe) + "," + N(re) + "," + N(solver.LastPositionError) + "," + N(solver.LastRotationErrorDeg) + "," + N(margin) + "," + Vec(targetP) + "," + Vec(actualP) + "," + Quat(targetQ) + "," + Quat(actualQ) + "," + Join(q));
                index++;
                status = Label + " " + index + "/341; converged " + converged;
                nextTime = Time.unscaledTime + Mathf.Max(.01f, secondsBetweenSamples);
                if (index == paths[condition].Count) EndCondition();
            }
            catch (Exception e) { Abort(e.Message); }
        }

        void EndCondition()
        {
            summaries.WriteLine(Label + "," + index + "," + converged + "," + N((double)converged/index) + "," +
                N(Math.Sqrt(posSq/index)) + "," + N(rotSum/index) + "," + nearCount + "," +
                (converged > 0 ? N((double)nearCount/converged) + "," + N(minMargin) : "NaN,NaN"));
            samples.Flush(); summaries.Flush();
            Debug.Log("[KIN EVAL] " + Label + " completed; convergence=" + converged + "/" + index +
                "; actual TCP RMSE=" + N(Math.Sqrt(posSq/index)) + " m", this);
            if (condition == 0) { condition = 1; BeginCondition(); return; }
            Close();
            File.Delete(Path.Combine(outputDirectory, "INCOMPLETE.txt"));
            status = "Complete - both conditions exported";
            Debug.Log("[KIN EVAL] COMPLETE. " + outputDirectory, this);
        }

        void Abort(string reason)
        {
            Close(); status = "Stopped: " + reason;
            Debug.LogError("[KIN EVAL] " + status + ". Partial files are NOT a completed comparison.", this);
        }
        void Close()
        {
            running = false;
            if (samples != null) { samples.Dispose(); samples = null; }
            if (summaries != null) { summaries.Dispose(); summaries = null; }
            if (solver != null) solver.EndExternalTargetReplay();
            foreach (Behaviour b in followers) if (b != null) b.enabled = true;
            followers.Clear();
        }
        void OnDisable() { if (running) Abort("Component disabled or Play stopped before completion"); }
        void OnGUI()
        {
            GUILayout.BeginArea(new Rect(15, 15, 450, 150), GUI.skin.box);
            GUILayout.Label("First20 unified kinematic evaluation");
            GUILayout.Label(status);
            if (!running && GUILayout.Button("Run AR + NoAR")) StartComparison();
            if (running && GUILayout.Button("Stop (incomplete)")) Abort("Stopped by user");
            GUILayout.EndArea();
        }

        static bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);
        static string Vec(Vector3 v) => N(v.x) + "," + N(v.y) + "," + N(v.z);
        static string Quat(Quaternion q) => N(q.x) + "," + N(q.y) + "," + N(q.z) + "," + N(q.w);
        static string Join(double[] a) { var s = new string[a.Length]; for (int i=0;i<a.Length;i++) s[i]=N(a[i]); return string.Join(",",s); }
        static string Hash(string text) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant(); }
        static List<Sample> Parse(TextAsset asset)
        {
            var result = new List<Sample>();
            using (var reader = new StringReader(asset.text.TrimStart('\uFEFF')))
            {
                string first = reader.ReadLine();
                if (first == null) throw new FormatException("Empty CSV: " + asset.name);
                string[] header = first.Split(',');
                var cols = new Dictionary<string,int>();
                for(int i=0;i<header.Length;i++) cols.Add(header[i].Trim(),i);
                string line;
                while((line=reader.ReadLine()) != null)
                {
                    if(string.IsNullOrWhiteSpace(line)) continue;
                    string[] cells=line.Split(',');
                    Func<string,float> read = key => {
                        float v=float.Parse(cells[cols[key]], Inv);
                        if(!Finite(v)) throw new FormatException("Non-finite CSV value"); return v; };
                    var s=new Sample { time=read("time_s"), phase=read("phase"), grip=(int)read("gripper_code"),
                        p=new Vector3(read("relative_px_m"),read("relative_py_m"),read("relative_pz_m")),
                        q=new Quaternion(read("relative_qx"),read("relative_qy"),read("relative_qz"),read("relative_qw")) };
                    float norm=Mathf.Sqrt(s.q.x*s.q.x+s.q.y*s.q.y+s.q.z*s.q.z+s.q.w*s.q.w);
                    if(Mathf.Abs(norm-1)>.001f || s.p.magnitude>.8f || s.grip<0 || s.grip>2)
                        throw new FormatException("CSV quaternion, distance or gripper validation failed");
                    s.q=Quaternion.Normalize(s.q);
                    if(result.Count>0 && (s.time<=result[result.Count-1].time || s.phase<=result[result.Count-1].phase))
                        throw new FormatException("CSV time/phase must increase");
                    result.Add(s);
                }
            }
            if(result.Count!=341 || result[0].p.magnitude>1e-5f || Quaternion.Angle(result[0].q,Quaternion.identity)>.01f ||
                Mathf.Abs(result[0].time)>1e-5f || Mathf.Abs(result[0].phase)>1e-5f || Mathf.Abs(result[340].phase-1)>1e-5f)
                throw new FormatException("Expected 341 samples with identity start and phase 0..1");
            int transitions=0;
            for(int i=1;i<result.Count;i++) if(result[i].grip!=result[i-1].grip) transitions++;
            if(transitions!=16) throw new FormatException("Expected 16 gripper transitions");
            return result;
        }
    }
}
