using System;
using System.Collections.Generic;
using EndlessCarDriving.Core;
using EndlessCarDriving.Race;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Ui = EndlessCarDriving.UI.HorizonSettingsMenuUI;

namespace EndlessCarDriving.UI
{
    /// <summary>
    /// The mode cards of the start menu as a slider that goes round and round: arrows, a swipe or a click on a card bring it to
    /// the middle, and the card in the middle is the chosen mode as long as it is not locked. It takes over the cards of the
    /// scene and adds the one for the race, which also brings the choice of distance onto the left wing.
    /// </summary>
    public sealed class ModeCarouselUI : MonoBehaviour, IDragHandler
    {
        private sealed class Slot
        {
            public DriveGameMode mode;
            public RectTransform rect;
            public CanvasGroup group;
            public GameObject glow;
            public Image dot;
        }

        private const float Pitch = 540f;       // from card to card, in canvas pixels
        private const float SideScale = 0.86f;  // of the cards that are not in the middle
        private const float SwipeStart = 26f;   // pixels; below that a press is a click
        private const float SlideSpeed = 9f;

        private static readonly Color DotOff = new Color(0.62f, 0.80f, 0.92f, 0.45f);
        private static readonly Color DotOn = new Color(1f, 0.80f, 0.36f, 1f);
        private static readonly Color Ice = new Color(0.94f, 0.97f, 1f);
        private static readonly Color Cream = new Color(1f, 0.95f, 0.80f);
        private static readonly Color Muted = new Color(0.72f, 0.84f, 0.94f, 0.92f);

        private static readonly string[] DistanceNames = { "Quick Sprint", "Classic Race", "Grand Prix", "Endurance" };

        private readonly List<Slot> slots = new List<Slot>();
        private readonly List<GameObject> questBlock = new List<GameObject>();
        private EndlessGameManager gm;
        private CurvedUIBridge centreBridge, leftBridge;
        private GameObject distanceBlock;
        private Action refreshDistances;
        private float scroll;      // the card in the middle, and between two whole numbers while sliding
        private int target;        // may run past the ends; the cards wrap around
        private PointerEventData drag;
        private float dragStartScroll, dragStartX;
        private bool swiping;
        private int redrawFrames;

        /// <summary>The pointer was moved sideways since it was pressed, so its release is no click.</summary>
        public bool Swiping => swiping;

        public static ModeCarouselUI Create(EndlessGameManager gm, Transform menuRoot, Button endless, Button timeAttack, Button chase, TMP_Text style)
        {
            var canvas = endless.transform.parent;
            var root = Ui.NewRect("ModeCarousel", canvas, new Vector2(0f, ((RectTransform)endless.transform).anchoredPosition.y + 24f), new Vector2(1760f, 680f));
            root.SetSiblingIndex(endless.transform.GetSiblingIndex());
            var carousel = root.gameObject.AddComponent<ModeCarouselUI>();
            carousel.gm = gm;
            Transform anchor = menuRoot.Find("DriverPanoramicAnchor");
            carousel.centreBridge = anchor.Find("CenterMode_CurvedMesh").GetComponent<CurvedUIBridge>();
            carousel.leftBridge = anchor.Find("LeftWing_CurvedMesh").GetComponent<CurvedUIBridge>();
            carousel.Build(endless, timeAttack, chase, menuRoot.Find("OffscreenUIStage/LeftWing_Canvas"), style);
            return carousel;
        }

        private void Build(Button endless, Button timeAttack, Button chase, Transform leftWing, TMP_Text style)
        {
            var race = Instantiate(endless, endless.transform.parent);
            race.name = "Card_Race";
            race.transform.Find("Thumb").GetComponent<Image>().sprite = Ui.Sprite("RaceUI/thumb_race");
            race.transform.Find("Title").GetComponent<TMP_Text>().text = "Race";
            race.transform.Find("Sub").GetComponent<TMP_Text>().text = "Beat The Rival";
            race.onClick.AddListener(() => Choose(DriveGameMode.Race));

            AddSlot(DriveGameMode.Endless, endless);
            AddSlot(DriveGameMode.Race, race);
            AddSlot(DriveGameMode.TimeAttack, timeAttack);
            AddSlot(DriveGameMode.Chase, chase);

            AddArrow("ArrowLeft", -812f, -1);
            AddArrow("ArrowRight", 812f, 1);
            for (int i = 0; i < slots.Count; i++)
            {
                slots[i].dot = Ui.NewImage("Dot_" + i, transform, new Vector2((i - (slots.Count - 1) * 0.5f) * 38f, -326f), new Vector2(18f, 18f), "RaceUI/dot_plain");
                slots[i].dot.raycastTarget = false;
            }

            BuildDistances(leftWing, style);
            gm.OnGameModeChanged += HandleModeChanged;
            GameSettings.Changed += RefreshDistances;
            if (RaceDirector.Instance != null) RaceDirector.Instance.DistanceChanged += RefreshDistances;
            target = IndexOf(gm.GameMode);
            scroll = target;
            HandleModeChanged(gm.GameMode);
            Layout();
        }

