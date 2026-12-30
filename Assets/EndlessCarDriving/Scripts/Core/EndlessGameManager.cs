using System;
using UnityEngine;

namespace EndlessCarDriving.Core
{
    public enum GameState
    {
        Menu,
        Playing,
        Paused,
        GameOver
    }

    public enum DriveGameMode
    {
        Endless,
        TimeAttack,
        Chase,
        Race
    }

    public enum TimeOfDayMode
    {
        Day,
        Sunset,
        Night
    }

    public enum TrafficDensityMode
    {
        Light,
        Normal,
        RushHour
    }

    public enum DriveTunePreset
    {
        Comfort,
        SportPlus,
        TrackPro
    }

    /// <summary>
    /// Central game state, mode rules, progression quests/XP, world lighting/traffic settings,
    /// vehicle tune presets, and paint customization for Horizon Drive VR.
    /// </summary>
    public class EndlessGameManager : MonoBehaviour
    {
        public static EndlessGameManager Instance { get; private set; }

        private const string HighScoreKey = "EndlessVR_HighScore";
        private const string BestDistKey = "EndlessVR_BestDistanceKm";
        private const string XpKey = "EndlessVR_PlayerXP";
        private const string CreditsKey = "EndlessVR_Credits";
        private const string QuestOvertakesKey = "EndlessVR_QuestOvertakes";
        private const string QuestOvertakeDoneKey = "EndlessVR_QuestOvertakeDone";
        private const string QuestDistDoneKey = "EndlessVR_QuestDistDone";
        private const string QuestDistMetersKey = "EndlessVR_QuestDistMeters";
        private const string QuestDateKey = "EndlessVR_QuestDate";
        private const string ProfileSchemaKey = "EndlessVR_ProfileSchemaV2";
        private const string TimeOfDayKey = "EndlessVR_TimeOfDay";
        private const string TrafficKey = "EndlessVR_Traffic";
        private const string TuneKey = "EndlessVR_TunePreset";
        private const string ColorRKey = "EndlessVR_CarColR";
        private const string ColorGKey = "EndlessVR_CarColG";
        private const string ColorBKey = "EndlessVR_CarColB";

        public const int OvertakeQuestTarget = 15;
        public const float DistanceQuestTargetMeters = 5000f;
        private const int XpPerLevel = 1000;

        [Header("Mode Unlocks")]
        [SerializeField] private bool timeAttackUnlocked = false;
        [SerializeField] private bool chaseUnlocked = false;

        [Header("Current State")]
        [SerializeField] private GameState currentState = GameState.Menu;
        [SerializeField] private DriveGameMode gameMode = DriveGameMode.Endless;
        [SerializeField] private TimeOfDayMode timeOfDay = TimeOfDayMode.Sunset;
        [SerializeField] private TrafficDensityMode trafficDensity = TrafficDensityMode.Normal;
        [SerializeField] private DriveTunePreset tunePreset = DriveTunePreset.SportPlus;
        [SerializeField] private Color selectedCarColor = new Color(0.22f, 0.72f, 0.96f, 1f);

        [Header("Run Stats")]
        [SerializeField] private float score;
        [SerializeField] private float distanceKm;
        [SerializeField] private float topSpeedKmh;
        [SerializeField] private int nearMissCombo;
        [SerializeField] private int runNearMissCount;
        [SerializeField] private float peakNearMissMultiplier = 1f;
        [SerializeField] private float runElapsedSeconds;
        [SerializeField] private float currentSpeedKmh;
        [SerializeField] private float modeTimeRemaining = 60f;
        [SerializeField] private float highScore;
        [SerializeField] private float bestDistanceKm;
        [SerializeField] private int lastRunXpEarned;
        [SerializeField] private int lastRunCreditsEarned;
        [SerializeField] private bool wasNewHighScoreThisRun;

        [Header("Progression & Quests")]
        [SerializeField] private int totalXp = 0;
        [SerializeField] private int totalCredits = 0;
        [SerializeField] private int questOvertakes = 0;
        [SerializeField] private bool questOvertakeCompleted;
        [SerializeField] private float questDistanceMeters = 0f;
        [SerializeField] private bool questDistanceCompleted;

        private Light cachedSunLight;

