using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;
using EndlessCarDriving.Core;

namespace EndlessCarDriving.UI
{
    /// <summary>
    /// Controls the 180-degree curved panoramic spatial Start UI: Logo, START RUN, Mode Cards,
    /// Left Quests/Level/Race-Settings Wing, Right Car Turntable/Performance/Color Wheel Wing,
    /// plus Windshield HUD and GameOver/Pause overlay.
    /// </summary>
    public class HorizonSpatialStartUI : MonoBehaviour
    {
        [Header("Spatial Menu Roots")]
        [SerializeField] private GameObject panoramicMenuRoot;
        [SerializeField] private GameObject windshieldHudRoot;
        [SerializeField] private GameObject gameOverRoot;
        [SerializeField] private HorizonSpatialRetryUI panoramicRetryUI;
        [SerializeField] private HorizonSpatialPauseUI panoramicPauseUI;

        [Header("Center Start & Mode Cards")]
        [SerializeField] private Button startRunButton;
        [SerializeField] private Button endlessModeButton;
        [SerializeField] private Button timeAttackModeButton;
        [SerializeField] private Button chaseModeButton;
        [SerializeField] private GameObject endlessGlowFrame;
        [SerializeField] private GameObject timeAttackGlowFrame;
        [SerializeField] private GameObject chaseGlowFrame;
        [SerializeField] private GameObject timeAttackLockOverlay;
        [SerializeField] private GameObject chaseLockOverlay;

        [Header("Left Wing - Daily Quests, Level & Race Settings")]
        [SerializeField] private TMP_Text quest1ProgressText;
        [SerializeField] private TMP_Text quest2ProgressText;
        [SerializeField] private TMP_Text levelTitleText;
        [SerializeField] private Image[] xpSegmentImages;
        [SerializeField] private TMP_Text bestRecordText;
        [SerializeField] private Button timeOfDayButton;
        [SerializeField] private TMP_Text timeOfDayBadgeText;
        [SerializeField] private TMP_Text timeOfDaySubText;
        [SerializeField] private Button trafficDensityButton;
        [SerializeField] private TMP_Text trafficBadgeText;
        [SerializeField] private TMP_Text trafficSubText;

        [Header("Right Wing - Car Preview, Performance Tune & Color")]
        [SerializeField] private HologramCarPreview hologramPreview;
        [SerializeField] private Button refreshCarButton;
        [SerializeField] private TMP_Text carTuneBadgeText;
        [SerializeField] private Image speedFillBar;
        [SerializeField] private Image accelFillBar;
        [SerializeField] private Image handlingFillBar;
        [SerializeField] private Sprite segFilledSprite;
        [SerializeField] private Sprite segTipSprite;
        [SerializeField] private Sprite segEmptySprite;
        [SerializeField] private Image colorWheelImage;
        [SerializeField] private Button swatchWhiteButton;
        [SerializeField] private Button swatchCyanButton;
        [SerializeField] private Button swatchDarkButton;

        [Header("Windshield HUD Elements")]
        [SerializeField] private TMP_Text speedText;
        [SerializeField] private TMP_Text gearValueText;
        [SerializeField] private TMP_Text shiftHintText;
        [SerializeField] private Image rpmFillBar;
        [SerializeField] private Image gearBracketImage;
        [SerializeField] private Image canopyBrowImage;
        [SerializeField] private TMP_Text nearMissText;
        [SerializeField] private GameObject nearMissBadge;
        [SerializeField] private TMP_Text scoreText;
        [SerializeField] private TMP_Text distanceText;
        [SerializeField] private Image nitroFillBar;
        [SerializeField] private Image nitroCylinderIcon;
        [SerializeField] private Image nitroLiquidBar;
        [SerializeField] private TMP_Text nitroPercentText;
        [SerializeField] private EndlessCarDriving.Vehicle.NitroBarParticleFX hudNitroParticles;

        [Header("Game Over / Pause Elements")]
        [SerializeField] private TMP_Text gameOverTitleCyan;
        [SerializeField] private TMP_Text gameOverTitleWhite;
        [SerializeField] private Button resumeOrMenuButton;
        [SerializeField] private Button retryButton;

        private static readonly int HudNitroNormId = Shader.PropertyToID("_NitroNorm");
        private static readonly int HudBoostActiveId = Shader.PropertyToID("_BoostActive");
        private static readonly int HudFlowDirId = Shader.PropertyToID("_FlowDir");
        private static readonly int HudRpmNormId = Shader.PropertyToID("_RpmNorm");
        private static readonly int HudRaceModeId = Shader.PropertyToID("_RaceMode");

