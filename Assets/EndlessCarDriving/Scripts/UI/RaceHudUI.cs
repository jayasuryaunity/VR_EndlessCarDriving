using EndlessCarDriving.Core;
using EndlessCarDriving.Race;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Ui = EndlessCarDriving.UI.HorizonSettingsMenuUI;

namespace EndlessCarDriving.UI
{
    /// <summary>
    /// What the windshield shows during a race: the countdown over the road, and under the score a strip with the position, the gap,
    /// the distance left and both cars on their way to the finish. It has canvases of its own, so that its changes do not
    /// rebuild the rest of the HUD.
    /// </summary>
    public sealed class RaceHudUI : MonoBehaviour
    {
        private const float TrackWidth = 880f;
        private const float TextInterval = 0.1f;

        private static readonly Color Ice = new Color(0.90f, 0.98f, 1f);
        private static readonly Color Label = new Color(0.62f, 0.86f, 0.96f, 0.95f);
        private static readonly Color Gold = new Color(1f, 0.80f, 0.32f);
        private static readonly Color Good = new Color(0.36f, 1f, 0.62f);
        private static readonly Color Bad = new Color(1f, 0.42f, 0.34f);
        private static readonly Color Player = new Color(0.40f, 0.94f, 1f);

        private RaceDirector race;
        private GameObject strip;
        private RectTransform countRoot;
        private TMP_Text position, gap, left, count, countSub;
        private RectTransform playerDot, rivalDot;
        private Image rivalImage;
        private float nextText;
        private int shownStep = -100;
        private float shownAt;

        public static void Create(Transform hud, TMP_Text style)
        {
            var root = Ui.NewRect("RaceHUD", hud, new Vector2(61f, 0f), Vector2.zero);
            root.gameObject.AddComponent<RaceHudUI>().Build(style);
        }

        private void Build(TMP_Text style)
        {
            var panel = Ui.NewImage("Strip", transform, new Vector2(-24f, 566f), new Vector2(1100f, 172f), "RaceUI/hud_strip");
            panel.raycastTarget = false;
            strip = panel.gameObject;
            strip.AddComponent<Canvas>();
            Transform p = strip.transform;
            Text(style, "PositionLbl", p, -390f, 50f, "POSITION", 25f, Label);
            position = Text(style, "Position", p, -390f, 4f, "", 58f, Gold);
            Text(style, "GapLbl", p, 0f, 50f, "GAP", 25f, Label);
            gap = Text(style, "Gap", p, 0f, 4f, "", 52f, Ice);
            Text(style, "LeftLbl", p, 390f, 50f, "TO FINISH", 25f, Label);
            left = Text(style, "Left", p, 390f, 4f, "", 48f, Ice);

            var track = Ui.NewImage("Track", p, new Vector2(0f, -54f), new Vector2(TrackWidth, 5f), null);
            track.color = new Color(Label.r, Label.g, Label.b, 0.5f);
            var flag = Ui.NewImage("Flag", p, new Vector2(TrackWidth * 0.5f + 32f, -46f), new Vector2(40f, 40f), "RaceUI/icon_flag");
            flag.raycastTarget = false;
            rivalDot = Dot("RivalDot", p, 24f, Color.white);
            rivalImage = rivalDot.GetComponent<Image>();
            playerDot = Dot("PlayerDot", p, 28f, Player);

            countRoot = Ui.NewRect("Countdown", transform, new Vector2(-30f, 175f), Vector2.zero);
            countRoot.gameObject.AddComponent<Canvas>();
            count = Ui.StyledText(style, "Count", countRoot, Vector2.zero, new Vector2(1600f, 460f), "", 380f, Ice, TextAlignmentOptions.Center);
            countSub = Ui.StyledText(style, "CountSub", countRoot, new Vector2(0f, -145f), new Vector2(1400f, 90f), "", 62f, Ice, TextAlignmentOptions.Center);
            strip.SetActive(false);
            countRoot.gameObject.SetActive(false);
        }

        private static TMP_Text Text(TMP_Text style, string textName, Transform parent, float x, float y, string text, float size, Color color) =>
            Ui.StyledText(style, textName, parent, new Vector2(x, y), new Vector2(360f, 80f), text, size, color, TextAlignmentOptions.Center);

        private static RectTransform Dot(string dotName, Transform parent, float size, Color color)
        {
            var image = Ui.NewImage(dotName, parent, new Vector2(0f, -54f), new Vector2(size, size), "RaceUI/dot_plain");
            image.color = color;
            image.raycastTarget = false;
            return image.rectTransform;
        }

        private void Update()
        {
            if (race == null) race = RaceDirector.Instance;
            bool active = race != null && race.Phase != RacePhase.Idle;
            if (strip.activeSelf != active)
            {
                strip.SetActive(active);
                shownStep = -100;
                nextText = 0f;
                if (active) rivalImage.color = Color.Lerp(race.RivalColor, Color.white, 0.15f);
                else countRoot.gameObject.SetActive(false);
            }
            if (!active) return;

            UpdateBigText();
            playerDot.anchoredPosition = OnTrack(race.PlayerMetres);
            rivalDot.anchoredPosition = OnTrack(race.RivalMetres);
            if (Time.unscaledTime < nextText) return;
            nextText = Time.unscaledTime + TextInterval;

            float lead = race.LeadMetres;
            bool first = race.Phase == RacePhase.Finished ? race.Outcome == RaceOutcome.Won : lead >= 0f;
            position.text = first ? "1<size=60%>ST</size>" : "2<size=60%>ND</size>";
            position.color = first ? Gold : Ice;
            gap.text = $"{(lead >= 0f ? "+" : "-")}{ShortDistance(Mathf.Abs(lead))}";
            gap.color = lead >= 0f ? Good : Bad;
            left.text = ShortOrLong(Mathf.Max(0f, race.LengthMetres - race.PlayerMetres));
        }

        private Vector2 OnTrack(float metres) => new Vector2((Mathf.Clamp01(metres / race.LengthMetres) - 0.5f) * TrackWidth, -54f);

        private static bool Miles => GameSettings.DistanceUnits.Value != 0;

        private static string ShortDistance(float metres) => Miles ? $"{metres * 1.0936f:0} YD" : $"{metres:0} M";

        private static string ShortOrLong(float metres) =>
            metres < 1000f ? ShortDistance(metres) : $"{GameSettings.Distance(metres / 1000f):0.00} {GameSettings.DistanceUnit}";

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