        public GameState CurrentState => currentState;
        public DriveGameMode GameMode => gameMode;
        public TimeOfDayMode TimeOfDay => timeOfDay;
        public TrafficDensityMode TrafficDensity => trafficDensity;
        public DriveTunePreset TunePreset => tunePreset;
        public Color SelectedCarColor => selectedCarColor;
        public float Score => score;
        public float DistanceKm => distanceKm;
        public float TopSpeedKmh => topSpeedKmh;
        public int NearMissCombo => nearMissCombo;
        public int RunNearMissCount => runNearMissCount;
        public float PeakNearMissMultiplier => peakNearMissMultiplier;
        public float RunElapsedSeconds => runElapsedSeconds;
        public float CurrentSpeedKmh => currentSpeedKmh;
        public float ModeTimeRemaining => modeTimeRemaining;
        public float HighScore => highScore;
        public float BestDistanceKm => bestDistanceKm;
        public int LastRunXpEarned => lastRunXpEarned;
        public int LastRunCreditsEarned => lastRunCreditsEarned;
        public int TotalCredits => totalCredits;
        public bool WasNewHighScoreThisRun => wasNewHighScoreThisRun;

        /// <summary>Counts up with every new run, so that listeners can tell a restart from a resume.</summary>
        public int RunNumber { get; private set; }
        /// <summary>False when the last run ended without damage, at the finish of a race.</summary>
        public bool RunEndedInCrash { get; private set; }
        /// <summary>Stops the run clock while the cars wait for the start lights.</summary>
        public bool RunClockHeld { get; set; }

        public int TotalXp => totalXp;
        public int XpPerLevelStep => XpPerLevel;
        public int PlayerLevel => Mathf.Max(1, (totalXp / XpPerLevel) + 1);
        public float LevelProgress01 => Mathf.Clamp01((totalXp % XpPerLevel) / (float)XpPerLevel);
        public int XpSegmentsFilled => Mathf.Clamp((totalXp % XpPerLevel) / (XpPerLevel / 10), 0, 10);
        public int QuestOvertakes => questOvertakes;
        public bool QuestOvertakeCompleted => questOvertakeCompleted || questOvertakes >= OvertakeQuestTarget;
        public float QuestDistanceMeters => questDistanceMeters;
        public bool QuestDistanceCompleted => questDistanceCompleted || (questDistanceMeters >= DistanceQuestTargetMeters);

        public int SpeedStatLevel => tunePreset == DriveTunePreset.Comfort ? 4 : (tunePreset == DriveTunePreset.SportPlus ? 5 : 6);
        public int AccelStatLevel => tunePreset == DriveTunePreset.Comfort ? 4 : (tunePreset == DriveTunePreset.SportPlus ? 4 : 6);
        public int HandlingStatLevel => tunePreset == DriveTunePreset.Comfort ? 5 : (tunePreset == DriveTunePreset.SportPlus ? 5 : 6);

        public float TopSpeedMultiplier => tunePreset == DriveTunePreset.Comfort ? 0.90f : (tunePreset == DriveTunePreset.SportPlus ? 1.00f : 1.15f);
        public float AccelMultiplier => tunePreset == DriveTunePreset.Comfort ? 0.92f : (tunePreset == DriveTunePreset.SportPlus ? 1.00f : 1.20f);
        public float HandlingMultiplier => tunePreset == DriveTunePreset.Comfort ? 1.00f : (tunePreset == DriveTunePreset.SportPlus ? 1.08f : 1.18f);
        public float TrafficSpawnMultiplier => trafficDensity == TrafficDensityMode.Light ? 0.65f : (trafficDensity == TrafficDensityMode.Normal ? 1.0f : 1.55f);

        public string PlayerRankTitle
        {
            get
            {
                int lvl = PlayerLevel;
                if (lvl >= 20) return "APEX LEGEND";
                if (lvl >= 14) return "SPEED DEMON";
                if (lvl >= 8) return "HIGHWAY ACE";
                if (lvl >= 4) return "STREET RACER";
                return "ROOKIE DRIVER";
            }
        }

        public event Action<GameState> OnGameStateChanged;
        public event Action<DriveGameMode> OnGameModeChanged;
        public event Action<TimeOfDayMode> OnTimeOfDayChanged;
        public event Action<TrafficDensityMode> OnTrafficDensityChanged;
        public event Action<DriveTunePreset> OnTunePresetChanged;
        public event Action<Color> OnCarColorChanged;
        public event Action OnProgressionUpdated;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            ConfigureQuestPerformance();
            if (Application.isPlaying) gameObject.AddComponent<Race.RaceDirector>();

