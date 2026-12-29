using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;
using EndlessCarDriving.Core;

namespace EndlessCarDriving.UI
{
    /// <summary>
    /// Controls the 180-degree curved panoramic VR Crash / Retry Menu:
    /// Left Wing (RUN SUMMARY), Center (IMPACT DETECTED banner + RETRY RUN + QUIT TO MENU + [A]/Trigger Quick Restart),
    /// and Right Wing (XP & REWARDS + Credits + Live Daily Quests).
    /// </summary>
    public class HorizonSpatialRetryUI : MonoBehaviour
    {
        [Header("Left Wing - Run Summary")]
        [SerializeField] private TMP_Text summaryScoreText;
        [SerializeField] private GameObject highScoreBadgeRoot;
        [SerializeField] private TMP_Text highScoreBadgeText;
        [SerializeField] private TMP_Text summaryDistanceText;
        [SerializeField] private TMP_Text summaryNearMissesText;
        [SerializeField] private TMP_Text summaryMultiplierText;
        [SerializeField] private TMP_Text summaryTopSpeedText;
        [SerializeField] private TMP_Text summaryBestRunText;

        [Header("Right Wing - XP, Credits & Daily Quests")]
        [SerializeField] private TMP_Text xpRankTitleText;
        [SerializeField] private Image[] xpSegmentImages;
        [SerializeField] private Sprite xpSegFilledSprite;
        [SerializeField] private Sprite xpSegTipSprite;
        [SerializeField] private Sprite xpSegEmptySprite;
        [SerializeField] private TMP_Text xpEarnedDetailText;
        [SerializeField] private TMP_Text creditsEarnedText;
        [SerializeField] private TMP_Text quest1StatusText;
        [SerializeField] private Image quest1DotImage;
        [SerializeField] private TMP_Text quest2StatusText;
        [SerializeField] private Image quest2DotImage;

        [Header("Center Actions & Bridges")]
        [SerializeField] private Button retryRunButton;
        [SerializeField] private Button quitToMenuButton;
        [SerializeField] private CurvedUIBridge[] curvedBridges;

        private EndlessGameManager gm;
        private float shownAtUnscaledTime = -10f;
        private bool quitHovered;
        private bool listenersBound;
        private RaceResultSkin raceSkin;

        private void Awake()
        {
            if (curvedBridges == null || curvedBridges.Length == 0)
                curvedBridges = GetComponentsInChildren<CurvedUIBridge>(true);
            EnsureListenersBound();
        }

        private void Start()
        {
            gm = EndlessGameManager.Instance;
            EnsureListenersBound();
        }

        private void EnsureListenersBound()
        {
            if (listenersBound) return;
            listenersBound = true;

            if (retryRunButton != null)
                retryRunButton.onClick.AddListener(HandleRetryClicked);
            if (quitToMenuButton != null)
            {
                quitToMenuButton.onClick.AddListener(HandleQuitClicked);
                WireQuitHoverGuard();
            }
        }

        private void OnEnable()
        {
            EnsureListenersBound();
            shownAtUnscaledTime = Time.unscaledTime;
            quitHovered = false;
            RefreshStatsAndRender();
        }

        private void Update()
        {
            if (!gameObject.activeInHierarchy) return;
            if (gm == null) gm = EndlessGameManager.Instance;
            if (gm == null || gm.CurrentState != GameState.GameOver) return;

            // Brief grace period so holding throttle trigger into a collision doesn't immediately skip the Retry Menu
            if (Time.unscaledTime < shownAtUnscaledTime + 0.65f)
                return;

            bool aPressed = OVRInput.GetDown(OVRInput.Button.One);
            bool triggerPressedOutsideUi = !quitHovered && !IsPointerOverSelectableButton() &&
                (OVRInput.GetDown(OVRInput.Button.SecondaryIndexTrigger) || OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger));
            bool kbRestart = false;

#if ENABLE_INPUT_SYSTEM
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null)
                kbRestart = kb.rKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame;
#else
            kbRestart = Input.GetKeyDown(KeyCode.R) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space);
