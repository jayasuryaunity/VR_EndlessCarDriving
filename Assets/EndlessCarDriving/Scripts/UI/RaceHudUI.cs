using EndlessCarDriving.Core;
using EndlessCarDriving.Race;
using EndlessCarDriving.Traffic;
using EndlessCarDriving.Vehicle;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Ui = EndlessCarDriving.UI.HorizonSettingsMenuUI;

namespace EndlessCarDriving.UI
{
    /// <summary>
    /// The race HUD in the glass along the top of the windshield. Left the nitro gauge (part of the windshield HUD),
    /// in the middle the race line with YOU, the gap, the rival and the finish, on the right the standings and a
    /// speed graph. Also the big countdown and result text.
    /// </summary>
    public sealed class RaceHudUI : MonoBehaviour
    {
        private const float TextInterval = 0.1f;
        private const float GraphInterval = 0.35f;
        private const float PathStart = -258f, PathEnd = 218f, PathY = -7f;
        private const float CarWidth = 66f, CarHeight = 21.7f;
        private const float CarGap = 176f; // least distance between the two cars, so that the gap fits between them
        private const float Condensed = 0.84f;

        private static readonly Color Ice = new Color(0.95f, 0.98f, 1.00f, 1f);
        private static readonly Color Soft = new Color(0.72f, 0.89f, 0.95f, 1f);
        private static readonly Color Cyan = new Color(0.416f, 0.929f, 0.937f, 1f); // the colour of the speed HUD
        private static readonly Color Gold = new Color(1.00f, 0.80f, 0.30f, 1f);
        private static readonly Color Amber = new Color(1.00f, 0.56f, 0.13f, 1f);
        private static readonly Color Good = new Color(0.32f, 1.00f, 0.58f, 1f);
        private static readonly Color Bad = new Color(1.00f, 0.42f, 0.34f, 1f);
        private static readonly int PaintId = Shader.PropertyToID("_Paint");

        private RaceDirector race;
        private EndlessGameManager gm;
        private VRCarController car;

        private GameObject canopyRoot;
        private RectTransform countRoot;
        private TMP_Text count, countSub;

        private TMP_FontAsset font;
        private TMP_Text deltaText, timeText, infoText;
        private TMP_Text gapText, youText, rivalText, finishText;
        private TMP_Text placeVal, toFinishVal, rivalVal, leaderVal, graphCaption;
        private RacePathGraphic path;
        private ProceduralPerfGraphGraphic graph;
        private RectTransform playerCar, rivalCar;
        private Material playerPaint, rivalPaint;
        private float closingKmh;
        private float nextGraphAt;

        private float nextTextAt;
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
            gm = EndlessGameManager.Instance;
            car = FindAnyObjectByType<VRCarController>();

            Transform parentBrow = canopyBrow != null ? (Transform)canopyBrow : transform;
            var canopyRect = Ui.NewRect("RaceCanopyContent", parentBrow, canopyBrow != null ? Vector2.zero : new Vector2(61f, 780f), new Vector2(1500f, 244f));
            canopyRoot = canopyRect.gameObject;
            canopyRoot.AddComponent<Canvas>(); // keeps the moving cars from rebuilding the whole windshield HUD
            Transform p = canopyRoot.transform;

            font = Resources.Load<TMP_FontAsset>("RaceUI/Roboto-Medium SDF");
            var bright = Resources.Load<Material>("RaceUI/Mat_RaceHudLine");
            const TextAlignmentOptions left = TextAlignmentOptions.CaplineLeft, center = TextAlignmentOptions.Capline, right = TextAlignmentOptions.CaplineRight;

            // Middle: time gap, race time, race facts, and the straight race path
            deltaText = Txt("Delta", p, PathStart, 57f, "", 17.5f, Good, left);
            timeText = Txt("RaceTimer", p, 328f, 58f, "", 21f, Ice, right);
            infoText = Txt("RaceInfo", p, PathStart, 31f, "", 14f, Soft, left);

