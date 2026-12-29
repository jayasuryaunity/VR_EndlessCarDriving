using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace EndlessCarDriving.Core
{
    /// <summary>
    /// Quest frame budget keeper. Draws the eyes through the on-tile renderer, and raises or lowers the foveation of the
    /// screen edges with the measured GPU time, so the centre of the view always keeps its full resolution.
    /// Left stick click shows FPS and timings in the headset; right stick click then compares the two render paths.
    /// </summary>
    public sealed class VRPerformanceGovernor : MonoBehaviour
    {
        // Index in the renderer list of Mobile_RPAsset. Renderer 0 stays the default for mirrors and UI cameras.
        private const int OnTileRendererIndex = 1;

        // Off, Low, Medium, High, High Top. Menus start at Off, because their side panels sit where foveation blurs most.
        private static readonly float[] FoveationSteps = { 0f, 0.25f, 0.5f, 0.75f, 1f };
        // One entry per RENDER QUALITY choice, from HIGH to LOW
        private static readonly float[] QuestRenderScales = { 1.14f, 1.08f, 1.02f };
        private static readonly float[] DesktopRenderScales = { 1.05f, 0.9f, 0.75f };
        private const int DriveStartStep = 2;
        private const int DriveMinStep = 1;
        private const int MenuMaxStep = 2;
        private const int CalmChecksToSharpen = 4; // sharpen slowly, so the edges do not pop back and forth
        private const int OverBudgetChecksToRescale = 3;
        private const float CheckInterval = 1.0f;
        private const float HudInterval = 0.5f;

        private static readonly List<XRDisplaySubsystem> Displays = new List<XRDisplaySubsystem>();

        private Camera eye;
        private XRDisplaySubsystem display;
        private int step;
        private int driveStep = DriveStartStep;
        private bool driving;
        private int calmChecks, overBudgetChecks;
        private bool rescalePending;
        private int scaleIndex;
        private int shownQuality = -1;
        private bool onTile;
        private float gpuMs, cpuMs;
        private float nextCheck, nextHud;
        private int hudFrames;
        private float hudTime, hudWorst;
        private TextMeshPro hud;
        private readonly StringBuilder text = new StringBuilder(160);

        public static void Attach(Camera eyeCamera)
        {
            if (eyeCamera == null || eyeCamera.GetComponent<VRPerformanceGovernor>() != null) return;
            eyeCamera.gameObject.AddComponent<VRPerformanceGovernor>().eye = eyeCamera;
        }

        private void Start()
        {
            if (eye == null) eye = GetComponent<Camera>();
            // Stay on Renderer 0 (Mobile_Renderer): On-Tile PostProcess merges 4x MSAA scene buffers with Quest's 1x XR backbuffer and breaks Vulkan RenderPass creation.
            SetOnTile(false);
            SetDriving(false);
            GameSettings.Changed += ApplySettings;
            ApplySettings();
        }

        private void OnDestroy() => GameSettings.Changed -= ApplySettings;

        private void ApplySettings()
        {
            if (eye == null) return;
            eye.GetUniversalAdditionalCameraData().renderShadows = GameSettings.Shadows.Value == 1;
            ShowHud(GameSettings.ShowFps.Value == 1);

            int quality = GameSettings.Quality.Value;
            if (quality == shownQuality) return;
            shownQuality = quality;
            scaleIndex = QuestRenderScales.Length - 1 - quality;
            overBudgetChecks = 0;
            rescalePending = false;
            SetRenderScale(ChosenRenderScale(Application.platform == RuntimePlatform.Android));
        }

        /// <summary>Render scale of the RENDER QUALITY setting.</summary>
        public static float ChosenRenderScale(bool standaloneQuest) =>
            (standaloneQuest ? QuestRenderScales : DesktopRenderScales)[QuestRenderScales.Length - 1 - GameSettings.Quality.Value];

        private static void SetRenderScale(float scale)
        {
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp) urp.renderScale = scale;
            if (XRSettings.isDeviceActive) XRSettings.eyeTextureResolutionScale = scale;
        }

        private void SetDriving(bool on)
        {
            if (driving) driveStep = step;
            driving = on;
            step = on ? driveStep : 0;
            calmChecks = overBudgetChecks = 0;
            nextCheck = Time.unscaledTime + CheckInterval * 2f; // let the smoothed GPU time settle first
            if (display != null) display.foveatedRenderingLevel = FoveationSteps[step];

            // The compositor's sharpening makes menu text crisper. Off on the road, where it would add foliage shimmer.
            if (Application.platform == RuntimePlatform.Android && OVRManager.instance != null)
                OVRManager.instance.sharpenType = on ? OVRPlugin.LayerSharpenType.None : OVRPlugin.LayerSharpenType.Normal;

            if (!on && rescalePending) LowerRenderScale();
        }

        private void SetOnTile(bool on)
        {
            var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null) return;
            if (on && (asset.rendererDataList.Length <= OnTileRendererIndex || (Application.platform == RuntimePlatform.Android && asset.msaaSampleCount > 1)))
            {
                on = false;
            }
            if (eye != null)
            {
                eye.GetUniversalAdditionalCameraData().SetRenderer(on ? OnTileRendererIndex : 0);
            }
            onTile = on;
        }

        private void Update()
        {
            if (display == null || !display.running)
            {
                display = null;
                SubsystemManager.GetSubsystems(Displays);
                foreach (var d in Displays)
                    if (d.running) display = d;
                if (display != null) display.foveatedRenderingLevel = FoveationSteps[step];
            }

            var gm = EndlessGameManager.Instance;
            bool nowDriving = gm != null && gm.CurrentState == GameState.Playing;
            if (nowDriving != driving) SetDriving(nowDriving);

            ReadTimings();
            if (Time.unscaledTime >= nextCheck)
            {
                nextCheck = Time.unscaledTime + CheckInterval;
                AdjustFoveation();
            }

            if (OVRInput.GetDown(OVRInput.RawButton.LThumbstick)) GameSettings.ShowFps.Value = 1 - GameSettings.ShowFps.Value;
            if (hud != null && hud.gameObject.activeSelf)
            {
                if (OVRInput.GetDown(OVRInput.RawButton.RThumbstick)) SetOnTile(!onTile);
                RefreshHud();
            }
        }

        private void ReadTimings()
        {
            float gpu = 0f, cpu = 0f;
            if (Application.platform == RuntimePlatform.Android)
            {
                gpu = (OVRPlugin.GetPerfMetricsFloat(OVRPlugin.PerfMetrics.App_GpuTime_Float) ?? 0f) * 1000f;
                cpu = (OVRPlugin.GetPerfMetricsFloat(OVRPlugin.PerfMetrics.App_CpuTime_Float) ?? 0f) * 1000f;
            }
            if (gpu <= 0f && display != null && display.TryGetAppGPUTimeLastFrame(out float seconds)) gpu = seconds * 1000f;
            if (gpu > 0f) gpuMs = gpuMs <= 0f ? gpu : Mathf.Lerp(gpuMs, gpu, 0.08f);
            if (cpu > 0f) cpuMs = cpuMs <= 0f ? cpu : Mathf.Lerp(cpuMs, cpu, 0.08f);
        }

        private void AdjustFoveation()
        {
            if (display == null || gpuMs <= 0f) return;
            float refresh = XRDevice.refreshRate > 1f ? XRDevice.refreshRate : 72f;
            float load = gpuMs / (1000f / refresh);
            int min = driving ? DriveMinStep : 0;
            int max = driving ? FoveationSteps.Length - 1 : MenuMaxStep;
            int target = step;
            calmChecks = load < 0.68f ? calmChecks + 1 : 0;
            if (load > 0.88f) target++;
            else if (calmChecks >= CalmChecksToSharpen) target--;
            target = Mathf.Clamp(target, min, max);
            if (target != step)
            {
                step = target;
                calmChecks = 0;
                display.foveatedRenderingLevel = FoveationSteps[step];
            }

            // Changing the render scale reallocates the eye textures, a visible hitch. So it only ever goes down, and waits
            // for the next menu unless frames are really being missed.
            if (Application.platform != RuntimePlatform.Android || scaleIndex >= QuestRenderScales.Length - 1) return;
            bool atMax = step == max;
            if (driving && atMax && load > 0.94f) rescalePending = true;
            overBudgetChecks = atMax && load > 1f ? overBudgetChecks + 1 : 0;
            if (overBudgetChecks >= OverBudgetChecksToRescale) LowerRenderScale();
        }

        private void LowerRenderScale()
        {
            rescalePending = false;
            overBudgetChecks = 0;
            if (scaleIndex >= QuestRenderScales.Length - 1) return;
            SetRenderScale(QuestRenderScales[++scaleIndex]);
        }

        private void ShowHud(bool show)
        {
            if (show == (hud != null && hud.gameObject.activeSelf)) return;
            if (hud == null)
            {
                var go = new GameObject("VRPerformanceHud");
                go.transform.SetParent(eye.transform, false);
                go.transform.localPosition = new Vector3(0f, 0.12f, 0.9f);
                hud = go.AddComponent<TextMeshPro>();
                hud.fontSize = 0.34f;
                hud.alignment = TextAlignmentOptions.Center;
                hud.color = new Color(0.55f, 1f, 0.6f);
                hud.rectTransform.sizeDelta = new Vector2(0.9f, 0.2f);
            }
            else hud.gameObject.SetActive(show);
            hudFrames = 0;
            hudTime = hudWorst = 0f;
            nextHud = Time.unscaledTime + HudInterval;
        }

        private void RefreshHud()
        {
            hudFrames++;
            hudTime += Time.unscaledDeltaTime;
            hudWorst = Mathf.Max(hudWorst, Time.unscaledDeltaTime);
            if (Time.unscaledTime < nextHud || hudTime <= 0f) return;
            nextHud = Time.unscaledTime + HudInterval;

            text.Clear();
            text.Append("FPS ").Append(Mathf.RoundToInt(hudFrames / hudTime))
                .Append("  worst ").Append((hudWorst * 1000f).ToString("0.0")).Append(" ms\nGPU ");
            AppendMs(gpuMs);
            text.Append("  CPU ");
            AppendMs(cpuMs);
            text.Append("\nfoveation ").Append(display != null ? display.foveatedRenderingLevel.ToString("0.00") : "-")
                .Append("  path ").Append(onTile ? "on-tile" : "classic")
                .Append("  eye ").Append(XRSettings.eyeTextureWidth).Append('x').Append(XRSettings.eyeTextureHeight);
            hud.SetText(text);
            hudFrames = 0;
            hudTime = hudWorst = 0f;
        }

        private void AppendMs(float ms)
        {
            if (ms > 0f) text.Append(ms.ToString("0.0")).Append(" ms");
            else text.Append('-');
        }
    }
}