        private EndlessGameManager gm;
        private HorizonSettingsMenuUI settingsMenu;
        private ModeCarouselUI modes;
        private TMP_Text speedUnitText;
        private TMP_Text scoreTitleText;
        private RaceHudUI raceHudUI;
        private bool hasStarted;
        private Material hudNitroRuntimeMat;
        private Material hudPillarRpmRuntimeMat;
        private Material hudCanopyBrowRuntimeMat;
        private Material hudGearBracketRuntimeMat;
        private bool layoutCached;
        private bool activeRaceCanopyLayout;
        private Vector2 origBrowPos, origBrowSize;
        private Vector2 origBottlePos, origBottleSize;
        private Vector2 origNitroBarPos, origNitroBarSize;
        private Vector2 origNitroPctPos, origNitroPctSize;
        private float origNitroPctFontSize;
        private const float HudTextInterval = 0.1f; // every text change rebuilds the HUD canvas, so not on every frame
        private float nextHudTextRefresh;
        private int shownSpeed = -1;
        private int shownNitroPercent = -1;
        private float hudPrevNitro = 1f;
        private float hudDisplayedNitro = 1f;
        private float hudBoostBlend;
        private float hudFlowBlend;

        private void Start()
        {
            if (EventSystem.current != null)
                EventSystem.current.sendNavigationEvents = false;

            if (panoramicRetryUI == null)
                panoramicRetryUI = GetComponentInChildren<HorizonSpatialRetryUI>(true);
            if (panoramicPauseUI == null)
                panoramicPauseUI = GetComponentInChildren<HorizonSpatialPauseUI>(true);
            AutoResolveHudReferences();
            if (GetComponentInParent<Vehicle.DriverComfortRig>() == null)
                GetComponentInParent<Vehicle.VRCarController>()?.gameObject.AddComponent<Vehicle.DriverComfortRig>();
            GameSettings.Changed += HandleSettingsChanged;

            gm = EndlessGameManager.Instance;
            if (panoramicMenuRoot != null && gm != null)
            {
                var style = startRunButton.transform.Find("Label").GetComponent<TMP_Text>();
                modes = ModeCarouselUI.Create(gm, panoramicMenuRoot.transform, endlessModeButton, timeAttackModeButton, chaseModeButton, style);
                settingsMenu = gameObject.AddComponent<HorizonSettingsMenuUI>();
                settingsMenu.SetupForStartMenu(panoramicMenuRoot.transform, startRunButton, modes.gameObject);
                if (windshieldHudRoot != null)
                    raceHudUI = RaceHudUI.Create(windshieldHudRoot.transform, style, canopyBrowImage != null ? canopyBrowImage.rectTransform : null);
            }
            if (gm != null)
            {
                gm.OnGameStateChanged += HandleGameStateChanged;
                gm.OnGameModeChanged += HandleModeChanged;
                gm.OnTimeOfDayChanged += HandleTimeOfDayChanged;
                gm.OnTrafficDensityChanged += HandleTrafficChanged;
                gm.OnTunePresetChanged += HandleTuneChanged;
                gm.OnProgressionUpdated += RefreshLeftWingProgression;
            }

            if (startRunButton != null) startRunButton.onClick.AddListener(() => gm?.StartDrive());
            if (endlessModeButton != null) endlessModeButton.onClick.AddListener(() => ChooseMode(DriveGameMode.Endless));
            if (timeAttackModeButton != null) timeAttackModeButton.onClick.AddListener(() => ChooseMode(DriveGameMode.TimeAttack));
            if (chaseModeButton != null) chaseModeButton.onClick.AddListener(() => ChooseMode(DriveGameMode.Chase));

            if (timeOfDayButton != null) timeOfDayButton.onClick.AddListener(() => gm?.CycleTimeOfDay());
            if (trafficDensityButton != null) trafficDensityButton.onClick.AddListener(() => gm?.CycleTrafficDensity());

            if (refreshCarButton != null) refreshCarButton.onClick.AddListener(() =>
            {
                gm?.CycleTunePreset();
                hologramPreview?.TriggerSpinOrReset();
            });

            if (swatchWhiteButton != null) swatchWhiteButton.onClick.AddListener(() => PickColor(new Color(0.92f, 0.94f, 0.97f, 1f)));
            if (swatchCyanButton != null) swatchCyanButton.onClick.AddListener(() => PickColor(new Color(0.20f, 0.72f, 0.96f, 1f)));
            if (swatchDarkButton != null) swatchDarkButton.onClick.AddListener(() => PickColor(new Color(0.14f, 0.17f, 0.22f, 1f)));

            SetupColorWheelInteraction();

            if (retryButton != null) retryButton.onClick.AddListener(() => gm?.RetryDrive());
            if (resumeOrMenuButton != null) resumeOrMenuButton.onClick.AddListener(() =>
            {
                if (gm != null && gm.CurrentState == GameState.Paused) gm.TogglePause();
                else gm?.ReturnToMenu();
            });

            if (gm != null)
            {
                ApplyModeLockStates();
                HandleModeChanged(gm.GameMode);
                HandleTimeOfDayChanged(gm.TimeOfDay);
                HandleTrafficChanged(gm.TrafficDensity);
                HandleTuneChanged(gm.TunePreset);
                hologramPreview?.ApplyColor(gm.SelectedCarColor);
                RefreshLeftWingProgression();
                HandleGameStateChanged(gm.CurrentState);
            }

            if (Application.isPlaying && nitroLiquidBar != null && nitroLiquidBar.material != null)
            {
                hudNitroRuntimeMat = new Material(nitroLiquidBar.material);
                nitroLiquidBar.material = hudNitroRuntimeMat;
            }
            if (Application.isPlaying && rpmFillBar != null && rpmFillBar.material != null)
            {
                hudPillarRpmRuntimeMat = new Material(rpmFillBar.material);
                rpmFillBar.material = hudPillarRpmRuntimeMat;
            }
            if (Application.isPlaying && canopyBrowImage != null && canopyBrowImage.material != null)
            {
                hudCanopyBrowRuntimeMat = new Material(canopyBrowImage.material);
                canopyBrowImage.material = hudCanopyBrowRuntimeMat;
            }
            if (Application.isPlaying && gearBracketImage != null && gearBracketImage.material != null)
            {
                hudGearBracketRuntimeMat = new Material(gearBracketImage.material);
                gearBracketImage.material = hudGearBracketRuntimeMat;
            }
            SyncRaceCanopyLayout(gm != null && gm.GameMode == DriveGameMode.Race);
            HandleSettingsChanged();
            hasStarted = true;
        }