            var pathRect = Ui.NewRect("RacePath", p, new Vector2((PathStart + PathEnd) * 0.5f, PathY), new Vector2(PathEnd - PathStart, 40f));
            path = pathRect.gameObject.AddComponent<RacePathGraphic>();
            path.raycastTarget = false;
            path.material = bright;
            rivalCar = NewCar("RivalCar", p, out rivalPaint);
            playerCar = NewCar("PlayerCar", p, out playerPaint);
            gapText = Txt("GapOnPath", p, 0f, PathY, "", 17f, Amber, center);
            youText = Txt("YouLabel", p, 0f, -31f, "", 14f, Cyan, center);
            rivalText = Txt("RivalLabel", p, 0f, -31f, "", 14f, Ice, center);
            finishText = Txt("FinishLabel", p, PathEnd + 7f, PathY, "", 15f, Ice, left);

            // Right: standings and speed graph
            Txt("PosLbl", p, 366f, 58f, "POSITION:", 14f, Soft, left);
            placeVal = Txt("PosVal", p, 366f, 39f, "", 22f, Gold, left);
            Txt("ToFinishLbl", p, 366f, 18f, "GAP TO FINISH:", 14f, Soft, left);
            toFinishVal = Txt("ToFinishVal", p, 366f, -1f, "", 21f, Ice, left);
            Txt("RivalLbl", p, 366f, -20f, "RIVAL:", 14f, Soft, left);
            rivalVal = Txt("RivalVal", p, 366f, -36f, "", 15.5f, Ice, left);

            Txt("LeaderLbl", p, 478f, 58f, "LEADER:", 14f, Soft, left);
            leaderVal = Txt("LeaderVal", p, 478f, 39f, "", 19f, Good, left);
            Txt("GraphLbl", p, 478f, 18f, "LIVE PERFORMANCE:", 14f, Soft, left);
            graph = Ui.NewRect("PerfGraph", p, new Vector2(539f, -9f), new Vector2(122f, 36f)).gameObject.AddComponent<ProceduralPerfGraphGraphic>();
            graph.raycastTarget = false;
            graph.material = bright;
            graph.ResetSamples();
            graphCaption = Txt("GraphCaption", p, 600f, -36f, "", 13f, Soft, right);

            // --- Center Windshield Countdown / Finish Overlay ---
            countRoot = Ui.NewRect("Countdown", transform, new Vector2(-30f, 175f), Vector2.zero);
            countRoot.gameObject.AddComponent<Canvas>();
            count = Ui.StyledText(style, "Count", countRoot, Vector2.zero, new Vector2(1600f, 460f), "", 380f, Ice, TextAlignmentOptions.Center);
            countSub = Ui.StyledText(style, "CountSub", countRoot, new Vector2(0f, -145f), new Vector2(1400f, 90f), "", 62f, Ice, TextAlignmentOptions.Center);

            canopyRoot.SetActive(false);
            countRoot.gameObject.SetActive(false);
        }

        private static RectTransform NewCar(string objectName, Transform parent, out Material paint)
        {
            var image = Ui.NewImage(objectName, parent, Vector2.zero, new Vector2(CarWidth, CarHeight), "RaceUI/car_base");
            image.raycastTarget = false;
            image.material = paint = new Material(Resources.Load<Material>("RaceUI/Mat_RaceHudCar"));
            image.rectTransform.pivot = new Vector2(0.5f, 0.42f);
            return image.rectTransform;
        }

        /// <summary>A narrow text whose capitals are centred on y, and which starts, ends or has its middle at x.</summary>
        private TMP_Text Txt(string objectName, Transform parent, float x, float y, string text, float size, Color color, TextAlignmentOptions align)
        {
            var rect = Ui.NewRect(objectName, parent, new Vector2(x, y), new Vector2(200f, 40f));
            rect.pivot = new Vector2(align == TextAlignmentOptions.CaplineRight ? 1f : align == TextAlignmentOptions.Capline ? 0.5f : 0f, 0.5f);
            rect.localScale = new Vector3(Condensed, 1f, 1f);
            var t = rect.gameObject.AddComponent<TextMeshProUGUI>();
            t.font = font;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.raycastTarget = false;
            t.text = text;
            return t;
        }

