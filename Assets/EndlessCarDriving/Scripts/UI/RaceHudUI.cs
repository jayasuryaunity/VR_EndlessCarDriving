using EndlessCarDriving.Core;
using EndlessCarDriving.Race;
using EndlessCarDriving.Vehicle;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Ui = EndlessCarDriving.UI.HorizonSettingsMenuUI;

namespace EndlessCarDriving.UI
{
    /// <summary>
    /// Windshield Race HUD rendered inside the tinted CanopyBrow visor bar (displacing Endless NearMiss/Score/Dist):
    /// shows Nitro bar on left, procedural 3D Live Track Horizon path with procedural mini colored Player &amp; Rival cars
    /// and checkered finish flag in the center, and live Position, Gap to Finish, Rival, Leader delta, and Performance sparkline
    /// on the right, plus the centered countdown/outcome text over the highway.
    /// </summary>
    public sealed class RaceHudUI : MonoBehaviour
    {
        private const float TextInterval = 0.1f;
        private const float GraphInterval = 0.35f;

        private static readonly Color Ice = new Color(0.92f, 0.98f, 1.00f, 1f);
        private static readonly Color Header = new Color(0.76f, 0.94f, 1.00f, 0.92f);
        private static readonly Color Muted = new Color(0.68f, 0.88f, 0.96f, 0.82f);
        private static readonly Color Gold = new Color(1.00f, 0.80f, 0.30f, 1f);
        private static readonly Color Good = new Color(0.32f, 1.00f, 0.58f, 1f);
        private static readonly Color Bad = new Color(1.00f, 0.38f, 0.30f, 1f);
        private static readonly Color PlayerFallback = new Color(0.24f, 0.82f, 1.00f, 1f);

        private RaceDirector race;
        private EndlessGameManager gm;
        private VRCarController car;
        private TMP_Text textStyle;

        private GameObject canopyRoot;
        private RectTransform countRoot;
        private TMP_Text count, countSub;

        // Center Live Track HUD controls
        private TMP_Text trackTitleText, deltaText, timerText, startLbl, finishLbl;
        private ProceduralRaceTrackGraphic trackGraphic;
        private Image flagImage;
        private RectTransform playerCarRect, rivalCarRect;
        private Image playerCarImg, rivalCarImg;

        // Right Status + Sparkline controls
        private TMP_Text posVal, gapVal, rivalVal, leaderVal, perfCaption;
        private ProceduralPerfGraphGraphic perfGraph;

        // Runtime-generated crisp sprites & textures cleaned up on destroy
        private Texture2D playerCarTex, rivalCarTex, flagTex;
        private Sprite playerCarSprite, rivalCarSprite, flagSprite;
        private Color cachedPlayerColor, cachedRivalColor;

        private float nextTextAt;
        private float nextGraphAt;
        private int lastRunId = -1;
        private float shownPlayerProg = -1f;
        private float shownRivalProg = -1f;
        private int shownStep = -100;
        private float shownAt;
        private bool canopyActive;

        public static RaceHudUI Create(Transform hud, TMP_Text style, RectTransform canopyBrow = null)
        {
            var root = Ui.NewRect("RaceHUD", hud, Vector2.zero, Vector2.zero);
            var ui = root.gameObject.AddComponent<RaceHudUI>();
            ui.Build(style, canopyBrow);
            return ui;
        }

        public void SetCanopyActive(bool active)
        {
            canopyActive = active;
            if (canopyRoot != null && canopyRoot.activeSelf != active)
                canopyRoot.SetActive(active);
            if (!active && countRoot != null && countRoot.gameObject.activeSelf)
                countRoot.gameObject.SetActive(false);
        }

