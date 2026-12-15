extern alias LegacyCustomSaber;

using System.Collections.Generic;
using System.Linq;
using SabersCore.Utilities.Common;
using UnityEngine;
using LegacyColorType = LegacyCustomSaber::CustomSaber.ColorType;
using LegacyCustomTrail = LegacyCustomSaber::CustomSaber.CustomTrail;

namespace SabersCore.Models.Legacy;

internal static class LegacyTrails
{
    /// <summary>
    /// Converts the legacy CustomTrail components of one saber hand into trail data.
    /// </summary>
    public static ITrailData[] FromSaber(GameObject saberObject) => saberObject
        .GetComponentsInChildren<LegacyCustomTrail>(true)
        .Where(trail => trail.PointStart != null && trail.PointEnd != null && trail.TrailMaterial != null)
        .Select(trail => new CustomTrailData(
            trailTopOffset: trail.PointEnd.position - saberObject.transform.position,
            trailBottomOffset: trail.PointStart.position - saberObject.transform.position,
            materials: [trail.TrailMaterial],
            lengthSeconds: TrailUtils.ConvertLegacyLength(trail.Length),
            colorProviders: [new LegacyTrailColorProvider(trail.TrailMaterial, trail.colorType, trail.TrailColor, trail.MultiplierColor)]))
        .ToArray<ITrailData>();

    public static IEnumerable<Material> GetMaterials(GameObject prefab) => prefab
        .GetComponentsInChildren<LegacyCustomTrail>(true)
        .Select(trail => trail.TrailMaterial)
        .Where(material => material != null);

    public static bool HasTrails(GameObject prefab) =>
        prefab.GetComponentsInChildren<LegacyCustomTrail>(true).Any();
}

/// <summary>
/// Colors a legacy trail: the saber color (or the trail's own color) times its multiplier, applied to the
/// vertex colors, and to the material's "_Color" when the material is flagged as recolorable.
/// </summary>
internal class LegacyTrailColorProvider : ITrailColorProvider
{
    private const string UnusedPropertyName = "_SabersCoreLegacyUnused";

    private readonly Material material;
    private readonly LegacyColorType colorType;
    private readonly Color customColor;
    private readonly Color multiplier;
    private readonly string propertyName;

    public LegacyTrailColorProvider(Material material, LegacyColorType colorType, Color customColor, Color multiplier)
    {
        this.material = material;
        this.colorType = colorType;
        this.customColor = customColor;
        this.multiplier = multiplier;
        propertyName = LegacySaber.IsColorable(material) ? "_Color" : UnusedPropertyName;
    }

    public TrailColorInfo GetColorInfo(ColorScheme colorScheme) => Info(colorType switch
    {
        LegacyColorType.LeftSaber => colorScheme.saberAColor,
        LegacyColorType.RightSaber => colorScheme.saberBColor,
        _ => customColor
    });

    public TrailColorInfo GetPropertiesWithBoostColors(ColorScheme colorScheme, bool boost) => GetColorInfo(colorScheme);

    public TrailColorInfo? GetSpecificColorInfo(Color color) =>
        colorType is LegacyColorType.LeftSaber or LegacyColorType.RightSaber ? Info(color) : null;

    public TrailColorInfo GetDefault() => Info(customColor);

    private TrailColorInfo Info(Color color) => new(material, 0, propertyName, color * multiplier, true);
}