        private void OnDestroy()
        {
            if (playerPaint != null) Destroy(playerPaint);
            if (rivalPaint != null) Destroy(rivalPaint);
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

            if (gm.RunNumber != lastRunId) // a new race
            {
                lastRunId = gm.RunNumber;
                shownStep = -100;
                nextTextAt = 0f;
                shownPlayerProg = 0f;
                shownRivalProg = 0f;
                closingKmh = 0f;
                nextGraphAt = 0f;
                graph.ResetSamples();
            }

            UpdateBigText();
            UpdateCars();

            if (Time.unscaledTime >= nextGraphAt)
            {
                nextGraphAt = Time.unscaledTime + GraphInterval;
                if (race.Phase == RacePhase.Racing && car != null)
                    graph.PushSample(Mathf.Clamp01(Mathf.Abs(car.CurrentSpeedKmh) / 290f));
            }

            if (Time.unscaledTime < nextTextAt) return;
            nextTextAt = Time.unscaledTime + TextInterval;

            UpdateReadouts();
        }

        private void UpdateCars()
        {
            float len = Mathf.Max(1f, race.LengthMetres);
            float ease = Mathf.Clamp01(Mathf.Max(Time.unscaledDeltaTime, 0.001f) * 10f);
            shownPlayerProg = Mathf.Lerp(shownPlayerProg, Mathf.Clamp01(race.PlayerMetres / len), ease);
            shownRivalProg = Mathf.Lerp(shownRivalProg, Mathf.Clamp01(race.RivalMetres / len), ease);

            // The cars move from the start to the finish mark. A real gap would be too small to see, so they are
            // moved apart as soon as one of them leads.
            float from = PathStart + CarWidth * 0.5f, to = PathEnd - CarWidth * 0.5f - 4f;
            float player = Mathf.Lerp(from, to, shownPlayerProg), rival = Mathf.Lerp(from, to, shownRivalProg);
            float lead = (shownPlayerProg - shownRivalProg) * len;
            float apart = Mathf.SmoothStep(0f, 1f, Mathf.Abs(lead) / 8f), least = CarGap * apart;
            if (Mathf.Abs(player - rival) < least)
            {
                float middle = (player + rival) * 0.5f, half = 0.5f * least * Mathf.Sign(lead);
                player = middle + half;
                rival = middle - half;
            }
            float shift = Mathf.Max(0f, from - Mathf.Min(player, rival));
            shift -= Mathf.Max(0f, Mathf.Max(player, rival) + shift - to);
            player += shift;
            rival += shift;

            playerCar.anchoredPosition = new Vector2(player, PathY);
            rivalCar.anchoredPosition = new Vector2(rival, PathY + 6f * (1f - apart)); // side by side it is on the far lane
            youText.rectTransform.anchoredPosition = new Vector2(player, youText.rectTransform.anchoredPosition.y);
            rivalText.rectTransform.anchoredPosition = new Vector2(rival, rivalText.rectTransform.anchoredPosition.y);

            float rear = Mathf.Min(player, rival), front = Mathf.Max(player, rival), edge = CarWidth * 0.5f + 3f;
            float show = Mathf.InverseLerp(0.8f, 1f, apart), centre = (PathStart + PathEnd) * 0.5f;
            gapText.rectTransform.anchoredPosition = new Vector2((rear + front) * 0.5f, PathY);
            gapText.alpha = rivalText.alpha = show;
            path.Set(rear - edge - centre, front + edge - centre, rear + edge + 2f - centre, front - edge - 2f - centre,
                gapText.preferredWidth * 0.5f * Condensed, show, gapText.color);
        }

