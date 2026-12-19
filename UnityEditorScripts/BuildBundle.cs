using UnityEditor;
using System.IO;

// Lives in Assets/Editor/ of the Unity project (2019.4.18f1).
// Editor tooling, not part of the shipped mod assembly.

public class BuildBundle
{
    [MenuItem("Assets/Build RaymarchedPlumeTrails Bundle")]
    static void Build()
    {
        // Assign the bundle name programmatically instead of relying on each asset's
        // .meta. New assets otherwise import without one and get silently left out of the
        // bundle, which shows up much later as a null shader at runtime.
        const string BundleName = "raymarchedplumetrails_bundle";
        foreach (string guid in AssetDatabase.FindAssets("", new[] { "Assets/RaymarchedPlumeTrails" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (AssetDatabase.IsValidFolder(path)) continue;
            AssetImporter importer = AssetImporter.GetAtPath(path);
            if (importer == null || importer.assetBundleName == BundleName) continue;
            importer.assetBundleName = BundleName;
            importer.SaveAndReimport();
            UnityEngine.Debug.Log("[BuildBundle] assigned bundle to " + path);
        }

        string outputDir = "AssetBundles";
        if (!Directory.Exists(outputDir))
            Directory.CreateDirectory(outputDir);

        // a compute shader has code only for the APIs listed here; the default is D3D11 alone and Unity 6 players draw with D3D12
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,
            new[] { UnityEngine.Rendering.GraphicsDeviceType.Direct3D11, UnityEngine.Rendering.GraphicsDeviceType.Direct3D12 });

        BuildPipeline.BuildAssetBundles(
            outputDir,
            BuildAssetBundleOptions.UncompressedAssetBundle,
            BuildTarget.StandaloneWindows64); // StandaloneLinux64 for a Linux build

        UnityEngine.Debug.Log("[BuildBundle] built to " + Path.GetFullPath(outputDir));
    }
}