            highScore = PlayerPrefs.GetFloat(HighScoreKey, 0f);
            bestDistanceKm = PlayerPrefs.GetFloat(BestDistKey, 0f);
            totalXp = Mathf.Max(0, PlayerPrefs.GetInt(XpKey, 0));
            if (PlayerPrefs.GetInt(ProfileSchemaKey, 0) == 0)
            {
                // Migrate legacy builds that pre-seeded dummy 13,700 XP (Level 14 mockup value)
                if (totalXp >= 13700)
                {
                    totalXp = Mathf.Max(0, totalXp - 13700);
                    PlayerPrefs.SetInt(XpKey, totalXp);
                }
                PlayerPrefs.SetInt(ProfileSchemaKey, 1);
                PlayerPrefs.Save();
            }
            totalCredits = Mathf.Max(0, PlayerPrefs.GetInt(CreditsKey, 0));
            EnsureTodayDailyQuests(saveNow: false);

            timeOfDay = (TimeOfDayMode)Mathf.Clamp(PlayerPrefs.GetInt(TimeOfDayKey, (int)TimeOfDayMode.Sunset), 0, 2);
            trafficDensity = (TrafficDensityMode)Mathf.Clamp(PlayerPrefs.GetInt(TrafficKey, (int)TrafficDensityMode.Normal), 0, 2);
            tunePreset = (DriveTunePreset)Mathf.Clamp(PlayerPrefs.GetInt(TuneKey, (int)DriveTunePreset.SportPlus), 0, 2);
            if (!IsModeUnlocked(gameMode)) gameMode = DriveGameMode.Endless;

            if (PlayerPrefs.HasKey(ColorRKey))
            {
                selectedCarColor = new Color(
                    PlayerPrefs.GetFloat(ColorRKey, 0.22f),
                    PlayerPrefs.GetFloat(ColorGKey, 0.72f),
                    PlayerPrefs.GetFloat(ColorBKey, 0.96f),
                    1f);
            }
        }

        private void Start()
        {
            ConfigureQuestPerformance();
            ApplyEnvironmentLighting();
            OnCarColorChanged?.Invoke(selectedCarColor);
            OnProgressionUpdated?.Invoke();
            SetState(GameState.Menu);
        }

        private void Update()
        {
            if (currentState != GameState.Playing) return;
            if (RunClockHeld) return;
            runElapsedSeconds += Time.deltaTime;

            if (gameMode == DriveGameMode.TimeAttack)
            {
                modeTimeRemaining -= Time.deltaTime;
                if (modeTimeRemaining <= 0f)
                {
                    modeTimeRemaining = 0f;
                    TriggerGameOver();
                }
            }
        }

        public void StartDrive()
        {
            EnsureTodayDailyQuests(saveNow: true);
            score = 0f;
            distanceKm = 0f;
            topSpeedKmh = 0f;
            nearMissCombo = 0;
            runNearMissCount = 0;
            peakNearMissMultiplier = 1.0f;
            runElapsedSeconds = 0f;
            currentSpeedKmh = 0f;
            lastRunXpEarned = 0;
            lastRunCreditsEarned = 0;
            wasNewHighScoreThisRun = false;
            RunNumber++;
            RunClockHeld = false;
            modeTimeRemaining = gameMode == DriveGameMode.TimeAttack ? 60f : 0f;
            Time.timeScale = 1f;
            SetState(GameState.Playing);
        }

        public void RetryDrive() => StartDrive();

        public void ReturnToMenu()
        {
            Time.timeScale = 1f;
            SetState(GameState.Menu);
        }

        public void TogglePause()
        {
            if (currentState == GameState.Playing)
            {
                Time.timeScale = 0f;
                SetState(GameState.Paused);
            }
            else if (currentState == GameState.Paused)
            {
                Time.timeScale = 1f;
                SetState(GameState.Playing);
            }
        }

        public void TriggerGameOver()
        {
            if (Race.RaceDirector.Instance != null) Race.RaceDirector.Instance.NotifyCrash();
            EndRun(true, 0, 0);
        }

        /// <summary>Ends a race at its finish line. Winning pays a bonus that grows with the distance.</summary>
        public void FinishRace(bool won, float raceKm) =>
            EndRun(false, RaceXp(won, raceKm), won ? Mathf.RoundToInt(100f + raceKm * 80f) : 0);

