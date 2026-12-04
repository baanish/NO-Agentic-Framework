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
/// camera rather than on the level's volume, whose enabled state the game reads.
/// </para>
/// </summary>
internal sealed class Potato : MonoBehaviour
{
    const float RenderScale = 0.5f, LodBias = 0.25f, CloudDetail = 0.1f;

    static readonly FieldInfo GrassEnabled = AccessTools.Field(typeof(DetailSettings), "_grassEnabled");
    static readonly FieldInfo TreeRange = AccessTools.Field(typeof(DetailSettings), "_treeRangeMultiplier");
    static readonly FieldInfo Clouds = AccessTools.Field(typeof(GraphicsHelper), "_cloudDetail");

    internal Trace Trace = null!;
    float nextAt;
    bool told;

    void Awake() => SceneManager.sceneLoaded += (_, _) => nextAt = 0f;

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
        QualitySettings.anisotropicFiltering = AnisotropicFiltering.Disable;
        QualitySettings.lodBias = LodBias;
        if (PlayerSettings.DetailSettings is { } detail)
        {
            GrassEnabled.SetValue(detail, false);
            TreeRange.SetValue(detail, DetailSettings.TreeRangeMultiplierMin);
        }

        if (PlayerSettings.graphics is { } graphics)
        {
            Clouds.SetValue(graphics, CloudDetail);
        }

        foreach (var camera in Camera.allCameras)
        {
            if (camera.TryGetComponent<UniversalAdditionalCameraData>(out var data))
            {
                data.renderPostProcessing = false;
            }
        }

        if (!told)
        {
            told = true;
            var overrides = FormattableString.Invariant(
                $"shadows=off,soft_shadows=off,additional_lights=0,msaa=1,render_scale={RenderScale},anisotropic=off,lod_bias={LodBias},grass=off,tree_range={DetailSettings.TreeRangeMultiplierMin},cloud_detail={CloudDetail},post_processing=off");
            Plugin.Log.LogInfo("Potato graphics: " + overrides);
            Trace.Event(EventNames.Potato, (EventFields.Overrides, overrides));
        }
    }
}
