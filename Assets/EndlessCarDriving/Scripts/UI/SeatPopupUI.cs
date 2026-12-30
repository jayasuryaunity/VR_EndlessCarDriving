using System;
using EndlessCarDriving.Vehicle;
using Oculus.Interaction;
using Oculus.Interaction.Surfaces;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Ui = EndlessCarDriving.UI.HorizonSettingsMenuUI;

namespace EndlessCarDriving.UI
{
    /// <summary>
    /// The glass popup of the power seat: the live view of hand and switches in a round window, the seat as a hologram that
    /// moves away from the outline of its old place, the position in centimetres, AUTO FIT and three saved positions.
    /// </summary>
    public sealed class SeatPopupUI : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private const string Art = "SeatUI/";
        private const float Width = 1500f, Height = 860f;       // canvas pixels
        // Seen from the driver's eye: between the door, the steering wheel and the speed display on the windscreen
        private const float MetresPerPixel = 0.37f / Width;
        private const float Distance = 0.44f, Yaw = -36f, Pitch = 4f;
        private static readonly Vector3 DriverEye = new Vector3(-0.46f, 1.26f, -0.20f); // in the car, for a driver on the left

        private const float LensX = 352f, LensY = 430f, LensRadius = 270f;
        private const float SeatX = 900f, SeatY = 375f, SeatPixelsPerCm = 7f;
        private const float RulerPixelsPerCm = 16f, HeightPixelsPerCm = 265f / 16f;
        private const float OpenSeconds = 0.18f;
        private const int TetherDots = 14;

        private static readonly Color Ice = new Color(0.94f, 0.97f, 1.00f, 1f);
        private static readonly Color Soft = new Color(0.69f, 0.84f, 0.89f, 1f);
        private static readonly Color Cyan = new Color(0.416f, 0.929f, 0.937f, 1f);
        private static readonly Color Gold = new Color(1.00f, 0.77f, 0.33f, 1f);
        private static readonly Color Cream = new Color(1.00f, 0.95f, 0.80f, 1f);
        private static readonly Color Bad = new Color(1.00f, 0.38f, 0.30f, 1f);

        private SeatControl seat;
        private Transform car;
        private CanvasGroup group;
        private Canvas canvas;
        private RayInteractable ray;
        private PokeInteractable poke;
        private Material lensMaterial;
        private TMP_FontAsset labelFont, numberFont;
        private Material labelMaterial;

        private Image ring, focus, statusDot;
        private readonly Image[] arrows = new Image[4]; // forward, back, up, down
        private TMP_Text statusText, hintText, slotHint, heightText, forwardText;
        private RectTransform hologram, shadow, heightMarker, forwardMarker, heightBar, forwardBar, tether;
        private readonly RectTransform[] tetherDots = new RectTransform[TetherDots];
        private readonly Image[] slotImages = new Image[SeatControl.SlotCount];
        private readonly TMP_Text[] slotTexts = new TMP_Text[SeatControl.SlotCount];
        private readonly SeatHoldButton[] slotButtons = new SeatHoldButton[SeatControl.SlotCount];

        private bool pointerInside, open;
        private float openAmount, size = 1f;
        private int shownState = -1, shownHeight = int.MinValue, shownForward = int.MinValue, shownSlots = -1, savedSlot = -1;
        private Vector2 shownDirection = Vector2.one * 9f;
        private float savedUntil;

        public bool IsPointedAt => pointerInside
            || (ray != null && (ray.State == InteractableState.Hover || ray.State == InteractableState.Select))
            || (poke != null && (poke.State == InteractableState.Hover || poke.State == InteractableState.Select));

        public static SeatPopupUI Create(Transform car, SeatControl seat, Texture live)
        {
            var lensShader = Resources.Load<Shader>(Art + "UI_SeatLens");
            if (lensShader == null)
            {
                Debug.LogError("[SeatPopupUI] Resources/SeatUI/UI_SeatLens is missing; the seat popup is left out.");
                return null;
            }
            RectTransform root = Ui.NewRect("SeatPopup", car, Vector2.zero, new Vector2(Width, Height));
            root.gameObject.SetActive(false); // the interaction parts need their references before they wake up
            var ui = root.gameObject.AddComponent<SeatPopupUI>();
            ui.car = car;
            ui.seat = seat;
            ui.lensMaterial = new Material(lensShader) { name = "RuntimeMat_SeatLens" };
            ui.Build(live);
            return ui;
        }

