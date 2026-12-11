using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace SabersCore.Models.Legacy;

/// <summary>
/// Swaps legacy saber materials whose shaders used GrabPass (which URP can't run) for URP shaders built from
/// ..\LegacyShaders and embedded as Resources\legacy-shaders.bundle:
/// <list type="bullet">
/// <item>"SabersCore/LegacyDistortion" for the SF-style screen distortion shaders</item>
/// <item>"SabersCore/LegacyLit" for the rest. Those shaders' drawing passes were built-in-pipeline only
/// (ForwardBase), which URP never runs, so the materials drew nothing and only logged GrabPass errors.
/// Known shaders get their properties mapped; any other GrabPass shader gets a plain textured, lit fallback.</item>
/// </list>
/// Refraction samples the camera Opaque Texture instead of a grab texture, so it only shows opaque geometry.
/// </summary>
internal static class LegacyShaderReplacement
{
    private const string BundleResource = "SabersCore.Resources.legacy-shaders.bundle";
    private const string DistortionShaderName = "SabersCore/LegacyDistortion";
    private const string LitShaderName = "SabersCore/LegacyLit";

    // A Unity 6/URP port of the real BeatSaber/Uber (LegacyShaders/Assets/Shaders/Uber), used as is with the material's own
    // properties and keywords. LitFromUber only runs if it can't be loaded
    private const string UberShaderName = "BeatSaber/Uber";
    private const string UberGrabPassKeyword = "_GRABPASS_ON";

    // The Opaque Texture is copied after the opaque queues; anything sampling it has to draw later
    private const int FirstQueueAfterOpaqueTexture = (int)RenderQueue.GeometryLast + 1;

    private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
    private static readonly int StrengthId = Shader.PropertyToID("_Strength");
    private static readonly int ScrollVelocityId = Shader.PropertyToID("_ScrollVelocity");
    private static readonly int TintId = Shader.PropertyToID("_Tint");
    private static readonly int UseColorTintId = Shader.PropertyToID("_UseColorTint");
    private static readonly int AddColorId = Shader.PropertyToID("_AddColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int CustomColorsId = Shader.PropertyToID("_CustomColors");
    private static readonly int MatcapId = Shader.PropertyToID("_Matcap");
    private static readonly int MatcapIntensityId = Shader.PropertyToID("_MatcapIntensity");
    private static readonly int RimScaleId = Shader.PropertyToID("_RimScale");
    private static readonly int RimOffsetId = Shader.PropertyToID("_RimOffset");
    private static readonly int GlowAlphaId = Shader.PropertyToID("_GlowAlpha");
    private static readonly int CullModeId = Shader.PropertyToID("_CullMode");
    private static readonly int ZWriteId = Shader.PropertyToID("_ZWrite");

    private static readonly Dictionary<string, Shader?> shaders = new();
    private static bool loadAttempted;

    /// <summary>
    /// A replacement for a GrabPass material, or null when the replacement shaders couldn't be loaded.
    /// </summary>
    /// <param name="original">The legacy material</param>
    /// <param name="fallbackNoise">A displacement texture to use when the original has none</param>
    /// <param name="needsOpaqueTexture">Whether the replacement samples the URP Opaque Texture</param>
    /// <param name="kind">What the original was recognised as, for logging</param>
    public static Material? TryCreateReplacement(Material original, Texture? fallbackNoise, out bool needsOpaqueTexture, out string kind)
    {
        needsOpaqueTexture = false;

        if (original.shader.name == UberShaderName && TryCreateUber(original, out needsOpaqueTexture) is { } uber)
        {
            kind = needsOpaqueTexture ? "Uber port, refraction" : "Uber port";
            uber.name = $"{original.name} (URP {kind})";
            return uber;
        }

        kind = "distortion";
        var replacement = original.shader.name switch
        {
            "Custom/Distortion" => FromDisplacement(original, tintProperty: "_TintColor", useColorTint: false),
            "Custom/ScreenDisplacement 2018" => FromDisplacement(original, tintProperty: null, useColorTint: true),
            "Custom/SaberBlade2018" => FromSaberBlade2018(original),
            "Custom/Marble" => FromMarble(original, fallbackNoise),
            // Same families under other names. Blade shaders (e.g. Custom/Urki/SaberBlade) add a saber-colored rim
            // over the distortion; without it the blade would be fully see-through
            _ when original.HasProperty("_DisplacementStrength") && original.HasProperty("_LightRimScale") && original.HasProperty(MainTexId) =>
                FromSaberBlade2018(original),
            // Screen displacement shaders (e.g. Custom/Urki/ScreenDisplacement): a displacement texture with a strength
            _ when original.HasProperty("_DisplacementStrength") && original.HasProperty(MainTexId) =>
                FromDisplacement(original, tintProperty: original.HasProperty("_TintColor") ? "_TintColor" : null, useColorTint: false),
            _ => null
        };

        if (replacement != null)
        {
            needsOpaqueTexture = true;
            replacement.renderQueue = original.renderQueue;
            CopyFloat(original, replacement, "_CullMode", CullModeId);
            CopyFloat(original, replacement, "_ZWrite", ZWriteId);
        }
        else
        {
            var lit = NewMaterial(LitShaderName);
            if (lit == null) return null;
            replacement = lit;
            kind = original.shader.name switch
            {
                "BeatSaber/Uber" => LitFromUber(original, lit),
                "BeatSaber/Standard" => LitFromBeatSaberStandard(original, lit),
                "BeatSaber/GlassRefraction" => LitFromGlassRefraction(original, lit),
                "FX/Crystal" => LitFromCrystal(original, lit),
                "Purp1e/Fresnel" => LitFromFresnel(original, lit),
                "Particles/Standard Unlit" => LitFromParticlesUnlit(original, lit),
                var name when name.EndsWith("/Surface Rain") => LitFromSurfaceRain(original, lit),
                _ => LitFallback(original, lit)
            };
            if (lit.GetFloat(LitProps.Refraction) > 0.5f)
            {
                needsOpaqueTexture = true;
                lit.renderQueue = Math.Max(lit.renderQueue, FirstQueueAfterOpaqueTexture);
            }
        }

        replacement.name = $"{original.name} (URP {kind})";
        return replacement;
    }

    /// <summary>
    /// Turns on the URP Opaque Texture that the replacement shaders sample. Costs one screen copy per frame,
    /// so it's only called when a saber that uses a refracting replacement is created.
    /// </summary>
    public static void EnsureOpaqueTexture()
    {
        if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset urp)
        {
            Plugin.Log.Warn("The render pipeline is not URP; legacy distortion materials will not show the scene behind them");
            return;
        }
        if (urp.supportsCameraOpaqueTexture) return;
        urp.supportsCameraOpaqueTexture = true;
        Plugin.Log.Info("Enabled the URP Opaque Texture for legacy saber distortion materials");
    }

