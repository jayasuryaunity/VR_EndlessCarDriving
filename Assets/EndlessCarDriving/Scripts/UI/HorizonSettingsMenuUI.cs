using System;
using System.Collections.Generic;
using EndlessCarDriving.Core;
using EndlessCarDriving.Vehicle;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace EndlessCarDriving.UI
{
    /// <summary>
    /// Settings of the start and the pause menu: their settings button swaps the menu's own buttons for a wheel of six categories, and the
    /// chosen category opens its options on a curved glass panel that wraps around the wheel, on the
    /// side of the chosen icon. BACK or the settings button closes it.
    /// Built in code from the panels of the menu it belongs to, so it shares their glass, font and pointer handling.
    /// </summary>
    public sealed class HorizonSettingsMenuUI : MonoBehaviour
    {
        private sealed class Category
        {
            public string name, title, icon;
            public Action<HorizonSettingsMenuUI> build;
            public GameObject page;
            public Image wedge;
            public Image iconImage;
            public TMP_Text label;
            public Image dot;
        }

        /// <summary>A curved mesh in front of the driver with its own offscreen canvas.</summary>
        private sealed class Panel
        {
            public GameObject mesh;
            public CurvedUIBridge bridge;
            public RectTransform canvas;
            public RenderTexture rt;
            public Material material;
        }

        private const string Art = "SettingsUI/";
        private const int UILayer = 5;
        private const float OpenSeconds = 0.2f;

        // Wheel and options lie on one cylinder around the driver, and share a scale: this many metres per canvas pixel
        private const float MetresPerPixel = 0.211f / 1024f;
        private const float CylinderRadius = 0.35f;
        private static readonly Vector3 CylinderAxis = new Vector3(0f, -0.0365f, 0.025f);

        // The glass of options_glass.png, in pixels from the middle of the wheel
        private const float GlassLeft = 190f, GlassWidth = 1170f, GlassHeight = 1160f;
        private const float ContentX = 950f - GlassLeft - GlassWidth * 0.5f, ContentWidth = 610f;
        private const float GlowMargin = 20f; // the pill sprites have this much glow around the button

        private static readonly Color Ice = new Color(0.94f, 0.97f, 1f);
        private static readonly Color Cyan = new Color(0.66f, 0.92f, 1f);
        private static readonly Color Cream = new Color(1f, 0.95f, 0.80f);
        private static readonly Color Gold = new Color(1f, 0.80f, 0.36f);

        private readonly List<Action> refreshers = new List<Action>();
        private readonly List<GameObject> hiddenWhileOpen = new List<GameObject>();
        private Category[] categories;
        private Panel wheel, options;
        private CurvedUIBridge centreBridge;
        private TMP_Text style; // lends its font to all texts here
        private Transform meshSource, stage;
        private string wing;
        private DriverComfortRig comfortRig;
        private RectTransform page; // where the row builders add their rows
        private float rowY;
        private float choicePitch;
        private int selected = 2; // COMFORT
        private bool open;
        private float openAmount;
        private float popAmount; // of the options panel, which pops out again when it changes sides
        private bool onLeft;
        private RectTransform glass;
        private int redrawFrames;

        public bool IsOpen => open;

        /// <summary>The menu's own buttons are gone or back again.</summary>
        public event Action OpenChanged;

        public void SetupForStartMenu(Transform menuRoot, Button startRun, GameObject modeCards)
        {
            hiddenWhileOpen.Add(modeCards);
            Transform anchor = menuRoot.Find("DriverPanoramicAnchor");
            if (Build(menuRoot.Find("OffscreenUIStage"), "RightWing", anchor, "CenterMode_CurvedMesh", startRun))
                AddGearButton((RectTransform)startRun.transform);
        }

        /// <summary>The pause menu brings its own settings button; everything below its banner makes room for the wheel.</summary>
        public void SetupForPauseMenu(Transform menuRoot, Button settingsButton)
        {
            if (settingsButton != null)
                foreach (Transform child in settingsButton.transform.parent)
                    if (child.name != "GamePausedBanner") hiddenWhileOpen.Add(child.gameObject);
            Transform anchor = menuRoot.Find("PausePanoramicAnchor");
            Build(menuRoot.Find("OffscreenPauseUIStage"), "PauseRightWing", anchor, "PauseCenter_CurvedMesh", settingsButton);
        }

        private bool Build(Transform uiStage, string wingName, Transform anchor, string centreName, Button styleSource)
        {
            stage = uiStage;
            wing = wingName;
            meshSource = anchor != null ? anchor.Find(wingName + "_CurvedMesh") : null;
            centreBridge = anchor != null ? anchor.Find(centreName)?.GetComponent<CurvedUIBridge>() : null;
            style = styleSource != null ? styleSource.transform.Find("Label")?.GetComponent<TMP_Text>() : null;
            if (stage == null || meshSource == null || centreBridge == null || style == null)
            {
                Debug.LogError($"[HorizonSettingsMenuUI] Parts of the menu on {name} not found; its settings are left out.");
                enabled = false;
                return false;
            }
            comfortRig = GetComponentInParent<DriverComfortRig>();

            categories = new[]
            {
                new Category { name = "AUDIO", title = "AUDIO SETTINGS", icon = "audio", build = m => m.BuildAudio() },
                new Category { name = "CONTROLS", title = "CONTROL SETTINGS", icon = "controls", build = m => m.BuildControls() },
                new Category { name = "COMFORT", title = "COMFORT SETTINGS", icon = "comfort", build = m => m.BuildComfort() },
                new Category { name = "CAR", title = "CAR SETTINGS", icon = "car", build = m => m.BuildCar() },
                new Category { name = "UNITS", title = "UNIT SETTINGS", icon = "units", build = m => m.BuildUnits() },
                new Category { name = "GRAPHICS", title = "GRAPHICS SETTINGS", icon = "graphics", build = m => m.BuildGraphics() },
            };

            // Straight ahead, below the logo or banner of the menu
            wheel = NewPanel("SettingsWheel", 9f, 1024, 1024, 0f, 3042, uv => (uv - new Vector2(0.5f, 0.5f)).magnitude < 0.47f);
            // Beside the wheel, over the wing of the menu on that side
            options = NewPanel("SettingsOptions", 12f, (int)GlassWidth, (int)GlassHeight, GlassLeft + GlassWidth * 0.5f, 3041, IsOnGlass);
            var glassImage = NewImage("Glass", options.canvas, Vector2.zero, options.canvas.sizeDelta, "options_glass");
            glassImage.raycastTarget = false;
            glass = glassImage.rectTransform;
            BuildWheel();
            foreach (var c in categories) BuildPage(c);

            GameSettings.Changed += Refresh;
            Select(selected);
            SetPanelsActive(false);
            return true;
        }

        private bool IsOnGlass(Vector2 uv)
        {
            if (onLeft) uv.x = 1f - uv.x;
            float x = GlassLeft + uv.x * GlassWidth, y = Mathf.Abs(uv.y - 0.5f) * GlassHeight;
            return x < 1330f && y < Mathf.LerpUnclamped(432f, 556f, (x - 150f) / 1185f) && x * x + y * y > 490f * 490f;
        }

        private void OnDestroy()
        {
            GameSettings.Changed -= Refresh;
            Release(wheel);
            Release(options);
        }

        private static void Release(Panel p)
        {
            if (p == null) return;
            if (p.rt != null) { p.rt.Release(); Destroy(p.rt); }
            if (p.material != null) Destroy(p.material);
        }

        // --- Open and close ---

        public void Toggle()
        {
            if (open) Close();
            else Open();
        }

        public void Open()
        {
            if (open || wheel == null) return;
            open = true;
            SetPanelsActive(true);
            foreach (var go in hiddenWhileOpen) go.SetActive(false);
            Refresh();
            OpenChanged?.Invoke();
        }

        public void Close()
        {
            if (!open) return;
            open = false;
            foreach (var go in hiddenWhileOpen) go.SetActive(true);
            GameSettings.Save();
            Redraw();
            OpenChanged?.Invoke();
        }

        // Resuming with the controller button takes the menu away without BACK
        private void OnDisable()
        {
            if (open) GameSettings.Save();
        }

        /// <summary>Closes at once, for when the menu itself comes or goes.</summary>
        public void CloseNow()
        {
            if (wheel == null) return;
            Close();
            openAmount = popAmount = 0f;
            SetPanelsActive(false);
        }

        private void SetPanelsActive(bool on)
        {
            wheel.mesh.SetActive(on);
            options.mesh.SetActive(on);
            ApplyOpenAmount();
        }

        private void ApplyOpenAmount()
        {
            float k = Mathf.SmoothStep(0f, 1f, openAmount);
            wheel.mesh.transform.localScale = Vector3.one * Mathf.Max(0.02f, k);

            // The options slide out from behind the wheel
            float pop = Mathf.SmoothStep(0f, 1f, popAmount);
            float middle = (GlassLeft + GlassWidth * 0.5f) * Mathf.Lerp(0.6f, 1f, pop);
            PlaceOnCylinder(options.mesh.transform, onLeft ? -middle : middle);
            options.mesh.transform.localScale = new Vector3(Mathf.Max(0.02f, pop), Mathf.Lerp(0.6f, 1f, pop), 1f);
        }

        /// <summary>Puts a panel this many pixels to the right of the wheel, facing the driver.</summary>
        private static void PlaceOnCylinder(Transform panel, float pixels)
        {
            Quaternion turn = Quaternion.Euler(0f, pixels * MetresPerPixel / CylinderRadius * Mathf.Rad2Deg, 0f);
            panel.localPosition = CylinderAxis + turn * new Vector3(0f, 0f, CylinderRadius);
            panel.localRotation = turn;
        }

        // The panels only redraw while a pointer is on them, so ask for it after every change made from here
        private void Redraw() => redrawFrames = 2;

        private void LateUpdate()
        {
            if (wheel == null) return;
            float target = open ? 1f : 0f;
            if (!Mathf.Approximately(openAmount, target) || !Mathf.Approximately(popAmount, target))
            {
                float step = Time.unscaledDeltaTime / OpenSeconds;
                openAmount = Mathf.MoveTowards(openAmount, target, step);
                popAmount = Mathf.MoveTowards(popAmount, target, step);
                ApplyOpenAmount();
                if (!open && openAmount <= 0f) SetPanelsActive(false);
            }
            if (redrawFrames <= 0) return;
            redrawFrames--;
            if (centreBridge.isActiveAndEnabled) centreBridge.RenderNow();
            if (!open) return;
            wheel.bridge.RenderNow();
            options.bridge.RenderNow();
        }

        // Clockwise from the top
        private static float SegmentAngle(int index) => -30f + 60f * index;

        private void Select(int index)
        {
            selected = index;
            for (int i = 0; i < categories.Length; i++)
            {
                bool on = i == index;
                var c = categories[i];
                c.page.SetActive(on);
                c.wedge.sprite = Sprite(on ? "wheel_segment_active" : "wheel_segment");
                c.iconImage.color = on ? Cream : Cyan;
                c.label.color = on ? Cream : Ice;
                c.dot.enabled = on;
            }

            bool left = Mathf.Sin(SegmentAngle(index) * Mathf.Deg2Rad) < 0f;
            if (left != onLeft)
            {
                onLeft = left;
                glass.localScale = new Vector3(left ? -1f : 1f, 1f, 1f);
                popAmount = 0f;
                ApplyOpenAmount();
            }
            // The pages are laid out for the right side; on the left their rows move away from the wheel the other way
            ((RectTransform)categories[index].page.transform).anchoredPosition = new Vector2(left ? -2f * ContentX : 0f, 0f);
            Redraw();
        }

        private void Refresh()
        {
            foreach (var r in refreshers) r();
            Redraw();
        }

        // --- Pages ---

        private void BuildAudio()
        {
            AddSlider(GameSettings.MasterVolume);
            AddSlider(GameSettings.EngineVolume);
            AddSlider(GameSettings.EffectsVolume);
        }

        private void BuildControls()
        {
            AddChoice(GameSettings.Haptics);
            AddChoice(GameSettings.GasHand);
            AddChoice(GameSettings.YButton);
        }

        private void BuildComfort()
        {
            AddChoice(GameSettings.Vignette);
            AddChoice(GameSettings.HorizonLock);
            AddChoice(GameSettings.MotionBlur);
            AddGoldButton("RECENTER VR", "recenter", () => { if (comfortRig != null) comfortRig.Recentre(); });
        }

        private void BuildCar()
        {
            RectTransform pageRoot = page;
            var tabHandling = NewRect("Tab_SteeringBrake", pageRoot, Vector2.zero, pageRoot.sizeDelta);
            var tabCabin = NewRect("Tab_CabinSeat", pageRoot, Vector2.zero, pageRoot.sizeDelta);
            int activeTab = 0;

            const float tabGap = 22f;
            float tabW = (ContentWidth - tabGap) * 0.5f;
            Action<int> setTab = null;
            var btnHandling = NewButton("TabBtn_Handling", pageRoot, new Vector2(ContentX - tabW * 0.5f - tabGap * 0.5f, 308f), new Vector2(tabW, 60f), "pill_active", () => setTab?.Invoke(0));
            var imgHandling = (Image)btnHandling.targetGraphic;
            var lblHandling = NewText("Label", btnHandling.transform, Vector2.zero, new Vector2(tabW - 14f, 50f), "STEERING & BRAKE", 28f, Cream, TextAlignmentOptions.Center);

            var btnCabin = NewButton("TabBtn_Cabin", pageRoot, new Vector2(ContentX + tabW * 0.5f + tabGap * 0.5f, 308f), new Vector2(tabW, 60f), "pill_idle", () => setTab?.Invoke(1));
            var imgCabin = (Image)btnCabin.targetGraphic;
            var lblCabin = NewText("Label", btnCabin.transform, Vector2.zero, new Vector2(tabW - 14f, 50f), "CABIN & SEAT", 28f, Ice, TextAlignmentOptions.Center);

            setTab = t =>
            {
                activeTab = t;
                tabHandling.gameObject.SetActive(activeTab == 0);
                tabCabin.gameObject.SetActive(activeTab == 1);
                Refresh();
            };
            refreshers.Add(() =>
            {
                bool hOn = activeTab == 0;
                imgHandling.sprite = Sprite(hOn ? "pill_active" : "pill_idle");
                lblHandling.color = hOn ? Cream : Ice;
                imgCabin.sprite = Sprite(!hOn ? "pill_active" : "pill_idle");
                lblCabin.color = !hOn ? Cream : Ice;
            });

            // Page 1: Real-life Steering & Braking tuning
            page = tabHandling;
            rowY = 228f;
            choicePitch = 132f;
            AddChoice(GameSettings.SteeringLock);
            AddChoice(GameSettings.DriftMode);
            rowY -= 4f;
            AddSlider(GameSettings.SteeringSensitivity);
            AddSlider(GameSettings.SteeringWeight);
            AddSlider(GameSettings.BrakeSensitivity);

            // Page 2: Cabin layout & Gear mode
            page = tabCabin;
            rowY = 228f;
            choicePitch = 152f;
            AddChoice(GameSettings.SteeringSide);
            AddChoice(GameSettings.GearMode);
            rowY -= 10f;
            AddSlider(GameSettings.SeatHeight);
            AddSlider(GameSettings.SeatForward);

            page = pageRoot;
            tabHandling.gameObject.SetActive(true);
            tabCabin.gameObject.SetActive(false);
        }

        private void BuildGraphics()
        {
            AddChoice(GameSettings.Quality);
            AddChoice(GameSettings.Shadows);
            AddChoice(GameSettings.Mirrors);
            AddChoice(GameSettings.ShowFps);
        }

        private void BuildUnits()
        {
            AddChoice(GameSettings.SpeedUnits);
            AddChoice(GameSettings.DistanceUnits);
            AddChoice(GameSettings.TemperatureUnits);
        }

        private void BuildPage(Category c)
        {
            page = NewRect("Page_" + c.name, options.canvas, Vector2.zero, options.canvas.sizeDelta);
            c.page = page.gameObject;

            var icon = NewImage("Icon", page, new Vector2(ContentX - 272f, 418f), new Vector2(70f, 70f), "icon_" + c.icon);
            icon.color = Cyan;
            NewText("Title", page, new Vector2(ContentX + 56f, 418f), new Vector2(560f, 70f), c.title, 48f, Ice, TextAlignmentOptions.Left).characterSpacing = 3f;
            var line = NewImage("Line", page, new Vector2(ContentX, 366f), new Vector2(ContentWidth, 3f), null);
            line.color = new Color(Cyan.r, Cyan.g, Cyan.b, 0.45f);

            rowY = 308f;
            choicePitch = 172f;
            c.build(this);

            var back = NewButton("BackButton", page, new Vector2(ContentX, -430f), new Vector2(300f, 82f), "pill_round", Close);
            NewText("Label", back.transform, Vector2.zero, new Vector2(280f, 70f), "BACK", 38f, Ice, TextAlignmentOptions.Center).characterSpacing = 4f;
        }

        private void AddChoice(ChoiceSetting setting)
        {
            NewText("Label_" + setting.Label, page, new Vector2(ContentX, rowY), new Vector2(ContentWidth, 48f), setting.Label, 36f, Ice, TextAlignmentOptions.Left).characterSpacing = 2f;
            int n = setting.Options.Length;
            const float gap = 26f;
            float w = (ContentWidth - gap * (n - 1)) / n;
            for (int i = 0; i < n; i++)
            {
                int choice = i;
                var pos = new Vector2(ContentX - ContentWidth * 0.5f + w * (i + 0.5f) + gap * i, rowY - 70f);
                var button = NewButton($"{setting.Label}_{setting.Options[i]}", page, pos, new Vector2(w, 74f), "pill_idle", () => setting.Value = choice);
                var image = (Image)button.targetGraphic;
                var label = NewText("Label", button.transform, Vector2.zero, new Vector2(w - 12f, 60f), setting.Options[i], 35f, Ice, TextAlignmentOptions.Center);
                refreshers.Add(() =>
                {
                    bool on = setting.Value == choice;
                    image.sprite = Sprite(on ? "pill_active" : "pill_idle");
                    label.color = on ? Cream : Ice;
                });
            }
            rowY -= choicePitch;
        }

        private void AddSlider(SliderSetting setting)
        {
            float sliderPitch = choicePitch * 0.64f;
            NewText("Label_" + setting.Label, page, new Vector2(ContentX - 60f, rowY), new Vector2(ContentWidth - 120f, 48f), setting.Label, 34f, Ice, TextAlignmentOptions.Left).characterSpacing = 1f;
            var value = NewText("Value_" + setting.Label, page, new Vector2(ContentX + ContentWidth * 0.5f - 80f, rowY), new Vector2(160f, 48f), "", 36f, Gold, TextAlignmentOptions.Right);

            var root = NewRect("Slider_" + setting.Label, page, new Vector2(ContentX, rowY - 42f), new Vector2(ContentWidth, 54f));
            var hit = root.gameObject.AddComponent<Image>(); // invisible, makes the thin track easy to point at
            hit.color = Color.clear;
            var track = NewImage("Track", root, Vector2.zero, new Vector2(ContentWidth + 12f, 34f), "slider_track");
            track.type = Image.Type.Sliced;
            track.raycastTarget = false;

            var fillArea = Stretch("FillArea", root, new Vector2(0f, 0f), new Vector2(0f, 0f));
            var fill = NewImage("Fill", fillArea, Vector2.zero, Vector2.zero, "slider_fill");
            fill.type = Image.Type.Sliced;
            fill.raycastTarget = false;
            fill.rectTransform.sizeDelta = new Vector2(12f, -26f);

            var handleArea = Stretch("HandleArea", root, new Vector2(18f, 0f), new Vector2(-18f, 0f));
            var knob = NewImage("Knob", handleArea, Vector2.zero, Vector2.zero, "slider_knob");
            knob.raycastTarget = false;
            knob.rectTransform.sizeDelta = new Vector2(66f, 6f);

            var slider = root.gameObject.AddComponent<Slider>();
            slider.transition = Selectable.Transition.None;
            slider.navigation = new Navigation { mode = Navigation.Mode.None };
            slider.fillRect = fill.rectTransform;
            slider.handleRect = knob.rectTransform;
            slider.minValue = setting.Min;
            slider.maxValue = setting.Max;
            slider.SetValueWithoutNotify(setting.Value);
            slider.onValueChanged.AddListener(v => { setting.Value = v; slider.SetValueWithoutNotify(setting.Value); });
            refreshers.Add(() =>
            {
                value.text = setting.Text;
                slider.SetValueWithoutNotify(setting.Value);
            });
            rowY -= sliderPitch;
        }

        private void AddGoldButton(string text, string icon, Action onClick)
        {
            var button = NewButton(text, page, new Vector2(ContentX, rowY - 40f), new Vector2(430f, 88f), "pill_active", onClick);
            var image = NewImage("Icon", button.transform, new Vector2(-160f, 0f), new Vector2(54f, 54f), "icon_" + icon);
            image.color = Cream;
            image.raycastTarget = false;
            NewText("Label", button.transform, new Vector2(32f, 0f), new Vector2(320f, 70f), text, 38f, Cream, TextAlignmentOptions.Center).characterSpacing = 2f;
        }

        // --- Wheel and gear button ---

        private void BuildWheel()
        {
            var size = new Vector2(1024f, 1024f);
            for (int i = 0; i < categories.Length; i++)
            {
                int index = i;
                var c = categories[i];
                float angle = SegmentAngle(i);
                Vector2 dir = new Vector2(Mathf.Sin(angle * Mathf.Deg2Rad), Mathf.Cos(angle * Mathf.Deg2Rad));

                var root = NewRect("Segment_" + c.name, wheel.canvas, Vector2.zero, size);
                c.wedge = NewImage("Wedge", root, Vector2.zero, size, "wheel_segment");
                c.wedge.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -angle);
                c.wedge.gameObject.AddComponent<SettingsWheelSegment>();
                var glow = NewImage("HoverGlow", root, Vector2.zero, size, "wheel_segment_active");
                glow.rectTransform.localRotation = c.wedge.rectTransform.localRotation;
                glow.raycastTarget = false;

                Vector2 centre = dir * 340f;
                c.iconImage = NewImage("Icon", root, centre + new Vector2(0f, 34f), new Vector2(104f, 104f), "icon_" + c.icon);
                c.iconImage.raycastTarget = false;
                c.label = NewText("Label", root, centre + new Vector2(0f, -50f), new Vector2(260f, 56f), c.name, 41f, Ice, TextAlignmentOptions.Center);
                c.dot = NewImage("SelectedDot", root, dir * 456f, new Vector2(56f, 56f), "dot");
                c.dot.raycastTarget = false;

                AddClick(root.gameObject, c.wedge, () => Select(index));
                root.gameObject.AddComponent<SpatialButtonHoverGlow>().Configure(glow, 0f, 0.45f, 1.015f);
            }

            NewImage("Hub", wheel.canvas, Vector2.zero, size, "wheel_hub").raycastTarget = false;
            var hubIcon = NewImage("HubIcon", wheel.canvas, Vector2.zero, new Vector2(196f, 196f), "icon_headset");
            hubIcon.color = Cyan;
            hubIcon.raycastTarget = false;
        }

        private void AddGearButton(RectTransform startRun)
        {
            // Both buttons together stay centred under the logo
            Vector2 start = startRun.anchoredPosition;
            startRun.anchoredPosition = new Vector2(-206f, start.y);

            var root = NewRect("SettingsButton", startRun.parent, new Vector2(546f, start.y), new Vector2(480f, startRun.sizeDelta.y));
            root.SetSiblingIndex(startRun.GetSiblingIndex() + 1);
            var image = root.gameObject.AddComponent<Image>();
            image.sprite = Sprite("btn_gear");
            var glow = NewImage("HoverGlow", root, Vector2.zero, root.sizeDelta, "btn_gear_hover");
            glow.raycastTarget = false;
            var icon = NewImage("Icon", root, Vector2.zero, new Vector2(136f, 136f), "icon_gear");
            icon.color = Cream;
            icon.raycastTarget = false;
            AddClick(root.gameObject, image, Toggle);
            root.gameObject.AddComponent<SpatialButtonHoverGlow>().Configure(glow, 0f, 1f, 1.035f);
        }

        // --- Building blocks ---

        private Panel NewPanel(string panelName, float stageX, int width, int height, float middle, int queue,
            Func<Vector2, bool> shape)
        {
            var p = new Panel();
            var sourceBridge = meshSource.GetComponent<CurvedUIBridge>();
            p.rt = new RenderTexture(sourceBridge.TargetRT.descriptor)
            {
                name = "RT_" + panelName,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
                wrapMode = TextureWrapMode.Clamp
            };
            p.rt.width = width;
            p.rt.height = height;
            p.rt.Create();

            var camSource = stage.Find(wing + "_UICam").GetComponent<Camera>();
            var cam = Instantiate(camSource, stage);
            cam.name = panelName + "_UICam";
            Vector3 camPos = camSource.transform.localPosition;
            cam.transform.localPosition = new Vector3(stageX, camPos.y, camPos.z);
            cam.targetTexture = p.rt;
            cam.enabled = false;

            var canvasSource = stage.Find(wing + "_Canvas").GetComponent<Canvas>();
            var canvasGo = new GameObject(panelName + "_Canvas") { layer = UILayer };
            canvasGo.transform.SetParent(stage, false);
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = canvasSource.planeDistance;
            canvas.additionalShaderChannels = canvasSource.additionalShaderChannels;
            var raycaster = canvasGo.AddComponent<GraphicRaycaster>();
            p.canvas = NewRect("Content", canvasGo.transform, Vector2.zero, new Vector2(width, height));

            p.mesh = Instantiate(meshSource.gameObject, meshSource.parent);
            p.mesh.name = panelName + "_CurvedMesh";
            PlaceOnCylinder(p.mesh.transform, middle);
            p.mesh.transform.localScale = Vector3.one;
            p.mesh.GetComponent<CurvedSpatialPanel>().BuildMesh(CylinderRadius, width * MetresPerPixel / CylinderRadius * Mathf.Rad2Deg, height * MetresPerPixel);
            p.mesh.GetComponent<CurvedSpatialSurface>().HitShape = shape;

            var renderer = p.mesh.GetComponent<MeshRenderer>();
            p.material = new Material(renderer.sharedMaterial) { name = "RuntimeMat_" + panelName, renderQueue = queue };
            p.material.SetTexture("_MainTex", p.rt);
            // No glass from the shader: the canvas draws its own shape
            p.material.SetColor("_GlassTint", Color.clear);
            p.material.SetColor("_EdgeGlowColor", Color.clear);
            p.material.SetFloat("_AlphaMult", 1f);
            renderer.sharedMaterial = p.material;

            p.bridge = p.mesh.GetComponent<CurvedUIBridge>();
            p.bridge.Order = queue;
            p.bridge.Initialize(cam, canvas, raycaster, p.mesh.GetComponent<CurvedSpatialPanel>(), p.rt);
            return p;
        }

        private static readonly Dictionary<string, Sprite> Sprites = new Dictionary<string, Sprite>();

        /// <summary>From the art of this menu, or from another folder in Resources if the name has one.</summary>
        internal static Sprite Sprite(string artName)
        {
            if (Sprites.TryGetValue(artName, out var s) && s != null) return s;
            s = Resources.Load<Sprite>(artName.Contains('/') ? artName : Art + artName);
            if (s == null) Debug.LogError($"[HorizonSettingsMenuUI] Missing sprite {artName}");
            Sprites[artName] = s;
            return s;
        }

        internal static RectTransform NewRect(string objectName, Transform parent, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(objectName, typeof(RectTransform)) { layer = UILayer };
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        private static RectTransform Stretch(string objectName, Transform parent, Vector2 offsetMin, Vector2 offsetMax)
        {
            var rt = NewRect(objectName, parent, Vector2.zero, Vector2.zero);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
            return rt;
        }

        internal static Image NewImage(string objectName, Transform parent, Vector2 pos, Vector2 size, string artName)
        {
            var image = NewRect(objectName, parent, pos, size).gameObject.AddComponent<Image>();
            if (artName != null) image.sprite = Sprite(artName);
            else image.raycastTarget = false;
            return image;
        }

        private TMP_Text NewText(string objectName, Transform parent, Vector2 pos, Vector2 size, string text, float fontSize, Color color, TextAlignmentOptions align) =>
            StyledText(style, objectName, parent, pos, size, text, fontSize, color, align);

        /// <summary>A bold text in the font of another one.</summary>
        internal static TMP_Text StyledText(TMP_Text style, string objectName, Transform parent, Vector2 pos, Vector2 size, string text, float fontSize, Color color, TextAlignmentOptions align)
        {
            var t = NewRect(objectName, parent, pos, size).gameObject.AddComponent<TextMeshProUGUI>();
            t.font = style.font;
            t.fontSharedMaterial = style.fontSharedMaterial;
            t.fontStyle = FontStyles.Bold;
            t.fontSize = fontSize;
            t.color = color;
            t.alignment = align;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.raycastTarget = false;
            t.text = text;
            return t;
        }

        internal static Button NewButton(string objectName, Transform parent, Vector2 pos, Vector2 size, string artName, Action onClick)
        {
            size += Vector2.one * (GlowMargin * 2f);
            var image = NewImage(objectName, parent, pos, size, artName);
            image.type = Image.Type.Sliced;
            image.raycastPadding = Vector4.one * GlowMargin;
            var glow = NewImage("HoverGlow", image.transform, Vector2.zero, size, "pill_active");
            glow.type = Image.Type.Sliced;
            glow.raycastTarget = false;
            var button = AddClick(image.gameObject, image, onClick);
            image.gameObject.AddComponent<SpatialButtonHoverGlow>().Configure(glow, 0f, 0.35f, 1.03f);
            return button;
        }

        internal static Button AddClick(GameObject go, Graphic target, Action onClick)
        {
            var button = go.AddComponent<Button>();
            button.targetGraphic = target;
            button.transition = Selectable.Transition.None;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(() => onClick());
            return button;
        }
    }
}