        private void OnDestroy()
        {
            if (lensMaterial != null) Destroy(lensMaterial);
        }

        // --- Build. Positions are pixels from the top left corner of the popup. ---

        private static Vector2 At(float x, float y) => new Vector2(x - Width * 0.5f, Height * 0.5f - y);

        private Image Picture(string objectName, Transform parent, float x, float y, float width, float height, string art)
        {
            Image image = Ui.NewImage(objectName, parent, At(x, y), new Vector2(width, height), Art + art);
            image.raycastTarget = false;
            return image;
        }

        private void Build(Texture live)
        {
            FindFonts();
            canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 20; // over the speed display on the windscreen
            canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;
            gameObject.AddComponent<GraphicRaycaster>();
            group = gameObject.AddComponent<CanvasGroup>();

            Picture("Glass", transform, Width * 0.5f, Height * 0.5f, Width, Height, "seat_panel").raycastTarget = true;

            // The round window
            var lens = Ui.NewRect("LiveView", transform, At(LensX, LensY), Vector2.one * (LensRadius * 2f)).gameObject.AddComponent<RawImage>();
            lens.texture = live;
            lens.material = lensMaterial;
            lens.raycastTarget = false;
            focus = Picture("SwitchFocus", transform, LensX, LensY, 220f, 150f, "seat_focus");
            ring = Picture("StateRing", transform, LensX, LensY, 620f, 620f, "seat_ring");
            var arrowDirections = new[] { Vector2.left, Vector2.right, Vector2.up, Vector2.down };
            for (int i = 0; i < arrows.Length; i++)
            {
                Vector2 way = arrowDirections[i] * (LensRadius + 21f);
                arrows[i] = Picture("Arrow" + i, transform, LensX + way.x, LensY - way.y, 96f, 96f, "seat_arrow");
                arrows[i].rectTransform.localRotation = Quaternion.Euler(0f, 0f, Vector2.SignedAngle(Vector2.left, arrowDirections[i]));
            }

            // Title and state
            Label("Title", 735f, 152f, 420f, "SEAT CONTROL", 46f, Ice, TextAlignmentOptions.Left);
            statusDot = Picture("StatusDot", transform, 1262f, 152f, 64f, 64f, "seat_dot");
            statusText = Label("Status", 1284f, 152f, 200f, "", 32f, Cream, TextAlignmentOptions.Left);

            // The seat, the outline of where it was, and the scales
            shadow = Picture("SeatBefore", transform, SeatX, SeatY, 394f, 370f, "seat_shadow").rectTransform;
            hologram = Picture("SeatHologram", transform, SeatX, SeatY, 394f, 370f, "seat_hologram").rectTransform;
            heightBar = Bar("HeightBar", new Vector2(0.5f, 0f));
            forwardBar = Bar("ForwardBar", new Vector2(0f, 0.5f));
            heightMarker = Marker("HeightMarker", 0f);
            forwardMarker = Marker("ForwardMarker", -90f);

            Label("HeightLabel", 1180f, 288f, 260f, "HEIGHT", 32f, Soft, TextAlignmentOptions.Left);
            heightText = Number("HeightValue", 1180f, 346f);
            Label("ForwardLabel", 1180f, 456f, 260f, "FORWARD", 32f, Soft, TextAlignmentOptions.Left);
            forwardText = Number("ForwardValue", 1180f, 514f);

            hintText = Label("Hint", 726f, 643f, 330f, "", 27f, Cyan, TextAlignmentOptions.Left);
            slotHint = Label("SlotHint", 1056f, 643f, 330f, "", 27f, Soft, TextAlignmentOptions.Left);

            // Buttons
            Button fit = SlantedButton("AutoFit", 865f, 707f, 290f, "seat_button_on", out _);
            fit.onClick.AddListener(seat.AutoFit);
            ButtonText(fit.transform, "AUTO FIT", 40f, Cream, labelFont);
            for (int i = 0; i < slotImages.Length; i++)
            {
                int slot = i;
                Button button = SlantedButton("Slot" + (i + 1), 1104f + i * 110f, 707f, 104f, "seat_button", out slotImages[i]);
                slotTexts[i] = ButtonText(button.transform, (i + 1).ToString(), 44f, Soft, numberFont);
                slotButtons[i] = button.gameObject.AddComponent<SeatHoldButton>();
                slotButtons[i].Tapped = () => seat.UseSlot(slot);
                slotButtons[i].Held = () => seat.SaveSlot(slot);
            }

            // Dots of light from the hand to the window
            tether = Ui.NewRect("Tether", transform, Vector2.zero, Vector2.zero);
            tether.gameObject.AddComponent<Canvas>().additionalShaderChannels = canvas.additionalShaderChannels;
            for (int i = 0; i < TetherDots; i++)
            {
                Image dot = Picture("Dot", tether, Width * 0.5f, Height * 0.5f, 64f, 64f, "seat_dot");
                dot.color = new Color(Gold.r, Gold.g, Gold.b, Mathf.Lerp(0.35f, 0.95f, i / (TetherDots - 1f)));
                tetherDots[i] = dot.rectTransform;
                tetherDots[i].localScale = Vector3.one * Mathf.Lerp(0.5f, 0.95f, i / (TetherDots - 1f));
            }

            AddInteraction();
        }