    /// <summary>
    /// A plain opaque, unlit, textured material (used by the render test's backdrop).
    /// </summary>
    public static Material? CreateUnlitTextureMaterial(Texture texture)
    {
        var lit = NewMaterial(LitShaderName);
        if (lit == null) return null;
        lit.SetFloat(LitProps.Lit, 0f);
        lit.SetTexture(LitProps.MainTex, texture);
        lit.SetTextureScale(LitProps.MainTex, new Vector2(4f, 4f));
        SetBlending(lit, Blending.Opaque, zWrite: 1f);
        return lit;
    }

    #region SabersCore/LegacyDistortion

    private static Material? FromDisplacement(Material original, string? tintProperty, bool useColorTint)
    {
        var material = NewMaterial(DistortionShaderName);
        if (material == null) return null;
        CopyMainTexture(original, material, original.GetTexture(MainTexId));
        material.SetFloat(StrengthId, DisplacementToScreenUV(GetFloat(original, "_DisplacementStrength", 0f)));
        material.SetVector(ScrollVelocityId, GetScrollVelocity(original));
        material.SetColor(TintId, tintProperty != null ? GetColor(original, tintProperty, Color.white) : Color.white);
        material.SetFloat(UseColorTintId, useColorTint ? 1f : 0f);
        material.SetColor(AddColorId, GetColor(original, "_AddColor", Color.clear));
        material.SetColor(ColorId, GetColor(original, "_Color", Color.white));
        material.SetFloat(CustomColorsId, GetFloat(original, "_CustomColors", 0f));
        return material;
    }

    private static Material? FromSaberBlade2018(Material original)
    {
        var material = FromDisplacement(original, tintProperty: null, useColorTint: true);
        if (material == null) return null;
        material.SetFloat(RimScaleId, GetFloat(original, "_LightRimScale", 0f));
        material.SetFloat(RimOffsetId, GetFloat(original, "_LightRimOffset", 0f));
        material.SetFloat(GlowAlphaId, 1f);
        return material;
    }

