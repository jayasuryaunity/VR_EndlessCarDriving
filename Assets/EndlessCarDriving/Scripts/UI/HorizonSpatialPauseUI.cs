using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;
using EndlessCarDriving.Core;
using EndlessCarDriving.Vehicle;

namespace EndlessCarDriving.UI
{
    /// <summary>
    /// Controls the 180-degree curved panoramic VR Pause Menu opened by Left Controller [X] / [Start] / [Esc]:
    /// Left Wing (CURRENT RUN STATS), Center (GAME PAUSED banner + RESUME / RESTART RUN / SETTINGS & OPTIONS / QUIT TO MENU),
    /// and Right Wing (ACTIVE OBJECTIVES live Daily Quests + Vehicle/Track/Traffic + inline Quick Settings toggle).
    /// </summary>
    public class HorizonSpatialPauseUI : MonoBehaviour
    {
        [Header("Left Wing - Current Run Stats")]
        [SerializeField] private TMP_Text pauseScoreText;
        [SerializeField] private TMP_Text pauseDistanceText;
        [SerializeField] private TMP_Text pauseTimeElapsedText;
        [SerializeField] private TMP_Text pauseCurrentSpeedText;
        [SerializeField] private TMP_Text pauseGearText;
        [SerializeField] private TMP_Text pauseBestRunText;

        [Header("Right Wing - Active Objectives")]
        [SerializeField] private GameObject objectivesGroupRoot;
        [SerializeField] private TMP_Text quest1StatusText;
        [SerializeField] private GameObject quest1ProgressRow;
        [SerializeField] private Image quest1ProgressFill;
        [SerializeField] private TMP_Text quest1PercentText;
        [SerializeField] private Image quest1DotImage;
        [SerializeField] private TMP_Text quest2StatusText;
        [SerializeField] private GameObject quest2ProgressRow;
        [SerializeField] private Image quest2ProgressFill;
        [SerializeField] private TMP_Text quest2PercentText;
        [SerializeField] private Image quest2DotImage;
        [SerializeField] private TMP_Text vehicleValueText;
        [SerializeField] private TMP_Text trackValueText;
        [SerializeField] private TMP_Text trafficValueText;

        [Header("Right Wing - Inline Quick Settings")]
        [SerializeField] private GameObject quickSettingsGroupRoot;
        [SerializeField] private Button settingsTimeOfDayButton;
        [SerializeField] private TMP_Text settingsTimeOfDayValueText;
        [SerializeField] private Button settingsTrafficButton;
        [SerializeField] private TMP_Text settingsTrafficValueText;
        [SerializeField] private Button settingsTuneButton;
        [SerializeField] private TMP_Text settingsTuneValueText;
        [SerializeField] private Button settingsBackButton;

        [Header("Center Actions & Bridges")]
        [SerializeField] private Button resumeButton;
        [SerializeField] private Button restartRunButton;
        [SerializeField] private Button settingsOptionsButton;
        [SerializeField] private Button quitToMenuButton;
        [SerializeField] private CurvedUIBridge[] curvedBridges;

        private EndlessGameManager gm;
        private VRCarController carController;
        private float shownAtUnscaledTime = -10f;
        private int activeHoverCount;
        private bool listenersBound;
        private bool showingQuickSettings;
        private HorizonSettingsMenuUI settingsMenu;

        private void Awake()
        {
            if (curvedBridges == null || curvedBridges.Length == 0)
                curvedBridges = GetComponentsInChildren<CurvedUIBridge>(true);
            EnsureListenersBound();
            if (!Application.isPlaying) return;
            settingsMenu = gameObject.AddComponent<HorizonSettingsMenuUI>();
            settingsMenu.SetupForPauseMenu(transform, settingsOptionsButton);
            settingsMenu.OpenChanged += HandleSettingsOpenChanged;
        }

        // The hovered button is gone without a pointer exit, and the click that did it must not resume the run
        private void HandleSettingsOpenChanged()
        {
            activeHoverCount = 0;
            shownAtUnscaledTime = Time.unscaledTime;
        }

        private void OnDisable() => GameSettings.Changed -= RefreshStatsAndRender;

        private void Start()
        {
            gm = EndlessGameManager.Instance;
            carController = FindAnyObjectByType<VRCarController>();
            EnsureListenersBound();
        }

