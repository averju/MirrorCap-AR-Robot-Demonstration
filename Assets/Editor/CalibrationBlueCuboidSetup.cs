#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using ARUMI.PolicyReplay;

public static class CalibrationBlueCuboidSetup
{
    [MenuItem("Tools/AR UMI/Apply Blue Lightweight Calibration Cuboid")]
    public static void Apply()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode){Debug.LogError("Exit Play first.");return;}
        SingleGraspCalibration found=null;
        foreach(var c in Object.FindObjectsByType<SingleGraspCalibration>(FindObjectsSortMode.None))
        {
            if(c.gameObject.scene!=EditorSceneManager.GetActiveScene())continue;
            if(found!=null){Debug.LogError("More than one calibration runner in active scene.");return;}found=c;
        }
        if(found==null||found.cuboid==null){Debug.LogError("Open calibration scene and assign Cuboid first.");return;}
        var renderer=found.cuboid.GetComponent<Renderer>();
        if(renderer==null){Debug.LogError("Cuboid Renderer missing.");return;}
        var shader=Shader.Find("Universal Render Pipeline/Lit");
        if(shader==null)shader=Shader.Find("Standard");
        if(shader==null){Debug.LogError("No supported Lit shader found.");return;}
        var mat=new Material(shader){name="Calibration_Blue_Matte"};
        Color blue=new Color(0.06f,0.32f,0.85f,1f);
        if(mat.HasProperty("_BaseColor"))mat.SetColor("_BaseColor",blue);
        if(mat.HasProperty("_Color"))mat.SetColor("_Color",blue);
        if(mat.HasProperty("_Metallic"))mat.SetFloat("_Metallic",0);
        if(mat.HasProperty("_Smoothness"))mat.SetFloat("_Smoothness",.15f);
        if(mat.HasProperty("_Glossiness"))mat.SetFloat("_Glossiness",.15f);
        if(!AssetDatabase.IsValidFolder("Assets/CalibrationMaterials"))AssetDatabase.CreateFolder("Assets","CalibrationMaterials");
        AssetDatabase.CreateAsset(mat,AssetDatabase.GenerateUniqueAssetPath("Assets/CalibrationMaterials/Calibration_Blue_Matte.mat"));
        Undo.RecordObject(renderer,"Blue calibration cuboid");renderer.sharedMaterial=mat;
        Undo.RecordObject(found.cuboid,"Lightweight calibration mass");found.cuboid.mass=.02f;
        EditorUtility.SetDirty(renderer);EditorUtility.SetDirty(found.cuboid);
        EditorSceneManager.MarkSceneDirty(found.gameObject.scene);AssetDatabase.SaveAssets();
        Selection.activeGameObject=found.cuboid.gameObject;
        Debug.Log("[GRASP CAL SETUP] Blue matte appearance; mass=0.02 kg (20 g) provisional assumption. No deformation added. Save scene with Ctrl+S; replace mass with measured value before evaluation.");
    }
}
#endif
