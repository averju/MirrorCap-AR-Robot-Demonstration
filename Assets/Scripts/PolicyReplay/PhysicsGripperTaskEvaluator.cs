using System;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace ARUMI.PolicyReplay
{
    /// <summary>
    /// Contact-based experimental Unity grasp evaluator. Does not attach the cube.
    /// Virtual kinematic pads push a dynamic Rigidbody through collider contacts.
    /// </summary>
    public sealed class PhysicsGripperTaskEvaluator : MonoBehaviour
    {
        [Header("Scene references")]
        [Tooltip("Assign this for direct trajectory.csv replay. Leave GMR Replay empty.")]
        [SerializeField] private RawTrialTrajectoryReplay rawReplay;
        [Tooltip("Legacy learned-trajectory source. Leave empty when Raw Replay is assigned.")]
        [SerializeField] private GmrTrajectoryReplay replay;
        [SerializeField] private FrankaDLSController solver;
        [SerializeField] private Transform frankaTcp;
        [SerializeField] private Rigidbody cuboid;
        [SerializeField] private BoxCollider table;
        [SerializeField] private string condition = "AR";

        [Header("Per-trial cube initialization")]
        [Tooltip("Initialise the cube from this raw trial's first grasp pose.")]
        [SerializeField] private bool initialiseCubeFromRawFirstGrasp = true;
        [Tooltip("Cube centre relative to the recorded first-grasp IK target. " +
                 "The default was calibrated from T001 and the supplied scene.")]
        [SerializeField] private Vector3 cubeCenterFromFirstGraspLocal =
            new Vector3(-0.001047f, 0.003205f, -0.023281f);
        [Tooltip("Cube rotation relative to the recorded first-grasp IK target. " +
                 "Do not set this to zero unless the cube and TCP coordinate axes match.")]
        [SerializeField] private Vector3 cubeRotationFromFirstGraspEuler =
            new Vector3(-116.420f, -5.011f, 2.472f);

        [Header("Grip geometry in FrankaTCP local coordinates")]
        [Tooltip("Inspect the finger geometry before finalising this offset.")]
        [SerializeField] private Vector3 gripCenterOffset = new Vector3(0f, 0f, -0.02f);
        [SerializeField] private Vector3 gripClosingAxis = Vector3.right;
        [Tooltip("Box size: closing-direction thickness, height, finger length (TCP axes).")]
        [SerializeField] private Vector3 padSize = new Vector3(0.012f, 0.018f, 0.05f);
        [SerializeField, Range(0.05f, 0.12f)] private float openWidthM = 0.08f;
        [Tooltip("The cuboid's short side is 0.05m. Slight over-closure is a contact target, not calibrated grip force.")]
        [SerializeField, Range(0.03f, 0.08f)] private float closedWidthM = 0.048f;
        [SerializeField, Range(0.01f, 0.5f)] private float closingSpeedMPerSecond = 0.12f;
        [SerializeField, Range(0f, 2f)] private float staticAndDynamicFriction = 0.9f;
        [SerializeField] private bool showProxyPads = true;

        [Header("Task rules (same for AR and NoAR)")]
        [SerializeField] private Vector3 flipAxisInTable = Vector3.forward;
        [SerializeField] private Vector3 markedFaceInCube = Vector3.up;
        [SerializeField, Range(5f, 120f)] private float minimumSignedFlipAngleDeg = 40f;
        [SerializeField, Range(0f, 0.15f)] private float minimumLiftAboveTableM = 0.01f;
        [SerializeField, Range(0.02f, 0.2f)] private float maximumCubeToGripDistanceM = 0.095f;
        [SerializeField, Range(0f, 0.1f)] private float tableEdgeAllowanceM = 0.015f;
        [SerializeField, Range(0f, 0.1f)] private float maximumBottomAboveTableM = 0.05f;
        [SerializeField, Range(0f, 1f)] private float maximumSettledSpeedMps = 0.15f;
        [SerializeField, Range(0.05f, 3f)] private float settleSeconds = 0.5f;

        private Rigidbody[] pads;
        private PhysicsPadContact[] contacts;
        private Collider cubeCollider;
        private PhysicsMaterial padMaterial;
        private float currentWidth;
        private float targetWidth;
        private Vector3 initialPosition;
        private Quaternion initialRotation;
        private bool configured, running, gripping, pendingRelease, complete, invalid;
        private bool touchedBoth, liftedWithBoth, slipped;
        private int grasps, releases, firstDirection;
        private int validFlips, twoFingerGrasps, liftedGrasps, tableReleases, ikIssues;
        private float releaseAt, completeAt;
        private Quaternion graspRotation;
        private Vector3 graspFace;
        private string firstFailure = "";
        private ulong lastSolveSequence;
        private int solveObservations, runCounter;
        private string cubeInitialisationSource = "fixed_scene_pose";
        private Vector3 runFirstGraspPosition;
        private Quaternion runFirstGraspRotation = Quaternion.identity;

        private void Awake()
        {
            configured = ValidateReferences();
            if (!configured)
            {
                Debug.LogError("[PHYS GRASP] Assign exactly one replay source (Raw or GMR), solver, TCP, cube dynamic Rigidbody + BoxCollider, and enabled table BoxCollider. Check geometry.", this);
                enabled = false;
                return;
            }
            initialPosition = cuboid.position;
            initialRotation = cuboid.rotation;
            cubeCollider = cuboid.GetComponent<Collider>();
            padMaterial = new PhysicsMaterial("GMR pad friction");
            padMaterial.staticFriction = padMaterial.dynamicFriction = staticAndDynamicFriction;
            padMaterial.frictionCombine = PhysicsMaterialCombine.Maximum;
            pads = new Rigidbody[2];
            contacts = new PhysicsPadContact[2];
            for (int i = 0; i < 2; ++i) CreatePad(i);
            currentWidth = targetWidth = openWidthM;
            PositionPadsInstantly();
        }

        private bool ValidateReferences()
        {
            bool exactlyOneReplaySource = (rawReplay != null) != (replay != null);
            return exactlyOneReplaySource && solver != null && frankaTcp != null &&
                cuboid != null && cuboid.GetComponent<BoxCollider>() != null &&
                !cuboid.isKinematic && table != null && table.enabled &&
                table.gameObject.activeInHierarchy &&
                Mathf.Abs(Vector3.Dot(gripClosingAxis.normalized, Vector3.right)) > 0.99f &&
                Vector3.Cross(flipAxisInTable, markedFaceInCube).sqrMagnitude > 0.01f &&
                padSize.x > 0f && padSize.y > 0f && padSize.z > 0f &&
                closedWidthM < 0.05f && openWidthM >= 0.08f;
        }

        private void CreatePad(int index)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = index == 0 ? "GMR Physics Left Pad" : "GMR Physics Right Pad";
            go.transform.localScale = padSize;
            var box = go.GetComponent<BoxCollider>();
            box.material = padMaterial;
            box.isTrigger = false;
            contacts[index] = go.AddComponent<PhysicsPadContact>();
            contacts[index].Track(cubeCollider);
            pads[index] = go.AddComponent<Rigidbody>();
            pads[index].isKinematic = true;
            pads[index].useGravity = false;
            pads[index].collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            if (!showProxyPads) go.GetComponent<MeshRenderer>().enabled = false;
            // Existing FR3 link meshes are triggers; exclude those entirely.
            // Table contact is retained, so the pads cannot simply pass through it.
            foreach (Collider link in frankaTcp.root.GetComponentsInChildren<Collider>(true))
            {
                if (link != cubeCollider && link != table && link.isTrigger)
                    Physics.IgnoreCollision(box, link, true);
            }
        }

        private void OnEnable()
        {
            if (!configured) return;
            SubscribeIfNeeded();
        }

        private void Start()
        {
            // Normal Unity order is Awake -> OnEnable -> Start. This also
            // handles a component that is enabled later in Play mode.
            if (configured) SubscribeIfNeeded();
        }

        private bool subscribed;
        private void SubscribeIfNeeded()
        {
            if (subscribed) return;
            if (rawReplay != null)
            {
                rawReplay.onReplayStarted.AddListener(Begin);
                rawReplay.onGripperCodeChanged.AddListener(Command);
                rawReplay.onReplayCompleted.AddListener(Complete);
                rawReplay.onReplayAborted.AddListener(Abort);
            }
            else if (replay != null)
            {
                replay.onReplayStarted.AddListener(Begin);
                replay.onGripperCodeChanged.AddListener(Command);
                replay.onReplayCompleted.AddListener(Complete);
                replay.onReplayAborted.AddListener(Abort);
            }
            else return;
            subscribed = true;
        }

        private void OnDisable()
        {
            if (rawReplay != null)
            {
                rawReplay.onReplayStarted.RemoveListener(Begin);
                rawReplay.onGripperCodeChanged.RemoveListener(Command);
                rawReplay.onReplayCompleted.RemoveListener(Complete);
                rawReplay.onReplayAborted.RemoveListener(Abort);
            }
            if (replay != null)
            {
                replay.onReplayStarted.RemoveListener(Begin);
                replay.onGripperCodeChanged.RemoveListener(Command);
                replay.onReplayCompleted.RemoveListener(Complete);
                replay.onReplayAborted.RemoveListener(Abort);
            }
            subscribed = false;
            running = false;
        }

        private void OnDestroy()
        {
            if (pads != null)
                foreach (Rigidbody pad in pads)
                    if (pad != null) Destroy(pad.gameObject);
            if (padMaterial != null) Destroy(padMaterial);
        }

        private Vector3 GripCenter => frankaTcp.TransformPoint(gripCenterOffset);

        private void GetPadPose(int i, out Vector3 position, out Quaternion rotation)
        {
            Vector3 lateral = gripClosingAxis.normalized;
            // Width is the inner-surface gap, not the distance between pad centres.
            float sign = i == 0 ? -1f : 1f;
            Vector3 offset = gripCenterOffset + lateral *
                (sign * (currentWidth + padSize.x) * 0.5f);
            position = frankaTcp.TransformPoint(offset);
            rotation = frankaTcp.rotation;
        }

        private void PositionPadsInstantly()
        {
            for (int i = 0; i < 2; ++i)
            {
                GetPadPose(i, out Vector3 p, out Quaternion r);
                pads[i].position = p;
                pads[i].rotation = r;
            }
        }

        private void FixedUpdate()
        {
            if (!configured) return;
            currentWidth = Mathf.MoveTowards(currentWidth, targetWidth,
                closingSpeedMPerSecond * Time.fixedDeltaTime);
            for (int i = 0; i < 2; ++i)
            {
                GetPadPose(i, out Vector3 p, out Quaternion r);
                pads[i].MovePosition(p);
                pads[i].MoveRotation(r);
            }
            if (running && gripping)
            {
                bool both = contacts[0].HasCubeContact && contacts[1].HasCubeContact;
                touchedBoth |= both;
                float bottom = cubeCollider.bounds.min.y;
                liftedWithBoth |= both && bottom > table.bounds.max.y + minimumLiftAboveTableM;
                slipped |= touchedBoth &&
                    Vector3.Distance(cuboid.worldCenterOfMass, GripCenter) > maximumCubeToGripDistanceM;
            }
        }

        private void Begin()
        {
            if (!configured) return;
            if (running) End("restarted_before_completion");
            ++runCounter;
            running = true;
            complete = gripping = pendingRelease = invalid = false;
            grasps = releases = firstDirection = solveObservations = 0;
            validFlips = twoFingerGrasps = liftedGrasps = tableReleases = ikIssues = 0;
            firstFailure = "";
            lastSolveSequence = solver.SolveSequence;
            contacts[0].ResetContact();
            contacts[1].ResetContact();
            ResetCubeForCurrentTrial();
            cuboid.linearVelocity = cuboid.angularVelocity = Vector3.zero;
            targetWidth = currentWidth = openWidthM;
            PositionPadsInstantly();
            string runCondition = rawReplay != null ? rawReplay.Condition : condition;
            string runLabel = rawReplay != null ? rawReplay.TrialLabel : "GMR/run_" + runCounter;
            Debug.Log("[PHYS GRASP] Started " + runLabel + " (" + runCondition + "); cube=" +
                cubeInitialisationSource + ". " +
                "TCP-to-cube=" + Vector3.Distance(GripCenter, cuboid.worldCenterOfMass).ToString("F3", CultureInfo.InvariantCulture) + "m.", this);
        }

        private void ResetCubeForCurrentTrial()
        {
            if (initialiseCubeFromRawFirstGrasp && rawReplay != null &&
                rawReplay.TryGetFirstGraspWorldPose(out Vector3 firstPosition,
                    out Quaternion firstRotation))
            {
                runFirstGraspPosition = firstPosition;
                runFirstGraspRotation = firstRotation;
                cuboid.position = firstPosition + firstRotation * cubeCenterFromFirstGraspLocal;
                cuboid.rotation = firstRotation * Quaternion.Euler(cubeRotationFromFirstGraspEuler);
                cubeInitialisationSource = "raw_first_grasp_with_calibrated_offset";
                return;
            }

            runFirstGraspPosition = Vector3.zero;
            runFirstGraspRotation = Quaternion.identity;
            cuboid.position = initialPosition;
            cuboid.rotation = initialRotation;
            cubeInitialisationSource = "fixed_scene_pose";
        }

        private void Command(int code)
        {
            if (!running) return;
            if (code == 0) { targetWidth = openWidthM; return; }
            if (code == 1)
            {
                if (pendingRelease) CheckRelease();
                if (gripping) { Fail("overlapping_grasps"); return; }
                ++grasps;
                gripping = true;
                touchedBoth = liftedWithBoth = slipped = false;
                graspRotation = cuboid.rotation;
                graspFace = cuboid.rotation * markedFaceInCube.normalized;
                targetWidth = closedWidthM;
                Debug.Log("[PHYS GRASP] Grasp " + grasps + " commanded: gap " +
                    openWidthM.ToString("F3", CultureInfo.InvariantCulture) + " -> " +
                    closedWidthM.ToString("F3", CultureInfo.InvariantCulture) + "m; cube-to-grip=" +
                    Vector3.Distance(cuboid.worldCenterOfMass, GripCenter).ToString("F3", CultureInfo.InvariantCulture) + "m.", this);
            }
            else if (code == 2)
            {
                if (!gripping) { Fail("release_without_grasp"); return; }
                gripping = false;
                ++releases;
                targetWidth = openWidthM;
                if (touchedBoth) ++twoFingerGrasps;
                if (liftedWithBoth) ++liftedGrasps;
                Vector3 axis = table.transform.TransformDirection(flipAxisInTable.normalized);
                float angle = Vector3.SignedAngle(graspFace,
                    cuboid.rotation * markedFaceInCube.normalized, axis);
                bool enoughRotation = Mathf.Abs(angle) >= minimumSignedFlipAngleDeg &&
                    Quaternion.Angle(graspRotation, cuboid.rotation) >= minimumSignedFlipAngleDeg;
                int direction = angle >= 0 ? 1 : -1;
                if (releases == 1 && enoughRotation) firstDirection = direction;
                bool correctDirection = firstDirection != 0 &&
                    direction == (releases <= 4 ? firstDirection : -firstDirection);
                if (enoughRotation && correctDirection) ++validFlips;
                pendingRelease = true;
                releaseAt = Time.time;
                Debug.Log("[PHYS GRASP] Release " + releases + ": two-pad-contact=" + touchedBoth +
                    ", held-and-lifted=" + liftedWithBoth + ", slipped=" + slipped +
                    ", angle=" + angle.ToString("F1", CultureInfo.InvariantCulture) +
                    ", valid-flip=" + (enoughRotation && correctDirection), this);
            }
        }

        private void Update()
        {
            if (!running) return;
            if (solver.SolveSequence != lastSolveSequence)
            {
                lastSolveSequence = solver.SolveSequence;
                ++solveObservations;
                if (!solver.JointLimitsValid ||
                    (solver.LastSolveStatus != FrankaDLSController.IKSolveStatus.Converged &&
                     solver.LastSolveStatus != FrankaDLSController.IKSolveStatus.StepCompleted))
                    ++ikIssues;
            }
            if (pendingRelease && Time.time - releaseAt >= settleSeconds) CheckRelease();
            if (complete && !pendingRelease && Time.time - completeAt >= settleSeconds) End(null);
        }

        private void CheckRelease()
        {
            pendingRelease = false;
            if (IsCubeOnTable()) ++tableReleases;
        }

        private bool IsCubeOnTable()
        {
            Vector3 local = table.transform.InverseTransformPoint(cuboid.worldCenterOfMass);
            Vector3 center = table.center;
            Vector3 scale = table.transform.lossyScale;
            bool inside = Mathf.Abs(local.x - center.x) <= table.size.x * 0.5f +
                    tableEdgeAllowanceM / Mathf.Max(Mathf.Abs(scale.x), 0.0001f) &&
                Mathf.Abs(local.z - center.z) <= table.size.z * 0.5f +
                    tableEdgeAllowanceM / Mathf.Max(Mathf.Abs(scale.z), 0.0001f);
            float bottom = cubeCollider.bounds.min.y;
            float surface = table.bounds.max.y;
            return inside && bottom >= surface - 0.01f &&
                bottom <= surface + maximumBottomAboveTableM;
        }

        private void Complete()
        {
            if (!running) return;
            complete = true;
            completeAt = Time.time;
            if (gripping) Fail("replay_completed_while_holding");
        }

        private void Abort(string reason)
        {
            if (running) End("replay_aborted_" + reason);
        }

        private void Fail(string reason)
        {
            if (invalid) return;
            invalid = true;
            firstFailure = reason;
            Debug.LogWarning("[PHYS GRASP] " + reason, this);
        }

        private void End(string forcedFailure)
        {
            if (!running) return;
            running = false;
            if (forcedFailure != null) Fail(forcedFailure);
            if (grasps != 8 || releases != 8) Fail("eight_grasps_and_releases_required");
            if (solveObservations == 0) Fail("no_ik_solves_observed");
            if (validFlips != 8) Fail("eight_ordered_physical_flips_required");
            if (twoFingerGrasps < 4) Fail("fewer_than_four_two_finger_contacts");
            if (tableReleases < 6) Fail("fewer_than_six_releases_on_table");
            if (!IsCubeOnTable()) Fail("cuboid_not_on_table_at_end");
            bool success = !invalid;
            string replayType = rawReplay != null ? "raw" : "gmr";
            string runCondition = rawReplay != null ? rawReplay.Condition : condition;
            string trialLabel = rawReplay != null ? rawReplay.TrialLabel : "GMR/run_" + runCounter;
            string path = Path.Combine(Application.persistentDataPath,
                rawReplay != null ? "raw_replay_physics_v1_trials.csv" :
                    "gmr_two_finger_physics_v3_trials.csv");
            string line = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "," +
                Clean(replayType) + "," + Clean(runCondition) + "," + Clean(trialLabel) + "," +
                runCounter + "," + (success ? 1 : 0) + "," + Clean(cubeInitialisationSource) + "," +
                Vec(runFirstGraspPosition) + "," + Quat(runFirstGraspRotation) + "," +
                Vec(cuboid.position) + "," + Quat(cuboid.rotation) + "," +
                grasps + "," + releases + "," + validFlips + "," +
                twoFingerGrasps + "," + liftedGrasps + "," + tableReleases + "," +
                ikIssues + "," + Clean(firstFailure) + Environment.NewLine;
            try
            {
                if (!File.Exists(path)) File.WriteAllText(path,
                    "utc,replay_type,condition,trial_label,run,success,cube_initialisation," +
                    "first_grasp_x,first_grasp_y,first_grasp_z," +
                    "first_grasp_qx,first_grasp_qy,first_grasp_qz,first_grasp_qw," +
                    "final_cube_x,final_cube_y,final_cube_z," +
                    "final_cube_qx,final_cube_qy,final_cube_qz,final_cube_qw," +
                    "grasps,releases,valid_flips,two_finger_grasps,lifted_grasps," +
                    "table_releases,ik_issues,first_failure" + Environment.NewLine);
                File.AppendAllText(path, line);
                Debug.Log("[PHYS GRASP] " + (success ? "SUCCESS" : "FAIL") +
                    " | " + firstFailure + " | " + path, this);
            }
            catch (Exception ex) { Debug.LogError("[PHYS GRASP] Cannot write CSV: " + ex.Message, this); }
        }

        private static string Clean(string value)
        {
            return (value ?? "").Replace(',', '_').Replace('\r', '_').Replace('\n', '_');
        }

        private static string Vec(Vector3 value)
        {
            return value.x.ToString("R", CultureInfo.InvariantCulture) + "," +
                value.y.ToString("R", CultureInfo.InvariantCulture) + "," +
                value.z.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string Quat(Quaternion value)
        {
            return value.x.ToString("R", CultureInfo.InvariantCulture) + "," +
                value.y.ToString("R", CultureInfo.InvariantCulture) + "," +
                value.z.ToString("R", CultureInfo.InvariantCulture) + "," +
                value.w.ToString("R", CultureInfo.InvariantCulture);
        }

        private void OnDrawGizmosSelected()
        {
            if (frankaTcp == null) return;
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(frankaTcp.TransformPoint(gripCenterOffset), 0.025f);
        }
    }

}
