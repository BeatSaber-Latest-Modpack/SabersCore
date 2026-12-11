using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public static class BuildShaderBundle
{
    public const string BundleName = "saberscore-legacy-shaders";
    private const string PipelineAssetPath = "Assets/Settings/URP.asset";

    // Builds the replacement shaders in Assets/Shaders into a standalone Windows asset bundle (output dir: -out <dir>)
    public static void Run()
    {
        var args = System.Environment.GetCommandLineArgs();
        var output = args[System.Array.IndexOf(args, "-out") + 1];
        EnsurePipelineAsset();
        Directory.CreateDirectory(output);
        var builds = new[]
        {
            new AssetBundleBuild
            {
                assetBundleName = BundleName,
                assetNames = new[] { "Assets/Shaders/LegacyDistortion.shader", "Assets/Shaders/LegacyLit.shader", "Assets/Shaders/Uber/bs_Uber.shader" }
            }
        };
        var manifest = BuildPipeline.BuildAssetBundles(output, builds, BuildAssetBundleOptions.ChunkBasedCompression, BuildTarget.StandaloneWindows64);
        if (manifest == null) throw new System.Exception("Asset bundle build failed");
    }

    // Without an active URP asset, URP's build-time stripping removes every variant of URP shaders
    private static void EnsurePipelineAsset()
    {
        var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelineAssetPath);
        if (asset == null)
        {
            Directory.CreateDirectory("Assets/Settings");
            var rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
            AssetDatabase.CreateAsset(rendererData, "Assets/Settings/URP_Renderer.asset");
            asset = UniversalRenderPipelineAsset.Create(rendererData);
            AssetDatabase.CreateAsset(asset, PipelineAssetPath);
        }
        asset.supportsCameraOpaqueTexture = true;
        EditorUtility.SetDirty(asset);
        GraphicsSettings.defaultRenderPipeline = asset;
        for (int i = 0; i < QualitySettings.names.Length; i++)
        {
            QualitySettings.SetQualityLevel(i, false);
            QualitySettings.renderPipeline = asset;
        }
        AssetDatabase.SaveAssets();
    }
}