        private void Build(TMP_Text style, RectTransform canopyBrow)
        {
            textStyle = style;
            gm = EndlessGameManager.Instance;
            car = FindAnyObjectByType<VRCarController>();

            Transform parentBrow = canopyBrow != null ? (Transform)canopyBrow : transform;
            var canopyRect = Ui.NewRect("RaceCanopyContent", parentBrow, canopyBrow != null ? Vector2.zero : new Vector2(61f, 780f), new Vector2(1500f, 244f));
            canopyRoot = canopyRect.gameObject;
            canopyRoot.AddComponent<Canvas>(); // Isolate dynamic car markers & graph rebuilds from main WindshieldHUD_Canvas
            Transform p = canopyRoot.transform;

            // --- Center Section: 3D LIVE TRACK HORIZON (-168 .. +218 inside 1500px CanopyBrow between div1=-177 and div2=+225) ---
            trackTitleText = Txt("TrackTitle", p, new Vector2(18f, 54f), new Vector2(376f, 24f), "3D LIVE TRACK HORIZON", 19.5f, Header, TextAlignmentOptions.Left);
            trackTitleText.characterSpacing = 2.0f;

            deltaText = Txt("DeltaInfo", p, new Vector2(-94f, 29f), new Vector2(148f, 22f), "\u25B2 READY TO LAUNCH", 13.5f, Good, TextAlignmentOptions.Left);
            timerText = Txt("RaceTimer", p, new Vector2(-94f, 5f), new Vector2(148f, 32f), "00:00.00", 25.5f, Ice, TextAlignmentOptions.Left);
            startLbl  = Txt("StartLabel", p, new Vector2(-108f, -42f), new Vector2(68f, 18f), "START", 13f, Ice, TextAlignmentOptions.Left);

            // Procedural 3D winding road path spline from START (-56) to FINISH (+186), clear of both RaceTimer and START!
            var trackRT = Ui.NewRect("ProceduralTrack", p, new Vector2(65f, -12f), new Vector2(242f, 74f));
            trackGraphic = trackRT.gameObject.AddComponent<ProceduralRaceTrackGraphic>();
            trackGraphic.raycastTarget = false;
            trackGraphic.BuildRoadProfile(0f, 2000f);

            Vector2 finLocal = trackGraphic.EvaluateLocalPoint(1f, out _);
            Vector2 finInBrow = (Vector2)trackRT.localPosition + finLocal;

            flagSprite = RaceHudProceduralSprites.CreateCheckeredFlagSprite(out flagTex);
            var flagRT = Ui.NewRect("FinishFlag", p, finInBrow + new Vector2(12f, 4f), new Vector2(36f, 36f));
            flagRT.localRotation = Quaternion.Euler(0f, 0f, -8f);
            flagImage = flagRT.gameObject.AddComponent<Image>();
            flagImage.sprite = flagSprite;
            flagImage.preserveAspect = true;
            flagImage.raycastTarget = false;

            finishLbl = Txt("FinishLabel", p, finInBrow + new Vector2(-16f, 23f), new Vector2(88f, 20f), "FINISH", 13f, Ice, TextAlignmentOptions.Center);

            // Procedural 3/4 isometric glossy miniature cars moving along the spline
            Color initPlayer = gm != null ? gm.SelectedCarColor : PlayerFallback;
            Color initRival = new Color(0.84f, 0.14f, 0.12f, 1f);
            rivalCarSprite = RaceHudProceduralSprites.CreateMiniCarSprite(initRival, out rivalCarTex);
            playerCarSprite = RaceHudProceduralSprites.CreateMiniCarSprite(initPlayer, out playerCarTex);
            cachedPlayerColor = initPlayer;
            cachedRivalColor = initRival;

            rivalCarRect = CreateCarMarker("RivalMiniCar", p, rivalCarSprite, out rivalCarImg);
            playerCarRect = CreateCarMarker("PlayerMiniCar", p, playerCarSprite, out playerCarImg);

            // --- Right Section: Position, Gap to Finish, Rival + Leader & Live Performance Graph (+233 .. +510 inside div2=+225..555) ---
            Txt("PosLbl", p, new Vector2(294f, 53f), new Vector2(122f, 18f), "POSITION:", 12.5f, Muted, TextAlignmentOptions.Left);
            posVal = Txt("PosVal", p, new Vector2(294f, 32f), new Vector2(122f, 28f), "1ST / 2", 24f, Gold, TextAlignmentOptions.Left);

            Txt("GapLbl", p, new Vector2(294f, 11f), new Vector2(122f, 18f), "GAP TO FINISH:", 12f, Muted, TextAlignmentOptions.Left);
            gapVal = Txt("GapVal", p, new Vector2(294f, -9f), new Vector2(122f, 26f), "2.00 KM", 21.5f, Ice, TextAlignmentOptions.Left);

            Txt("RivalLbl", p, new Vector2(294f, -27f), new Vector2(122f, 16f), "RIVAL:", 12f, Muted, TextAlignmentOptions.Left);
            rivalVal = Txt("RivalVal", p, new Vector2(294f, -43f), new Vector2(122f, 20f), "RED LC500", 15.5f, Ice, TextAlignmentOptions.Left);

            Txt("LeaderLbl", p, new Vector2(436f, 53f), new Vector2(148f, 18f), "LEADER:", 12.5f, Muted, TextAlignmentOptions.Left);
            leaderVal = Txt("LeaderVal", p, new Vector2(436f, 32f), new Vector2(148f, 24f), "+0M [0.00s]", 18.5f, Good, TextAlignmentOptions.Left);

            Txt("PerfLbl", p, new Vector2(436f, 11f), new Vector2(148f, 18f), "LIVE PERFORMANCE:", 11.5f, Muted, TextAlignmentOptions.Left);
            var graphRT = Ui.NewRect("PerfGraph", p, new Vector2(434f, -15f), new Vector2(142f, 38f));
            perfGraph = graphRT.gameObject.AddComponent<ProceduralPerfGraphGraphic>();
            perfGraph.raycastTarget = false;
            perfGraph.ResetSamples(0.08f);
            perfCaption = Txt("PerfCaption", p, new Vector2(436f, -43f), new Vector2(152f, 18f), $"LIVE PERFORMANCE ({GameSettings.SpeedUnit})", 10.5f, Header, TextAlignmentOptions.Left);

            // --- Center Windshield Countdown / Finish Overlay ---
            countRoot = Ui.NewRect("Countdown", transform, new Vector2(-30f, 175f), Vector2.zero);
            countRoot.gameObject.AddComponent<Canvas>();
            count = Ui.StyledText(style, "Count", countRoot, Vector2.zero, new Vector2(1600f, 460f), "", 380f, Ice, TextAlignmentOptions.Center);
            countSub = Ui.StyledText(style, "CountSub", countRoot, new Vector2(0f, -145f), new Vector2(1400f, 90f), "", 62f, Ice, TextAlignmentOptions.Center);

            canopyRoot.SetActive(false);
            countRoot.gameObject.SetActive(false);
        }