        private void CacheEndlessCanopyLayout()
        {
            if (layoutCached || canopyBrowImage == null) return;
            layoutCached = true;
            var browRt = canopyBrowImage.rectTransform;
            origBrowPos = browRt.anchoredPosition;
            origBrowSize = browRt.sizeDelta;

            if (nitroCylinderIcon != null)
            {
                origBottlePos = nitroCylinderIcon.rectTransform.anchoredPosition;
                origBottleSize = nitroCylinderIcon.rectTransform.sizeDelta;
            }
            if (nitroLiquidBar != null)
            {
                origNitroBarPos = nitroLiquidBar.rectTransform.anchoredPosition;
                origNitroBarSize = nitroLiquidBar.rectTransform.sizeDelta;
            }
            if (nitroPercentText != null)
            {
                origNitroPctPos = nitroPercentText.rectTransform.anchoredPosition;
                origNitroPctSize = nitroPercentText.rectTransform.sizeDelta;
                origNitroPctFontSize = nitroPercentText.fontSize;
            }
        }

        private void SyncRaceCanopyLayout(bool isRaceMode)
        {
            CacheEndlessCanopyLayout();
            activeRaceCanopyLayout = isRaceMode;

            if (hudCanopyBrowRuntimeMat != null)
                hudCanopyBrowRuntimeMat.SetFloat(HudRaceModeId, isRaceMode ? 1f : 0f);

            if (canopyBrowImage != null)
            {
                canopyBrowImage.rectTransform.anchoredPosition = isRaceMode ? new Vector2(origBrowPos.x, origBrowPos.y) : origBrowPos;
                canopyBrowImage.rectTransform.sizeDelta = isRaceMode ? new Vector2(1500f, 244f) : origBrowSize;
            }

            if (nitroCylinderIcon != null)
            {
                nitroCylinderIcon.rectTransform.anchoredPosition = isRaceMode ? new Vector2(-450f, 0f) : origBottlePos;
                nitroCylinderIcon.rectTransform.sizeDelta = isRaceMode ? new Vector2(60f, 88f) : origBottleSize;
            }
            if (nitroLiquidBar != null)
            {
                nitroLiquidBar.rectTransform.anchoredPosition = isRaceMode ? new Vector2(-342f, 0f) : origNitroBarPos;
                nitroLiquidBar.rectTransform.sizeDelta = isRaceMode ? new Vector2(170f, 88f) : origNitroBarSize;
            }
            if (nitroPercentText != null)
            {
                nitroPercentText.rectTransform.anchoredPosition = isRaceMode ? new Vector2(-228f, 0f) : origNitroPctPos;
                nitroPercentText.rectTransform.sizeDelta = isRaceMode ? new Vector2(78f, 56f) : origNitroPctSize;
                nitroPercentText.fontSize = isRaceMode ? 34f : origNitroPctFontSize;
            }

            if (hudNitroParticles != null)
            {
                hudNitroParticles.SetHudBarBounds(
                    isRaceMode ? new Vector2(-281f, 775f) : new Vector2(-234f, 775f),
                    isRaceMode ? new Vector2(158f, 48f) : new Vector2(238f, 60f));
            }

            bool showEndless = !isRaceMode;
            if (nearMissBadge != null) nearMissBadge.SetActive(showEndless);
            if (scoreTitleText != null) scoreTitleText.gameObject.SetActive(showEndless);
            if (scoreText != null) scoreText.gameObject.SetActive(showEndless);
            if (distanceText != null) distanceText.gameObject.SetActive(showEndless);
            raceHudUI?.SetCanopyActive(isRaceMode);
        }

