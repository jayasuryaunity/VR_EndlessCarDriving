using UnityEngine;
using UnityEngine.UI;
using TMPro;
using EndlessCarDriving.Core;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Drives the Lexus LC 500 Sport S+ digital instrument cluster mounted in Dummy001_sp_48:
    /// live 0..9k RPM sweeping glowing orange needle, km/h speed, Direct-Shift 10-speed mode (M1..M10/D/N/R/P),
    /// active gate indicator (R P N D M), Sport S+ badge, Range, After Reset average speed, and ODO.
    /// </summary>
    public class LC500SpeedometerCluster : MonoBehaviour
    {
        [Header("Linked Vehicle Systems")]
        [SerializeField] private VRCarController carController;
        [SerializeField] private VRGearShifter gearShifter;

        [Header("Cluster Visual Elements")]
        [SerializeField] private RectTransform needleTransform;
        [SerializeField] private Image bezelGlowOverlay;
        [SerializeField] private TMP_Text speedText;
        [SerializeField] private TMP_Text modePrefixText;
        [SerializeField] private TMP_Text gearDigitText;
        [SerializeField] private TMP_Text rangeValueText;
        [SerializeField] private TMP_Text avgSpeedValueText;
        [SerializeField] private TMP_Text odoValueText;
        [SerializeField] private TMP_Text clockText;
        [SerializeField] private TMP_Text outsideTempText;

        [Header("Integrated N2O Boost Arc & Digital Telemetry")]
        [SerializeField] private Image nitroArcOverlay;
        [SerializeField] private Image nitroCapacitorBar;
        [SerializeField] private TMP_Text nitroPercentText;
        [SerializeField] private TMP_Text nitroBurnTimeText;
        [SerializeField] private TMP_Text nitroMultText;
        [SerializeField] private TMP_Text nitroPressureText;
        [SerializeField] private TMP_Text coreTempText;

        [Header("R-P-N-D-M Console Gate Indicator Slots [0=R,1=P,2=N,3=D,4=M]")]
        [SerializeField] private TMP_Text[] gateSlotTexts = new TMP_Text[5];
        [SerializeField] private Image[] gateSlotBoxes = new Image[5];

        [Header("Baseline Telemetry")]
        [SerializeField] private float baseRangeKm = 421f;
        [SerializeField] private float baseOdoKm = 1568f;
        [SerializeField] private float maxClusterRpm = 9000f;

        private static readonly int ShaderNitroNormId = Shader.PropertyToID("_NitroNorm");
        private static readonly int ShaderBoostActiveId = Shader.PropertyToID("_BoostActive");
        private static readonly int ShaderFlowDirId = Shader.PropertyToID("_FlowDir");

        private const float TextInterval = 0.08f; // building all readout strings every frame caused garbage collection spikes
        private float nextTextRefresh;
        private float displayedRpm = 720f;
        private float displayedNitro = 0.88f;
        private float prevNitroTarget = 0.88f;
        private float smoothedFlowDir;
        private float boostGlowBlend;
        private float coreTempCelsius = 86f;
        private float activeDriveSeconds;
        private EndlessGameManager gm;
        private Material nitroArcRuntimeMat;
        private Material nitroBarRuntimeMat;
        private GameObject impactAlertRoot;
        private TMP_Text impactAlertText;
        [SerializeField] private Sprite warningTriangleSprite;

        public void Configure(
            VRCarController car,
            VRGearShifter shifter,
            RectTransform needle,
            Image bezelGlow,
            TMP_Text spd,
            TMP_Text modePrefix,
            TMP_Text gearDigit,
            TMP_Text rangeTxt,
            TMP_Text avgSpdTxt,
            TMP_Text odoTxt,
            TMP_Text clockTxt,
            TMP_Text tempTxt,
            TMP_Text[] gates,
            Image[] gateBoxes)
        {
            carController = car;
            gearShifter = shifter;
            needleTransform = needle;
            bezelGlowOverlay = bezelGlow;
            speedText = spd;
            modePrefixText = modePrefix;
            gearDigitText = gearDigit;
            rangeValueText = rangeTxt;
            avgSpeedValueText = avgSpdTxt;
            odoValueText = odoTxt;
            clockText = clockTxt;
            outsideTempText = tempTxt;
            gateSlotTexts = gates;
            gateSlotBoxes = gateBoxes;
            RefreshClusterVisuals(immediate: true);
        }

        private GameObject mphLabel;

        private void Start()
        {
            if (carController == null) carController = GetComponentInParent<VRCarController>();
            if (gearShifter == null && carController != null) gearShifter = carController.GetComponentInChildren<VRGearShifter>();
            gm = EndlessGameManager.Instance;
            AutoResolveNitroReferences();

            if (Application.isPlaying)
            {
                if (nitroArcOverlay != null && nitroArcOverlay.material != null)
                {
                    nitroArcRuntimeMat = new Material(nitroArcOverlay.material);
                    nitroArcOverlay.material = nitroArcRuntimeMat;
                }
                if (nitroCapacitorBar != null && nitroCapacitorBar.material != null)
                {
                    nitroBarRuntimeMat = new Material(nitroCapacitorBar.material);
                    nitroCapacitorBar.material = nitroBarRuntimeMat;
                }
            }

            RefreshClusterVisuals(immediate: true);
        }

        private void AutoResolveNitroReferences()
        {
            if (nitroArcOverlay == null) nitroArcOverlay = FindChildComponent<Image>("N2OArcOverlay");
            if (nitroCapacitorBar == null) nitroCapacitorBar = FindChildComponent<Image>("N2OCapacitorBar");
            if (nitroPercentText == null) nitroPercentText = FindChildComponent<TMP_Text>("NitroPercentTxt");
            if (nitroBurnTimeText == null) nitroBurnTimeText = FindChildComponent<TMP_Text>("NitroBurnVal");
            if (nitroMultText == null) nitroMultText = FindChildComponent<TMP_Text>("NitroMultVal");
            if (nitroPressureText == null) nitroPressureText = FindChildComponent<TMP_Text>("NitroPressureVal");
        }

        private T FindChildComponent<T>(string exactName) where T : Component
        {
            foreach (var c in GetComponentsInChildren<T>(true))
                if (c.gameObject.name == exactName) return c;
            return null;
        }

        private void OnDestroy()
        {
            if (nitroArcRuntimeMat != null) Destroy(nitroArcRuntimeMat);
            if (nitroBarRuntimeMat != null) Destroy(nitroBarRuntimeMat);
        }

        private void Update()
        {
            if (gm == null) gm = EndlessGameManager.Instance;
            if (gm != null && gm.CurrentState == GameState.Playing)
                activeDriveSeconds += Time.deltaTime;

            RefreshClusterVisuals(immediate: false);
        }

        private void RefreshClusterVisuals(bool immediate)
        {
            float targetRpm = carController != null ? carController.CurrentRpm : 720f;
            displayedRpm = immediate
                ? targetRpm
                : Mathf.Lerp(displayedRpm, targetRpm, Time.deltaTime * 18f);
            displayedRpm = Mathf.Clamp(displayedRpm, 0f, maxClusterRpm);

            if (needleTransform != null)
            {
                // Dial geometry matching LC 500 Sport S+ ring: 0 = 6 o'clock (+180 deg), 6 = 12 o'clock (0 deg), 9 = 3 o'clock (-90 deg)
                float rpmK = displayedRpm / 1000f;
                float angleZ = 180f - rpmK * 30f;
                needleTransform.localEulerAngles = new Vector3(0f, 0f, angleZ);
            }

            bool isCrashed = gm != null && gm.CurrentState == GameState.GameOver && gm.RunEndedInCrash;
            if (bezelGlowOverlay != null)
            {
                bool redZone = isCrashed || displayedRpm >= 6600f;
                float rpmNorm = Mathf.Clamp01(displayedRpm / 8200f);
                float alpha = isCrashed
                    ? (0.20f + 0.08f * Mathf.Sin(Time.unscaledTime * 6f))
                    : (redZone
                        ? Mathf.Lerp(0.10f, 0.24f, Mathf.Clamp01((displayedRpm - 6600f) / 1400f))
                        : Mathf.Lerp(0.04f, 0.08f, rpmNorm));
                bezelGlowOverlay.color = isCrashed
                    ? new Color(1.0f, 0.14f, 0.12f, alpha)
                    : (redZone
                        ? new Color(1.0f, 0.42f, 0.12f, alpha)
                        : new Color(0.32f, 0.78f, 1.0f, alpha));
            }

            UpdateImpactAlertOverlay();

            bool refreshText = immediate || Time.unscaledTime >= nextTextRefresh;
            if (refreshText) nextTextRefresh = Time.unscaledTime + TextInterval;

            UpdateNitroTelemetry(immediate, refreshText);
            if (!refreshText) return;

            float spdKmh = carController != null ? Mathf.Abs(carController.CurrentSpeedKmh) : 0f;
            if (speedText != null)
            {
                speedText.text = Mathf.RoundToInt(GameSettings.Speed(spdKmh)).ToString();
                ShowMphLabel(GameSettings.SpeedUnits.Value == 1);
            }

            var mode = gearShifter != null ? gearShifter.CurrentSelectorMode : VRGearShifter.SelectorMode.Neutral;
            int effGear = carController != null ? carController.EffectiveForwardGear : (gearShifter != null ? gearShifter.CurrentGear : 0);

            if (modePrefixText != null && gearDigitText != null)
            {
                modePrefixText.enabled = !isCrashed;
                gearDigitText.enabled = !isCrashed;
                switch (mode)
                {
                    case VRGearShifter.SelectorMode.Park:
                        modePrefixText.text = "";
                        gearDigitText.text = "P";
                        gearDigitText.color = new Color(0.85f, 0.94f, 1f, 1f);
                        break;
                    case VRGearShifter.SelectorMode.Reverse:
                        modePrefixText.text = "";
                        gearDigitText.text = "R";
                        gearDigitText.color = new Color(1f, 0.35f, 0.25f, 1f);
                        break;
                    case VRGearShifter.SelectorMode.Neutral:
                        modePrefixText.text = "";
                        gearDigitText.text = "N";
                        gearDigitText.color = new Color(0.55f, 0.92f, 1f, 1f);
                        break;
                    case VRGearShifter.SelectorMode.DriveAuto:
                        modePrefixText.text = "D";
                        modePrefixText.color = new Color(0.32f, 0.96f, 0.72f, 1f);
                        gearDigitText.text = Mathf.Clamp(effGear, 1, 10).ToString();
                        gearDigitText.color = Color.white;
                        break;
                    case VRGearShifter.SelectorMode.Manual:
                        modePrefixText.text = "M";
                        modePrefixText.color = new Color(1f, 0.66f, 0.14f, 1f);
                        gearDigitText.text = Mathf.Clamp(effGear, 1, 10).ToString();
                        gearDigitText.color = Color.white;
                        break;
                }
            }

            // Highlight matching R / P / N / D / M indicator inside PRNDM matrix
            int activeIdx = mode == VRGearShifter.SelectorMode.Reverse ? 0
                : (mode == VRGearShifter.SelectorMode.Park ? 1
                : (mode == VRGearShifter.SelectorMode.Neutral ? 2
                : (mode == VRGearShifter.SelectorMode.DriveAuto ? 3 : 4)));

            Color activeCol = mode == VRGearShifter.SelectorMode.Reverse
                ? new Color(1f, 0.35f, 0.25f, 1f)
                : (mode == VRGearShifter.SelectorMode.Manual
                    ? new Color(1f, 0.64f, 0.14f, 1f)
                    : (mode == VRGearShifter.SelectorMode.DriveAuto
                        ? new Color(0.28f, 0.95f, 0.68f, 1f)
                        : new Color(0.45f, 0.92f, 1f, 1f)));

            for (int i = 0; i < 5; i++)
            {
                bool on = i == activeIdx;
                if (gateSlotTexts != null && i < gateSlotTexts.Length && gateSlotTexts[i] != null)
                    gateSlotTexts[i].color = on ? activeCol : new Color(0.86f, 0.90f, 0.95f, 0.78f);
                if (gateSlotBoxes != null && i < gateSlotBoxes.Length && gateSlotBoxes[i] != null)
                {
                    gateSlotBoxes[i].enabled = on;
                    gateSlotBoxes[i].color = new Color(activeCol.r, activeCol.g, activeCol.b, 0.28f);
                }
            }

            float runKm = gm != null ? gm.DistanceKm : 0f;
            string distanceUnit = GameSettings.DistanceUnit.ToLowerInvariant();
            if (rangeValueText != null)
                rangeValueText.text = $"{Mathf.RoundToInt(GameSettings.Distance(Mathf.Max(12f, baseRangeKm - runKm)))} {distanceUnit}";

            if (avgSpeedValueText != null)
            {
                float avgKmh = activeDriveSeconds > 1.5f ? (runKm / (activeDriveSeconds / 3600f)) : 49f;
                avgSpeedValueText.text = $"{Mathf.RoundToInt(GameSettings.Speed(Mathf.Clamp(avgKmh, 0f, 320f)))} {GameSettings.SpeedUnit.ToLowerInvariant()}";
            }

            if (odoValueText != null)
                odoValueText.text = $"{Mathf.RoundToInt(GameSettings.Distance(baseOdoKm + runKm))} {distanceUnit}";

            if (clockText != null)
            {
                var now = System.DateTime.Now;
                clockText.text = $"{now.Hour}:{now.Minute:00}";
            }

            if (outsideTempText != null && gm != null)
            {
                outsideTempText.text = GameSettings.Temperature(gm.TimeOfDay == TimeOfDayMode.Night ? 16f
                    : (gm.TimeOfDay == TimeOfDayMode.Sunset ? 19f : 24f));
            }
        }

        // "km/h" is part of the gauge picture, so a small patch covers it while the speed is in miles
        private void ShowMphLabel(bool show)
        {
            if (mphLabel == null)
            {
                if (!show) return;
                mphLabel = new GameObject("MphLabel", typeof(RectTransform)) { layer = speedText.gameObject.layer };
                var patch = (RectTransform)mphLabel.transform;
                patch.SetParent(speedText.transform.parent, false);
                patch.SetSiblingIndex(speedText.transform.GetSiblingIndex());
                patch.anchoredPosition = new Vector2(speedText.rectTransform.anchoredPosition.x, 67f);
                patch.sizeDelta = new Vector2(48f, 17f);
                var cover = mphLabel.AddComponent<Image>();
                cover.color = new Color32(14, 23, 39, 255);
                cover.raycastTarget = false;

                var label = Instantiate(speedText, patch, false);
                label.name = "Label";
                label.rectTransform.anchorMin = label.rectTransform.anchorMax = label.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                label.rectTransform.anchoredPosition = Vector2.zero;
                label.rectTransform.sizeDelta = new Vector2(48f, 20f);
                label.enableAutoSizing = false;
                label.fontSize = 17f;
                label.alignment = TextAlignmentOptions.Center;
                label.text = "mph";
            }
            if (mphLabel.activeSelf != show) mphLabel.SetActive(show);
        }

        private void UpdateNitroTelemetry(bool immediate, bool refreshText)
        {
            float targetNitro = carController != null ? Mathf.Clamp01(carController.NitroNormalized) : 0.88f;
            bool isBoosting = carController != null && carController.IsNitroActive;
            float dt = Mathf.Max(Time.deltaTime, 0.0001f);

            float rawDir = immediate ? 0f : Mathf.Clamp((targetNitro - prevNitroTarget) / dt * 6f, -1f, 1f);
            if (isBoosting) rawDir = -1f;
            prevNitroTarget = targetNitro;

            displayedNitro = immediate ? targetNitro : Mathf.Lerp(displayedNitro, targetNitro, dt * 14f);
            boostGlowBlend = immediate ? (isBoosting ? 1f : 0f) : Mathf.Lerp(boostGlowBlend, isBoosting ? 1f : 0f, dt * 10f);
            smoothedFlowDir = immediate ? rawDir : Mathf.Lerp(smoothedFlowDir, rawDir, dt * 8f);

            var particleFx = GetComponent<NitroBarParticleFX>();
            if (particleFx != null)
                particleFx.SetNitroState(targetNitro, isBoosting, dt, immediate);

            if (nitroArcRuntimeMat != null)
            {
                nitroArcRuntimeMat.SetFloat(ShaderNitroNormId, displayedNitro);
                nitroArcRuntimeMat.SetFloat(ShaderBoostActiveId, boostGlowBlend);
                nitroArcRuntimeMat.SetFloat(ShaderFlowDirId, smoothedFlowDir);
            }
            if (nitroBarRuntimeMat != null)
            {
                nitroBarRuntimeMat.SetFloat(ShaderNitroNormId, displayedNitro);
                nitroBarRuntimeMat.SetFloat(ShaderBoostActiveId, boostGlowBlend);
                nitroBarRuntimeMat.SetFloat(ShaderFlowDirId, smoothedFlowDir);
            }

            float rpmFactor = Mathf.Clamp01((displayedRpm - 720f) / 7200f);
            float targetTemp = 84f + rpmFactor * 18f + (isBoosting ? 12f : 0f);
            coreTempCelsius = immediate ? targetTemp : Mathf.Lerp(coreTempCelsius, targetTemp, dt * 0.7f);
            if (!refreshText) return;

            if (nitroPercentText != null)
            {
                nitroPercentText.richText = true;
                nitroPercentText.text = $"N<size=68%>2</size>O BOOST: {Mathf.RoundToInt(displayedNitro * 100f)}%";
                nitroPercentText.color = isBoosting
                    ? new Color(0.55f, 0.96f, 1.0f, 1f)
                    : new Color(0.86f, 0.94f, 1.0f, 1f);
            }

            if (nitroBurnTimeText != null)
            {
                float drainRate = carController != null && carController.NitroDrainPerSec > 0.001f
                    ? carController.NitroDrainPerSec
                    : 0.28f;
                float burnSec = displayedNitro / drainRate;
                nitroBurnTimeText.text = $"{burnSec:00.0}s";
            }

            if (nitroMultText != null)
            {
                float mult = carController != null ? carController.NitroTorqueMult : 1.5f;
                nitroMultText.text = $"x{mult:0.0}";
                nitroMultText.color = isBoosting
                    ? new Color(0.32f, 0.90f, 1.0f, 1f)
                    : new Color(0.94f, 0.97f, 1.0f, 1f);
            }

            if (nitroPressureText != null)
            {
                int psi = Mathf.RoundToInt(Mathf.Lerp(420f, 1850f, displayedNitro));
                nitroPressureText.text = $"{psi:N0} PSI";
            }

            if (coreTempText != null)
                coreTempText.text = GameSettings.Temperature(coreTempCelsius);
        }

        private void UpdateImpactAlertOverlay()
        {
            bool isCrashed = gm != null && gm.CurrentState == GameState.GameOver && gm.RunEndedInCrash;
            if (isCrashed && impactAlertRoot == null && gearDigitText != null && gearDigitText.transform.parent != null)
                BuildImpactAlertOverlay(gearDigitText.transform.parent as RectTransform);

            if (impactAlertRoot != null && impactAlertRoot.activeSelf != isCrashed)
                impactAlertRoot.SetActive(isCrashed);

            if (isCrashed && impactAlertText != null)
            {
                float pulse = 0.78f + 0.22f * Mathf.Sin(Time.unscaledTime * 7f);
                impactAlertText.color = new Color(1.0f, 0.34f, 0.28f, pulse);
            }
        }

        private void BuildImpactAlertOverlay(RectTransform parent)
        {
            impactAlertRoot = new GameObject("ClusterImpactAlert", typeof(RectTransform));
            impactAlertRoot.layer = parent.gameObject.layer;
            var rt = impactAlertRoot.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchoredPosition = new Vector2(-14f, 18f);
            rt.sizeDelta = new Vector2(210f, 70f);

            var lblGo = new GameObject("ImpactAlertTxt", typeof(RectTransform));
            lblGo.layer = parent.gameObject.layer;
            var lrt = lblGo.GetComponent<RectTransform>();
            lrt.SetParent(rt, false);
            lrt.anchoredPosition = Vector2.zero;
            lrt.sizeDelta = new Vector2(180f, 64f);

            impactAlertText = lblGo.AddComponent<TMPro.TextMeshProUGUI>();
            if (gearDigitText != null && gearDigitText.font != null) impactAlertText.font = gearDigitText.font;
            impactAlertText.fontSize = 24f;
            impactAlertText.fontStyle = TMPro.FontStyles.Bold;
            impactAlertText.alignment = TMPro.TextAlignmentOptions.Center;
            impactAlertText.text = "IMPACT\nDETECTED";

            if (warningTriangleSprite != null)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    var wGo = new GameObject(side < 0 ? "WarnIconL" : "WarnIconR", typeof(RectTransform));
                    wGo.layer = parent.gameObject.layer;
                    var wrt = wGo.GetComponent<RectTransform>();
                    wrt.SetParent(rt, false);
                    wrt.anchoredPosition = new Vector2(side * 108f, 4f);
                    wrt.sizeDelta = new Vector2(36f, 36f);
                    var img = wGo.AddComponent<Image>();
                    img.sprite = warningTriangleSprite;
                    img.color = new Color(1.0f, 0.28f, 0.24f, 0.95f);
                    img.raycastTarget = false;
                }
            }
        }
    }
}