        private void FindFonts()
        {
            numberFont = Resources.Load<TMP_FontAsset>("RaceUI/Roboto-Medium SDF");
            labelFont = numberFont;
            foreach (TMP_Text text in car.GetComponentsInChildren<TMP_Text>(true)) // the bold font of the menus
            {
                if (text.font == null || !text.font.name.StartsWith("ARIALNB")) continue;
                labelFont = text.font;
                labelMaterial = text.font.material;
                break;
            }
        }

        private TMP_Text NewText(string objectName, Transform parent, Vector2 pos, Vector2 size, string text, float fontSize, Color color, TextAlignmentOptions align, TMP_FontAsset font)
        {
            var t = Ui.NewRect(objectName, parent, pos, size).gameObject.AddComponent<TextMeshProUGUI>();
            t.font = font;
            if (font == labelFont && labelMaterial != null) t.fontSharedMaterial = labelMaterial;
            t.fontSize = fontSize;
            t.color = color;
            t.alignment = align;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.raycastTarget = false;
            t.text = text;
            return t;
        }

        /// <summary>A text that starts at x and has its middle at y.</summary>
        private TMP_Text Label(string objectName, float x, float y, float width, string text, float size, Color color, TextAlignmentOptions align) =>
            NewText(objectName, transform, At(x + width * 0.5f, y), new Vector2(width, 60f), text, size, color, align, labelFont);

        private TMP_Text Number(string objectName, float x, float y) =>
            NewText(objectName, transform, At(x + 150f, y), new Vector2(300f, 90f), "", 74f, Ice, TextAlignmentOptions.Left, numberFont);

        private static TMP_Text ButtonTextRect(TMP_Text t)
        {
            t.rectTransform.anchorMin = Vector2.zero;
            t.rectTransform.anchorMax = Vector2.one;
            t.rectTransform.offsetMin = t.rectTransform.offsetMax = Vector2.zero;
            return t;
        }

        private TMP_Text ButtonText(Transform button, string text, float size, Color color, TMP_FontAsset font) =>
            ButtonTextRect(NewText("Label", button, Vector2.zero, Vector2.zero, text, size, color, TextAlignmentOptions.Center, font));

        private RectTransform Marker(string objectName, float turn)
        {
            Image image = Picture(objectName, transform, 0f, 0f, 58f, 58f, "seat_marker");
            image.color = Gold;
            image.rectTransform.localRotation = Quaternion.Euler(0f, 0f, turn);
            return image.rectTransform;
        }