    private static Material? FromMarble(Material original, Texture? fallbackNoise)
    {
        var material = NewMaterial(DistortionShaderName);
        if (material == null) return null;
        var noise = original.HasProperty("_DistortionTex") ? original.GetTexture("_DistortionTex") : null;
        CopyMainTexture(original, material, noise != null ? noise : fallbackNoise);
        // _DistortionIntensity is already a small 0-1 factor
        material.SetFloat(StrengthId, Mathf.Clamp(GetFloat(original, "_DistortionIntensity", 0f) * 0.2f, 0f, 0.05f));
        var colorIntensity = GetFloat(original, "_ColorIntensity", 0f);
        material.SetColor(TintId, Color.white * (1f - 0.5f * Mathf.Clamp01(colorIntensity)));
        material.SetFloat(UseColorTintId, 0f);
        if (original.HasProperty("_Matcap")) material.SetTexture(MatcapId, original.GetTexture("_Matcap"));
        material.SetFloat(MatcapIntensityId, colorIntensity);
        material.SetColor(ColorId, GetColor(original, "_Color", Color.white));
        material.SetFloat(CustomColorsId, GetFloat(original, "_CustomColors", 0f));
        return material;
    }

    /// <summary>
    /// The legacy shaders' "Displacement Strength" (10 to 1024 in practice) to a screen-UV offset.
    /// </summary>
    private static float DisplacementToScreenUV(float strength) =>
        Mathf.Min(0.003f * Mathf.Sqrt(Mathf.Max(strength, 0f)), 0.05f);

    private static Vector4 GetScrollVelocity(Material original) =>
        GetFloat(original, "_ScrollUV", 0f) > 0f && original.HasProperty("_ScrollUVVelocity")
            ? original.GetVector("_ScrollUVVelocity")
            : Vector4.zero;

    private static void CopyMainTexture(Material original, Material material, Texture? texture)
    {
        if (texture == null) return;
        material.SetTexture(MainTexId, texture);
        if (original.HasProperty(MainTexId) && original.GetTexture(MainTexId) == texture)
        {
            material.SetTextureScale(MainTexId, original.GetTextureScale(MainTexId));
            material.SetTextureOffset(MainTexId, original.GetTextureOffset(MainTexId));
        }
    }

    #endregion

    #region SabersCore/LegacyLit

    private static class LitProps
    {
        public const string MainTex = "_MainTex";
        public const string AlbedoColor = "_AlbedoColor";
        public const string UseVertexColor = "_UseVertexColor";
        public const string Color = "_Color";
        public const string CustomColors = "_CustomColors";
        public const string CustomColorsAlbedo = "_CustomColorsAlbedo";
        public const string CustomColorsEmissive = "_CustomColorsEmissive";
        public const string Lit = "_Lit";
        public const string LightDir = "_LightDir";
        public const string LightColor = "_LightColor";
        public const string AmbientLight = "_AmbientLight";
        public const string BumpMap = "_BumpMap";
        public const string BumpScale = "_BumpScale";
        public const string MetallicGlossMap = "_MetallicGlossMap";
        public const string UseMetallicGlossMap = "_UseMetallicGlossMap";
        public const string Metallic = "_Metallic";
        public const string Smoothness = "_Smoothness";
        public const string OcclusionMap = "_OcclusionMap";
        public const string OcclusionStrength = "_OcclusionStrength";
        public const string EmissionMap = "_EmissionMap";
        public const string EmissionColor = "_EmissionColor";
        public const string Glow = "_Glow";
        public const string GlowFromEmission = "_GlowFromEmission";
        public const string RimColor = "_RimColor";
        public const string RimTintBySaber = "_RimTintBySaber";
        public const string RimBias = "_RimBias";
        public const string RimScale = "_RimScale";
        public const string RimPower = "_RimPower";
        public const string RimAlpha = "_RimAlpha";
        public const string Refraction = "_Refraction";
        public const string DistortionMap = "_DistortionMap";
        public const string DistortionStrength = "_DistortionStrength";
        public const string ProceduralNoise = "_ProceduralNoise";
        public const string PanSpeed = "_PanSpeed";
        public const string SceneTint = "_SceneTint";
        public const string Cubemap = "_Cubemap";
        public const string ReflectionStrength = "_ReflectionStrength";
        public const string AlphaTest = "_AlphaTest";
        public const string Cutoff = "_Cutoff";
        public const string SrcBlend = "_SrcBlend";
        public const string DstBlend = "_DstBlend";
        public const string SrcBlendA = "_SrcBlendA";
        public const string DstBlendA = "_DstBlendA";
        public const string ZWrite = "_ZWrite";
        public const string Cull = "_Cull";
    }

