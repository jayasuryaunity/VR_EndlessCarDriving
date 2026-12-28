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

        // XRDisplaySubsystem.foveatedRenderingLevel; Quest maps 0.5 to its Medium setting
        private static readonly float[] FoveationSteps = { 0.25f, 0.5f, 0.75f, 1f };
        private const int StartStep = 1;
        private const int MaxStep = 2;
        private const float CheckInterval = 1.5f;
        private const float HudInterval = 0.5f;

        private static readonly List<XRDisplaySubsystem> Displays = new List<XRDisplaySubsystem>();

        private Camera eye;
        private XRDisplaySubsystem display;
        private int step = StartStep;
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
            if (Application.platform == RuntimePlatform.Android) SetOnTile(true);
        }

        private void SetOnTile(bool on)
        {
            var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null || asset.rendererDataList.Length <= OnTileRendererIndex) return;
            eye.GetUniversalAdditionalCameraData().SetRenderer(on ? OnTileRendererIndex : 0);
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

            ReadTimings();
            if (Time.unscaledTime >= nextCheck)
            {
                nextCheck = Time.unscaledTime + CheckInterval;
                AdjustFoveation();
            }

            if (OVRInput.GetDown(OVRInput.RawButton.LThumbstick)) ToggleHud();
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
            int target = step;
            if (load > 0.92f) target++;
            else if (load < 0.68f) target--;
            target = Mathf.Clamp(target, 0, MaxStep);
            if (target == step) return;
            step = target;
            display.foveatedRenderingLevel = FoveationSteps[step];
        }

        private void ToggleHud()
        {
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
            else hud.gameObject.SetActive(!hud.gameObject.activeSelf);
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