        private void EnsureListenersBound()
        {
            if (listenersBound) return;
            listenersBound = true;

            BindButton(resumeButton, HandleResumeClicked);
            BindButton(restartRunButton, HandleRestartClicked);
            BindButton(settingsOptionsButton, HandleSettingsToggleClicked);
            BindButton(quitToMenuButton, HandleQuitClicked);

            BindButton(settingsTimeOfDayButton, HandleCycleTimeOfDay);
            BindButton(settingsTrafficButton, HandleCycleTraffic);
            BindButton(settingsTuneButton, HandleCycleTune);
            BindButton(settingsBackButton, HandleSettingsBackClicked);
        }

        private void BindButton(Button btn, UnityEngine.Events.UnityAction action)
        {
            if (btn == null) return;
            btn.onClick.AddListener(action);
            WireHoverGuard(btn.gameObject);
        }

        private void OnEnable()
        {
            GameSettings.Changed += RefreshStatsAndRender; // units on the left wing
            EnsureListenersBound();
            shownAtUnscaledTime = Time.unscaledTime;
            activeHoverCount = 0;
            showingQuickSettings = false;
            ApplyRightWingViewMode();
            RefreshStatsAndRender();
        }

        private void Update()
        {
            if (!gameObject.activeInHierarchy) return;
            if (gm == null) gm = EndlessGameManager.Instance;
            if (gm == null || gm.CurrentState != GameState.Paused) return;

            if (Time.unscaledTime < shownAtUnscaledTime + 0.55f || settingsMenu != null && settingsMenu.IsOpen)
                return;

            // Clicking trigger on empty space outside pause buttons acts as a convenient VR quick-resume shortcut
            bool triggerOutsideButtons = activeHoverCount <= 0 && !IsPointerOverSelectableButton() &&
                (OVRInput.GetDown(OVRInput.Button.SecondaryIndexTrigger) || OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger));
            if (triggerOutsideButtons)
                HandleResumeClicked();
        }

        public void OnShowPauseMenu()
        {
            showingQuickSettings = false;
            if (!gameObject.activeSelf)
                gameObject.SetActive(true);
            if (settingsMenu != null) settingsMenu.CloseNow();
            ApplyRightWingViewMode();
            shownAtUnscaledTime = Time.unscaledTime;
            activeHoverCount = 0;
            RefreshStatsAndRender();
        }

        public void RefreshStatsAndRender()
        {
            if (gm == null) gm = EndlessGameManager.Instance;
            if (carController == null) carController = FindAnyObjectByType<VRCarController>();
            PopulateStats(gm, carController);
            Canvas.ForceUpdateCanvases();

            if (curvedBridges == null || curvedBridges.Length == 0)
                curvedBridges = GetComponentsInChildren<CurvedUIBridge>(true);

            bool canRenderNow = !Application.isPlaying ||
                (Time.frameCount > 0 && UnityEngine.Rendering.RenderPipelineManager.currentPipeline != null);

            if (canRenderNow && curvedBridges != null)
            {
                for (int i = 0; i < curvedBridges.Length; i++)
                {
                    if (curvedBridges[i] != null)
                        curvedBridges[i].RenderNow();
                }
            }
        }

