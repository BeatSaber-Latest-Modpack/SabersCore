using System.Collections.Generic;
using System.Linq;
using AssetComponents.Components.Sabers;
using SabersCore.Utilities.Extensions;
using UnityEngine;

namespace SabersCore.Models.Legacy;

/// <summary>
/// A wrapper around one hand of a legacy .saber object instance. Legacy sabers have no colorer components;
/// they are tinted through the "_Color" property of materials flagged with "_CustomColors", "_Glow" or "_Bloom".
/// </summary>
internal class LegacySaber : ISaber
{
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int CustomColorsId = Shader.PropertyToID("_CustomColors");
    private static readonly int GlowId = Shader.PropertyToID("_Glow");
    private static readonly int BloomId = Shader.PropertyToID("_Bloom");

    private readonly SaberType saberType;
    private readonly Material[] colorableMaterials;

    public GameObject GameObject { get; }
    public EventManager? EventManager { get; }

    public LegacySaber(GameObject gameObject, SaberType saberType)
    {
        this.saberType = saberType;
        GameObject = gameObject;
        GameObject.SetLayerRecursively(12);
        EventManager = gameObject.TryGetComponentOrAdd<EventManager>();
        colorableMaterials = GetColorableMaterials(gameObject).ToArray();
        // Lets LegacyPassRenderer draw this saber's built-in-pipeline (ForwardBase) passes
        foreach (var renderer in gameObject.GetComponentsInChildren<Renderer>(true))
        {
            renderer.renderingLayerMask |= Services.LegacyPassRenderer.RenderingLayer;
        }
    }

    public void SetColorScheme(ColorScheme colorScheme) =>
        SetSpecificColor(saberType == SaberType.SaberA ? colorScheme.saberAColor : colorScheme.saberBColor);

    // Legacy sabers have no concept of environment boost colors
    public void SetBoostColors(ColorScheme colorScheme, bool isBoostOn) { }

    public void SetSpecificColor(Color color)
    {
        foreach (var material in colorableMaterials)
        {
            if (material != null) material.SetColor(ColorId, color);
        }
    }

    public void SetParent(Transform parent)
    {
        GameObject.transform.SetParent(parent, false);
        GameObject.transform.position = parent.position;
        GameObject.transform.rotation = parent.rotation;
    }

    public void SetLength(float length) =>
        GameObject.transform.localScale = GameObject.transform.localScale with { z = length };

    public void SetWidth(float width) =>
        GameObject.transform.localScale = GameObject.transform.localScale with { x = width, y = width };

    public void Destroy()
    {
        if (GameObject != null)
        {
            GameObject.Destroy();
        }
    }

    /// <summary>
    /// Finds the recolorable materials of this instance, replacing them with copies so the prefab stays untouched.
    /// </summary>
    private static IEnumerable<Material> GetColorableMaterials(GameObject saberObject)
    {
        foreach (var renderer in saberObject.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null) continue;

            var materials = renderer.sharedMaterials;
            var changed = false;

            for (int i = 0; i < materials.Length; i++)
            {
                if (!IsColorable(materials[i])) continue;
                materials[i] = new(materials[i]);
                changed = true;
                yield return materials[i];
            }

            if (changed) renderer.sharedMaterials = materials;
        }
    }

    internal static bool IsColorable(Material? material) =>
        material != null && material.HasProperty(ColorId) && (material.HasProperty(CustomColorsId)
            ? material.GetFloat(CustomColorsId) > 0
            : material.HasProperty(GlowId) && material.GetFloat(GlowId) > 0
              || material.HasProperty(BloomId) && material.GetFloat(BloomId) > 0);
}