        private void HandleSettingsChanged()
        {
            shownSpeed = -1;
            if (speedUnitText != null) speedUnitText.text = GameSettings.SpeedUnit;
            RefreshLeftWingProgression();
        }

        private void AutoResolveHudReferences()
        {
            if (windshieldHudRoot == null)
                windshieldHudRoot = transform.Find("WindshieldHUD_Canvas")?.gameObject;
            if (windshieldHudRoot == null) return;

            Transform root = windshieldHudRoot.transform;
            speedUnitText = FindChildComponent<TMP_Text>(root, "SpeedUnit");
            scoreTitleText = FindChildComponent<TMP_Text>(root, "ScoreTitle");
            if (nitroLiquidBar == null) nitroLiquidBar = FindChildComponent<Image>(root, "NitroLiquidBar");
            if (nitroCylinderIcon == null) nitroCylinderIcon = FindChildComponent<Image>(root, "NitroCylinderIcon");
            if (nitroPercentText == null) nitroPercentText = FindChildComponent<TMP_Text>(root, "NitroPercentVal");
            if (canopyBrowImage == null) canopyBrowImage = FindChildComponent<Image>(root, "CanopyBrowPanel");
            if (gearBracketImage == null) gearBracketImage = FindChildComponent<Image>(root, "GearBracketBg");
            if (hudNitroParticles == null) hudNitroParticles = windshieldHudRoot.GetComponent<EndlessCarDriving.Vehicle.NitroBarParticleFX>();
            if (nitroFillBar == nitroLiquidBar) nitroFillBar = null;
        }

        private static T FindChildComponent<T>(Transform root, string exactName) where T : Component
        {
            foreach (var c in root.GetComponentsInChildren<T>(true))
                if (c.gameObject.name == exactName) return c;
            return null;
        }

        private void OnDestroy()
        {
            GameSettings.Changed -= HandleSettingsChanged;
            if (hudNitroRuntimeMat != null) Destroy(hudNitroRuntimeMat);
            if (hudPillarRpmRuntimeMat != null) Destroy(hudPillarRpmRuntimeMat);
            if (hudCanopyBrowRuntimeMat != null) Destroy(hudCanopyBrowRuntimeMat);
            if (hudGearBracketRuntimeMat != null) Destroy(hudGearBracketRuntimeMat);

            if (gm != null)
            {
                gm.OnGameStateChanged -= HandleGameStateChanged;
                gm.OnGameModeChanged -= HandleModeChanged;
                gm.OnTimeOfDayChanged -= HandleTimeOfDayChanged;
                gm.OnTrafficDensityChanged -= HandleTrafficChanged;
                gm.OnTunePresetChanged -= HandleTuneChanged;
                gm.OnProgressionUpdated -= RefreshLeftWingProgression;
            }
        }