        public static int RaceXp(bool won, float raceKm) => Mathf.RoundToInt(won ? 150f + raceKm * 75f : 25f + raceKm * 15f);

        private void EndRun(bool crashed, int bonusXp, int bonusCredits)
        {
            if (currentState == GameState.GameOver) return;
            RunEndedInCrash = crashed;
            // A race has its own result; the records belong to the open-ended modes
            bool countsForRecords = gameMode != DriveGameMode.Race;
            wasNewHighScoreThisRun = countsForRecords && score > 0f && score > highScore;
            if (countsForRecords && score > highScore)
            {
                highScore = score;
                PlayerPrefs.SetFloat(HighScoreKey, highScore);
            }
            if (countsForRecords && distanceKm > bestDistanceKm)
            {
                bestDistanceKm = distanceKm;
                PlayerPrefs.SetFloat(BestDistKey, bestDistanceKm);
            }

            // Award genuine XP & Credits strictly earned from this run's distance, score, and near misses
            bool hadMeaningfulDrive = distanceKm >= 0.01f || score >= 5f || runNearMissCount > 0;
            int distAndMissXp = hadMeaningfulDrive
                ? Mathf.Max(5, Mathf.RoundToInt(distanceKm * 120f) + runNearMissCount * 25)
                : 0;
            distAndMissXp += bonusXp;
            lastRunXpEarned += distAndMissXp;
            AwardXp(distAndMissXp);

            lastRunCreditsEarned = hadMeaningfulDrive
                ? Mathf.Max(5, Mathf.RoundToInt(score * 0.025f + distanceKm * 60f + runNearMissCount * 15f))
                : 0;
            lastRunCreditsEarned += bonusCredits;
            totalCredits += lastRunCreditsEarned;
            PlayerPrefs.SetInt(CreditsKey, totalCredits);

            PlayerPrefs.SetInt(QuestOvertakesKey, questOvertakes);
            PlayerPrefs.SetInt(QuestOvertakeDoneKey, questOvertakeCompleted ? 1 : 0);
            PlayerPrefs.SetFloat(QuestDistMetersKey, questDistanceMeters);
            PlayerPrefs.SetInt(QuestDistDoneKey, questDistanceCompleted ? 1 : 0);
            PlayerPrefs.Save();
            OnProgressionUpdated?.Invoke();
            SetState(GameState.GameOver);
        }

        public bool IsModeUnlocked(DriveGameMode mode) =>
            mode == DriveGameMode.Endless || mode == DriveGameMode.Race ||
            (mode == DriveGameMode.TimeAttack && timeAttackUnlocked) ||
            (mode == DriveGameMode.Chase && chaseUnlocked);

        public void SetGameMode(DriveGameMode mode)
        {
            if (!IsModeUnlocked(mode)) return;
            gameMode = mode;
            OnGameModeChanged?.Invoke(gameMode);
        }

        public void SetTimeOfDay(TimeOfDayMode mode)
        {
            timeOfDay = mode;
            PlayerPrefs.SetInt(TimeOfDayKey, (int)timeOfDay);
            ApplyEnvironmentLighting();
            OnTimeOfDayChanged?.Invoke(timeOfDay);
        }

        public void CycleTimeOfDay() => SetTimeOfDay((TimeOfDayMode)(((int)timeOfDay + 1) % 3));

        public void SetTrafficDensity(TrafficDensityMode mode)
        {
            trafficDensity = mode;
            PlayerPrefs.SetInt(TrafficKey, (int)trafficDensity);
            OnTrafficDensityChanged?.Invoke(trafficDensity);
        }

        public void CycleTrafficDensity() => SetTrafficDensity((TrafficDensityMode)(((int)trafficDensity + 1) % 3));

        public void SetTunePreset(DriveTunePreset preset)
        {
            tunePreset = preset;
            PlayerPrefs.SetInt(TuneKey, (int)tunePreset);
            OnTunePresetChanged?.Invoke(tunePreset);
        }

        public void CycleTunePreset() => SetTunePreset((DriveTunePreset)(((int)tunePreset + 1) % 3));

        public void SetCarColor(Color color)
        {
            selectedCarColor = color;
            PlayerPrefs.SetFloat(ColorRKey, color.r);
            PlayerPrefs.SetFloat(ColorGKey, color.g);
            PlayerPrefs.SetFloat(ColorBKey, color.b);
            OnCarColorChanged?.Invoke(selectedCarColor);
        }

