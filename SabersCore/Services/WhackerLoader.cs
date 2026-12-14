using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using AssetBundleLoadingTools.Models.Shaders;
using AssetBundleLoadingTools.Utilities;
using SabersCore.Models;
using SabersCore.Models.Legacy;
using SabersCore.Utilities.Common;
using SabersCore.Utilities.Extensions;
using UnityEngine;

namespace SabersCore.Services;

/// <summary>
/// Loads .whacker files (Qosmetics, the custom saber mod for Quest). They're zip archives with a bundle for each platform.
/// </summary>
internal class WhackerLoader
{
    private const string PrefabName = "_Whacker";

    private readonly SpriteCache spriteCache;

    public WhackerLoader(SpriteCache spriteCache)
    {
        this.spriteCache = spriteCache;
    }

    public async Task<ISaberData> LoadWhackerAsync(SaberFileInfo saberFile)
    {
        AssetBundle? bundle = null;
        GameObject? saberPrefab = null;

        try
        {
            if (!saberFile.FileInfo.Exists)
            {
                return new NoSaberData(saberFile, SaberLoaderError.FileNotFound);
            }

            Plugin.Log.Debug($"Attempting to load whacker file - {saberFile.FileInfo.Name}");

            await using var fileStream = saberFile.FileInfo.OpenRead();
            using var archive = new ZipArchive(fileStream, ZipArchiveMode.Read);

            var jsonEntry = archive.Entries.FirstOrDefault(entry => entry.FullName.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
            if (jsonEntry is null)
            {
                return new NoSaberData(saberFile, SaberLoaderError.FileNotFound);
            }

            await using var jsonStream = jsonEntry.Open();
            var whacker = jsonStream.DeserializeStream<WhackerModel>();
            if (whacker?.FileName is null || whacker.Config is { IsLegacy: true })
            {
                Plugin.Log.Warn($"{saberFile.FileInfo.Name} has no saber for PC");
                return new NoSaberData(saberFile, SaberLoaderError.InvalidFileType);
            }

            var bundleEntry = archive.GetEntry(whacker.FileName);
            if (bundleEntry is null)
            {
                return new NoSaberData(saberFile, SaberLoaderError.FileNotFound);
            }

            bundle = await BundleLoading.LoadBundle(await bundleEntry.ReadAllBytesAsync());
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

            var modelName = string.IsNullOrWhiteSpace(whacker.Descriptor?.Name)
                ? Path.GetFileNameWithoutExtension(saberFile.FileInfo.Name) : whacker.Descriptor!.Name!;

            saberPrefab.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            saberPrefab.name += $" {modelName}";
            var shaderInfo = await ShaderRepair.FixShadersOnGameObjectAsync(saberPrefab, new ShaderRepairOptions
            {
                Target = ShaderRepairTarget.Saber, Name = saberFile.FileInfo.Name, EnableOpaqueTexture = false, GammaLighting = true
            });

            var icon = await archive.LoadDownscaledIcon(whacker.Descriptor?.IconFileName, modelName);
            spriteCache.AddSprite(saberFile.Hash, icon);

            var descriptor = new Descriptor(
                RichTextString.Create(modelName),
                RichTextString.Create(whacker.Descriptor?.Author ?? string.Empty),
                icon != null ? icon : PluginResources.NullCoverImage);
            var metadata = new CustomSaberMetadata(saberFile, SaberLoaderError.None, descriptor, WhackerTrails.FromSaber(saberPrefab).Any());

            return new CustomSaberData(metadata, new LegacySaberPrefab(
                saberPrefab, WhackerTrails.FromSaber, shaderInfo.NeedsOpaqueTexture, shaderInfo.NeedsOpaqueTexture));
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
}