#endif

            if (aPressed || triggerPressedOutsideUi || kbRestart)
                HandleRetryClicked();
        }

        public void OnShowRetryMenu()
        {
            if (!gameObject.activeSelf)
                gameObject.SetActive(true);
            shownAtUnscaledTime = Time.unscaledTime;
            quitHovered = false;
            RefreshStatsAndRender();
        }

        public void RefreshStatsAndRender()
        {
            if (gm == null) gm = EndlessGameManager.Instance;
            PopulateStats(gm);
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

        private void PopulateStats(EndlessGameManager manager)
        {
            raceSkin?.Restore();
            float score = manager != null ? manager.Score : 0f;
            float distKm = manager != null ? manager.DistanceKm : 0f;
            int nearMisses = manager != null ? manager.RunNearMissCount : 0;
            float peakMult = manager != null ? manager.PeakNearMissMultiplier : 1.0f;
            float topSpd = manager != null ? manager.TopSpeedKmh : 0f;
            float bestKm = manager != null ? manager.BestDistanceKm : 0f;
            bool isNewHigh = manager != null && manager.WasNewHighScoreThisRun;
            float highSc = manager != null ? manager.HighScore : 0f;

            // Left Wing: RUN SUMMARY
            if (summaryScoreText != null)
                summaryScoreText.text = $"{Mathf.FloorToInt(score):N0} pts";

            if (highScoreBadgeRoot != null)
            {
                bool showBadge = isNewHigh || highSc > 0f;
                highScoreBadgeRoot.SetActive(showBadge);
                if (highScoreBadgeText != null)
                    highScoreBadgeText.text = isNewHigh ? "High Score" : $"Best: {Mathf.FloorToInt(highSc):N0}";
            }

            if (summaryDistanceText != null)
                summaryDistanceText.text = $"{GameSettings.Distance(distKm):0.0} {GameSettings.DistanceUnit}";

            if (summaryNearMissesText != null)
                summaryNearMissesText.text = nearMisses.ToString("N0");

            if (summaryMultiplierText != null)
            {
                summaryMultiplierText.richText = true;
                summaryMultiplierText.text = $"Multiplier: <color=#F7CA52>x{peakMult:0.0}</color>";
            }

            if (summaryTopSpeedText != null)
                summaryTopSpeedText.text = $"{Mathf.RoundToInt(GameSettings.Speed(topSpd))} {GameSettings.SpeedUnit}";

            if (summaryBestRunText != null)
                summaryBestRunText.text = $"{GameSettings.Distance(bestKm):0.0} {GameSettings.DistanceUnit}";

            // Right Wing: XP & REWARDS
            int level = manager != null ? manager.PlayerLevel : 1;
            string rank = manager != null ? manager.PlayerRankTitle : "ROOKIE DRIVER";
            float lvlProg = manager != null ? manager.LevelProgress01 : 0f;
            int xpEarned = manager != null ? manager.LastRunXpEarned : 0;
            int creditsEarned = manager != null ? manager.LastRunCreditsEarned : 0;

            if (xpRankTitleText != null)
            {
                xpRankTitleText.richText = true;
                xpRankTitleText.text = $"<color=#F8B84E>LEVEL {level}:</color> <color=#F2F7FC>{rank}</color>";
            }

            ApplyXpBar(lvlProg);

            if (xpEarnedDetailText != null)
            {
                xpEarnedDetailText.richText = true;
                int pct = Mathf.RoundToInt(lvlProg * 100f);
                xpEarnedDetailText.text = $"<color=#F7CA52>+{xpEarned:N0} XP</color> <color=#9CC2DE>• {pct}% to Level {level + 1}</color>";
            }

            if (creditsEarnedText != null)
                creditsEarnedText.text = $"+{creditsEarned:N0} CR";

            // Daily Quests (live daily tracking only, never hardcoded or spoofed from lifetime best)
            int q1Target = EndlessGameManager.OvertakeQuestTarget;
            int q1Count = manager != null ? Mathf.Clamp(manager.QuestOvertakes, 0, q1Target) : 0;
            bool q1Done = manager != null && manager.QuestOvertakeCompleted;
            if (quest1StatusText != null)
            {
                quest1StatusText.text = q1Done
                    ? $"[{q1Target}/{q1Target}] - COMPLETED! (+500 XP)"
                    : $"[{q1Count}/{q1Target}] - IN PROGRESS (+500 XP)";
                quest1StatusText.color = q1Done
                    ? new Color(0.96f, 0.78f, 0.30f, 1f)
                    : new Color(0.56f, 0.87f, 0.98f, 1f);
            }
            if (quest1DotImage != null)
                quest1DotImage.color = q1Done ? new Color(0.96f, 0.78f, 0.30f, 1f) : new Color(0.32f, 0.88f, 1f, 1f);

            float q2Meters = manager != null ? manager.QuestDistanceMeters : 0f;
            bool q2Done = manager != null && manager.QuestDistanceCompleted;
            if (quest2StatusText != null)
            {
                int dispMeters = Mathf.Clamp(Mathf.FloorToInt(q2Meters), 0, Mathf.RoundToInt(EndlessGameManager.DistanceQuestTargetMeters));
                quest2StatusText.text = q2Done
                    ? "[5,000m] - COMPLETED! (+500 XP)"
                    : $"[{dispMeters:N0}m / 5,000m] - IN PROGRESS (+500 XP)";
                quest2StatusText.color = q2Done
                    ? new Color(0.96f, 0.78f, 0.30f, 1f)
                    : new Color(0.56f, 0.87f, 0.98f, 1f);
            }
            if (quest2DotImage != null)
                quest2DotImage.color = q2Done ? new Color(0.96f, 0.78f, 0.30f, 1f) : new Color(0.32f, 0.88f, 1f, 1f);

            var race = Race.RaceDirector.Instance;
            if (manager == null || manager.GameMode != DriveGameMode.Race || race == null || race.Outcome == Race.RaceOutcome.None) return;
            if (raceSkin == null) raceSkin = new RaceResultSkin(transform);
            raceSkin.Apply(race, highScoreBadgeRoot, highScoreBadgeText);
        }

        private void ApplyXpBar(float levelProgress01)
        {
            if (xpSegmentImages == null || xpSegmentImages.Length == 0 || xpSegFilledSprite == null || xpSegEmptySprite == null)
                return;

            int count = xpSegmentImages.Length;
            float exact = Mathf.Clamp01(levelProgress01) * count;
            int filled = Mathf.FloorToInt(exact);
            bool hasTip = (exact - filled) >= 0.15f && filled < count && xpSegTipSprite != null;

            for (int i = 0; i < count; i++)
            {
                if (xpSegmentImages[i] == null) continue;
                xpSegmentImages[i].sprite = i < filled
                    ? xpSegFilledSprite
                    : ((hasTip && i == filled) ? xpSegTipSprite : xpSegEmptySprite);
            }
        }

        private void WireQuitHoverGuard()
        {
            var trig = quitToMenuButton.GetComponent<EventTrigger>();
            if (trig == null) trig = quitToMenuButton.gameObject.AddComponent<EventTrigger>();

            var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            enter.callback.AddListener(_ => quitHovered = true);
            trig.triggers.Add(enter);

            var exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
            exit.callback.AddListener(_ => quitHovered = false);
            trig.triggers.Add(exit);
        }

        private bool IsPointerOverSelectableButton()
        {
            if (EventSystem.current == null) return false;
            var currentSel = EventSystem.current.currentSelectedGameObject;
            if (quitToMenuButton != null && currentSel == quitToMenuButton.gameObject)
                return true;
            return false;
        }

        private void HandleRetryClicked()
        {
            if (gm == null) gm = EndlessGameManager.Instance;
            gm?.RetryDrive();
        }

        private void HandleQuitClicked()
        {
            if (gm == null) gm = EndlessGameManager.Instance;
            gm?.ReturnToMenu();
        }
    }
}