    private enum Blending { Opaque, Cutout, AlphaBlend, Additive }

    /// <summary>
    /// BeatSaber/Uber: Unity Standard-like inputs plus a fake light (_LightDir/_LightColor/_AmbientLight),
    /// saber color tinting of albedo and/or emission, and an optional GrabPass refraction (_GRABPASS_ON).
    /// </summary>
    private static string LitFromUber(Material original, Material lit)
    {
        CopyCommonColor(original, lit);
        CopyTexture(original, "_MainTex", lit, LitProps.MainTex);
        lit.SetColor(LitProps.AlbedoColor, GetColor(original, "_AlbedoColor", Color.white));
        lit.SetFloat(LitProps.CustomColorsAlbedo, original.IsKeywordEnabled("_TINT_ALBEDO") ? GetFloat(original, "_CustomColorsAlbedo", 0f) : 0f);
        lit.SetFloat(LitProps.CustomColorsEmissive, original.IsKeywordEnabled("_TINT_EMISSION") ? GetFloat(original, "_CustomColorsEmissive", 0f) : 0f);
        CopyFakeLight(original, lit, "_LightDir", "_LightColor", "_AmbientLight", negateLightDir: false);

        if (original.IsKeywordEnabled("_NORMALMAP") && CopyTexture(original, "_BumpMap", lit, LitProps.BumpMap))
            lit.SetFloat(LitProps.BumpScale, GetFloat(original, "_BumpScale", 1f));
        if (original.IsKeywordEnabled("_METALLICGLOSSMAP") && CopyTexture(original, "_MetallicGlossMap", lit, LitProps.MetallicGlossMap))
        {
            lit.SetFloat(LitProps.UseMetallicGlossMap, 1f);
            lit.SetFloat(LitProps.Smoothness, GetFloat(original, "_GlossMapScale", 1f));
        }
        else
        {
            lit.SetFloat(LitProps.Metallic, GetFloat(original, "_Metallic", 0f));
            lit.SetFloat(LitProps.Smoothness, GetFloat(original, "_Glossiness", 0.5f));
        }
        if (CopyTexture(original, "_OcclusionMap", lit, LitProps.OcclusionMap))
            lit.SetFloat(LitProps.OcclusionStrength, GetFloat(original, "_OcclusionStrength", 1f));

        var emissionColor = GetColor(original, "_EmissionColor", Color.black);
        var hasEmissionMap = CopyTexture(original, "_EmissionMap", lit, LitProps.EmissionMap);
        lit.SetColor(LitProps.EmissionColor, emissionColor);
        // With an emission map only its bright parts glow; without one the legacy _Glow applied everywhere
        lit.SetFloat(LitProps.GlowFromEmission, hasEmissionMap && emissionColor.maxColorComponent > 0f ? 1f : 0f);

        lit.SetFloat(LitProps.Cull, GetFloat(original, "_Culling", 2f));
        lit.renderQueue = original.renderQueue;

        if (original.IsKeywordEnabled("_GRABPASS_ON"))
        {
            // The surface is composited over the refracted scene by its albedo alpha in the shader
            lit.SetFloat(LitProps.Refraction, 1f);
            CopyTexture(original, "_DistortionMap", lit, LitProps.DistortionMap);
            lit.SetFloat(LitProps.DistortionStrength, Mathf.Clamp(GetFloat(original, "_DistortionIntensity", 0f) * 0.03f, 0f, 0.05f));
            SetBlending(lit, Blending.Opaque, zWrite: GetFloat(original, "_ZWrite", 1f));
            return "Uber refraction";
        }

        switch ((int)GetFloat(original, "_Mode", 0f))
        {
            case 0:
                SetBlending(lit, Blending.Opaque, zWrite: 1f);
                break;
            case 1:
                SetBlending(lit, Blending.Cutout, zWrite: 1f);
                lit.SetFloat(LitProps.Cutoff, GetFloat(original, "_Cutoff", 0.5f));
                break;
            default:
                // Fade or Transparent: keep the material's own blend factors
                SetBlending(lit, Blending.AlphaBlend, zWrite: GetFloat(original, "_ZWrite", 0f));
                lit.SetFloat(LitProps.SrcBlend, GetFloat(original, "_SrcBlend", (float)BlendMode.SrcAlpha));
                lit.SetFloat(LitProps.DstBlend, GetFloat(original, "_DstBlend", (float)BlendMode.OneMinusSrcAlpha));
                break;
        }
        return "Uber";
    }

