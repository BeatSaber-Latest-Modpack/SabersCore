using System;
using AssetBundleLoadingTools.Utilities;
using SabersCore.Utilities.Extensions;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SabersCore.Models.Legacy;

/// <summary>
/// A legacy .saber or .whacker prefab: a root holding "LeftSaber" and "RightSaber" children.
/// </summary>
internal class LegacySaberPrefab : ISaberPrefab
{
    private const string LeftSaberName = "LeftSaber";
    private const string RightSaberName = "RightSaber";

    private readonly GameObject prefab;
    private readonly ITrailData[] leftTrails = [];
    private readonly ITrailData[] rightTrails = [];

    private readonly bool needsOpaqueTexture;
    private readonly bool trailsNeedOpaqueTexture;

    /// <param name="prefab">The root object</param>
    /// <param name="getTrails">Gets the trails of one hand, which each file type stores differently</param>
    /// <param name="needsOpaqueTexture">Whether materials of the saber sample the URP Opaque Texture</param>
    /// <param name="trailsNeedOpaqueTexture">Whether materials of the trails do</param>
    public LegacySaberPrefab(
        GameObject prefab, Func<GameObject, ITrailData[]> getTrails, bool needsOpaqueTexture, bool trailsNeedOpaqueTexture)
    {
        this.prefab = prefab;
        this.needsOpaqueTexture = needsOpaqueTexture;
        this.trailsNeedOpaqueTexture = trailsNeedOpaqueTexture;

        var leftSaber = prefab.transform.Find(LeftSaberName);
        if (leftSaber != null) leftTrails = getTrails(leftSaber.gameObject);
        else Plugin.Log.Warn($"Legacy saber \"{prefab.name}\" is missing a {LeftSaberName} GameObject");

        var rightSaber = prefab.transform.Find(RightSaberName);
        if (rightSaber != null) rightTrails = getTrails(rightSaber.gameObject);
        else Plugin.Log.Warn($"Legacy saber \"{prefab.name}\" is missing a {RightSaberName} GameObject");
    }

    public SaberInstanceSet Instantiate()
    {
        if (needsOpaqueTexture || trailsNeedOpaqueTexture) ShaderRepair.EnsureOpaqueTexture();
        var root = Object.Instantiate(prefab);
        var leftSaber = Detach(root, LeftSaberName, SaberType.SaberA);
        var rightSaber = Detach(root, RightSaberName, SaberType.SaberB);
        root.Destroy();
        return new(leftSaber, rightSaber, leftTrails, rightTrails);
    }

    public ITrailData[] GetTrailsForType(SaberType saberType)
    {
        if (trailsNeedOpaqueTexture) ShaderRepair.EnsureOpaqueTexture();
        return saberType == SaberType.SaberA ? leftTrails : rightTrails;
    }

    public void Dispose()
    {
        if (prefab != null) prefab.Destroy();
    }

    private static LegacySaber? Detach(GameObject root, string childName, SaberType saberType)
    {
        var child = root.transform.Find(childName);
        if (child == null) return null;
        child.SetParent(null, false);
        return new(child.gameObject, saberType);
    }
}