        private static RectTransform CreateCarMarker(string objName, Transform parent, Sprite sprite, out Image img)
        {
            var rt = Ui.NewRect(objName, parent, Vector2.zero, new Vector2(52f, 31f));
            img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.preserveAspect = true;
            img.raycastTarget = false;
            return rt;
        }

        private TMP_Text Txt(string objName, Transform parent, Vector2 pos, Vector2 size, string text, float fontSize, Color color, TextAlignmentOptions align) =>
            Ui.StyledText(textStyle, objName, parent, pos, size, text, fontSize, color, align);

        private void OnDestroy()
        {
            if (playerCarSprite != null) Destroy(playerCarSprite);
            if (rivalCarSprite != null) Destroy(rivalCarSprite);
            if (flagSprite != null) Destroy(flagSprite);
            if (playerCarTex != null) Destroy(playerCarTex);
            if (rivalCarTex != null) Destroy(rivalCarTex);
            if (flagTex != null) Destroy(flagTex);
        }

        private void Update()
        {
            if (race == null) race = RaceDirector.Instance;
            if (gm == null) gm = EndlessGameManager.Instance;
            if (car == null) car = FindAnyObjectByType<VRCarController>();

            bool inRaceMode = gm != null && gm.GameMode == DriveGameMode.Race;
            bool racingOrCounting = race != null && race.Phase != RacePhase.Idle;
            bool showHud = canopyActive || (inRaceMode && gm.CurrentState == GameState.Playing);

            if (canopyRoot != null && canopyRoot.activeSelf != showHud)
                canopyRoot.SetActive(showHud);

            if (!showHud || !racingOrCounting)
            {
                if (countRoot != null && countRoot.gameObject.activeSelf && !racingOrCounting)
                    countRoot.gameObject.SetActive(false);
                return;
            }

            // Detect new race launch & build road-matched track curve + car colors cleanly
            if (gm.RunNumber != lastRunId)
            {
                lastRunId = gm.RunNumber;
                shownStep = -100;
                nextTextAt = 0f;
                nextGraphAt = 0f;
                shownPlayerProg = 0f;
                shownRivalProg = 0f;
                float startZ = car != null ? car.StartPosition.z : 0f;
                trackGraphic.BuildRoadProfile(startZ, race.LengthMetres);
                PositionFinishMarkers();
                perfGraph.ResetSamples(0.08f);
                RefreshMiniCarSprites();
            }

            UpdateBigText();
            UpdateCarPositionsAlongCurve();

            if (Time.unscaledTime >= nextGraphAt)
            {
                nextGraphAt = Time.unscaledTime + GraphInterval;
                if (race.Phase == RacePhase.Racing && car != null)
                {
                    float speedNorm = Mathf.Clamp01(Mathf.Abs(car.CurrentSpeedKmh) / 290f);
                    perfGraph.PushSample(speedNorm);
                }
            }

            if (Time.unscaledTime < nextTextAt) return;
            nextTextAt = Time.unscaledTime + TextInterval;

            RefreshMiniCarSprites();
            UpdateReadouts();
        }