        private RectTransform Bar(string objectName, Vector2 pivot)
        {
            Image bar = Ui.NewImage(objectName, transform, Vector2.zero, new Vector2(6f, 6f), null);
            bar.color = Gold;
            bar.rectTransform.pivot = pivot;
            return bar.rectTransform;
        }

        private Button SlantedButton(string objectName, float x, float y, float width, string art, out Image image)
        {
            const float glow = 20f; // the sprites have this much glow around the button
            image = Picture(objectName, transform, x, y, width + 2f * glow, 118f, art);
            image.type = Image.Type.Sliced;
            image.raycastTarget = true;
            image.raycastPadding = new Vector4(glow, glow * 0.5f, glow, glow * 0.5f);
            Image hover = Picture("HoverGlow", transform, x, y, width + 2f * glow, 118f, "seat_button_on");
            hover.type = Image.Type.Sliced;
            hover.transform.SetParent(image.transform, true);
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.None;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            image.gameObject.AddComponent<SpatialButtonHoverGlow>().Configure(hover, 0f, 0.45f, 1.04f);
            return button;
        }

        private void AddInteraction()
        {
            var plane = gameObject.AddComponent<PlaneSurface>();
            plane.InjectAllPlaneSurface(PlaneSurface.NormalFacing.Backward, false);
            var clipper = gameObject.AddComponent<BoundsClipper>();
            clipper.Size = new Vector3(Width, Height, 10f);
            var surface = gameObject.AddComponent<ClippedPlaneSurface>();
            surface.InjectAllClippedPlaneSurface(plane, new IBoundsClipper[] { clipper });
            var bridge = gameObject.AddComponent<WorldCanvasPointableBridge>();
            ray = gameObject.AddComponent<RayInteractable>();
            ray.InjectAllRayInteractable(surface);
            ray.InjectOptionalPointableElement(bridge);
            poke = gameObject.AddComponent<PokeInteractable>();
            poke.InjectAllPokeInteractable(surface);
            poke.InjectOptionalPointableElement(bridge);
        }

        // --- Open, close and every frame ---

        public void Open()
        {
            float side = seat.Mirrored ? -1f : 1f;
            PlacePopup(side);
            canvas.worldCamera = Camera.main;

            // Forward is left in the live view of a left-hand drive car, and right in a right-hand drive one
            hologram.localScale = shadow.localScale = new Vector3(side, 1f, 1f);
            Place(shadow, seat.Before);
            focus.rectTransform.anchoredPosition = At(LensX - 26f * side, LensY + 44f);

            open = true;
            pointerInside = false;
            shownState = shownSlots = -1;
            shownHeight = shownForward = int.MinValue;
            shownDirection = Vector2.one * 9f;
            openAmount = 0f;
            ApplyOpenAmount();
            gameObject.SetActive(true);
        }

        public void Close() => open = false;

        /// <summary>
        /// Towards the driver's own door, and along with the seat, but not forwards or downwards: the steering wheel is there.
        /// It always looks the same size.
        /// </summary>
        private void PlacePopup(float side)
        {
            Vector2 moved = seat.Position;
            Vector3 eye = new Vector3(DriverEye.x * side, DriverEye.y + moved.y, DriverEye.z + moved.x);
            Vector3 middle = new Vector3(DriverEye.x * side, DriverEye.y, DriverEye.z) + Quaternion.Euler(Pitch, Yaw * side, 0f) * new Vector3(0f, 0f, Distance);
            middle.y += 0.6f * Mathf.Max(moved.y, 0f) + 0.4f * Mathf.Max(moved.x, 0f); // under the roof pillar, over the rim
            middle.z += Mathf.Min(moved.x, 0f);
            transform.localPosition = middle;
            transform.localRotation = Quaternion.LookRotation(middle - eye);
            size = (middle - eye).magnitude / Distance;
            ApplyOpenAmount();
        }

        private void Update()
        {
            float target = open ? 1f : 0f;
            if (Mathf.Approximately(openAmount, target)) return;
            openAmount = Mathf.MoveTowards(openAmount, target, Time.unscaledDeltaTime / OpenSeconds);
            ApplyOpenAmount();
            if (!open && openAmount <= 0f) gameObject.SetActive(false);
        }