        public void AddRunProgress(float deltaDistanceKm, float currentSpeedKmh, float deltaScore)
        {
            if (currentState != GameState.Playing) return;
            float safeDeltaKm = Mathf.Max(0f, deltaDistanceKm);
            distanceKm += safeDeltaKm;
            questDistanceMeters += safeDeltaKm * 1000f;
            currentSpeedKmh = Mathf.Max(0f, currentSpeedKmh);
            float modeMult = gameMode == DriveGameMode.Chase ? 1.5f : 1.0f;
            score += deltaScore * modeMult;
            if (currentSpeedKmh > topSpeedKmh) topSpeedKmh = currentSpeedKmh;

            if (!questDistanceCompleted && questDistanceMeters >= DistanceQuestTargetMeters)
            {
                questDistanceCompleted = true;
                PlayerPrefs.SetInt(QuestDistDoneKey, 1);
                PlayerPrefs.SetFloat(QuestDistMetersKey, questDistanceMeters);
                lastRunXpEarned += 500;
                AwardXp(500);
                OnProgressionUpdated?.Invoke();
            }
        }

        public void RegisterOvertake()
        {
            if (currentState != GameState.Playing) return;
            bool wasComplete = questOvertakeCompleted || questOvertakes >= OvertakeQuestTarget;
            questOvertakes++;
            PlayerPrefs.SetInt(QuestOvertakesKey, questOvertakes);
            if (!wasComplete && questOvertakes >= OvertakeQuestTarget)
            {
                questOvertakeCompleted = true;
                PlayerPrefs.SetInt(QuestOvertakeDoneKey, 1);
                lastRunXpEarned += 500;
                AwardXp(500);
            }
            OnProgressionUpdated?.Invoke();
        }

        public void RegisterNearMiss(float bonusScore = 250f)
        {
            if (currentState != GameState.Playing) return;
            nearMissCombo++;
            runNearMissCount++;
            float modeMult = gameMode == DriveGameMode.Chase ? 1.5f : 1.0f;
            float activeMult = Mathf.Max(1.0f, (1.0f + Mathf.Min(nearMissCombo, 10) * 0.25f) * modeMult);
            if (activeMult > peakNearMissMultiplier) peakNearMissMultiplier = activeMult;

            score += bonusScore * nearMissCombo * modeMult;

            if (gameMode == DriveGameMode.TimeAttack)
                modeTimeRemaining = Mathf.Min(99f, modeTimeRemaining + 4f);

            OnProgressionUpdated?.Invoke();
        }

        private void EnsureTodayDailyQuests(bool saveNow)
        {
            string todayKey = System.DateTime.Now.ToString("yyyy-MM-dd");
            string savedDate = PlayerPrefs.GetString(QuestDateKey, string.Empty);
            if (savedDate != todayKey)
            {
                questOvertakes = 0;
                questOvertakeCompleted = false;
                questDistanceMeters = 0f;
                questDistanceCompleted = false;
                PlayerPrefs.SetString(QuestDateKey, todayKey);
                PlayerPrefs.SetInt(QuestOvertakesKey, 0);
                PlayerPrefs.SetInt(QuestOvertakeDoneKey, 0);
                PlayerPrefs.SetFloat(QuestDistMetersKey, 0f);
                PlayerPrefs.SetInt(QuestDistDoneKey, 0);
                if (saveNow) PlayerPrefs.Save();
            }
            else
            {
                questOvertakes = Mathf.Max(0, PlayerPrefs.GetInt(QuestOvertakesKey, 0));
                questOvertakeCompleted = PlayerPrefs.GetInt(QuestOvertakeDoneKey, 0) == 1 || questOvertakes >= OvertakeQuestTarget;
                questDistanceMeters = Mathf.Max(0f, PlayerPrefs.GetFloat(QuestDistMetersKey, 0f));
                questDistanceCompleted = PlayerPrefs.GetInt(QuestDistDoneKey, 0) == 1 || questDistanceMeters >= DistanceQuestTargetMeters;
            }
        }

