using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using Zenject;

namespace SabersCore.Services;

/// <summary>
/// Draws the built-in-pipeline passes (LightMode ForwardBase or Vertex) of legacy .saber materials, which URP never runs.
/// Many legacy saber shaders draw only in those passes, so without this they're invisible.
/// A URP pass is enqueued on every camera; it only draws renderers flagged with <see cref="RenderingLayer"/>,
/// which <see cref="Models.Legacy.LegacySaber"/> sets on its renderers. The built-in light inputs those
/// shaders read are given a fixed fake light, since URP doesn't set them.
/// </summary>
internal class LegacyPassRenderer : IInitializable, IDisposable
{
    /// <summary>
    /// The rendering layer bit marking legacy saber renderers
    /// </summary>
    public const uint RenderingLayer = 1u << 30;

    private static readonly int WorldSpaceLightPos0Id = Shader.PropertyToID("_WorldSpaceLightPos0");
    private static readonly int LightColor0Id = Shader.PropertyToID("_LightColor0");

    private readonly LegacyDrawPass opaquePass = new("SabersCore Legacy ForwardBase (opaque)", RenderQueueRange.opaque,
        SortingCriteria.CommonOpaque, RenderPassEvent.AfterRenderingOpaques);
    private readonly LegacyDrawPass transparentPass = new("SabersCore Legacy ForwardBase (transparent)", RenderQueueRange.transparent,
        SortingCriteria.CommonTransparent, RenderPassEvent.AfterRenderingTransparents);

    private bool loggedFirstUse;

    public void Initialize()
    {
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
        var compatibility = GraphicsSettings.TryGetRenderPipelineSettings<RenderGraphSettings>(out var settings) && settings.enableRenderCompatibilityMode;
        Plugin.Log.Info($"Legacy saber pass renderer ready (URP render graph: {(compatibility ? "off, compatibility mode" : "on")})");
    }

    public void Dispose() => RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;

    private void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
    {
        if (camera.cameraType is CameraType.Preview or CameraType.Reflection) return;
        if (!camera.TryGetComponent<UniversalAdditionalCameraData>(out var cameraData)) return;
        var renderer = cameraData.scriptableRenderer;
        if (renderer == null) return;

        // Fake directional light for the built-in lighting inputs: from above and in front, white
        Shader.SetGlobalVector(WorldSpaceLightPos0Id, new Vector4(0f, 0.7071f, -0.7071f, 0f));
        Shader.SetGlobalColor(LightColor0Id, new Color(0.8f, 0.8f, 0.8f, 1f));

        renderer.EnqueuePass(opaquePass);
        renderer.EnqueuePass(transparentPass);

        if (!loggedFirstUse)
        {
            loggedFirstUse = true;
            Plugin.Log.Info($"Legacy saber passes enqueued on camera '{camera.name}'");
        }
    }

    private class LegacyDrawPass : ScriptableRenderPass
    {
        // Vertex: the older vertex-lit passes, which some unlit legacy shaders use as their only pass
        private static readonly List<ShaderTagId> ShaderTags = [new("ForwardBase"), new("Vertex")];

        private readonly string name;
        private readonly RenderQueueRange queueRange;
        private readonly SortingCriteria sorting;

        public LegacyDrawPass(string name, RenderQueueRange queueRange, SortingCriteria sorting, RenderPassEvent passEvent)
        {
            this.name = name;
            this.queueRange = queueRange;
            this.sorting = sorting;
            profilingSampler = new ProfilingSampler(name);
            renderPassEvent = passEvent;
        }

        private class PassData
        {
            public RendererListHandle RendererList;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var resourceData = frameData.Get<UniversalResourceData>();
            var renderingData = frameData.Get<UniversalRenderingData>();
            var cameraData = frameData.Get<UniversalCameraData>();
            var lightData = frameData.Get<UniversalLightData>();

            var drawingSettings = RenderingUtils.CreateDrawingSettings(ShaderTags, renderingData, cameraData, lightData, sorting);
            var filteringSettings = new FilteringSettings(queueRange, ~0, RenderingLayer);
            var listParams = new RendererListParams(renderingData.cullResults, drawingSettings, filteringSettings);

            using var builder = renderGraph.AddRasterRenderPass<PassData>(name, out var passData, profilingSampler);
            passData.RendererList = renderGraph.CreateRendererList(listParams);
            builder.UseRendererList(passData.RendererList);
            builder.SetRenderAttachment(resourceData.activeColorTexture, 0);
            builder.SetRenderAttachmentDepth(resourceData.activeDepthTexture, AccessFlags.Write);
            builder.SetRenderFunc(static (PassData data, RasterGraphContext context) => context.cmd.DrawRendererList(data.RendererList));
        }
    }
}