    /// <summary>
    /// BeatSaber/Standard: _Color is both the surface color and the saber color, lit by a fake light
    /// (_LightDir/_LightIntensity/_Ambient), with a fresnel rim (_Scale/_Power) and a glow mask (_GlowTex).
    /// </summary>
    private static string LitFromBeatSaberStandard(Material original, Material lit)
    {
        CopyCommonColor(original, lit);
        CopyTexture(original, "_MainTex", lit, LitProps.MainTex);
        lit.SetFloat(LitProps.CustomColorsAlbedo, 1f);
        if (CopyTexture(original, "_NormalTex", lit, LitProps.BumpMap))
            lit.SetFloat(LitProps.BumpScale, GetFloat(original, "_BumpScale", 1f));
        CopyTexture(original, "_MetalTex", lit, LitProps.MetallicGlossMap);
        lit.SetFloat(LitProps.Metallic, GetFloat(original, "_Metallic", 0f));
        lit.SetFloat(LitProps.Smoothness, GetFloat(original, "_Smoothness", 0.5f));

        // Its _LightDir points the way the light travels, (0, -1, -2) in practice
        lit.SetVector(LitProps.LightDir, -GetVector(original, "_LightDir", new Vector4(0f, -1f, -1f, 0f)));
        lit.SetColor(LitProps.LightColor, Color.white * GetFloat(original, "_LightIntensity", 1f));
        lit.SetColor(LitProps.AmbientLight, Color.white * GetFloat(original, "_Ambient", 0.25f));

        lit.SetColor(LitProps.RimColor, Color.white * 0.5f);
        lit.SetFloat(LitProps.RimTintBySaber, 1f);
        lit.SetFloat(LitProps.RimScale, GetFloat(original, "_Scale", 0f));
        lit.SetFloat(LitProps.RimPower, Mathf.Max(GetFloat(original, "_Power", 2f), 0.01f));

        if (CopyTexture(original, "_GlowTex", lit, LitProps.EmissionMap))
        {
            lit.SetColor(LitProps.EmissionColor, Color.white);
            lit.SetFloat(LitProps.CustomColorsEmissive, 1f);
            lit.SetFloat(LitProps.Glow, 1f);
            lit.SetFloat(LitProps.GlowFromEmission, 1f);
        }

        SetBlending(lit, Blending.Opaque, zWrite: 1f);
        lit.renderQueue = original.renderQueue;
        return "Standard";
    }

    /// <summary>
    /// BeatSaber/GlassRefraction: the scene behind bent by a normal map (_BumpMap, _Distortion), plus a
    /// cubemap reflection that _RefractAmount fades out.
    /// </summary>
    private static string LitFromGlassRefraction(Material original, Material lit)
    {
        lit.SetFloat(LitProps.Lit, 0f);
        lit.SetColor(LitProps.AlbedoColor, Color.clear);
        lit.SetFloat(LitProps.Refraction, 1f);
        if (CopyTexture(original, "_BumpMap", lit, LitProps.BumpMap)) lit.SetFloat(LitProps.BumpScale, 1f);
        // _Distortion was in grab-texture pixels (0-128)
        lit.SetFloat(LitProps.DistortionStrength, Mathf.Clamp(GetFloat(original, "_Distortion", 0f) * 0.0004f, 0f, 0.05f));
        if (CopyTexture(original, "_MainTex", lit, LitProps.MainTex))
        {
            // The main texture tinted the glass; approximate with its average color
            var tex = original.GetTexture("_MainTex");
            lit.SetColor(LitProps.SceneTint, tex is Texture2D { isReadable: true } t2 ? AverageColor(t2) : Color.white);
        }
        CopyTexture(original, "_Cubemap", lit, LitProps.Cubemap);
        lit.SetFloat(LitProps.ReflectionStrength, 1f - Mathf.Clamp01(GetFloat(original, "_RefractAmount", 0f)));
        SetBlending(lit, Blending.Opaque, zWrite: 1f);
        lit.renderQueue = original.renderQueue;
        return "glass refraction";
    }