        private void PositionFinishMarkers()
        {
            if (trackGraphic == null) return;
            var trackRT = trackGraphic.rectTransform;
            Vector2 finLocal = trackGraphic.EvaluateLocalPoint(1f, out _);
            Vector2 finInBrow = (Vector2)trackRT.localPosition + finLocal;
            if (flagImage != null) flagImage.rectTransform.anchoredPosition = finInBrow + new Vector2(12f, 4f);
            if (finishLbl != null) finishLbl.rectTransform.anchoredPosition = finInBrow + new Vector2(-18f, 24f);
        }

        private void RefreshMiniCarSprites()
        {
            Color pCol = gm != null ? gm.SelectedCarColor : PlayerFallback;
            Color rCol = race != null ? race.RivalColor : new Color(0.84f, 0.14f, 0.12f, 1f);

            if (!ColorsClose(pCol, cachedPlayerColor))
            {
                cachedPlayerColor = pCol;
                if (playerCarSprite != null) Destroy(playerCarSprite);
                if (playerCarTex != null) Destroy(playerCarTex);
                playerCarSprite = RaceHudProceduralSprites.CreateMiniCarSprite(pCol, out playerCarTex);
                if (playerCarImg != null) playerCarImg.sprite = playerCarSprite;
            }

            if (!ColorsClose(rCol, cachedRivalColor))
            {
                cachedRivalColor = rCol;
                if (rivalCarSprite != null) Destroy(rivalCarSprite);
                if (rivalCarTex != null) Destroy(rivalCarTex);
                rivalCarSprite = RaceHudProceduralSprites.CreateMiniCarSprite(rCol, out rivalCarTex);
                if (rivalCarImg != null) rivalCarImg.sprite = rivalCarSprite;
            }
        }

        private static bool ColorsClose(Color a, Color b) =>
            Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) < 0.02f;

        private void UpdateCarPositionsAlongCurve()
        {
            float len = Mathf.Max(1f, race.LengthMetres);
            float pTarget = Mathf.Clamp01(race.PlayerMetres / len);
            float rTarget = Mathf.Clamp01(race.RivalMetres / len);
            float dt = Mathf.Max(Time.unscaledDeltaTime, 0.001f);
            shownPlayerProg = shownPlayerProg < 0f ? pTarget : Mathf.Lerp(shownPlayerProg, pTarget, dt * 10f);
            shownRivalProg = shownRivalProg < 0f ? rTarget : Mathf.Lerp(shownRivalProg, rTarget, dt * 10f);

            PlaceCarOnSpline(rivalCarRect, shownRivalProg, -3f);
            PlaceCarOnSpline(playerCarRect, shownPlayerProg, +3f);

            // Slight dual-lane separation when neck-and-neck so both car silhouettes remain crisp and unmistakable
            float diff = Mathf.Abs(shownPlayerProg - shownRivalProg);
            if (diff < 0.08f)
            {
                float blend = 1f - diff / 0.08f;
                float leadSign = shownPlayerProg >= shownRivalProg ? 1f : -1f;
                rivalCarRect.anchoredPosition += new Vector2(-4f * leadSign * blend, -6f * blend);
                playerCarRect.anchoredPosition += new Vector2(6f * leadSign * blend, 7f * blend);
            }
            playerCarRect.SetAsLastSibling();
        }

        private void PlaceCarOnSpline(RectTransform carRect, float progress01, float laneYOffset)
        {
            if (carRect == null || trackGraphic == null) return;
            Vector2 pt = trackGraphic.EvaluateLocalPoint(progress01, out float slopeDeg);
            Vector2 inBrow = (Vector2)trackGraphic.rectTransform.localPosition + pt;
            carRect.anchoredPosition = inBrow + new Vector2(0f, 7f + laneYOffset * 0.4f);
            carRect.localRotation = Quaternion.Euler(0f, 0f, Mathf.Clamp(slopeDeg * 0.65f, -24f, 24f));
        }