        private void OnDestroy()
        {
            if (gm != null) gm.OnGameModeChanged -= HandleModeChanged;
            GameSettings.Changed -= RefreshDistances;
            if (RaceDirector.Instance != null) RaceDirector.Instance.DistanceChanged -= RefreshDistances;
        }

        // The cards change their own size when pointed at, so the slider moves and scales a parent of each
        private void AddSlot(DriveGameMode mode, Button card)
        {
            var rect = Ui.NewRect("Slot_" + mode, transform, Vector2.zero, ((RectTransform)card.transform).sizeDelta);
            card.transform.SetParent(rect, false);
            ((RectTransform)card.transform).anchoredPosition = Vector2.zero;
            slots.Add(new Slot { mode = mode, rect = rect, group = rect.gameObject.AddComponent<CanvasGroup>(), glow = card.transform.Find("GlowFrame").gameObject });
        }

        private void AddArrow(string arrowName, float x, int step)
        {
            var image = Ui.NewImage(arrowName, transform, new Vector2(x, 0f), new Vector2(118f, 118f), "RaceUI/btn_arrow");
            var glow = Ui.NewImage("HoverGlow", image.transform, Vector2.zero, new Vector2(118f, 118f), "RaceUI/btn_arrow");
            glow.raycastTarget = false;
            if (step < 0) image.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 180f);
            Ui.AddClick(image.gameObject, image, () => { if (!swiping) Slide(step); });
            image.gameObject.AddComponent<SpatialButtonHoverGlow>().Configure(glow, 0f, 0.8f, 1.08f);
        }

        private int IndexOf(DriveGameMode mode) => slots.FindIndex(s => s.mode == mode);

        private int Wrapped(int index) => (index % slots.Count + slots.Count) % slots.Count;

        /// <summary>A card was clicked.</summary>
        public void Choose(DriveGameMode mode)
        {
            if (!swiping) gm.SetGameMode(mode);
        }

        private void Slide(int step) => SlideTo(target + step);

        private void SlideTo(int index)
        {
            target = index;
            var mode = slots[Wrapped(index)].mode;
            // A locked card can be looked at; the mode then stays what it was
            if (mode != gm.GameMode && gm.IsModeUnlocked(mode)) gm.SetGameMode(mode);
        }

        private void HandleModeChanged(DriveGameMode mode)
        {
            int index = IndexOf(mode);
            foreach (var s in slots) s.glow.SetActive(s.mode == mode);
            // The short way round
            int steps = Wrapped(index - target);
            if (steps > slots.Count / 2) steps -= slots.Count;
            target += steps;

            bool race = mode == DriveGameMode.Race;
            distanceBlock.SetActive(race);
            foreach (var go in questBlock) go.SetActive(!race);
            RefreshDistances();
        }

        public void OnDrag(PointerEventData eventData)
        {
            // The pointer code of this menu sends drags from the first frame of a press on, and the same event data each time
            if (drag != eventData)
            {
                drag = eventData;
                dragStartScroll = scroll;
                dragStartX = eventData.position.x;
                swiping = false;
            }
            float moved = eventData.position.x - dragStartX;
            if (!swiping && Mathf.Abs(moved) < SwipeStart) return;
            swiping = true;
            scroll = dragStartScroll - moved / Pitch;
            Layout();
            redrawFrames = Mathf.Max(redrawFrames, 1);
        }

        private void OnDisable()
        {
            drag = null;
            swiping = false;
            scroll = target;
        }

