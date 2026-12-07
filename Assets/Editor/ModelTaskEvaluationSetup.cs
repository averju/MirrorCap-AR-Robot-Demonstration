#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using ARUMI.PolicyReplay;

public static class ModelTaskEvaluationSetup
{
    static List<T> All<T>(Scene s) where T:Component {var list=new List<T>();foreach(GameObject root in s.GetRootGameObjects())list.AddRange(root.GetComponentsInChildren<T>(true));return list;}
    [MenuItem("Tools/AR UMI/Configure Model Task Evaluation")]
    public static void Configure()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode){EditorUtility.DisplayDialog("Stop Play","Exit Play before setup.","OK");return;}
        Scene scene=SceneManager.GetActiveScene();
        if(scene.name!="AR_UMI_ModelTaskEval"){EditorUtility.DisplayDialog("Open evaluation copy","Open Assets/Scenes/AR_UMI_ModelTaskEval.unity first. Keep the calibration scene as backup.","OK");return;}
        var cs=All<SingleGraspCalibration>(scene);
        if(cs.Count!=1){EditorUtility.DisplayDialog("Calibration required","Expected exactly one existing SingleGraspCalibration component (enabled or disabled).","OK");return;}
        var c=cs[0];
        if(c.solver==null||c.gripFrame==null||c.cuboid==null||c.cuboidBox==null||c.table==null){EditorUtility.DisplayDialog("Missing references","The calibration component must retain its five valid references.","OK");return;}
        var ar=AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/First20Trajectories/ar_first20_gmr_trajectory.csv");
        var noar=AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/First20Trajectories/noar_first20_gmr_trajectory.csv");
        if(ar==null||noar==null){EditorUtility.DisplayDialog("Missing CSV","Import the included Assets/First20Trajectories folder.","OK");return;}
        var rs=All<ModelTaskEvaluation>(scene);if(rs.Count>1)throw new Exception("Multiple ModelTaskEvaluation components.");
        Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("Set up model evaluation");
        ModelTaskEvaluation r;
        if(rs.Count==1)r=rs[0];else{var go=new GameObject("ModelTaskEvaluationRunner");Undo.RegisterCreatedObjectUndo(go,"Create runner");r=Undo.AddComponent<ModelTaskEvaluation>(go);}
        Undo.RecordObject(r,"Copy calibrated references and thresholds");r.solver=c.solver;r.gripFrame=c.gripFrame;r.cuboid=c.cuboid;r.cuboidBox=c.cuboidBox;r.table=c.table;r.arCsv=ar;r.noarCsv=noar;
        r.openGap=c.openGap;r.graspWidth=c.graspWidth;r.surfaceTolerance=c.surfaceTolerance;r.centerToleranceY=c.centerToleranceY;r.centerToleranceZ=c.centerToleranceZ;r.alignmentToleranceDeg=c.alignmentToleranceDeg;
        r.flipAxisInTable=c.flipAxisInTable;r.referenceFaceLocal=c.referenceFaceLocal;r.firstDirection=c.expectedDirection;r.angleToleranceDeg=c.angleToleranceDeg;r.supportTolerance=c.supportTolerance;
        r.settleSeconds=c.settleSeconds;r.settleTimeout=c.settleTimeout;r.maximumSettledSpeed=c.maximumSettledSpeed;r.maximumSettledAngularSpeedDeg=c.maximumSettledAngularSpeedDeg;r.enabled=true;
        var conflicts=new HashSet<string>{"SingleGraspCalibration","UnifiedKinematicEvaluation","GmrTrajectoryReplay","PhysicsGripperTaskEvaluator","CuboidFlipSimulationEvaluator","UMITargetFollower"};
        foreach(MonoBehaviour b in All<MonoBehaviour>(scene))if(b!=null&&conflicts.Contains(b.GetType().Name)){Undo.RecordObject(b,"Disable competing controller");b.enabled=false;EditorUtility.SetDirty(b);}
        foreach(Collider col in All<Collider>(scene))if(col.name=="IKTargetMarker"||col.name=="TCPMarker"||col.name=="UMITCPMarker"){Undo.RecordObject(col,"Disable marker collision");col.enabled=false;}
        foreach(Animator a in c.solver.KinematicBase.GetComponentsInChildren<Animator>(true)){Undo.RecordObject(a,"Disable animation");a.enabled=false;}
        var s=new SerializedObject(c.solver);s.FindProperty("enableRealtimeIK").boolValue=false;s.FindProperty("externalTargetReplayMode").boolValue=false;s.ApplyModifiedProperties();
        EditorUtility.SetDirty(r);EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);Undo.CollapseUndoOperations(group);Selection.activeGameObject=r.gameObject;
        EditorUtility.DisplayDialog("Ready","References and calibrated thresholds copied. Original calibration component retained but disabled.\n\nEnter Play and click 1 Run nominal AR + NoAR.\n\nNo object/table pose or trajectory mapping was changed.","OK");
    }
}
#endif
