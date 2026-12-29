using System.Collections.Generic;
using EndlessCarDriving.Core;
using EndlessCarDriving.Race;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Ui = EndlessCarDriving.UI.HorizonSettingsMenuUI;

namespace EndlessCarDriving.UI
{
    /// <summary>
    /// Turns the retry menu into the result of a race, a gold one for a victory and a red one for a defeat, and back again for the
    /// other modes. The menu fills in its own values first; this changes only what a race says differently.
    /// </summary>
    public sealed class RaceResultSkin
    {
        private static readonly Color Gold = new Color(1f, 0.80f, 0.32f);
        private static readonly Color Ice = new Color(0.95f, 0.98f, 1f);
        private static readonly Color Red = new Color(1f, 0.50f, 0.44f);

        private readonly Dictionary<string, TMP_Text> texts = new Dictionary<string, TMP_Text>();
        private readonly Dictionary<TMP_Text, (string text, Color color)> original = new Dictionary<TMP_Text, (string, Color)>();
        private readonly Image banner, icon;
        private readonly Sprite crashBanner, crashIcon;
        private bool applied;

        public RaceResultSkin(Transform retryMenu)
        {
            // Both buttons have a "Label", so the names of the parents go in too
            foreach (var t in retryMenu.GetComponentsInChildren<TMP_Text>(true)) texts[t.transform.parent.name + "/" + t.name] = t;
            foreach (var image in retryMenu.GetComponentsInChildren<Image>(true))
            {
                if (image.name == "ImpactDetectedBanner") banner = image;
                else if (image.name == "WarningTriIcon") icon = image;
            }
            crashBanner = banner.sprite;
            crashIcon = icon.sprite;
        }

        private void Set(string path, string text, Color? color = null)
        {
            var t = texts[path];
            if (!original.ContainsKey(t)) original[t] = (t.text, t.color);
            t.text = text;
            if (color.HasValue) t.color = color.Value;
        }

        public void Restore()
        {
            if (!applied) return;
            applied = false;
            banner.sprite = crashBanner;
            icon.sprite = crashIcon;
            foreach (var pair in original)
            {
                pair.Key.text = pair.Value.text;
                pair.Key.color = pair.Value.color;
            }
            original.Clear();
        }

        public void Apply(RaceDirector race, GameObject badge, TMP_Text badgeText)
        {
            applied = true;
            bool won = race.Outcome == RaceOutcome.Won, crashed = race.Outcome == RaceOutcome.Crashed;
            string length = ModeCarouselUI.FormatDistance(race.LengthMetres / 1000f);
            string gap = $"{race.FinishGapSeconds:0.00} S";
            banner.sprite = won ? Ui.Sprite("RaceUI/banner_victory") : crashBanner;
            icon.sprite = won ? Ui.Sprite("RaceUI/icon_trophy") : (crashed ? crashIcon : Ui.Sprite("RaceUI/icon_flag"));

            const string centre = "RetryCenter_Canvas/", left = "RetryLeftWing_Canvas/", bannerPath = "ImpactDetectedBanner/";
            Set(bannerPath + "BannerTitle", won ? "VICTORY  •  YOU WON" : (crashed ? "DEFEAT  •  CRASHED" : "DEFEAT  •  RIVAL WON"));
            Set(bannerPath + "BannerSub", won ? $"{length} RACE: WON BY {gap}" : (crashed ? $"{length} RACE: DID NOT FINISH" : $"{length} RACE: LOST BY {gap}"),
                won ? new Color(1f, 0.93f, 0.74f) : (Color?)null);
            Set("RetryRunButton/Label", "RACE AGAIN");
            Set("RetryRunButton/LabelShadow", "RACE AGAIN");
            Set(centre + "QuickRestartHint", "Press <color=#F7D560>[A]</color> or <color=#FFFFFF>Trigger</color> to Race Again");
            Set(centre + "QuickRestartHintShadow", "Press [A] or Trigger to Race Again");

            string winner = RaceDirector.FormatTime(race.RaceTime), loser = RaceDirector.FormatTime(race.RaceTime + race.FinishGapSeconds);
            Set(left + "RunSummaryHeader", "RACE RESULT");
            Set(left + "ScoreLbl", "YOUR TIME:");
            Set(left + "ScoreVal", crashed ? "NOT FINISHED" : (won ? winner : loser), won ? Gold : Red);
            Set(left + "DistLbl", "RIVAL TIME:");
            Set(left + "DistVal", crashed ? "WINS THE RACE" : (won ? loser : winner), won ? Ice : Gold);
            Set(left + "NearMissLbl", crashed ? "DISTANCE LEFT:" : "GAP AT THE FINISH:");
            Set(left + "NearMissVal", crashed ? ModeCarouselUI.FormatDistance(Mathf.Max(0f, race.LengthMetres - race.PlayerMetres) / 1000f) : gap);
            Set(left + "MultVal", "");
            Set(left + "BestRunLbl", "RACE DISTANCE:");
            Set(left + "BestRunVal", length);

            badge.SetActive(!crashed);
            badgeText.text = won ? "1ST" : "2ND";
        }
    }
}
