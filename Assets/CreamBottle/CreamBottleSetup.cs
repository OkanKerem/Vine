using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class CreamBottleSetup
{
    [MenuItem("Tools/Cream Bottle/Setup Materials and Prefab")]
    public static void Setup()
    {
        string folder = null;
        foreach (var guid in AssetDatabase.FindAssets("CreamBottleSetup t:MonoScript"))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileName(path) == "CreamBottleSetup.cs")
                folder = Path.GetDirectoryName(Path.GetDirectoryName(path)).Replace('\\', '/');
        }
        if (folder == null) throw new InvalidOperationException("CreamBottleSetup folder not found.");
        string modelPath = folder + "/CreamBottle.fbx";
        string texturePath = folder + "/CreamBottle_LabelPhoto.png";
        var importer = AssetImporter.GetAtPath(modelPath) as ModelImporter;
        var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
        if (importer == null || texture == null)
            throw new InvalidOperationException("Keep CreamBottle.fbx and CreamBottle_LabelPhoto.png beside the Editor folder.");
        var rp = GraphicsSettings.currentRenderPipeline;
        string shaderName = rp == null ? "Standard" :
            rp.GetType().Name.Contains("HDRender") ? "HDRP/Lit" : "Universal Render Pipeline/Lit";
        var shader = Shader.Find(shaderName);
        if (shader == null) throw new InvalidOperationException("Shader missing: " + shaderName);
        if (!AssetDatabase.IsValidFolder(folder + "/Materials"))
            AssetDatabase.CreateFolder(folder, "Materials");
        var ti = AssetImporter.GetAtPath(texturePath) as TextureImporter;
        if (ti != null) { ti.sRGBTexture = true; ti.textureCompression = TextureImporterCompression.Uncompressed; ti.SaveAndReimport(); }
        string[] names = { "Ivory", "Cap", "Print", "Cord", "PhotoLabel", "Label" };
        Color[] colors = { new Color(.84f,.8f,.65f), new Color(.014f,.017f,.015f), new Color(.65f,.52f,.3f), new Color(.028f,.026f,.019f), Color.white, new Color(.065f,.055f,.039f) };
        float[] metallic = { 0,.15f,.25f,0,0,0 };
        float[] smoothness = { .6f,.67f,.5f,.5f,.3f,.5f };
        for (int i = 0; i < names.Length; i++)
        {
            string name = "CreamBottle_" + names[i];
            string path = folder + "/Materials/" + name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, path); }
            mat.shader = shader;
            // Blender values are linear; Unity material color properties use sRGB input.
            Color color = colors[i].gamma;
            foreach (var property in new[] { "_Color", "_BaseColor" })
                if (mat.HasProperty(property)) mat.SetColor(property, color);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic[i]);
            foreach (var property in new[] { "_Smoothness", "_Glossiness" })
                if (mat.HasProperty(property)) mat.SetFloat(property, smoothness[i]);
            if (names[i] == "PhotoLabel")
                foreach (var property in new[] { "_MainTex", "_BaseMap", "_BaseColorMap" })
                    if (mat.HasProperty(property)) mat.SetTexture(property, texture);
            EditorUtility.SetDirty(mat);
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), name), mat);
        }
        importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        importer.SaveAndReimport();
        AssetDatabase.SaveAssets();
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
        try
        {
            instance.name = "CreamBottle";
            var prefab = PrefabUtility.SaveAsPrefabAsset(instance, folder + "/CreamBottle.prefab");
            Selection.activeObject = prefab;
            EditorGUIUtility.PingObject(prefab);
        }
        finally { UnityEngine.Object.DestroyImmediate(instance); }
        Debug.Log("CreamBottle: materials and photo texture assigned. Use CreamBottle.prefab.");
    }
}