        private void Update()
        {
            if (gm == null || gm.CurrentState != GameState.Playing) return;
            bool isRaceMode = gm.GameMode == DriveGameMode.Race;
            if (activeRaceCanopyLayout != isRaceMode)
                SyncRaceCanopyLayout(isRaceMode);

            if (Time.unscaledTime < nextHudTextRefresh) return;
            nextHudTextRefresh = Time.unscaledTime + HudTextInterval;

            if (isRaceMode) return;

            if (scoreText != null)
                scoreText.text = Mathf.FloorToInt(gm.Score).ToString("N0");

            if (distanceText != null)
            {
                distanceText.text = gm.GameMode == DriveGameMode.TimeAttack
                    ? $"•  {GameSettings.Distance(gm.DistanceKm):0.0} {GameSettings.DistanceUnit}  •  {Mathf.CeilToInt(gm.ModeTimeRemaining)}S"
                    : $"•  {GameSettings.Distance(gm.DistanceKm):0.0} {GameSettings.DistanceUnit}";

                if (scoreText != null && distanceText.rectTransform.parent == scoreText.rectTransform.parent)
                {
                    float scoreLeftEdge = scoreText.rectTransform.anchoredPosition.x - scoreText.rectTransform.sizeDelta.x * 0.5f;
                    float distHalfW = distanceText.rectTransform.sizeDelta.x * 0.5f;
                    float scoreW = Mathf.Clamp(scoreText.preferredWidth, 28f, scoreText.rectTransform.sizeDelta.x - 10f);
                    var dp = distanceText.rectTransform.anchoredPosition;
                    dp.x = scoreLeftEdge + scoreW + 16f + distHalfW;
                    distanceText.rectTransform.anchoredPosition = dp;
                }
            }

            if (nearMissText != null && nearMissBadge != null)
            {
                if (!nearMissBadge.activeSelf) nearMissBadge.SetActive(true);
                bool hasCombo = gm.NearMissCombo > 0;
                nearMissText.text = hasCombo ? $"x{gm.NearMissCombo}" : "x0";
                nearMissText.color = hasCombo
                    ? new Color(1.0f, 0.85f, 0.28f, 1.0f)
                    : new Color(0.55f, 0.90f, 0.98f, 0.55f);
            }
        }

        public void UpdateTelemetry(float speedKmh, float nitroNormalized)
            => UpdateTelemetry(speedKmh, nitroNormalized, "N", 0.12f, false, false);

        public void UpdateTelemetry(float speedKmh, float nitroNormalized, string gearLabel, float rpmNormalized, bool showShiftHint, bool nitroActive = false)
        {
            int speed = Mathf.RoundToInt(GameSettings.Speed(Mathf.Abs(speedKmh)));
            if (speedText != null && speed != shownSpeed)
            {
                shownSpeed = speed;
                speedText.text = speed.ToString();
            }

            Color gearCol = gearLabel == "R"
                ? new Color(1f, 0.36f, 0.28f, 1f)
                : (gearLabel == "N" || gearLabel == "P"
                    ? new Color(0.45f, 0.92f, 1f, 1f)
                    : (gearLabel.StartsWith("D")
                        ? new Color(0.20f, 0.96f, 0.56f, 1f)
                        : new Color(1f, 0.78f, 0.24f, 1f)));

            if (gearValueText != null)
            {
                gearValueText.text = gearLabel;
                gearValueText.color = gearCol;
            }
            // Concept 1 double chamfer brackets stay luminous icy sky-cyan (matching zoomed ref) with subtle gear hint
            Color bracketCol = Color.Lerp(new Color(0.34f, 0.90f, 1f, 1f), gearCol, 0.14f);
            if (hudGearBracketRuntimeMat != null)
                hudGearBracketRuntimeMat.color = bracketCol;
            else if (gearBracketImage != null)
                gearBracketImage.color = bracketCol;

            if (rpmFillBar != null)
            {
                float rNorm = Mathf.Clamp01(rpmNormalized);
                if (hudPillarRpmRuntimeMat != null)
                {
                    hudPillarRpmRuntimeMat.SetFloat(HudRpmNormId, rNorm);
                    hudPillarRpmRuntimeMat.SetFloat(HudBoostActiveId, nitroActive ? 1f : 0f);
                }
                else
                {
                    rpmFillBar.fillAmount = rNorm;
                    rpmFillBar.color = rNorm > 0.86f
                        ? new Color(1f, 0.30f, 0.22f, 1f)
                        : new Color(0.45f, 0.90f, 1f, 1f);
                }
            }

            if (hudCanopyBrowRuntimeMat != null)
                hudCanopyBrowRuntimeMat.SetFloat(HudBoostActiveId, nitroActive ? 1f : 0f);

            if (shiftHintText != null)
                shiftHintText.gameObject.SetActive(showShiftHint);

            if (nitroFillBar != null && nitroFillBar != nitroLiquidBar)
            {
                nitroFillBar.fillAmount = Mathf.Clamp01(nitroNormalized);
                nitroFillBar.color = nitroActive ? new Color(0.32f, 0.96f, 1f, 1f) : Color.white;
            }

            UpdateHudNitroVisuals(nitroNormalized, nitroActive);
        }

