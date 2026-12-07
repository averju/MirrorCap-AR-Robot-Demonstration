#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using ARUMI.PolicyReplay;

public static class SingleGraspCalibrationSetup
{
    [MenuItem("Tools/AR UMI/Create Single Grasp Calibration Scene")]
    public static void Create()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)
        {EditorUtility.DisplayDialog("Exit Play first","Stop Play before creating the calibration scene.","OK");return;}
        Scene source=SceneManager.GetActiveScene();
        if(string.IsNullOrEmpty(source.path))
        {EditorUtility.DisplayDialog("Save scene first","Open and save your working first20 kinematic scene first.","OK");return;}
        if(All<SingleGraspCalibration>(source).Count>0)
        {EditorUtility.DisplayDialog("Calibration already present","Use the existing SingleGraspCalibrationRunner. Open the source scene to create another copy.","OK");return;}
        var solvers=All<FrankaDLSController>(source);
        if(solvers.Count!=1 || solvers[0].KinematicTCP==null || solvers[0].KinematicBase==null)
        {EditorUtility.DisplayDialog("Solver required","Expected exactly one FrankaDLSController with a TCP reference.","OK");return;}
        string path=AssetDatabase.GenerateUniqueAssetPath(Path.GetDirectoryName(source.path).Replace('\\','/')+"/AR_UMI_GraspCalibration.unity");
        if(!EditorSceneManager.SaveScene(source,path)) return;
        Scene scene=SceneManager.GetActiveScene();
        Undo.IncrementCurrentGroup();int undo=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("Configure single grasp calibration copy");
        var solver=solvers[0];
        // All edits below affect the new scene, not the original scene asset.
        var remove=new HashSet<string>{"GmrTrajectoryReplay","PhysicsGripperTaskEvaluator","CuboidFlipSimulationEvaluator","UnifiedKinematicEvaluation"};
        foreach(MonoBehaviour b in All<MonoBehaviour>(scene))
            if(b!=null && remove.Contains(b.GetType().Name)) Undo.DestroyObjectImmediate(b);
        foreach(Transform t in All<Transform>(scene))
            if(t!=null && (t.name=="GMR Physics Left Pad" || t.name=="GMR Physics Right Pad")) Undo.DestroyObjectImmediate(t.gameObject);
        foreach(MonoBehaviour b in All<MonoBehaviour>(scene))
            if(b!=null && b.GetType().Name=="UMITargetFollower") {Undo.RecordObject(b,"Pause live UMI input");b.enabled=false;}
        foreach(Animator a in solver.KinematicBase.GetComponentsInChildren<Animator>(true))
        {Undo.RecordObject(a,"Disable robot animation");a.enabled=false;}
        Undo.RecordObject(solver,"Disable realtime IK");solver.enabled=true;
        var serialized=new SerializedObject(solver);
        serialized.FindProperty("enableRealtimeIK").boolValue=false;
        serialized.FindProperty("externalTargetReplayMode").boolValue=false;
        serialized.ApplyModifiedProperties();

        Transform cube=FindUnique(scene,"TaskCuboid");
        Transform desk=FindUnique(scene,"DigitalTableTop");
        Transform grip=solver.KinematicTCP.Find("CalibrationGripFrame");
        if(grip==null)
        {
            var g=new GameObject("CalibrationGripFrame");Undo.RegisterCreatedObjectUndo(g,"Create grip frame");
            grip=g.transform;grip.SetParent(solver.KinematicTCP,false);
            // Starting guess only. User must align to real finger geometry.
            grip.localPosition=new Vector3(0,0,-.02f);grip.localRotation=Quaternion.Euler(-90,0,0);grip.localScale=Vector3.one;
        }
        var runner=new GameObject("SingleGraspCalibrationRunner");Undo.RegisterCreatedObjectUndo(runner,"Create calibration runner");
        var c=Undo.AddComponent<SingleGraspCalibration>(runner);
        c.solver=solver;c.gripFrame=grip;
        if(cube!=null)
        {
            Undo.RecordObject(cube.gameObject,"Enable task cube");cube.gameObject.SetActive(true);
            c.cuboid=cube.GetComponent<Rigidbody>();c.cuboidBox=cube.GetComponent<BoxCollider>();
        }
        if(desk!=null)
        {
            Undo.RecordObject(desk.gameObject,"Enable tabletop");desk.gameObject.SetActive(true);
            c.table=desk.GetComponent<BoxCollider>();
        }
        if(c.cuboidBox!=null && c.table!=null)
        {
            // Infer object axes from its present geometry. No cube pose mutation.
            Vector3[] axes={Vector3.right,Vector3.up,Vector3.forward};
            Vector3 sz=c.cuboidBox.size;float longest=-1;int longIndex=0,upIndex=0;float upDot=0;
            for(int i=0;i<3;i++)
            {
                float length=c.cuboidBox.transform.TransformVector(axes[i]*sz[i]).magnitude;
                if(length>longest){longest=length;longIndex=i;}
                float dot=Vector3.Dot(c.cuboidBox.transform.TransformDirection(axes[i]),c.table.transform.up);
                if(Mathf.Abs(dot)>Mathf.Abs(upDot)){upDot=dot;upIndex=i;}
            }
            c.referenceFaceLocal=axes[upIndex]*Mathf.Sign(upDot);
            c.flipAxisInTable=c.table.transform.InverseTransformDirection(c.cuboidBox.transform.TransformDirection(axes[longIndex])).normalized;
            Vector3 close=Vector3.Cross(c.referenceFaceLocal,axes[longIndex]);
            if(close.sqrMagnitude>.5f)c.cubeClosingAxisLocal=close.normalized;
        }
        EditorUtility.SetDirty(c);EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
        Undo.CollapseUndoOperations(undo);Selection.activeGameObject=runner;
        Debug.Log("[GRASP CAL SETUP] Created "+path+". Original scene retained. Check all five references, cube physics and CalibrationGripFrame alignment before Play. Initial frame offset is NOT calibrated.",runner);
        EditorUtility.DisplayDialog("Calibration scene created",path+"\n\nCheck five references and Grip Frame alignment. No model is evaluated by this tool.\n\nRead README_操作步骤.md before Play.","OK");
    }

    static List<T> All<T>(Scene s) where T:Component
    {
        var result=new List<T>();foreach(GameObject go in s.GetRootGameObjects())result.AddRange(go.GetComponentsInChildren<T>(true));return result;
    }
    static Transform FindUnique(Scene s,string name)
    {
        Transform found=null;
        foreach(Transform t in All<Transform>(s))if(t.name==name)
        {if(found!=null){Debug.LogWarning("[GRASP CAL SETUP] Duplicate name "+name+"; assign reference manually.");return null;}found=t;}
        return found;
    }
}
#endif