        private void UpdateReadouts()
        {
            float lead = race.LeadMetres;
            float spdMs = car != null ? Mathf.Max(12f, Mathf.Abs(car.CurrentSpeedKmh) / 3.6f) : 25f;
            float gapSecs = race.Phase == RacePhase.Finished ? (race.Outcome == RaceOutcome.Won ? race.FinishGapSeconds : -race.FinishGapSeconds) : (lead / spdMs);
            bool ahead = race.Phase == RacePhase.Finished ? race.Outcome == RaceOutcome.Won : lead >= 0f;

            timerText.text = RaceDirector.FormatTime(race.RaceTime);

            if (race.Phase == RacePhase.Countdown)
            {
                deltaText.text = $"\u25B2 {ModeCarouselUI.FormatDistance(race.LengthMetres / 1000f)} SPRINT";
                deltaText.color = Header;
            }
            else
            {
                string sign = gapSecs >= 0f ? "+" : "-";
                string status = ahead ? "BETTER" : "BEHIND";
                deltaText.text = $"{(ahead ? "\u25B2" : "\u25BC")} {sign}{Mathf.Abs(gapSecs):0.00}s ({status})";
                deltaText.color = ahead ? Good : Bad;
            }

            posVal.text = ahead ? "1<size=65%>ST</size> / 2" : "2<size=65%>ND</size> / 2";
            posVal.color = ahead ? Gold : Ice;

            gapVal.text = ShortOrLong(Mathf.Max(0f, race.LengthMetres - race.PlayerMetres));

            Color rCol = race.RivalColor;
            string rivalTag = rCol.g > 0.35f ? "GOLD LC500" : "RED LC500";
            rivalVal.text = rivalTag;
            rivalVal.color = Color.Lerp(rCol, Color.white, 0.55f);

            string mSign = lead >= 0f ? "+" : "-";
            string sSign = gapSecs >= 0f ? "+" : "-";
            leaderVal.text = $"{mSign}{ShortDistance(Mathf.Abs(lead))} [{sSign}{Mathf.Abs(gapSecs):0.00}s]";
            leaderVal.color = ahead ? Good : Bad;

            perfCaption.text = $"LIVE PERFORMANCE ({GameSettings.SpeedUnit})";
        }

        private static bool Miles => GameSettings.DistanceUnits.Value != 0;

        private static string ShortDistance(float metres) => Miles ? $"{metres * 1.0936f:0}YD" : $"{metres:0}M";

        private static string ShortOrLong(float metres) =>
            metres < 1000f ? (Miles ? $"{metres * 1.0936f:0} YD" : $"{metres:0} M") : $"{GameSettings.Distance(metres / 1000f):0.00} {GameSettings.DistanceUnit}";

        private void UpdateBigText()
        {
            // 0 get ready, 1-3 the count, 10 go, 20 finish
            int step = race.Phase == RacePhase.Countdown ? race.Count : (race.Phase == RacePhase.Racing ? 10 : 20);
            if (step != shownStep)
            {
                shownStep = step;
                shownAt = Time.time;
                countRoot.gameObject.SetActive(true);
                switch (step)
                {
                    case 0:
                        Show("READY", 210f, Ice, $"{ModeCarouselUI.FormatDistance(race.LengthMetres / 1000f)} RACE");
                        break;
                    case 10:
                        Show("GO!", 400f, Good, "");
                        break;
                    case 20:
                        bool won = race.Outcome == RaceOutcome.Won;
                        Show(won ? "YOU WIN!" : "YOU LOSE", 185f, won ? Gold : Bad, won ? "FIRST ACROSS THE LINE" : "THE RIVAL WAS FASTER");
                        break;
                    default:
                        Show(step.ToString(), 400f, step == 1 ? Gold : Ice, "");
                        break;
                }
            }

            // Pops in, and GO leaves the road free soon after
            float t = Time.time - shownAt;
            float scale = 1f + 0.55f * Mathf.Exp(-t * 11f);
            float alpha = Mathf.Clamp01(t * 9f);
            if (step == 10) alpha *= Mathf.Clamp01((1.1f - t) * 3f);
            if (step == 10 && t > 1.1f)
            {
                if (countRoot.gameObject.activeSelf) countRoot.gameObject.SetActive(false);
                return;
            }
            countRoot.localScale = Vector3.one * scale;
            count.alpha = alpha;
            countSub.alpha = alpha;
        }

        private void Show(string text, float size, Color color, string sub)
        {
            count.text = text;
            count.fontSize = size;
            count.color = color;
            countSub.text = sub;
            countSub.color = Ice;
        }
    }
}