        private void UpdateHudNitroVisuals(float nitroNormalized, bool nitroActive)
        {
            float target = Mathf.Clamp01(nitroNormalized);
            float dt = Mathf.Max(Time.deltaTime, 0.0001f);
            float rawDir = Mathf.Clamp((target - hudPrevNitro) / dt * 6f, -1f, 1f);
            if (nitroActive) rawDir = -1f;
            hudPrevNitro = target;

            hudDisplayedNitro = Mathf.Lerp(hudDisplayedNitro, target, dt * 14f);
            hudBoostBlend = Mathf.Lerp(hudBoostBlend, nitroActive ? 1f : 0f, dt * 10f);
            hudFlowBlend = Mathf.Lerp(hudFlowBlend, rawDir, dt * 8f);

            if (hudNitroParticles == null && windshieldHudRoot != null)
                hudNitroParticles = windshieldHudRoot.GetComponent<EndlessCarDriving.Vehicle.NitroBarParticleFX>();
            if (hudNitroParticles != null)
                hudNitroParticles.SetNitroState(target, nitroActive, dt);

            if (hudNitroRuntimeMat != null)
            {
                hudNitroRuntimeMat.SetFloat(HudNitroNormId, hudDisplayedNitro);
                hudNitroRuntimeMat.SetFloat(HudBoostActiveId, hudBoostBlend);
                hudNitroRuntimeMat.SetFloat(HudFlowDirId, hudFlowBlend);
            }

            if (nitroPercentText != null)
            {
                int percent = Mathf.RoundToInt(hudDisplayedNitro * 100f);
                if (percent != shownNitroPercent)
                {
                    shownNitroPercent = percent;
                    nitroPercentText.text = $"{percent}%";
                }
                nitroPercentText.color = nitroActive
                    ? new Color(0.55f, 0.97f, 1f, 1f)
                    : (hudFlowBlend > 0.15f ? new Color(0.38f, 0.96f, 0.88f, 1f) : new Color(0.92f, 0.97f, 1f, 1f));
            }

            if (nitroCylinderIcon != null)
            {
                float pulse = nitroActive ? (1.0f + 0.07f * Mathf.Sin(Time.time * 18f)) : (1.0f + 0.025f * Mathf.Max(0f, hudFlowBlend) * Mathf.Sin(Time.time * 7f));
                nitroCylinderIcon.rectTransform.localScale = new Vector3(pulse, pulse, 1f);
                nitroCylinderIcon.color = nitroActive
                    ? new Color(0.85f, 1f, 1f, 1f)
                    : (hudFlowBlend > 0.15f ? new Color(0.78f, 1f, 0.96f, 1f) : new Color(0.94f, 0.98f, 1f, 1f));
            }
        }

        private void SetupColorWheelInteraction()
        {
            if (colorWheelImage == null) return;
            var trigger = colorWheelImage.GetComponent<EventTrigger>();
            if (trigger == null) trigger = colorWheelImage.gameObject.AddComponent<EventTrigger>();

            void HandleWheelEvent(BaseEventData data)
            {
                if (data is PointerEventData ped && RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    colorWheelImage.rectTransform, ped.position, ped.pressEventCamera, out Vector2 localPt))
                {
                    float angle = Mathf.Atan2(-localPt.y, localPt.x);
                    float hue = ((angle / (2f * Mathf.PI)) + 1f) % 1f;
                    PickColor(Color.HSVToRGB(hue, 0.88f, 0.94f));
                }
            }

            var downEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
            downEntry.callback.AddListener(HandleWheelEvent);
            trigger.triggers.Add(downEntry);

            var dragEntry = new EventTrigger.Entry { eventID = EventTriggerType.Drag };
            dragEntry.callback.AddListener(HandleWheelEvent);
            trigger.triggers.Add(dragEntry);

