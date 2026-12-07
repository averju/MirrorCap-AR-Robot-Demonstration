#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

/// <summary>Optional isolated checks using real Unity Physics; no NUnit dependency.</summary>
public static class FrankaSelfCollisionChecks
{
    [MenuItem("Tools/MirrorCap/Run Self Collision Checks")]
    public static void Run()
    {
        if (Application.isPlaying)
        { Debug.LogWarning("Exit Play before running the isolated collision checks."); return; }
        GameObject temporary = null;
        int passed = 0;
        try
        {
            temporary = new GameObject("Temporary Self Collision Checks");
            temporary.hideFlags = HideFlags.HideAndDontSave;
            GameObject robot = Child(temporary.transform, "test_robot");
            GameObject config = Child(temporary.transform, "test_pairs");
            FrankaSelfCollisionChecker checker = temporary.AddComponent<FrankaSelfCollisionChecker>();
            var settings = new SerializedObject(checker);
            settings.FindProperty("robotBase").objectReferenceValue = robot.transform;
            settings.FindProperty("pairConfigurationRoot").objectReferenceValue = config.transform;
            settings.ApplyModifiedPropertiesWithoutUndo();
            BoxCollider firstB = null;
            SelfCollisionVisualizer firstDefinition = null;
            for (int i = 0; i < 14; i++)
            {
                GameObject a = Child(robot.transform, "a_" + i);
                GameObject b = Child(robot.transform, "b_" + i);
                a.transform.position = new Vector3(i * 5f, 0, 0);
                b.transform.position = new Vector3(i * 5f + 2f, 0, 0);
                a.AddComponent<BoxCollider>();
                BoxCollider boxB = b.AddComponent<BoxCollider>();
                GameObject definitionObject = Child(config.transform, "pair_" + i);
                SelfCollisionVisualizer definition = definitionObject.AddComponent<SelfCollisionVisualizer>();
                definition.enabled = false;
                definition.objectA = a.transform;
                definition.objectB = b.transform;
                if (i == 0) { firstB = boxB; firstDefinition = definition; }
            }

            bool collision;
            string pair, issue;
            float depth;
            checker.RebuildPairConfiguration();
            Require(checker.TryCheckCurrentPose(out collision, out pair, out depth, out issue) &&
                !collision && checker.CheckedPairCount == 14, "Separated pairs must be available and clear");
            passed++;

            firstB.transform.position = new Vector3(0.5f, 0, 0);
            Require(checker.TryCheckCurrentPose(out collision, out pair, out depth, out issue) &&
                collision && depth > 0.49f && depth < 0.51f && pair == "a_0 <-> b_0",
                "Half-overlapping boxes must report the correct pair and penetration");
            passed++;
            Require(!firstDefinition.enabled && checker.CheckedPairCount == 14,
                "Disabled visualization must not disable configured collision checks");
            passed++;

            firstB.transform.position = new Vector3(2f, 0, 0);
            Require(checker.TryCheckCurrentPose(out collision, out pair, out depth, out issue) && !collision,
                "Separating the colliders must clear collision on the next check");
            passed++;

            firstB.enabled = false;
            Require(!checker.TryCheckCurrentPose(out collision, out pair, out depth, out issue) &&
                !checker.CheckAvailable, "Disabled collider must be unavailable, never a clear result");
            passed++;
            firstB.enabled = true;

            UnityEngine.Object.DestroyImmediate(firstDefinition.gameObject);
            checker.RebuildPairConfiguration();
            Require(!checker.TryCheckCurrentPose(out collision, out pair, out depth, out issue),
                "Missing configured pair must be unavailable");
            passed++;

            Require(Classify(FrankaDLSController.IKSolveStatus.Converged) ==
                FrankaFeasibilityEvaluator.FeasibilityState.Safe, "Converged midpoint joints remain Safe");
            passed++;
            Require(Classify(FrankaDLSController.IKSolveStatus.SelfCollision) ==
                FrankaFeasibilityEvaluator.FeasibilityState.Infeasible, "SelfCollision must classify Infeasible");
            passed++;
            Require(Classify(FrankaDLSController.IKSolveStatus.MaxIterations) ==
                FrankaFeasibilityEvaluator.FeasibilityState.Infeasible, "Existing IK exhaustion remains Infeasible");
            passed++;
            Require(Classify(FrankaDLSController.IKSolveStatus.CollisionCheckUnavailable) ==
                FrankaFeasibilityEvaluator.FeasibilityState.Unknown, "Unavailable collision check must classify Unknown");
            passed++;

            // Independent warning routing must not label converged-but-colliding
            // candidates as an IK convergence failure, nor hide a real IK failure.
            Require(FrankaFeasibilityEvaluator.GetKinematicWarningState(
                FrankaFeasibilityEvaluator.FeasibilityState.Infeasible,
                FrankaDLSController.IKSolveStatus.SelfCollision, false) ==
                FrankaFeasibilityEvaluator.FeasibilityState.Safe,
                "Collision alone must not show IK INFEASIBLE");
            passed++;
            Require(FrankaFeasibilityEvaluator.GetKinematicWarningState(
                FrankaFeasibilityEvaluator.FeasibilityState.Infeasible,
                FrankaDLSController.IKSolveStatus.SelfCollision, true) ==
                FrankaFeasibilityEvaluator.FeasibilityState.NearLimit,
                "Collision with near-limit joints must retain the yellow warning");
            passed++;
            Require(FrankaFeasibilityEvaluator.GetKinematicWarningState(
                FrankaFeasibilityEvaluator.FeasibilityState.Infeasible,
                FrankaDLSController.IKSolveStatus.MaxIterations, false) ==
                FrankaFeasibilityEvaluator.FeasibilityState.Infeasible,
                "IK exhaustion with collision must retain the red warning");
            passed++;
            Require(FrankaFeasibilityEvaluator.GetKinematicWarningState(
                FrankaFeasibilityEvaluator.FeasibilityState.Unknown,
                FrankaDLSController.IKSolveStatus.SelfCollision, true) ==
                FrankaFeasibilityEvaluator.FeasibilityState.Unknown,
                "Unknown must suppress historical kinematic warnings");
            passed++;
            Require(FrankaFeasibilityEvaluator.GetKinematicWarningState(
                FrankaFeasibilityEvaluator.FeasibilityState.NearLimit,
                FrankaDLSController.IKSolveStatus.Converged, true) ==
                FrankaFeasibilityEvaluator.FeasibilityState.NearLimit,
                "The existing converged near-limit warning must remain unchanged");
            passed++;

            Debug.Log("SELF COLLISION CHECKS PASSED: " + passed +
                ". Temporary geometry only; validate the real FR3 collision meshes and rollback separately.");
        }
        catch (Exception exception)
        {
            Debug.LogError("SELF COLLISION CHECKS FAILED after " + passed + " checks: " + exception);
        }
        finally
        {
            if (temporary != null) UnityEngine.Object.DestroyImmediate(temporary);
        }
    }

    private static GameObject Child(Transform parent, string name)
    {
        var obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        return obj;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static FrankaFeasibilityEvaluator.FeasibilityState Classify(FrankaDLSController.IKSolveStatus status)
    {
        var q = new double[7];
        var lower = new double[] { -1, -1, -1, -1, -1, -1, -1 };
        var upper = new double[] { 1, 1, 1, 1, 1, 1, 1 };
        double margin;
        int joint;
        bool[] near;
        string explanation;
        return FrankaFeasibilityEvaluator.ClassifySnapshot(status, q, lower, upper,
            0, 0, 0.05, out margin, out joint, out near, out explanation);
    }
}
#endif