    /// <summary>
    /// FX/Crystal (a variant of Unity's stained bump-distort glass): the scene behind, bent by a normal map
    /// (_BumpMap, _BumpAmt), lit up by _EmissionColor (its alpha the strength). The emission is drawn as a tint
    /// that grows towards the edges, since the refraction replaces the surface color.
    /// </summary>
    private static string LitFromCrystal(Material original, Material lit)
    {
        lit.SetFloat(LitProps.Lit, 0f);
        lit.SetColor(LitProps.AlbedoColor, Color.clear);
        lit.SetFloat(LitProps.Refraction, 1f);
        if (CopyTexture(original, "_BumpMap", lit, LitProps.BumpMap)) lit.SetFloat(LitProps.BumpScale, 1f);
        // _BumpAmt was in grab-texture pixels (0-128)
        lit.SetFloat(LitProps.DistortionStrength, Mathf.Clamp(GetFloat(original, "_BumpAmt", 10f) * 0.0004f, 0f, 0.05f));
        var emission = GetColor(original, "_EmissionColor", Color.clear);
        lit.SetColor(LitProps.RimColor, new Color(emission.r, emission.g, emission.b, 1f));
        lit.SetFloat(LitProps.RimTintBySaber, 0f);
        lit.SetFloat(LitProps.RimBias, emission.a);
        lit.SetFloat(LitProps.RimScale, 1f);
        lit.SetFloat(LitProps.RimPower, 2f);
        SetBlending(lit, Blending.Opaque, zWrite: 1f);
        lit.renderQueue = original.renderQueue;
        return "crystal refraction";
    }

    /// <summary>
    /// Purp1e/Fresnel: an unlit additive fresnel glow in the saber color. Version 2 has _FresnelIntensity/_Power;
    /// version 1 has _Bias/_Power/_Opacity.
    /// </summary>
    private static string LitFromFresnel(Material original, Material lit)
    {
        CopyCommonColor(original, lit);
        lit.SetFloat(LitProps.Lit, 0f);
        lit.SetColor(LitProps.AlbedoColor, new Color(0f, 0f, 0f, GetFloat(original, "_Opacity", 1f)));
        lit.SetColor(LitProps.RimColor, Color.white);
        lit.SetFloat(LitProps.RimTintBySaber, 1f);
        lit.SetFloat(LitProps.RimBias, original.HasProperty("_Bias") ? GetFloat(original, "_Bias", 0f) * 0.25f : 0f);
        lit.SetFloat(LitProps.RimScale, GetFloat(original, "_FresnelIntensity", 1f));
        lit.SetFloat(LitProps.RimPower, Mathf.Max(GetFloat(original, "_Power", 2f), 0.01f));
        lit.SetFloat(LitProps.RimAlpha, 1f);
        SetBlending(lit, Blending.Additive, zWrite: 0f);
        lit.renderQueue = Math.Max(original.renderQueue, (int)RenderQueue.Transparent);
        return "fresnel";
    }

    /// <summary>
    /// Mawntee Surface Rain: a blurred, rain-streaked, glitching screen refraction. Approximated as a procedural
    /// scrolling refraction with a saber-colored fresnel edge.
    /// </summary>
    private static string LitFromSurfaceRain(Material original, Material lit)
    {
        CopyCommonColor(original, lit);
        lit.SetFloat(LitProps.Lit, 0f);
        lit.SetColor(LitProps.AlbedoColor, Color.clear);
        lit.SetFloat(LitProps.Refraction, 1f);
        lit.SetFloat(LitProps.ProceduralNoise, 1f);
        lit.SetFloat(LitProps.DistortionStrength, Mathf.Clamp(GetFloat(original, "_dis", 0.5f) * 0.02f, 0.002f, 0.03f));
        var pan = GetVector(original, "_PanSpeed", Vector4.zero);
        lit.SetVector(LitProps.PanSpeed, pan == Vector4.zero ? new Vector4(0f, 0.1f, 0f, 0f) : pan);
        lit.SetColor(LitProps.SceneTint, Color.white * Mathf.Clamp(GetFloat(original, "_fogBright", 1f), 0.5f, 1.5f));
        lit.SetColor(LitProps.RimColor, Color.white * 0.5f);
        lit.SetFloat(LitProps.RimTintBySaber, 1f);
        lit.SetFloat(LitProps.RimScale, GetFloat(original, "_FresnelScale", 1f) * 0.5f);
        lit.SetFloat(LitProps.RimPower, Mathf.Max(GetFloat(original, "_FresnelPower", 2f), 0.01f));
        lit.SetFloat(LitProps.Cull, GetFloat(original, "_CullMode", 2f));
        SetBlending(lit, Blending.Opaque, zWrite: GetFloat(original, "_ZWrite", 1f));
        lit.renderQueue = original.renderQueue;
        return "rain refraction (approximate)";
    }