        private void OnDisable() => pointerInside = false;

        private void ApplyOpenAmount()
        {
            float k = Mathf.SmoothStep(0f, 1f, openAmount);
            transform.localScale = Vector3.one * (MetresPerPixel * size * Mathf.Lerp(0.7f, 1f, k));
            group.alpha = k;
        }

        public void OnPointerEnter(PointerEventData eventData) => pointerInside = true;
        public void OnPointerExit(PointerEventData eventData) => pointerInside = false;

        public void NoteSaved(int slot)
        {
            savedSlot = slot;
            savedUntil = Time.unscaledTime + 1.6f;
        }

        /// <summary>Brings the popup up to date. Texts and pictures are only touched when they change.</summary>
        public void Show(float now)
        {
            SeatControl.SeatState state = seat.State;
            Color stateColor = state == SeatControl.SeatState.Moving ? Gold : state == SeatControl.SeatState.Ready ? Cyan : Bad;
            if (shownState != (int)state)
            {
                shownState = (int)state;
                ring.color = focus.color = statusDot.color = stateColor;
                statusText.text = state == SeatControl.SeatState.Moving ? "MOVING" : state == SeatControl.SeatState.Limit ? "LIMIT" : state == SeatControl.SeatState.HandLost ? "HAND LOST" : "READY";
                hintText.text = state == SeatControl.SeatState.HandLost ? "OR USE LEFT STICK" : "HOLD GRIP + PUSH";
                hintText.color = state == SeatControl.SeatState.HandLost ? Bad : Cyan;
                shownDirection = Vector2.one * 9f;
            }

            if (shownDirection != seat.Direction)
            {
                shownDirection = seat.Direction;
                bool mirrored = seat.Mirrored;
                SetArrow(0, mirrored ? shownDirection.x < 0f : shownDirection.x > 0f, stateColor);
                SetArrow(1, mirrored ? shownDirection.x > 0f : shownDirection.x < 0f, stateColor);
                SetArrow(2, shownDirection.y > 0f, stateColor);
                SetArrow(3, shownDirection.y < 0f, stateColor);
                heightText.color = shownDirection.y != 0f ? Gold : Ice;
                forwardText.color = shownDirection.x != 0f ? Gold : Ice;
            }

            Vector2 cm = seat.Position * 100f;
            Place(hologram, seat.Position);
            bool moved = (seat.Position - seat.Before).sqrMagnitude > 0.004f * 0.004f;
            if (shadow.gameObject.activeSelf != moved) shadow.gameObject.SetActive(moved);
            float side = seat.Mirrored ? -1f : 1f;
            PlacePopup(side);
            PlaceScale(heightMarker, heightBar, new Vector2(1118f, 367.5f), new Vector2(0f, HeightPixelsPerCm), cm.y, true);
            PlaceScale(forwardMarker, forwardBar, new Vector2(900f, 586f), new Vector2(-RulerPixelsPerCm * side, 0f), cm.x, false);
            SetCentimetres(heightText, cm.y, ref shownHeight);
            SetCentimetres(forwardText, cm.x, ref shownForward);
            ShowSlots(now);
            ShowTether();
        }

        private void SetArrow(int index, bool on, Color color)
        {
            arrows[index].sprite = Ui.Sprite(Art + (on ? "seat_arrow_on" : "seat_arrow"));
            arrows[index].color = on ? color : new Color(Soft.r, Soft.g, Soft.b, 0.85f);
        }

        private void Place(RectTransform picture, Vector2 position)
        {
            float forward = seat.Mirrored ? 1f : -1f;
            picture.anchoredPosition = At(SeatX, SeatY) + new Vector2(position.x * forward, position.y) * (100f * SeatPixelsPerCm);
        }

