using System;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Effects;
using NoAgenticFramework.Shared;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace NoAgenticFramework;

/// <summary>
/// With <c>--potato</c> (<see cref="Protocol.PotatoFlag"/>): holds the game's graphics at the lightest GPU load for this process.
/// Every cut goes through the URP asset, QualitySettings, a camera or a private field of the game's settings objects, never a
/// settings property, since those write PlayerPrefs. The game re-applies its own settings when a scene loads or the graphics
/// menu changes, so the cuts are applied again on the first frame after a scene loads and once a second.
/// <para>
/// Left out on purpose: the texture mip limit, since the game reads textures on the CPU for AI pathing (NodeGrid.cs:49), terrain
/// colour (MapSettings.cs:145) and clouds (CloudLayer.cs:234), and anything the simulation reads. Cloud detail only scales the
/// particles drawn; IR cloud occlusion comes from the weather alone (LevelInfo.GetCloudOcclusion). Post processing goes off per
/// camera rather than on the level's volume, whose enabled state the game reads. The game reads no camera's far clip plane or
/// culling mask and no renderer's visibility, and LOD groups switch renderers, never colliders, so the draw distance, LOD bias and
/// culling mask change only what is drawn. The tree range goes below the menu's minimum, to none: it only sizes the GPU's cull.
/// </para>
/// <para>
/// With <c>--headless</c> (<see cref="Headless"/>) every camera culls everything as well, set as each one starts to render so
/// a camera enabled or rendered by hand between sweeps is caught too. The game still runs its cameras, which it reads
/// (Camera.main), but draws no scene; screen-space UI draws without a camera and stays. Unity's batch mode would draw nothing at all, but the game then takes
/// itself for a dedicated server and turns off every radar (Radar.Awake) and its effects.
/// </para>
/// </summary>
internal sealed class Potato : MonoBehaviour
{
    const float RenderScale = 0.1f, LodBias = 0.01f, CloudDetail = 0.1f, TreeRange = 0f, DrawDistance = 2000f;

    static readonly FieldInfo GrassEnabled = AccessTools.Field(typeof(DetailSettings), "_grassEnabled");
    static readonly FieldInfo TreeRangeField = AccessTools.Field(typeof(DetailSettings), "_treeRangeMultiplier");
    static readonly FieldInfo Clouds = AccessTools.Field(typeof(GraphicsHelper), "_cloudDetail");

    internal Trace Trace = null!;
    internal bool Headless;
    float nextAt;
    bool told;

    void Awake()
    {
        SceneManager.sceneLoaded += (_, _) => nextAt = 0f;
        RenderPipelineManager.beginCameraRendering += (_, camera) =>
        {
            if (Headless)
            {
                camera.cullingMask = 0;
            }
        };
    }

    void Update()
    {
        if (Time.unscaledTime < nextAt)
        {
            return;
        }

        nextAt = Time.unscaledTime + 1f;
        if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset urp)
        {
            return;
        }

        UnityGraphicsBullshit.MainLightCastShadows = false;
        UnityGraphicsBullshit.AdditionalLightCastShadows = false;
        UnityGraphicsBullshit.SoftShadowsEnabled = false;
        urp.maxAdditionalLightsCount = 0;
        urp.msaaSampleCount = 1;
        urp.renderScale = RenderScale;
        urp.supportsHDR = false;
        urp.supportsCameraDepthTexture = false;
        urp.supportsCameraOpaqueTexture = false;
        QualitySettings.anisotropicFiltering = AnisotropicFiltering.Disable;
        QualitySettings.lodBias = LodBias;
        QualitySettings.pixelLightCount = 0;
        QualitySettings.realtimeReflectionProbes = false;
        QualitySettings.softParticles = false;
        if (PlayerSettings.DetailSettings is { } detail)
        {
            GrassEnabled.SetValue(detail, false);
            TreeRangeField.SetValue(detail, TreeRange);
        }

        if (PlayerSettings.graphics is { } graphics)
        {
            Clouds.SetValue(graphics, CloudDetail);
        }

        foreach (var camera in Camera.allCameras)
        {
            camera.farClipPlane = DrawDistance;
            if (camera.TryGetComponent<UniversalAdditionalCameraData>(out var data))
            {
                data.renderPostProcessing = false;
            }
        }

        if (!told)
        {
            told = true;
            var overrides = FormattableString.Invariant(
                $"shadows=off,soft_shadows=off,additional_lights=0,pixel_lights=0,msaa=1,hdr=off,depth_texture=off,opaque_texture=off,render_scale={RenderScale},anisotropic=off,lod_bias={LodBias},reflection_probes=off,soft_particles=off,grass=off,tree_range={TreeRange},cloud_detail={CloudDetail},draw_distance={DrawDistance},post_processing=off{(Headless ? ",culling_mask=nothing" : "")}");
            Plugin.Log.LogInfo((Headless ? "Headless graphics: " : "Potato graphics: ") + overrides);
            Trace.Event(EventNames.Potato, (EventFields.Overrides, overrides));
        }
    }
}