            var clickEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerClick };
            clickEntry.callback.AddListener(HandleWheelEvent);
            trigger.triggers.Add(clickEntry);
        }

        private void PickColor(Color col)
        {
            gm?.SetCarColor(col);
            hologramPreview?.ApplyColor(col);
        }

        private void RefreshLeftWingProgression()
        {
            if (gm == null) return;

            Color completeAmber = new Color(0.98f, 0.72f, 0.28f, 1f);
            Color progressIce = new Color(0.76f, 0.93f, 1f, 1f);

            if (quest1ProgressText != null)
            {
                int q1Target = EndlessGameManager.OvertakeQuestTarget;
                bool q1Done = gm.QuestOvertakeCompleted;
                int dispQ1 = Mathf.Clamp(gm.QuestOvertakes, 0, q1Target);
                quest1ProgressText.text = q1Done ? "[COMPLETE]" : $"[{dispQ1}/{q1Target}]";
                quest1ProgressText.color = q1Done ? completeAmber : progressIce;
            }

            if (quest2ProgressText != null)
            {
                float q2Meters = gm.QuestDistanceMeters;
                bool q2Done = gm.QuestDistanceCompleted;
                int meters = Mathf.Clamp(Mathf.FloorToInt(q2Meters), 0, Mathf.RoundToInt(EndlessGameManager.DistanceQuestTargetMeters));
                quest2ProgressText.text = q2Done ? "[COMPLETE]" : $"[{meters:N0}/5,000m]";
                quest2ProgressText.color = q2Done ? completeAmber : progressIce;
            }

            if (levelTitleText != null)
            {
                levelTitleText.richText = true;
                levelTitleText.text = $"<color=#F8B84E>LEVEL {gm.PlayerLevel}:</color> <color=#F2F7FC>{gm.PlayerRankTitle}</color>";
            }

            ApplySegmentBar(xpSegmentImages, gm.LevelProgress01);

            if (bestRecordText != null)
                bestRecordText.text = $"Best: {GameSettings.Distance(gm.BestDistanceKm):0.0} {GameSettings.DistanceUnit}";
        }

        private void HandleTimeOfDayChanged(TimeOfDayMode mode)
        {
            if (timeOfDayBadgeText != null)
                timeOfDayBadgeText.text = mode == TimeOfDayMode.Sunset ? "Sunset" : (mode == TimeOfDayMode.Night ? "Night" : "Day");
            if (timeOfDaySubText != null)
                timeOfDaySubText.text = mode == TimeOfDayMode.Sunset ? "Golden Highway" : (mode == TimeOfDayMode.Night ? "Midnight Neon" : "Coastal Daylight");
        }

        private void HandleTrafficChanged(TrafficDensityMode mode)
        {
            if (trafficBadgeText != null)
                trafficBadgeText.text = mode == TrafficDensityMode.Light ? "Light" : (mode == TrafficDensityMode.Normal ? "Normal" : "Rush");
            if (trafficSubText != null)
                trafficSubText.text = mode == TrafficDensityMode.Light ? "Open Lanes (0.7x)" : (mode == TrafficDensityMode.Normal ? "Highway Flow (1.0x)" : "Heavy Traffic (1.5x)");
        }

        private void HandleTuneChanged(DriveTunePreset preset)
        {
            if (gm == null) return;
            if (carTuneBadgeText != null)
            {
                carTuneBadgeText.text = preset == DriveTunePreset.Comfort ? "LEXUS LC 500 WALD • COMFORT"
                    : (preset == DriveTunePreset.SportPlus ? "LEXUS LC 500 WALD • SPORT S+" : "LEXUS LC 500 WALD • TRACK PRO");
            }
            if (speedFillBar != null) speedFillBar.fillAmount = Mathf.Clamp01(gm.SpeedStatLevel / 6f);
            if (accelFillBar != null) accelFillBar.fillAmount = Mathf.Clamp01(gm.AccelStatLevel / 6f);
            if (handlingFillBar != null) handlingFillBar.fillAmount = Mathf.Clamp01(gm.HandlingStatLevel / 6f);
        }

        private void ApplySegmentBar(Image[] segments, float levelProgress01)
        {
            if (segments == null || segments.Length == 0 || segFilledSprite == null || segEmptySprite == null) return;

            bool isDualRow = segments.Length >= 16 && (segments.Length % 2 == 0);
            int colCount = isDualRow ? segments.Length / 2 : segments.Length;
            float exactCols = Mathf.Clamp01(levelProgress01) * colCount;
            int fullCols = Mathf.FloorToInt(exactCols);
            bool hasTip = (exactCols - fullCols) >= 0.15f && fullCols < colCount && segTipSprite != null;

            for (int c = 0; c < colCount; c++)
            {
                Sprite sp = c < fullCols ? segFilledSprite : ((hasTip && c == fullCols) ? segTipSprite : segEmptySprite);
                if (segments[c] != null) segments[c].sprite = sp;
                if (isDualRow && segments[c + colCount] != null) segments[c + colCount].sprite = sp;
            }
        }

        private void ApplyModeLockStates()
        {
            bool taUnlocked = gm != null && gm.IsModeUnlocked(DriveGameMode.TimeAttack);
            bool chUnlocked = gm != null && gm.IsModeUnlocked(DriveGameMode.Chase);

            ConfigureModeCardLock(timeAttackModeButton, timeAttackLockOverlay, timeAttackGlowFrame, taUnlocked);
            ConfigureModeCardLock(chaseModeButton, chaseLockOverlay, chaseGlowFrame, chUnlocked);
        }

        private static void ConfigureModeCardLock(Button btn, GameObject lockOverlay, GameObject glowFrame, bool unlocked)
        {
            if (btn != null)
            {
                btn.interactable = unlocked;
                var hoverGlow = btn.GetComponent<SpatialButtonHoverGlow>();
                if (hoverGlow != null) hoverGlow.enabled = unlocked;
            }
            if (lockOverlay != null) lockOverlay.SetActive(!unlocked);
            if (!unlocked && glowFrame != null) glowFrame.SetActive(false);
        }

        private void ChooseMode(DriveGameMode mode)
        {
            if (modes != null) modes.Choose(mode);
            else gm?.SetGameMode(mode);
        }

        private void HandleModeChanged(DriveGameMode mode)
        {
            bool taUnlocked = gm == null || gm.IsModeUnlocked(DriveGameMode.TimeAttack);
            bool chUnlocked = gm == null || gm.IsModeUnlocked(DriveGameMode.Chase);
            foreach (var label in startRunButton.GetComponentsInChildren<TMP_Text>(true))
                label.text = mode == DriveGameMode.Race ? "START RACE" : "START RUN";
            if (endlessGlowFrame != null) endlessGlowFrame.SetActive(mode == DriveGameMode.Endless);
            if (timeAttackGlowFrame != null) timeAttackGlowFrame.SetActive(taUnlocked && mode == DriveGameMode.TimeAttack);
            if (chaseGlowFrame != null) chaseGlowFrame.SetActive(chUnlocked && mode == DriveGameMode.Chase);
            SyncRaceCanopyLayout(mode == DriveGameMode.Race);
        }

        private void HandleGameStateChanged(GameState state)
        {
            if (EventSystem.current != null)
            {
                EventSystem.current.sendNavigationEvents = false;
                if (state == GameState.Playing)
                    EventSystem.current.SetSelectedGameObject(null);
            }

            if (state != GameState.Menu && settingsMenu != null) settingsMenu.CloseNow();
            if (panoramicMenuRoot != null)
                panoramicMenuRoot.SetActive(state == GameState.Menu);

            if (windshieldHudRoot != null)
                windshieldHudRoot.SetActive(state == GameState.Playing || (panoramicPauseUI == null && state == GameState.Paused));

            bool usePanoramicRetry = panoramicRetryUI != null;
            bool usePanoramicPause = panoramicPauseUI != null;
            if (gameOverRoot != null)
                gameOverRoot.SetActive((!usePanoramicPause && state == GameState.Paused) || (!usePanoramicRetry && state == GameState.GameOver));

            if (panoramicRetryUI != null)
            {
                if (state == GameState.GameOver)
                    panoramicRetryUI.OnShowRetryMenu();
                else if (panoramicRetryUI.gameObject.activeSelf)
                    panoramicRetryUI.gameObject.SetActive(false);
            }

            if (panoramicPauseUI != null)
            {
                if (state == GameState.Paused)
                    panoramicPauseUI.OnShowPauseMenu();
                else if (panoramicPauseUI.gameObject.activeSelf)
                    panoramicPauseUI.gameObject.SetActive(false);
            }

            if (state == GameState.Menu)
            {
                RefreshLeftWingProgression();
                Canvas.ForceUpdateCanvases();
                if (hasStarted && Application.isPlaying && Time.frameCount > 0 && UnityEngine.Rendering.RenderPipelineManager.currentPipeline != null)
                {
                    foreach (var bridge in GetComponentsInChildren<CurvedUIBridge>(true))
                        bridge.RenderNow();
                }
            }

            if (state == GameState.Paused)
            {
                if (gameOverTitleCyan != null) gameOverTitleCyan.text = "PAUSED";
                if (gameOverTitleWhite != null) gameOverTitleWhite.text = "/ DRIVE";
            }
            else if (state == GameState.GameOver)
            {
                if (gameOverTitleCyan != null) gameOverTitleCyan.text = "GAME";
                if (gameOverTitleWhite != null) gameOverTitleWhite.text = "/ OVER";
            }
        }
    }
}