        private void UpdateReadouts()
        {
            playerPaint.SetColor(PaintId, gm.SelectedCarColor);
            rivalPaint.SetColor(PaintId, race.RivalColor);

            bool racing = race.Phase == RacePhase.Racing, finished = race.Phase == RacePhase.Finished, waiting = race.Phase == RacePhase.Countdown;
            float mySpeed = car != null ? Mathf.Abs(car.CurrentSpeedKmh) : 0f;
            var rivalCarNow = HighwayTrafficDirector.Instance != null ? HighwayTrafficDirector.Instance.Rival : null;
            float faster = racing && rivalCarNow != null ? mySpeed - rivalCarNow.CurrentSpeedKmh : 0f;
            closingKmh = Mathf.Lerp(closingKmh, faster, 0.25f);

            float lead = race.LeadMetres;
            bool first = finished ? race.Outcome == RaceOutcome.Won : lead >= 0f;
            float seconds = finished ? race.FinishGapSeconds : Mathf.Abs(lead) / Mathf.Max(12f, mySpeed / 3.6f);
            string sign = first ? "+" : "-";
            string gap = $"{sign}{ShortOrLong(Mathf.Abs(lead), "0.0")}", gapSeconds = $"{sign}{seconds:0.00}s";
            float left = Mathf.Max(0f, race.LengthMetres - race.PlayerMetres);
            string toFinish = ShortOrLong(left, "0.00", " ");
            string place = first ? "1ST" : "2ND";
            Color gapColor = first ? Good : Amber;

            int hundredths = Mathf.FloorToInt(race.RaceTime * 100f);
            timeText.text = $"{hundredths / 6000:00}:{hundredths / 100 % 60:00}.{hundredths % 100:00}";

            if (waiting)
            {
                deltaText.text = "GET READY";
                deltaText.color = Gold;
                infoText.text = $"POSITION: {White("- / 2")}  \u2022  TO FINISH: {White(toFinish)} (100% REMAINING)";
            }
            else
            {
                deltaText.text = $"{gapSeconds} ({(first ? "BETTER" : "BEHIND")})";
                deltaText.color = first ? Good : Bad;
                int faster10 = Mathf.RoundToInt(GameSettings.Speed(closingKmh));
                string pace = finished ? "FINISHED" : $"{(faster10 < 0 ? "LOSING" : first ? "GAINING" : "CLOSING")} AT {(faster10 < 0 ? "-" : "+")}{Mathf.Abs(faster10)} {GameSettings.SpeedUnit}";
                infoText.text = $"POSITION: {White(place + " / 2")}  \u2022  GAP: <color=#{ColorUtility.ToHtmlStringRGB(gapColor)}>{gap} ({gapSeconds})</color>  \u2022  {pace}  \u2022  "
                    + $"TO FINISH: {White(toFinish)} ({Mathf.CeilToInt(left / Mathf.Max(1f, race.LengthMetres) * 100f)}% REMAINING)";
            }

            gapText.text = gap;
            gapText.color = new Color(gapColor.r, gapColor.g, gapColor.b, gapText.alpha);
            youText.text = waiting ? "| YOU" : $"| YOU ({place})";
            rivalText.text = first ? "| RIVAL (2ND)" : "| LEADER (1ST)";
            finishText.text = $"FINISH: {toFinish}";

            placeVal.text = waiting ? "- / 2" : $"{place} / 2";
            placeVal.color = first && !waiting ? Gold : Ice;
            toFinishVal.text = toFinish;
            rivalVal.text = race.RivalColor.g > 0.35f ? "GOLD LC500" : "RED LC500";
            rivalVal.color = Color.Lerp(race.RivalColor, Color.white, 0.55f);
            leaderVal.text = waiting ? "-" : $"{gap}<size=75%> [{gapSeconds}]</size>";
            leaderVal.color = waiting ? Ice : first ? Good : Bad;
            graphCaption.text = $"SPEED ({GameSettings.SpeedUnit})";
        }

        private static string White(string text) => $"<color=#F2FAFF>{text}</color>";

        private static bool Miles => GameSettings.DistanceUnits.Value != 0;

        /// <summary>Metres or yards below one kilometre, else kilometres or miles.</summary>
        private static string ShortOrLong(float metres, string longFormat, string space = "")
        {
            if (metres < 999.5f) return $"{(Miles ? metres * 1.0936f : metres):0}{space}{(Miles ? "YD" : "M")}";
            return $"{GameSettings.Distance(metres / 1000f).ToString(longFormat)}{space}{GameSettings.DistanceUnit}";
        }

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