        [ContextMenu("Reset Saved Progress (Test Rookie Start)")]
        public void ResetSavedProgress()
        {
            highScore = 0f;
            bestDistanceKm = 0f;
            totalXp = 0;
            totalCredits = 0;
            questOvertakes = 0;
            questOvertakeCompleted = false;
            questDistanceMeters = 0f;
            questDistanceCompleted = false;
            string todayKey = System.DateTime.Now.ToString("yyyy-MM-dd");
            PlayerPrefs.DeleteKey(HighScoreKey);
            PlayerPrefs.DeleteKey(BestDistKey);
            PlayerPrefs.SetInt(XpKey, 0);
            PlayerPrefs.SetInt(CreditsKey, 0);
            PlayerPrefs.SetInt(ProfileSchemaKey, 1);
            PlayerPrefs.SetString(QuestDateKey, todayKey);
            PlayerPrefs.SetInt(QuestOvertakesKey, 0);
            PlayerPrefs.SetInt(QuestOvertakeDoneKey, 0);
            PlayerPrefs.SetFloat(QuestDistMetersKey, 0f);
            PlayerPrefs.SetInt(QuestDistDoneKey, 0);
            PlayerPrefs.Save();
            OnProgressionUpdated?.Invoke();
        }

        public void ResetNearMissCombo() => nearMissCombo = 0;

        private void AwardXp(int amount)
        {
            if (amount <= 0) return;
            totalXp += amount;
            PlayerPrefs.SetInt(XpKey, totalXp);
        }

        public void ApplyEnvironmentLighting()
        {
            var envDir = Environment.HorizonEnvironmentDirector.Instance;
            if (envDir == null)
                envDir = FindAnyObjectByType<Environment.HorizonEnvironmentDirector>();

            if (envDir != null)
            {
                envDir.ApplyTimeOfDay(timeOfDay);
                return;
            }

            if (cachedSunLight == null)
            {
                foreach (var l in FindObjectsByType<Light>())
                {
                    if (l.type == LightType.Directional) { cachedSunLight = l; break; }
                }
            }

            if (timeOfDay == TimeOfDayMode.Sunset)
            {
                if (cachedSunLight != null)
                {
                    cachedSunLight.useColorTemperature = false;
                    cachedSunLight.transform.rotation = Quaternion.Euler(13f, -24f, 0f);
                    cachedSunLight.color = new Color(1.0f, 0.66f, 0.34f);
                    cachedSunLight.intensity = 1.55f;
                }
                RenderSettings.ambientLight = new Color(0.32f, 0.25f, 0.30f);
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogColor = new Color(0.78f, 0.49f, 0.39f);
                RenderSettings.fogDensity = 0.00115f;
            }
            else if (timeOfDay == TimeOfDayMode.Night)
            {
                if (cachedSunLight != null)
                {
                    cachedSunLight.useColorTemperature = false;
                    cachedSunLight.transform.rotation = Quaternion.Euler(26f, -38f, 0f);
                    cachedSunLight.color = new Color(0.52f, 0.68f, 0.98f);
                    cachedSunLight.intensity = 0.68f;
                }
                RenderSettings.ambientLight = new Color(0.12f, 0.16f, 0.28f);
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogColor = new Color(0.09f, 0.11f, 0.24f);
                RenderSettings.fogDensity = 0.00128f;
            }
            else
            {
                if (cachedSunLight != null)
                {
                    cachedSunLight.useColorTemperature = false;
                    cachedSunLight.transform.rotation = Quaternion.Euler(44f, -34f, 0f);
                    cachedSunLight.color = new Color(1.0f, 0.96f, 0.89f);
                    cachedSunLight.intensity = 1.85f;
                }
                RenderSettings.ambientLight = new Color(0.42f, 0.48f, 0.56f);
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogColor = new Color(0.72f, 0.86f, 0.97f);
                RenderSettings.fogDensity = 0.00095f;
            }
        }

        private const float QuestTargetHz = 72f;

