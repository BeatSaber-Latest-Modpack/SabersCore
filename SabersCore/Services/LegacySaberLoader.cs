extern alias LegacyCustomSaber;

using System;
using System.Linq;
using System.Threading.Tasks;
using AssetBundleLoadingTools.Models.Shaders;
using AssetBundleLoadingTools.Utilities;
using SabersCore.Models;
using SabersCore.Models.Legacy;
using SabersCore.Utilities.Common;
using SabersCore.Utilities.Extensions;
using UnityEngine;
using LegacySaberDescriptor = LegacyCustomSaber::SaberDescriptor;

namespace SabersCore.Services;

/// <summary>
/// Loads legacy .saber files (ModelSaber format). Their components are bound to the stub classes in
/// Libs\CustomSaber.dll. Shaders built for the pre-URP renderer may not render correctly in Beat Saber 1.46+.
/// </summary>
internal class LegacySaberLoader
{
    private const string PrefabName = "_CustomSaber";

    private readonly SpriteCache spriteCache;

    public LegacySaberLoader(SpriteCache spriteCache)
    {
        this.spriteCache = spriteCache;
    }

    public async Task<ISaberData> LoadCustomSaberAsync(SaberFileInfo saberFile)
    {
        AssetBundle? bundle = null;
        GameObject? saberPrefab = null;

        try
        {
            if (!saberFile.FileInfo.Exists)
            {
                return new NoSaberData(saberFile, SaberLoaderError.FileNotFound);
            }

            _ = typeof(LegacySaberDescriptor).Assembly;

            Plugin.Log.Debug($"Attempting to load legacy saber file - {saberFile.FileInfo.Name}");

            bundle = await BundleLoading.LoadBundle(saberFile.FileInfo.FullName);
            if (bundle == null)
            {
                return new NoSaberData(saberFile, SaberLoaderError.NullBundle);
            }

            saberPrefab = await BundleLoading.LoadAsset<GameObject>(bundle, PrefabName);
            if (saberPrefab == null)
            {
                bundle.Unload(true);
                return new NoSaberData(saberFile, SaberLoaderError.NullAsset);
            }

            var saberDescriptor = saberPrefab.GetComponent<LegacySaberDescriptor>();
            var fileName = System.IO.Path.GetFileNameWithoutExtension(saberFile.FileInfo.Name);
            var modelName = saberDescriptor != null && !string.IsNullOrWhiteSpace(saberDescriptor.SaberName)
                ? saberDescriptor.SaberName : fileName;
            var authorName = saberDescriptor != null ? saberDescriptor.AuthorName : string.Empty;

            saberPrefab.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            saberPrefab.name += $" {modelName}";
            var shaderInfo = await ShaderRepair.FixShadersOnGameObjectAsync(saberPrefab, new ShaderRepairOptions
            {
                Target = ShaderRepairTarget.Saber, Name = saberFile.FileInfo.Name, EnableOpaqueTexture = false, GammaLighting = true
            });
            var trailMaterials = LegacyTrails.GetMaterials(saberPrefab)
                .Except(ShaderRepair.GetMaterialsFromGameObjectRenderers(saberPrefab))
                .ToArray();
            var trailShaderInfo = await ShaderRepair.FixShadersOnMaterialsAsync(trailMaterials, new ShaderRepairOptions
            {
                Target = ShaderRepairTarget.Model, Name = $"{saberFile.FileInfo.Name} trails", EnableOpaqueTexture = false, GammaLighting = true
            });

            var icon = GetDownscaledIcon(saberDescriptor, modelName);
            spriteCache.AddSprite(saberFile.Hash, icon);

            var descriptor = new Descriptor(
                RichTextString.Create(modelName),
                RichTextString.Create(authorName),
                icon != null ? icon : PluginResources.NullCoverImage);
            var metadata = new CustomSaberMetadata(saberFile, SaberLoaderError.None, descriptor, LegacyTrails.HasTrails(saberPrefab));

            return new CustomSaberData(metadata, new LegacySaberPrefab(
                saberPrefab, LegacyTrails.FromSaber, shaderInfo.NeedsOpaqueTexture, trailShaderInfo.NeedsOpaqueTexture));
        }
        catch (Exception ex)
        {
            if (bundle != null) bundle.Unload(true);
            Plugin.Log.Error($"Encountered a problem while trying to load file - {saberFile.FileInfo.Name}\n{ex}");
            return new NoSaberData(saberFile, SaberLoaderError.Unknown);
        }
        finally
        {
            if (saberPrefab != null) saberPrefab.hideFlags &= ~HideFlags.DontUnloadUnusedAsset;
            if (bundle != null) bundle.Unload(false);
        }
    }

    private static Sprite? GetDownscaledIcon(LegacySaberDescriptor? saberDescriptor, string name)
    {
        var cover = saberDescriptor != null ? saberDescriptor.CoverImage : null;
        if (cover == null || cover.texture == null) return null;
        try
        {
            return cover.texture.DuplicateTexture().Downscale(128, 128).ToSprite(rename: name);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warn($"Could not read the cover image of {name}: {ex.Message}");
            return null;
        }
    }
}
