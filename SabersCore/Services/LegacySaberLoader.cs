extern alias LegacyCustomSaber;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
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

            // Make sure the stub assembly is loaded before Unity deserializes the bundle's components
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
            var needsOpaqueTexture = ReplaceGrabPassMaterials(saberPrefab, saberFile.FileInfo.Name);

            var icon = GetDownscaledIcon(saberDescriptor, modelName);
            spriteCache.AddSprite(saberFile.Hash, icon);

            var descriptor = new Descriptor(
                RichTextString.Create(modelName),
                RichTextString.Create(authorName),
                icon != null ? icon : PluginResources.NullCoverImage);
            var metadata = new CustomSaberMetadata(saberFile, SaberLoaderError.None, descriptor, LegacyTrails.HasTrails(saberPrefab));

            return new CustomSaberData(metadata, new LegacySaberPrefab(saberPrefab, needsOpaqueTexture));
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

    /// <summary>
    /// Replaces materials whose shader has a GrabPass with URP materials (see <see cref="LegacyShaderReplacement"/>).
    /// URP can't run GrabPass: Unity logs "GrabPasses::ApplyGrabPassMainThread can't be called from a job thread"
    /// every frame while one is visible, and these shaders' other passes are mostly built-in-pipeline only.
    /// A GrabPass shows up as a pass with an empty name; regular passes are named, or "&lt;Unnamed Pass N&gt;".
    /// </summary>
    /// <returns>Whether a replacement samples the scene, meaning the saber needs the URP Opaque Texture</returns>
    private static bool ReplaceGrabPassMaterials(GameObject saberPrefab, string fileName)
    {
        var renderers = saberPrefab.GetComponentsInChildren<Renderer>(true);
        // Some shaders (Custom/Marble) can have no noise texture of their own; borrow one from the same saber's
        // displacement materials
        var fallbackNoise = renderers
            .SelectMany(r => r.sharedMaterials)
            .Where(m => UsesGrabPass(m) && m.HasProperty("_DisplacementStrength") && m.HasProperty("_MainTex"))
            .Select(m => m.GetTexture("_MainTex"))
            .FirstOrDefault(t => t != null);

        var needsOpaqueTexture = false;
        var replacements = new System.Collections.Generic.Dictionary<Material, Material?>();
        foreach (var renderer in renderers)
        {
            var materials = renderer.sharedMaterials;
            if (!materials.Any(UsesGrabPass)) continue;

            var result = new System.Collections.Generic.List<Material>();
            foreach (var material in materials)
            {
                if (!UsesGrabPass(material))
                {
                    result.Add(material);
                    continue;
                }
                if (!replacements.TryGetValue(material, out var replacement))
                {
                    replacement = LegacyShaderReplacement.TryCreateReplacement(material, fallbackNoise, out var samplesScene, out var kind);
                    replacements[material] = replacement;
                    needsOpaqueTexture |= replacement != null && samplesScene;
                    if (replacement != null)
                        Plugin.Log.Info($"{fileName}: replaced GrabPass shader '{material.shader.name}' ({material.name}) with the URP {kind} shader");
                    else
                        Plugin.Log.Warn($"{fileName}: kept '{material.name}' ({material.shader.name}), the replacement shaders are unavailable");
                }
                result.Add(replacement != null ? replacement : material);
            }

            renderer.sharedMaterials = result.ToArray();
        }
        return needsOpaqueTexture;
    }

    // GrabPass shaders the pass-name check misses. FX/Crystal's GrabPass carries a LightMode ForwardBase tag, so
    // LegacyPassRenderer ran it (logging GrabPass errors every frame) and the material was never replaced
    private static readonly HashSet<string> KnownGrabPassShaders = new(StringComparer.Ordinal) { "FX/Crystal" };

    private static bool UsesGrabPass(Material? material)
    {
        if (material == null || material.shader == null) return false;
        if (KnownGrabPassShaders.Contains(material.shader.name)) return true;
        for (int i = 0; i < material.passCount; i++)
        {
            if (string.IsNullOrEmpty(material.GetPassName(i))) return true;
        }
        return false;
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