    /// <summary>
    /// Particles/Standard Unlit (its GrabPass was the optional distortion): texture times color times vertex color.
    /// </summary>
    private static string LitFromParticlesUnlit(Material original, Material lit)
    {
        lit.SetFloat(LitProps.Lit, 0f);
        CopyTexture(original, "_MainTex", lit, LitProps.MainTex);
        lit.SetColor(LitProps.AlbedoColor, GetColor(original, "_Color", Color.white));
        lit.SetFloat(LitProps.UseVertexColor, 1f);
        if (GetFloat(original, "_EmissionEnabled", 0f) > 0f)
        {
            CopyTexture(original, "_EmissionMap", lit, LitProps.EmissionMap);
            lit.SetColor(LitProps.EmissionColor, GetColor(original, "_EmissionColor", Color.black));
        }
        lit.SetFloat(LitProps.Cull, GetFloat(original, "_Cull", 2f));
        CopyBlendingByMode(original, lit);
        return "particles";
    }

    /// <summary>
    /// Any other GrabPass shader: its main texture and color, lit by a default fake light, so it at least shows.
    /// </summary>
    private static string LitFallback(Material original, Material lit)
    {
        CopyCommonColor(original, lit);
        CopyTexture(original, "_MainTex", lit, LitProps.MainTex);
        lit.SetFloat(LitProps.CustomColorsAlbedo, 1f);
        if (CopyTexture(original, "_BumpMap", lit, LitProps.BumpMap))
            lit.SetFloat(LitProps.BumpScale, GetFloat(original, "_BumpScale", 1f));
        if (CopyTexture(original, "_EmissionMap", lit, LitProps.EmissionMap))
            lit.SetColor(LitProps.EmissionColor, GetColor(original, "_EmissionColor", Color.black));
        lit.SetFloat(LitProps.Metallic, GetFloat(original, "_Metallic", 0f));
        lit.SetFloat(LitProps.Smoothness, GetFloat(original, "_Glossiness", 0.5f));
        lit.SetFloat(LitProps.Cull, GetFloat(original, "_Cull", GetFloat(original, "_Culling", GetFloat(original, "_CullMode", 2f))));
        CopyBlendingByMode(original, lit);
        return "fallback";
    }

    // _Color is the slot SabersCore writes the saber color to; _CustomColors/_Glow decide whether it does
    private static void CopyCommonColor(Material original, Material lit)
    {
        lit.SetColor(LitProps.Color, GetColor(original, "_Color", Color.white));
        lit.SetFloat(LitProps.CustomColors, GetFloat(original, "_CustomColors", 0f));
        lit.SetFloat(LitProps.Glow, GetFloat(original, "_Glow", 0f));
    }

    private static void CopyFakeLight(Material original, Material lit, string dir, string color, string ambient, bool negateLightDir)
    {
        var lightDir = GetVector(original, dir, new Vector4(0f, 1f, 1f, 0f));
        lit.SetVector(LitProps.LightDir, negateLightDir ? -lightDir : lightDir);
        lit.SetColor(LitProps.LightColor, GetColor(original, color, Color.white));
        lit.SetColor(LitProps.AmbientLight, GetColor(original, ambient, new Color(0.25f, 0.25f, 0.25f, 1f)));
    }

    // Unity Standard-style _Mode (0 opaque, 1 cutout, 2+ blended with the material's _SrcBlend/_DstBlend), or the queue
    private static void CopyBlendingByMode(Material original, Material lit)
    {
        var mode = original.HasProperty("_Mode")
            ? (int)GetFloat(original, "_Mode", 0f)
            : original.renderQueue > (int)RenderQueue.GeometryLast ? 2 : 0;
        lit.renderQueue = original.renderQueue;
        switch (mode)
        {
            case 0:
                SetBlending(lit, Blending.Opaque, zWrite: 1f);
                break;
            case 1:
                SetBlending(lit, Blending.Cutout, zWrite: 1f);
                lit.SetFloat(LitProps.Cutoff, GetFloat(original, "_Cutoff", 0.5f));
                break;
            default:
                SetBlending(lit, Blending.AlphaBlend, zWrite: GetFloat(original, "_ZWrite", 0f));
                lit.SetFloat(LitProps.SrcBlend, GetFloat(original, "_SrcBlend", (float)BlendMode.SrcAlpha));
                lit.SetFloat(LitProps.DstBlend, GetFloat(original, "_DstBlend", (float)BlendMode.OneMinusSrcAlpha));
                break;
        }
    }

