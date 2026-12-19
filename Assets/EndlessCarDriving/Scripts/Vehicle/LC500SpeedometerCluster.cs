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

        [Header("R-P-N-D-M Console Gate Indicator Slots [0=R,1=P,2=N,3=D,4=M]")]
        [SerializeField] private TMP_Text[] gateSlotTexts = new TMP_Text[5];
        [SerializeField] private Image[] gateSlotBoxes = new Image[5];

        [Header("Baseline Telemetry")]
        [SerializeField] private float baseRangeKm = 421f;
        [SerializeField] private float baseOdoKm = 1568f;
        [SerializeField] private float maxClusterRpm = 9000f;

        private float displayedRpm = 720f;
        private float activeDriveSeconds;
        private EndlessGameManager gm;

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

        private void Start()
        {
            if (carController == null) carController = GetComponentInParent<VRCarController>();
            if (gearShifter == null && carController != null) gearShifter = carController.GetComponentInChildren<VRGearShifter>();
            gm = EndlessGameManager.Instance;
            RefreshClusterVisuals(immediate: true);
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

            if (bezelGlowOverlay != null)
            {
                bool redZone = displayedRpm >= 6600f;
                float rpmNorm = Mathf.Clamp01(displayedRpm / 8200f);
                float alpha = redZone
                    ? Mathf.Lerp(0.32f, 0.72f, Mathf.Clamp01((displayedRpm - 6600f) / 1400f))
                    : Mathf.Lerp(0.16f, 0.28f, rpmNorm);
                bezelGlowOverlay.color = redZone
                    ? new Color(1.0f, 0.38f, 0.08f, alpha)
                    : new Color(0.58f + rpmNorm * 0.42f, 0.78f - rpmNorm * 0.20f, 0.98f - rpmNorm * 0.55f, alpha);
            }

            float spdKmh = carController != null ? Mathf.Abs(carController.CurrentSpeedKmh) : 0f;
            if (speedText != null)
                speedText.text = Mathf.RoundToInt(spdKmh).ToString();

            var mode = gearShifter != null ? gearShifter.CurrentSelectorMode : VRGearShifter.SelectorMode.Neutral;
            int effGear = carController != null ? carController.EffectiveForwardGear : (gearShifter != null ? gearShifter.CurrentGear : 0);

            if (modePrefixText != null && gearDigitText != null)
            {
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
            if (rangeValueText != null)
                rangeValueText.text = $"{Mathf.Max(12, Mathf.RoundToInt(baseRangeKm - runKm))} km";

            if (avgSpeedValueText != null)
            {
                float avgKmh = activeDriveSeconds > 1.5f ? (runKm / (activeDriveSeconds / 3600f)) : 49f;
                avgSpeedValueText.text = $"{Mathf.Clamp(Mathf.RoundToInt(avgKmh), 0, 320)} km/h";
            }

            if (odoValueText != null)
                odoValueText.text = $"{Mathf.RoundToInt(baseOdoKm + runKm)}";

            if (clockText != null)
            {
                var now = System.DateTime.Now;
                clockText.text = $"{now.Hour}:{now.Minute:00}";
            }

            if (outsideTempText != null && gm != null)
            {
                outsideTempText.text = gm.TimeOfDay == TimeOfDayMode.Night ? "16°C"
                    : (gm.TimeOfDay == TimeOfDayMode.Sunset ? "19°C" : "24°C");
            }
        }
    }
}
