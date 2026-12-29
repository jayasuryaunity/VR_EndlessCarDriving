using UnityEngine;
using UnityEngine.UI;
using TMPro;
using EndlessCarDriving.Core;

namespace EndlessCarDriving.UI
{
    /// <summary>
    /// Controls the Mercedes-AMG A45 VR Windshield Holographic HUD and glassmorphic Start/Settings/GameOver Menus.
    /// </summary>
    public class CarCockpitHUD : MonoBehaviour
    {
        [Header("Canvases / Panels")]
        [SerializeField] private GameObject windshieldHudRoot;
        [SerializeField] private GameObject startMenuRoot;
        [SerializeField] private GameObject settingsMenuRoot;
        [SerializeField] private GameObject gameOverRoot;

        [Header("Windshield HUD Elements")]
        [SerializeField] private TMP_Text speedText;
        [SerializeField] private TMP_Text nearMissText;
        [SerializeField] private GameObject nearMissBadge;
        [SerializeField] private TMP_Text scoreText;
        [SerializeField] private TMP_Text distanceText;
        [SerializeField] private Image nitroFillBar;

        [Header("Start Menu Elements")]
        [SerializeField] private Button playButton;
        [SerializeField] private Button settingsButton;
        [SerializeField] private Button quitButton;

        [Header("Settings Menu Elements")]
        [SerializeField] private Button timeOfDayButton;
        [SerializeField] private TMP_Text timeOfDayLabel;
        [SerializeField] private Button trafficButton;
        [SerializeField] private TMP_Text trafficLabel;
        [SerializeField] private Button settingsBackButton;

        [Header("Game Over / Pause Elements")]
        [SerializeField] private TMP_Text gameOverTitleCyan;
        [SerializeField] private TMP_Text gameOverTitleWhite;
        [SerializeField] private Button resumeOrMenuButton;
        [SerializeField] private Button retryButton;

        private EndlessGameManager gm;
        private bool inSettings;

        private void Start()
        {
            gm = EndlessGameManager.Instance;
            if (gm != null)
            {
                gm.OnGameStateChanged += HandleGameStateChanged;
                gm.OnTimeOfDayChanged += HandleTimeOfDayChanged;
                gm.OnTrafficDensityChanged += HandleTrafficChanged;
            }

            if (playButton != null) playButton.onClick.AddListener(() => { inSettings = false; gm?.StartDrive(); });
            if (settingsButton != null) settingsButton.onClick.AddListener(OpenSettings);
            if (quitButton != null) quitButton.onClick.AddListener(QuitGame);
            if (settingsBackButton != null) settingsBackButton.onClick.AddListener(CloseSettings);

            if (timeOfDayButton != null) timeOfDayButton.onClick.AddListener(() => gm?.CycleTimeOfDay());
            if (trafficButton != null) trafficButton.onClick.AddListener(() => gm?.CycleTrafficDensity());

            if (retryButton != null) retryButton.onClick.AddListener(() => gm?.RetryDrive());
            if (resumeOrMenuButton != null) resumeOrMenuButton.onClick.AddListener(() =>
            {
                if (gm != null && gm.CurrentState == GameState.Paused) gm.TogglePause();
                else gm?.ReturnToMenu();
            });

            RefreshSettingsLabels();
            HandleGameStateChanged(gm != null ? gm.CurrentState : GameState.Menu);
        }

        private void OnDestroy()
        {
            if (gm != null)
            {
                gm.OnGameStateChanged -= HandleGameStateChanged;
                gm.OnTimeOfDayChanged -= HandleTimeOfDayChanged;
                gm.OnTrafficDensityChanged -= HandleTrafficChanged;
            }
        }

        private void Update()
        {
            if (gm == null || gm.CurrentState != GameState.Playing) return;

            if (scoreText != null)
                scoreText.text = Mathf.FloorToInt(gm.Score).ToString("N0");

            if (distanceText != null)
                distanceText.text = $"{GameSettings.Distance(gm.DistanceKm):0.0} {GameSettings.DistanceUnit}";

            if (nearMissText != null && nearMissBadge != null)
            {
                bool hasCombo = gm.NearMissCombo > 0;
                nearMissBadge.SetActive(hasCombo);
                if (hasCombo)
                    nearMissText.text = $"x{gm.NearMissCombo}";
            }
        }

        public void UpdateTelemetry(float speedKmh, float nitroNormalized)
        {
            if (speedText != null)
                speedText.text = Mathf.RoundToInt(GameSettings.Speed(Mathf.Abs(speedKmh))).ToString();

            if (nitroFillBar != null)
                nitroFillBar.fillAmount = Mathf.Clamp01(nitroNormalized);
        }

        private void OpenSettings()
        {
            inSettings = true;
            RefreshSettingsLabels();
            if (startMenuRoot != null) startMenuRoot.SetActive(false);
            if (settingsMenuRoot != null) settingsMenuRoot.SetActive(true);
        }

        private void CloseSettings()
        {
            inSettings = false;
            if (settingsMenuRoot != null) settingsMenuRoot.SetActive(false);
            if (startMenuRoot != null) startMenuRoot.SetActive(true);
        }

        private void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void HandleGameStateChanged(GameState state)
        {
            bool isMenu = state == GameState.Menu;
            if (startMenuRoot != null)
                startMenuRoot.SetActive(isMenu && !inSettings);

            if (settingsMenuRoot != null)
                settingsMenuRoot.SetActive(isMenu && inSettings);

            if (windshieldHudRoot != null)
                windshieldHudRoot.SetActive(state == GameState.Playing || state == GameState.Paused);

            if (gameOverRoot != null)
                gameOverRoot.SetActive(state == GameState.GameOver || state == GameState.Paused);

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

        private void HandleTimeOfDayChanged(TimeOfDayMode mode) => RefreshSettingsLabels();
        private void HandleTrafficChanged(TrafficDensityMode mode) => RefreshSettingsLabels();

        private void RefreshSettingsLabels()
        {
            if (gm == null) return;
            if (timeOfDayLabel != null)
                timeOfDayLabel.text = $"TIME: {gm.TimeOfDay.ToString().ToUpper()}";
            if (trafficLabel != null)
                trafficLabel.text = gm.TrafficDensity == TrafficDensityMode.RushHour ? "TRAFFIC: RUSH HOUR" : "TRAFFIC: NORMAL";
        }
    }
}