        private void LateUpdate()
        {
            if (drag != null && !drag.dragging)
            {
                if (swiping)
                {
                    // A short swipe is enough to get to the next card
                    float moved = scroll - dragStartScroll;
                    int steps = Mathf.Abs(moved) < 0.15f ? 0 : (int)Mathf.Sign(moved) * Mathf.Max(1, Mathf.RoundToInt(Mathf.Abs(moved)));
                    SlideTo(Mathf.RoundToInt(dragStartScroll) + steps);
                }
                drag = null;
                swiping = false;
            }

            if (drag == null && !Mathf.Approximately(scroll, target))
            {
                scroll = Mathf.Lerp(scroll, target, 1f - Mathf.Exp(-SlideSpeed * Time.unscaledDeltaTime));
                if (Mathf.Abs(scroll - target) < 0.004f) scroll = target;
                Layout();
                redrawFrames = 2;
            }
            if (redrawFrames <= 0) return;
            redrawFrames--;
            centreBridge.RenderNow();
            leftBridge.RenderNow();
        }

        private void Layout()
        {
            int n = slots.Count;
            int middle = Wrapped(Mathf.RoundToInt(scroll));
            for (int i = 0; i < n; i++)
            {
                Slot s = slots[i];
                float d = Mathf.Repeat(i - scroll + n * 0.5f, n) - n * 0.5f; // cards away from the middle
                float away = Mathf.Abs(d);
                bool visible = away < 1.55f;
                if (s.rect.gameObject.activeSelf != visible) s.rect.gameObject.SetActive(visible);
                s.rect.anchoredPosition = new Vector2(d * Pitch, 0f);
                s.rect.localScale = Vector3.one * Mathf.Lerp(1f, SideScale, away);
                s.group.alpha = Mathf.InverseLerp(1.5f, 1.15f, away);
                s.dot.color = i == middle ? DotOn : DotOff;
                s.dot.rectTransform.localScale = Vector3.one * (i == middle ? 1.25f : 1f);
            }
            slots[middle].rect.SetSiblingIndex(n - 1); // on top of its neighbours, below the arrows
        }

        // --- Distance of the race, on the left wing ---

        private void BuildDistances(Transform wing, TMP_Text style)
        {
            foreach (string part in new[] { "QuestsHeader", "Q1Title", "Q1Prog", "Q2Title", "Q2Prog", "Dot_Q1", "Dot_Q2", "Div1", "PlayerAva", "LevelTxt", "XPBar" })
            {
                var t = wing.Find(part);
                if (t != null) questBlock.Add(t.gameObject);
            }

            var block = Ui.NewRect("RaceDistance", wing, Vector2.zero, Vector2.zero);
            distanceBlock = block.gameObject;
            Ui.StyledText(style, "Header", block, new Vector2(-115f, 515f), new Vector2(700f, 68f), "RACE DISTANCE", 48f, Ice, TextAlignmentOptions.Left);
            var hint = Ui.StyledText(style, "Hint", block, new Vector2(0f, 118f), new Vector2(920f, 50f), "First across the finish line wins", 33f, Muted, TextAlignmentOptions.Center);
            hint.fontStyle = FontStyles.Normal;

            for (int i = 0; i < RaceDirector.DistancesKm.Length; i++)
            {
                int choice = i;
                var pos = new Vector2(i % 2 == 0 ? -232f : 232f, i < 2 ? 405f : 238f);
                var button = Ui.NewButton("Distance_" + RaceDirector.DistancesKm[i], block, pos, new Vector2(430f, 138f), "pill_idle",
                    () => RaceDirector.Instance.DistanceIndex = choice);
                var image = (Image)button.targetGraphic;
                var number = Ui.StyledText(style, "Number", button.transform, new Vector2(0f, 20f), new Vector2(400f, 76f), "", 60f, Ice, TextAlignmentOptions.Center);
                var sub = Ui.StyledText(style, "Name", button.transform, new Vector2(0f, -36f), new Vector2(400f, 44f), DistanceNames[i], 30f, Muted, TextAlignmentOptions.Center);
                refreshDistances += () =>
                {
                    bool on = RaceDirector.Instance.DistanceIndex == choice;
                    image.sprite = Ui.Sprite(on ? "pill_active" : "pill_idle");
                    number.text = FormatDistance(RaceDirector.DistancesKm[choice]);
                    number.color = on ? Cream : Ice;
                    sub.color = on ? Cream : Muted;
                };
            }
        }

        public static string FormatDistance(float km) => $"{GameSettings.Distance(km):0.#} {GameSettings.DistanceUnit}";

        private void RefreshDistances()
        {
            if (RaceDirector.Instance != null) refreshDistances();
            redrawFrames = 2;
        }
    }
}