        private static void ConfigureQuestPerformance()
        {
            bool standaloneQuest = Application.platform == RuntimePlatform.Android;
            // 1.5x render scale + 4x MSAA + SubsampledLayout High foveation against edge flicker; the scale only drops while the GPU cannot hold 72 FPS.
            int msaa = standaloneQuest ? VRPerformanceGovernor.QuestMsaa : 4;
            float maxRefresh = standaloneQuest ? QuestTargetHz : 90f;
            float renderScale = VRPerformanceGovernor.ChosenRenderScale(standaloneQuest);

            QualitySettings.vSyncCount = 0;
            QualitySettings.antiAliasing = msaa;
            // Road, facade and UI textures ask for anisotropy themselves; forcing it on every cabin texture costs Quest GPU time
            QualitySettings.anisotropicFiltering = standaloneQuest ? AnisotropicFiltering.Enable : AnisotropicFiltering.ForceEnable;
            Texture.SetGlobalAnisotropicFilteringLimits(4, 8);
            Application.targetFrameRate = (int)maxRefresh;
            Time.fixedDeltaTime = 1f / maxRefresh;
            Time.maximumDeltaTime = 0.05f;

            if (UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset urpAsset)
            {
                urpAsset.renderScale = renderScale;
                urpAsset.msaaSampleCount = msaa;
                urpAsset.supportsHDR = false;
                urpAsset.shadowCascadeCount = 1; // Single cascade halves shadow-pass cost cleanly
                urpAsset.shadowDistance = standaloneQuest ? 16f : 22f;
                urpAsset.mainLightShadowmapResolution = standaloneQuest ? 512 : 1024;
                urpAsset.shadowNormalBias = standaloneQuest ? 1.35f : 1.0f;
            }

            foreach (var cam in Camera.allCameras)
            {
                if (cam == null) continue;
                string camName = cam.name;
                if (camName == "CenterEyeAnchor" || camName == "LeftEyeAnchor" || camName == "RightEyeAnchor")
                {
                    cam.allowMSAA = true;
                    cam.allowHDR = false;
                    var uac = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                    if (uac != null)
                    {
                        // No post-processing on Quest, so MSAA resolves in tile memory without a full-screen copy pass.
                        uac.renderPostProcessing = !standaloneQuest;
                        uac.antialiasing = UnityEngine.Rendering.Universal.AntialiasingMode.None;
                    }
                    if (camName == "CenterEyeAnchor")
                    {
                        VRPerformanceGovernor.Attach(cam);
                        if (standaloneQuest) VRPerformanceGovernor.EnableQuestDynamicResolution(cam);
                    }
                }
            }

            try
            {
                if (standaloneQuest || OVRManager.isHmdPresent)
                {
                    OVRManager.useDynamicFoveatedRendering = false;
                    OVRManager.foveatedRenderingLevel = standaloneQuest
                        ? OVRManager.FoveatedRenderingLevel.High
                        : OVRManager.FoveatedRenderingLevel.Low;
                    OVRManager.suggestedCpuPerfLevel = OVRManager.ProcessorPerformanceLevel.SustainedHigh;
                    OVRManager.suggestedGpuPerfLevel = OVRManager.ProcessorPerformanceLevel.SustainedHigh;

                    if (UnityEngine.XR.XRSettings.isDeviceActive)
                        UnityEngine.XR.XRSettings.eyeTextureResolutionScale = renderScale;

                    var disp = OVRManager.display;
                    if (disp != null)
                    {
                        float[] freqs = disp.displayFrequenciesAvailable;
                        if (freqs != null && freqs.Length > 0)
                        {
                            float chosen = maxRefresh;
                            if (standaloneQuest)
                            {
                                // Lock Quest standalone strictly at 72 Hz when supported so frame budget stays 13.89 ms
                                float bestDiff = float.MaxValue;
                                for (int i = 0; i < freqs.Length; i++)
                                {
                                    float diff = Mathf.Abs(freqs[i] - QuestTargetHz);
                                    if (freqs[i] >= 71.5f && diff < bestDiff)
                                    {
                                        bestDiff = diff;
                                        chosen = freqs[i];
                                    }
                                }
                            }
                            else
                            {
                                float best = 72f;
                                for (int i = 0; i < freqs.Length; i++)
                                {
                                    if (freqs[i] >= 72f && freqs[i] <= maxRefresh + 0.5f && freqs[i] > best)
                                        best = freqs[i];
                                }
                                chosen = best;
                            }
                            disp.displayFrequency = chosen;
                            Application.targetFrameRate = Mathf.RoundToInt(chosen);
                            Time.fixedDeltaTime = 1f / Mathf.Clamp(chosen, 72f, 90f);
                        }
                    }
                }
            }
            catch
            {
                // Non-OVR preview runtime: ignore safely
            }
        }

        private void SetState(GameState newState)
        {
            currentState = newState;
            OnGameStateChanged?.Invoke(currentState);
        }
    }
}