        private static void PlaceScale(RectTransform marker, RectTransform bar, Vector2 middle, Vector2 pixelsPerCm, float cm, bool upright)
        {
            Vector2 from = At(middle.x, middle.y), offset = pixelsPerCm * cm;
            marker.anchoredPosition = from + offset + (upright ? new Vector2(-10f, 0f) : new Vector2(0f, 10f));
            bar.anchoredPosition = from + (upright ? new Vector2(8f, 0f) : new Vector2(0f, -8f));
            bar.sizeDelta = upright ? new Vector2(6f, Mathf.Abs(offset.y)) : new Vector2(Mathf.Abs(offset.x), 6f);
            bar.localScale = new Vector3(upright || offset.x >= 0f ? 1f : -1f, upright && offset.y < 0f ? -1f : 1f, 1f);
        }

        private static void SetCentimetres(TMP_Text text, float cm, ref int shown)
        {
            int value = Mathf.RoundToInt(cm);
            if (value == shown) return;
            shown = value;
            text.text = $"{value:+0;-0;0} <size=48%>CM</size>";
        }

        private void ShowSlots(float now)
        {
            bool justSaved = now < savedUntil;
            int look = justSaved ? 1000 * (savedSlot + 1) : seat.SavingToDoorButton ? 9000 : 0;
            int holding = -1;
            for (int i = 0; i < slotImages.Length; i++)
            {
                if (slotButtons[i].IsHeldDown) holding = i;
                look += (seat.IsAtSlot(i) ? 1 : seat.HasSlot(i) ? 2 : 3) << (2 * i);
            }
            if (holding >= 0) look += 100000 * (holding + 1);
            if (look == shownSlots) return;
            shownSlots = look;
            for (int i = 0; i < slotImages.Length; i++)
            {
                bool here = seat.IsAtSlot(i);
                slotImages[i].sprite = Ui.Sprite(Art + (here ? "seat_button_on" : "seat_button"));
                slotTexts[i].color = here ? Cream : seat.HasSlot(i) ? Ice : new Color(Soft.r, Soft.g, Soft.b, 0.45f);
            }
            slotHint.text = justSaved ? $"SAVED ON {savedSlot + 1}" : seat.SavingToDoorButton ? "SET: PRESS 1 2 3" : holding >= 0 ? "KEEP HOLDING..." : "HOLD 1 2 3 TO SAVE";
            slotHint.color = justSaved || seat.SavingToDoorButton || holding >= 0 ? Gold : Soft;
        }

        private void ShowTether()
        {
            bool show = seat.HandIsNear;
            if (tether.gameObject.activeSelf != show) tether.gameObject.SetActive(show);
            if (!show) return;
            Vector3 from = transform.InverseTransformPoint(seat.HandPosition);
            Vector3 to = At(LensX, LensY + LensRadius + 62f);
            Vector3 bend = new Vector3(Mathf.Lerp(from.x, to.x, 0.35f) - 60f, Mathf.Lerp(from.y, to.y, 0.7f), from.z * 0.5f);
            for (int i = 0; i < TetherDots; i++)
            {
                float t = (i + 1f) / TetherDots, u = 1f - t;
                tetherDots[i].localPosition = u * u * from + 2f * u * t * bend + t * t * to;
            }
        }
    }

    /// <summary>A button that does one thing when it is tapped and another when it is held for a moment.</summary>
    public sealed class SeatHoldButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler, IPointerClickHandler
    {
        private const float HoldSeconds = 0.9f, ShowHoldAfter = 0.25f;

        public Action Tapped, Held;
        private float downSince = -1f;
        private bool used;

        public bool IsHeldDown => downSince >= 0f && Time.unscaledTime - downSince > ShowHoldAfter;

        public void OnPointerDown(PointerEventData eventData)
        {
            downSince = Time.unscaledTime;
            used = false;
        }

        public void OnPointerUp(PointerEventData eventData) => downSince = -1f;
        public void OnPointerExit(PointerEventData eventData) => downSince = -1f;

        public void OnPointerClick(PointerEventData eventData)
        {
            if (!used) Tapped?.Invoke();
            used = false;
        }

        private void OnDisable() => downSince = -1f;

        private void Update()
        {
            if (downSince < 0f || Time.unscaledTime - downSince < HoldSeconds) return;
            downSince = -1f;
            used = true; // the click that follows when the finger leaves is part of this hold
            Held?.Invoke();
        }
    }
}