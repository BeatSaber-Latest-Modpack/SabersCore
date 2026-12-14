extern alias LegacyCustomSaber;

using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using SabersCore.Utilities.Common;
using UnityEngine;
using UnityEngine.UI;
using LegacyColorType = LegacyCustomSaber::CustomSaber.ColorType;

namespace SabersCore.Models.Legacy;

/// <summary>
/// Gets the trails of .whacker sabers. Those have no components of their own: the settings are JSON in disabled Text components. One is next
/// to a renderer without a mesh, which has the material, and two more with the same ID are on the objects at the ends of the trail.
/// </summary>
internal static class WhackerTrails
{
    /// <summary>
    /// Converts the trails of one saber hand into trail data.
    /// </summary>
    public static ITrailData[] FromSaber(GameObject saberObject)
    {
        var texts = saberObject.GetComponentsInChildren<Text>(true);
        var ends = Read<TrailEnd>(texts, "isTop").ToList();

        return Read<Trail>(texts, "trailColor")
            .Select(trail => (
                trail.Data,
                Material: trail.Text.TryGetComponent<MeshRenderer>(out var renderer) ? renderer.sharedMaterial : null,
                Top: FindEnd(trail.Data.TrailId, isTop: true),
                Bottom: FindEnd(trail.Data.TrailId, isTop: false)))
            .Where(trail => trail.Material != null && trail.Top != null && trail.Bottom != null)
            .Select(trail => new CustomTrailData(
                trailTopOffset: trail.Top!.position - saberObject.transform.position,
                trailBottomOffset: trail.Bottom!.position - saberObject.transform.position,
                materials: [trail.Material!],
                lengthSeconds: TrailUtils.ConvertLegacyLength(trail.Data.Length),
                colorProviders: [new LegacyTrailColorProvider(trail.Material!, trail.Data.ColorType, trail.Data.TrailColor, trail.Data.MultiplierColor)]))
            .ToArray<ITrailData>();

        Transform? FindEnd(int trailId, bool isTop) => ends
            .Where(end => end.Data.TrailId == trailId && end.Data.IsTop == isTop)
            .Select(end => end.Text.transform)
            .FirstOrDefault();
    }

    private static IEnumerable<(Text Text, T Data)> Read<T>(IEnumerable<Text> texts, string property) where T : class
    {
        foreach (var text in texts)
        {
            if (text.text == null || text.text.IndexOf($"\"{property}\"", StringComparison.OrdinalIgnoreCase) < 0) continue;

            T? data = null;
            try
            {
                data = JsonConvert.DeserializeObject<T>(text.text);
            }
            catch (JsonException ex)
            {
                Plugin.Log.Warn($"Could not read the trail settings on \"{text.name}\": {ex.Message}");
            }

            if (data != null) yield return (text, data);
        }
    }

    private class Trail
    {
        public int TrailId { get; set; }
        public LegacyColorType ColorType { get; set; }
        public Color TrailColor { get; set; } = Color.white;
        public Color MultiplierColor { get; set; } = Color.white;
        public int Length { get; set; }
    }

    private class TrailEnd
    {
        public int TrailId { get; set; }
        public bool IsTop { get; set; }
    }
}