        private void PopulateStats(EndlessGameManager manager, VRCarController car)
        {
            float score = manager != null ? manager.Score : 0f;
            float distKm = manager != null ? manager.DistanceKm : 0f;
            float elapsedSec = manager != null ? Mathf.Max(0f, manager.RunElapsedSeconds) : 0f;
            float curSpeed = car != null ? Mathf.Abs(car.CurrentSpeedKmh) : (manager != null ? manager.CurrentSpeedKmh : 0f);
            float bestKm = manager != null ? Mathf.Max(manager.BestDistanceKm, distKm) : 0f;
            string gearLabel = car != null ? car.GetDetailedGearLabel() : "D1 (DRIVE AUTO 1ST)";

            // Left Wing: CURRENT RUN STATS
            if (pauseScoreText != null)
                pauseScoreText.text = $"{Mathf.FloorToInt(score):N0} pts";

            if (pauseDistanceText != null)
                pauseDistanceText.text = $"{GameSettings.Distance(distKm):0.0} {GameSettings.DistanceUnit}";

            if (pauseTimeElapsedText != null)
            {
                int totalSec = Mathf.FloorToInt(elapsedSec);
                int mins = totalSec / 60;
                int secs = totalSec % 60;
                pauseTimeElapsedText.text = $"{mins:00}:{secs:00}";
            }

            if (pauseCurrentSpeedText != null)
                pauseCurrentSpeedText.text = $"{Mathf.RoundToInt(GameSettings.Speed(curSpeed))} {GameSettings.SpeedUnit}";

            if (pauseGearText != null)
                pauseGearText.text = gearLabel;

            if (pauseBestRunText != null)
                pauseBestRunText.text = $"{GameSettings.Distance(bestKm):0.0} {GameSettings.DistanceUnit}";

            // Right Wing: ACTIVE OBJECTIVES (Daily Quests + Settings)
            Color completeAmber = new Color(0.96f, 0.78f, 0.30f, 1f);
            Color progressCyan = new Color(0.76f, 0.90f, 0.98f, 1f);

            int q1Target = EndlessGameManager.OvertakeQuestTarget;
            int q1Count = manager != null ? Mathf.Clamp(manager.QuestOvertakes, 0, q1Target) : 0;
            bool q1Done = manager != null && manager.QuestOvertakeCompleted;
            float q1Ratio = q1Target > 0 ? Mathf.Clamp01(q1Count / (float)q1Target) : 0f;

            if (quest1StatusText != null)
            {
                quest1StatusText.text = q1Done
                    ? $"[{q1Target}/{q1Target}] - COMPLETED! (+500 XP)"
                    : $"[{q1Count}/{q1Target}]";
                quest1StatusText.color = q1Done ? completeAmber : progressCyan;
            }
            if (quest1ProgressRow != null)
                quest1ProgressRow.SetActive(!q1Done);
            if (quest1ProgressFill != null)
                quest1ProgressFill.fillAmount = q1Ratio;
            if (quest1PercentText != null)
                quest1PercentText.text = $"{Mathf.RoundToInt(q1Ratio * 100f)}%";
            if (quest1DotImage != null)
                quest1DotImage.color = q1Done ? completeAmber : progressCyan;

            float q2Meters = manager != null ? manager.QuestDistanceMeters : 0f;
            float q2TargetM = EndlessGameManager.DistanceQuestTargetMeters;
            bool q2Done = manager != null && manager.QuestDistanceCompleted;
            float q2Ratio = q2TargetM > 0f ? Mathf.Clamp01(q2Meters / q2TargetM) : 0f;
            int dispMeters = Mathf.Clamp(Mathf.FloorToInt(q2Meters), 0, Mathf.RoundToInt(q2TargetM));

            if (quest2StatusText != null)
            {
                quest2StatusText.text = q2Done
                    ? "[5,000m] - COMPLETED! (+500 XP)"
                    : $"[{dispMeters:N0}m / 5,000m]";
                quest2StatusText.color = q2Done ? completeAmber : progressCyan;
            }
            if (quest2ProgressRow != null)
                quest2ProgressRow.SetActive(!q2Done);
            if (quest2ProgressFill != null)
                quest2ProgressFill.fillAmount = q2Ratio;
            if (quest2PercentText != null)
                quest2PercentText.text = $"{Mathf.RoundToInt(q2Ratio * 100f)}%";
            if (quest2DotImage != null)
                quest2DotImage.color = q2Done ? completeAmber : progressCyan;

            string tuneLabel = FormatTuneDisplay(manager != null ? manager.TunePreset : DriveTunePreset.SportPlus);
            string timeLabel = FormatTimeOfDayDisplay(manager != null ? manager.TimeOfDay : TimeOfDayMode.Sunset);
            string modeLabel = FormatModeDisplay(manager != null ? manager.GameMode : DriveGameMode.Endless);
            string trafficLabel = FormatTrafficDisplay(manager != null ? manager.TrafficDensity : TrafficDensityMode.Normal);

            if (vehicleValueText != null)
                vehicleValueText.text = $"Lexus LC 500 Wald • {tuneLabel}";

            if (trackValueText != null)
                trackValueText.text = $"{timeLabel} ({modeLabel})";

            if (trafficValueText != null)
                trafficValueText.text = trafficLabel;

            // Inline Quick Settings labels
            if (settingsTimeOfDayValueText != null)
                settingsTimeOfDayValueText.text = timeLabel;
            if (settingsTrafficValueText != null)
                settingsTrafficValueText.text = trafficLabel;
            if (settingsTuneValueText != null)
                settingsTuneValueText.text = tuneLabel;
        }