    private static void SetBlending(Material lit, Blending blending, float zWrite)
    {
        var (src, dst, srcA, dstA) = blending switch
        {
            Blending.Additive => (BlendMode.One, BlendMode.One, BlendMode.One, BlendMode.One),
            // Blended surfaces leave the bloom (alpha) of what's behind them untouched
            Blending.AlphaBlend => (BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, BlendMode.Zero, BlendMode.One),
            _ => (BlendMode.One, BlendMode.Zero, BlendMode.One, BlendMode.Zero)
        };
        lit.SetFloat(LitProps.SrcBlend, (float)src);
        lit.SetFloat(LitProps.DstBlend, (float)dst);
        lit.SetFloat(LitProps.SrcBlendA, (float)srcA);
        lit.SetFloat(LitProps.DstBlendA, (float)dstA);
        lit.SetFloat(LitProps.ZWrite, zWrite);
        lit.SetFloat(LitProps.AlphaTest, blending == Blending.Cutout ? 1f : 0f);
    }

    /// <returns>Whether the original had a texture there</returns>
    private static bool CopyTexture(Material original, string from, Material lit, string to)
    {
        if (!original.HasProperty(from)) return false;
        var texture = original.GetTexture(from);
        if (texture == null) return false;
        lit.SetTexture(to, texture);
        if (texture.dimension == TextureDimension.Tex2D)
        {
            lit.SetTextureScale(to, original.GetTextureScale(from));
            lit.SetTextureOffset(to, original.GetTextureOffset(from));
        }
        return true;
    }

    private static Color AverageColor(Texture2D texture)
    {
        var pixels = texture.GetPixels32(texture.mipmapCount - 1);
        if (pixels.Length == 0) return Color.white;
        float r = 0, g = 0, b = 0;
        foreach (var p in pixels) { r += p.r; g += p.g; b += p.b; }
        var n = pixels.Length * 255f;
        return new Color(r / n, g / n, b / n, 1f);
    }

    #endregion

    private static Material? TryCreateUber(Material original, out bool needsOpaqueTexture)
    {
        needsOpaqueTexture = false;
        LoadShaders();
        if (!shaders.TryGetValue(UberShaderName, out var shader) || shader == null) return null;

        // keywords the new shader doesn't declare are dropped and the queue resets when the shader changes
        var keywords = original.shaderKeywords;
        var uber = new Material(original) { shader = shader, shaderKeywords = keywords, renderQueue = original.renderQueue };

        if (uber.IsKeywordEnabled(UberGrabPassKeyword))
        {
            needsOpaqueTexture = true;
            uber.renderQueue = Math.Max(uber.renderQueue, FirstQueueAfterOpaqueTexture);
        }
        return uber;
    }

    private static Material? NewMaterial(string shaderName)
    {
        LoadShaders();
        return shaders.TryGetValue(shaderName, out var shader) && shader != null ? new Material(shader) : null;
    }

    private static void LoadShaders()
    {
        if (loadAttempted) return;
        loadAttempted = true;
        try
        {
            using var stream = typeof(LegacyShaderReplacement).Assembly.GetManifestResourceStream(BundleResource);
            if (stream == null)
            {
                Plugin.Log.Error($"Embedded resource {BundleResource} is missing");
                return;
            }
            var bytes = new byte[stream.Length];
            _ = stream.Read(bytes, 0, bytes.Length);
            // The bundle stays loaded for the session: materials keep referencing its shaders
            var bundle = AssetBundle.LoadFromMemory(bytes);
            var loaded = bundle != null ? bundle.LoadAllAssets<Shader>() : [];
            foreach (var name in new[] { DistortionShaderName, LitShaderName, UberShaderName })
            {
                var shader = loaded.FirstOrDefault(s => s.name == name);
                shaders[name] = shader;
                if (shader == null) Plugin.Log.Error($"Could not load shader {name} from the embedded bundle");
                else if (!shader.isSupported) Plugin.Log.Warn($"Shader {name} reports it is not supported on this GPU");
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error($"Could not load the legacy replacement shaders\n{ex}");
        }
    }

    private static float GetFloat(Material material, string name, float fallback) =>
        material.HasProperty(name) ? material.GetFloat(name) : fallback;

    private static Color GetColor(Material material, string name, Color fallback) =>
        material.HasProperty(name) ? material.GetColor(name) : fallback;

    private static Vector4 GetVector(Material material, string name, Vector4 fallback) =>
        material.HasProperty(name) ? material.GetVector(name) : fallback;

    private static void CopyFloat(Material from, Material to, string name, int id)
    {
        if (from.HasProperty(name)) to.SetFloat(id, from.GetFloat(name));
    }
}
