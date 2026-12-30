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
    /// Quest frame budget keeper. Raises or lowers the foveation of the screen edges with the measured GPU time. If that
    /// is not enough, the headset itself lowers the eye resolution for as long as the load lasts, so 72 FPS comes first.
    /// Left stick click shows FPS and timings in the headset; right stick click then compares 2x and 4x MSAA on Quest
    /// (the two render paths on PC).
    /// </summary>
    public sealed class VRPerformanceGovernor : MonoBehaviour
    {
        // Index in the renderer list of Mobile_RPAsset. Renderer 0 stays the default for mirrors and UI cameras.
        private const int OnTileRendererIndex = 1;

        // Off, Low, Medium, High, High Top. Driving runs High -> HighTop SubsampledLayout foveation so center keeps full 1.5x at 72 FPS.
        private static readonly float[] FoveationSteps = { 0f, 0.25f, 0.5f, 0.75f, 1f };
        // 1.5x supersampling on Quest & Desktop so thin edges never shimmer. On Quest this is the highest scale (see QuestMinRenderScale).
        private const float LockedRenderScale = 1.5f;
        // The eye textures stay allocated at the locked scale; under load the headset draws into a smaller part of them
        // With 4x MSAA, 1.3x flickers about as little as 1.5x with 2x MSAA; below that thin edges start to shimmer again
        private const float QuestMinRenderScale = 1.3f;
        // Smooths the edges of objects for far less GPU time than a higher render scale would
        public const int QuestMsaa = 4;
        private static readonly float[] QuestRenderScales = { LockedRenderScale, LockedRenderScale, LockedRenderScale };
        private static readonly float[] DesktopRenderScales = { LockedRenderScale, LockedRenderScale, LockedRenderScale };
        private const int DriveStartStep = 3;
        private const int DriveMinStep = 3;
        private const int MenuStartStep = 2;
        private const int MenuMaxStep = 3;
        private const int CalmChecksToSharpen = 4; // sharpen slowly, so the edges do not pop back and forth
        private const float CheckInterval = 0.75f;
        private const float HudInterval = 0.5f;

        private static readonly List<XRDisplaySubsystem> Displays = new List<XRDisplaySubsystem>();

        private Camera eye;
        private XRDisplaySubsystem display;
        private int step;
        private int driveStep = DriveStartStep;
        private bool driving;
        private int calmChecks;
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
            SetRenderScale(ChosenRenderScale(Application.platform == RuntimePlatform.Android));
        }

        /// <summary>Locked 1.5x supersampled render scale across Quest & Desktop to eliminate edge shimmer.</summary>
        public static float ChosenRenderScale(bool standaloneQuest) => LockedRenderScale;

        /// <summary>
        /// Lets Horizon OS pick the eye resolution between 1.3x and the locked scale from the real GPU load and heat.
        /// It also unlocks the highest GPU clock, which the system only gives to apps with dynamic resolution.
        /// </summary>
        public static void EnableQuestDynamicResolution(Camera eyeCamera)
        {
            OVRManager ovr = OVRManager.instance;
            if (ovr == null || Application.platform != RuntimePlatform.Android) return;
            // OVRManager copies the range of the headset it runs on when it starts, which can be before or after this call
            ovr.quest2MinDynamicResolutionScale = ovr.quest3MinDynamicResolutionScale = ovr.minDynamicResolutionScale = QuestMinRenderScale;
            ovr.quest2MaxDynamicResolutionScale = ovr.quest3MaxDynamicResolutionScale = ovr.maxDynamicResolutionScale = LockedRenderScale;
            // Keeps point and spot lights in place in URP while the drawn area shrinks (Meta XR SDK before v209)
            if (eyeCamera != null) eyeCamera.allowDynamicResolution = true;
            ovr.enableDynamicResolution = true;
        }

        private static void SetMsaa(int samples)
        {
            QualitySettings.antiAliasing = samples;
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp) urp.msaaSampleCount = samples;
        }

        private static void SetRenderScale(float scale)
        {
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp) urp.renderScale = scale;
            if (XRSettings.isDeviceActive) XRSettings.eyeTextureResolutionScale = scale;
        }

        private void ApplyFoveationStep(int targetStep)
        {
            step = Mathf.Clamp(targetStep, 0, FoveationSteps.Length - 1);
            if (display != null) display.foveatedRenderingLevel = FoveationSteps[step];
            if (Application.platform == RuntimePlatform.Android)
            {
                try
                {
                    OVRManager.useDynamicFoveatedRendering = false;
                    OVRManager.foveatedRenderingLevel = (OVRManager.FoveatedRenderingLevel)step;
                }
                catch { }
            }
        }

        private void SetDriving(bool on)
        {
            if (driving) driveStep = step;
            driving = on;
            calmChecks = 0;
            nextCheck = Time.unscaledTime + CheckInterval * 1.5f;
            ApplyFoveationStep(on ? Mathf.Max(driveStep, DriveStartStep) : MenuStartStep);

            // At 1.5x native render scale, compositor sharpening adds edge ringing shimmer; keep None always on Quest.
            if (Application.platform == RuntimePlatform.Android && OVRManager.instance != null)
                OVRManager.instance.sharpenType = OVRPlugin.LayerSharpenType.None;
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
                if (display != null) ApplyFoveationStep(step);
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
                if (OVRInput.GetDown(OVRInput.RawButton.RThumbstick))
                {
                    if (Application.platform == RuntimePlatform.Android) SetMsaa(QualitySettings.antiAliasing == QuestMsaa ? 2 : QuestMsaa);
                    else SetOnTile(!onTile);
                }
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
            int min = driving ? DriveMinStep : MenuStartStep;
            int max = driving ? FoveationSteps.Length - 1 : MenuMaxStep;
            int target = step;
            calmChecks = load < 0.60f ? calmChecks + 1 : 0;
            if (load > 0.78f) target++;
            else if (calmChecks >= CalmChecksToSharpen) target--;
            target = Mathf.Clamp(target, min, max);
            if (target != step)
            {
                calmChecks = 0;
                ApplyFoveationStep(target);
            }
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
                .Append("\neye ").Append(XRSettings.eyeTextureWidth).Append('x').Append(XRSettings.eyeTextureHeight)
                .Append("  scale ").Append((LockedRenderScale * XRSettings.renderViewportScale).ToString("0.00"))
                .Append("  MSAA ").Append(QualitySettings.antiAliasing);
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