        private void ApplyRightWingViewMode()
        {
            if (objectivesGroupRoot != null)
                objectivesGroupRoot.SetActive(!showingQuickSettings);
            if (quickSettingsGroupRoot != null)
                quickSettingsGroupRoot.SetActive(showingQuickSettings);
        }

        private static string FormatTuneDisplay(DriveTunePreset p)
            => p == DriveTunePreset.Comfort ? "Comfort" : (p == DriveTunePreset.TrackPro ? "Track Pro" : "Sport S+");

        private static string FormatTimeOfDayDisplay(TimeOfDayMode t)
            => t == TimeOfDayMode.Day ? "Coastal Daylight" : (t == TimeOfDayMode.Night ? "Midnight Neon" : "Golden Highway");

        private static string FormatModeDisplay(DriveGameMode m)
            => m == DriveGameMode.TimeAttack ? "Time Attack" : (m == DriveGameMode.Chase ? "Chase" : (m == DriveGameMode.Race ? "Race" : "Endless"));

        private static string FormatTrafficDisplay(TrafficDensityMode d)
            => d == TrafficDensityMode.Light ? "Open Lanes (0.7x)" : (d == TrafficDensityMode.RushHour ? "Heavy Traffic (1.5x)" : "Highway Flow (1.0x)");

        private void WireHoverGuard(GameObject target)
        {
            var trig = target.GetComponent<EventTrigger>();
            if (trig == null) trig = target.AddComponent<EventTrigger>();

            var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            enter.callback.AddListener(_ => activeHoverCount++);
            trig.triggers.Add(enter);

            var exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
            exit.callback.AddListener(_ => activeHoverCount = Mathf.Max(0, activeHoverCount - 1));
            trig.triggers.Add(exit);
        }

        private bool IsPointerOverSelectableButton()
        {
            if (EventSystem.current == null) return false;
            var sel = EventSystem.current.currentSelectedGameObject;
            if (sel == null) return false;
            return (resumeButton != null && sel == resumeButton.gameObject)
                || (restartRunButton != null && sel == restartRunButton.gameObject)
                || (settingsOptionsButton != null && sel == settingsOptionsButton.gameObject)
                || (quitToMenuButton != null && sel == quitToMenuButton.gameObject)
                || (settingsTimeOfDayButton != null && sel == settingsTimeOfDayButton.gameObject)
                || (settingsTrafficButton != null && sel == settingsTrafficButton.gameObject)
                || (settingsTuneButton != null && sel == settingsTuneButton.gameObject)
                || (settingsBackButton != null && sel == settingsBackButton.gameObject);
        }

        private void HandleResumeClicked()
        {
            if (gm == null) gm = EndlessGameManager.Instance;
            if (gm != null && gm.CurrentState == GameState.Paused)
                gm.TogglePause();
        }

        private void HandleRestartClicked()
        {
            if (gm == null) gm = EndlessGameManager.Instance;
            gm?.RetryDrive();
        }

        private void HandleSettingsToggleClicked()
        {
            if (settingsMenu != null) settingsMenu.Toggle();
        }

        private void HandleSettingsBackClicked()
        {
            showingQuickSettings = false;
            ApplyRightWingViewMode();
            RefreshStatsAndRender();
        }

        private void HandleCycleTimeOfDay()
        {
            if (gm == null) gm = EndlessGameManager.Instance;
            gm?.CycleTimeOfDay();
            RefreshStatsAndRender();
        }

        private void HandleCycleTraffic()
        {
            if (gm == null) gm = EndlessGameManager.Instance;
            gm?.CycleTrafficDensity();
            RefreshStatsAndRender();
        }

        private void HandleCycleTune()
        {
            if (gm == null) gm = EndlessGameManager.Instance;
            gm?.CycleTunePreset();
            RefreshStatsAndRender();
        }

        private void HandleQuitClicked()
        {
            if (gm == null) gm = EndlessGameManager.Instance;
            gm?.ReturnToMenu();
        }
    }
}
