using System;
using UnityEngine;
using TMPro;
using Oculus.Interaction;
using Oculus.Interaction.HandGrab;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// VR Gear Shifter powered by Meta XR Interaction SDK (Grabbable, GrabInteractable,
    /// HandGrabInteractable, TouchHandGrabInteractable) as a custom ITransformer.
    /// Supports both the legacy 6-speed H-pattern and the Lexus LC 500 Direct-Shift 10-speed
    /// (R - P - N - D - M with +/- sequential grab, console P toggle, steering paddles,
    /// Right Thumbstick, and Windows keyboard shortcuts 1..9 / Q / E / T / R / N / P).
    /// </summary>
    public class VRGearShifter : MonoBehaviour, ITransformer
    {
        public enum ShifterLayout
        {
            HPattern6Speed,
            LexusDirectShift10Speed
        }

        public enum SelectorMode
        {
            Park,
            Reverse,
            Neutral,
            DriveAuto,
            Manual
        }

        private readonly struct GearSlotDef
        {
            public readonly int gear;
            public readonly string label;
            public readonly int col;
            public readonly float localX;
            public readonly float localZ;

            public GearSlotDef(int gear, string label, int col, float localX, float localZ)
            {
                this.gear = gear;
                this.label = label;
                this.col = col;
                this.localX = localX;
                this.localZ = localZ;
            }
        }

        private static readonly GearSlotDef[] HSlots =
        {
            new GearSlotDef(-1, "R", 0, -0.042f, +0.046f),
            new GearSlotDef( 1, "1", 1, -0.014f, +0.046f),
            new GearSlotDef( 2, "2", 1, -0.014f, -0.046f),
            new GearSlotDef( 3, "3", 2, +0.014f, +0.046f),
            new GearSlotDef( 4, "4", 2, +0.014f, -0.046f),
            new GearSlotDef( 5, "5", 3, +0.042f, +0.046f),
            new GearSlotDef( 6, "6", 3, +0.042f, -0.046f),
        };

        private static readonly float[] ColumnXs = { -0.042f, -0.014f, +0.014f, +0.042f };

        [Header("Transmission Layout")]
        [SerializeField] private ShifterLayout layoutMode = ShifterLayout.LexusDirectShift10Speed;
        [SerializeField] private SelectorMode selectorMode = SelectorMode.Neutral;
        [SerializeField] private int currentGear = 0; // -1 = R, 0 = N/P, 1..10 = Forward

        [Header("Shifter References")]
        [SerializeField] private Transform leverPivot;
        [SerializeField] private Transform knobGrabPoint;
        [SerializeField] private Renderer knobGlowRing;
        [SerializeField] private TMP_Text consoleActiveGearText;
        [SerializeField] private Renderer[] slotLedRenderers;

        [Header("Gamified Holographic Gate & Popup UI")]
        [SerializeField] private Renderer holoGateRenderer;
        [SerializeField] private CanvasGroup holoPopupCanvasGroup;
        [SerializeField] private UnityEngine.UI.Image holoBracketImage;
        [SerializeField] private TMP_Text popupGearBadgeText;
        [SerializeField] private TMP_Text popupModeTitleText;
        [SerializeField] private TMP_Text popupActionGlyphText;
        [SerializeField] private TMP_Text popupHintText;

        [Header("VR Grab Settings")]
        [SerializeField] private float grabRadius = 0.14f;
        [SerializeField] private float maxPitchDeg = 16f;
        [SerializeField] private float maxRollDeg = 12f;
        [SerializeField] private float neutralBandZ = 0.020f;
        [SerializeField] private float engageThresholdZ = 0.022f;
        [SerializeField] private float releaseEngageThresholdZ = 0.016f;
        [SerializeField] private float vrThrowSensitivityX = 1.25f;
        [SerializeField] private float vrThrowSensitivityZ = 1.25f;

        [Header("Meta ISDK Grab Components")]
        [SerializeField] private Grabbable isdkGrabbable;
        [SerializeField] private GrabInteractable isdkGrabInteractable;
        [SerializeField] private HandGrabInteractable isdkHandGrabInteractable;
        [SerializeField] private TouchHandGrabInteractable isdkTouchGrabInteractable;

        [Header("VR Hands")]
        [SerializeField] private Transform leftHandAnchor;
        [SerializeField] private Transform rightHandAnchor;
        [SerializeField] private OVRHand leftOvrHand;
        [SerializeField] private OVRHand rightOvrHand;

        private IGrabbable grabbableRef;
        private bool isGrabbed;
        private bool grabbedByRight = true;
        private bool latestInputAllowed = true;
        private Vector3 grabStartHandLocal;
        private Vector2 grabStartLeverXZ;
        private Vector2 leverXZ;
        private bool manualSeqArmed = true;
        private MaterialPropertyBlock mpb;
        private Material holoBracketMat;
        private float hapticClearTime;
        private float keyFlashUntil;
        private float popupRevealUntil;
        private float currentPopupAlpha = 0.85f;
        private const int DirectLeftGrabId = -1920001;
        private const int DirectRightGrabId = -1920002;

        private bool stickNeutralLatch = true;
        private bool hasStarted;
        private float lexusSeqVisualOffsetZ;
        private VRCarController cachedCar;
        private VRSteeringWheel cachedWheel;
        private bool directGrabActive;
        private bool directGrabIsRight = true;
        private SphereCollider cachedKnobCollider;
        private Transform leftControllerGrabLoc;
        private Transform rightControllerGrabLoc;
        private bool resolvedGrabLocations;

        public ShifterLayout LayoutMode => layoutMode;
        public SelectorMode CurrentSelectorMode => selectorMode;
        public bool IsAutoMode => selectorMode == SelectorMode.DriveAuto;
        public bool IsParked => selectorMode == SelectorMode.Park;
        public bool IsManualMode => selectorMode == SelectorMode.Manual;
        public int MaxForwardGear => layoutMode == ShifterLayout.LexusDirectShift10Speed ? 10 : 6;
        public int CurrentGear => currentGear;
        public float GrabRadius => grabRadius;
        public bool IsGrabbed => isGrabbed || (hasStarted && Application.isPlaying && isdkGrabbable != null && isdkGrabbable.SelectingPointsCount > 0);
        public bool IsLeftHandGrabbing => IsGrabbed && !grabbedByRight;
        public bool IsRightHandGrabbing => IsGrabbed && grabbedByRight;

        public string CurrentGearLabel
        {
            get
            {
                if (layoutMode == ShifterLayout.LexusDirectShift10Speed)
                {
                    switch (selectorMode)
                    {
                        case SelectorMode.Park: return "P";
                        case SelectorMode.Reverse: return "R";
                        case SelectorMode.Neutral: return "N";
                        case SelectorMode.DriveAuto: return "D";
                        case SelectorMode.Manual: return "M" + Mathf.Clamp(currentGear, 1, 10);
                    }
                }
                return currentGear == -1 ? "R" : (currentGear == 0 ? "N" : currentGear.ToString());
            }
        }

        public bool IsHovered => Application.isPlaying && (
            (isdkGrabInteractable != null && isdkGrabInteractable.State == InteractableState.Hover) ||
            (isdkHandGrabInteractable != null && isdkHandGrabInteractable.State == InteractableState.Hover) ||
            (isdkTouchGrabInteractable != null && isdkTouchGrabInteractable.State == InteractableState.Hover));

        public event Action<int> OnGearChanged;
        public event Action<SelectorMode, int> OnSelectorChanged;

        public void Configure(
            Transform pivot,
            Transform grabPoint,
            Renderer glowRing,
            TMP_Text activeText,
            Renderer[] ledRenderers,
            Transform leftAnchor,
            Transform rightAnchor,
            ShifterLayout mode = ShifterLayout.LexusDirectShift10Speed)
        {
            layoutMode = mode;
            leverPivot = pivot;
            knobGrabPoint = grabPoint;
            knobGlowRing = glowRing;
            consoleActiveGearText = activeText;
            slotLedRenderers = ledRenderers;
            leftHandAnchor = leftAnchor;
            rightHandAnchor = rightAnchor;
            AutoResolveISDK();
            WireISDKTransformer();
            SnapVisualToCurrentState(immediate: true, dt: 0f);
            if (hasStarted) UpdateGateVisuals(highlighted: false);
        }

        public void ConfigureISDK(
            Grabbable grabbable,
            GrabInteractable grabInteractable,
            HandGrabInteractable handGrabInteractable,
            TouchHandGrabInteractable touchGrabInteractable = null)
        {
            isdkGrabbable = grabbable;
            isdkGrabInteractable = grabInteractable;
            isdkHandGrabInteractable = handGrabInteractable;
            isdkTouchGrabInteractable = touchGrabInteractable;
            WireISDKTransformer();
            UpdateGateVisuals(highlighted: IsHovered || IsGrabbed);
        }

        private void Awake()
        {
            cachedCar = transform.root.GetComponentInChildren<VRCarController>();
            if (holoBracketImage != null && holoBracketImage.material != null && holoBracketImage.material.HasProperty("_HoloColor"))
            {
                holoBracketMat = new Material(holoBracketImage.material);
                holoBracketImage.material = holoBracketMat;
            }
            mpb = new MaterialPropertyBlock();
            AutoResolveHandAnchors();
            AutoResolveISDK();
            WireISDKTransformer();
            SnapVisualToCurrentState(immediate: true, dt: 0f);
        }

        private void Start()
        {
            hasStarted = true;
            UpdateGateVisuals(highlighted: false);
        }

        public void Initialize(IGrabbable grabbable) => grabbableRef = grabbable;

        public void BeginTransform()
        {
            if (grabbableRef == null || grabbableRef.GrabPoints == null || grabbableRef.GrabPoints.Count == 0)
            {
                isGrabbed = false;
                return;
            }

            Vector3 grabWorld = grabbableRef.GrabPoints[0].position;
            grabbedByRight = DetermineGrabIsRightSide(grabWorld);
            isGrabbed = true;
            manualSeqArmed = true;

            leverXZ = layoutMode == ShifterLayout.LexusDirectShift10Speed
                ? GetLexusRestXZ(selectorMode)
                : GetHSlotPosition(currentGear);
            grabStartHandLocal = transform.InverseTransformPoint(grabWorld);
            grabStartLeverXZ = leverXZ;

            TriggerHaptic(grabbedByRight ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch, 0.18f, 0.045f);
            UpdateGateVisuals(highlighted: true);
        }

        public void UpdateTransform()
        {
            if (grabbableRef == null || grabbableRef.GrabPoints == null || grabbableRef.GrabPoints.Count == 0)
                return;

            isGrabbed = true;
            if (layoutMode == ShifterLayout.LexusDirectShift10Speed)
                TrackGrabbedPositionLexus(grabbableRef.GrabPoints[0].position);
            else
                TrackGrabbedPositionHPattern(grabbableRef.GrabPoints[0].position);

            ApplyLeverRotation(leverXZ);
            UpdateGateVisuals(highlighted: true);
        }

        public void EndTransform()
        {
            isGrabbed = false;

            if (layoutMode == ShifterLayout.HPattern6Speed)
            {
                int finalGear = EvaluateReleaseSnapGear(leverXZ);
                if (finalGear != currentGear)
                {
                    currentGear = finalGear;
                    if (finalGear != 0)
                        TriggerHaptic(grabbedByRight ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch, 0.34f, 0.05f);
                    NotifyStateChanged();
                }
            }
            else
            {
                // Snap back gently into active R-N-D-M detent cleanly
                TriggerHaptic(grabbedByRight ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch, 0.14f, 0.03f);
            }

            UpdateGateVisuals(highlighted: IsHovered);
        }

        private float neutralHoldTimer;

        // --- Public Selection APIs (works seamlessly for Console Buttons, Paddles, Keys & Tests) ---

        public void SelectPark()
        {
            if (layoutMode == ShifterLayout.HPattern6Speed) { SelectNeutral(); return; }
            var gm = Core.EndlessGameManager.Instance;
            if (gm != null && gm.CurrentState == Core.GameState.Playing && cachedCar != null && Mathf.Abs(cachedCar.CurrentSpeedKmh) > 6f)
            {
                // Safety interlock: never jam into Park while moving above walking speed
                return;
            }
            ApplyLexusSelection(SelectorMode.Park, 0);
        }

        public void SelectReverse()
        {
            if (layoutMode == ShifterLayout.HPattern6Speed) { ShiftToGear(-1); return; }
            var car = cachedCar != null ? cachedCar : transform.root.GetComponentInChildren<VRCarController>();
            if (car != null && car.CurrentSpeedKmh > 8f)
            {
                // Safety interlock: never snap into Reverse while driving forward above 8 km/h
                return;
            }
            ApplyLexusSelection(SelectorMode.Reverse, -1);
        }

        public void SelectNeutral()
        {
            if (layoutMode == ShifterLayout.HPattern6Speed) { ShiftToGear(0); return; }
            ApplyLexusSelection(SelectorMode.Neutral, 0);
        }

        public void SelectDriveAuto()
        {
            if (layoutMode == ShifterLayout.HPattern6Speed) { ShiftToGear(Mathf.Max(1, currentGear)); return; }
            int fwd = Mathf.Clamp(currentGear, 1, 10);
            ApplyLexusSelection(SelectorMode.DriveAuto, fwd);
        }

        public void SelectManualGear(int gear)
        {
            gear = Mathf.Clamp(gear, 1, MaxForwardGear);
            if (layoutMode == ShifterLayout.HPattern6Speed)
            {
                ShiftToGear(gear);
                return;
            }
            ApplyLexusSelection(SelectorMode.Manual, gear);
        }

        public void ShiftManualDelta(int delta)
        {
            if (layoutMode == ShifterLayout.HPattern6Speed)
            {
                ShiftToGear(currentGear + delta);
                return;
            }

            if (delta > 0)
            {
                if (selectorMode == SelectorMode.Park || selectorMode == SelectorMode.Neutral)
                {
                    SelectManualGear(1);
                    lexusSeqVisualOffsetZ = +0.025f;
                }
                else if (selectorMode == SelectorMode.Reverse)
                {
                    SelectNeutral();
                }
                else if (selectorMode == SelectorMode.DriveAuto || selectorMode == SelectorMode.Manual)
                {
                    SelectManualGear(Mathf.Clamp(currentGear + 1, 1, MaxForwardGear));
                    lexusSeqVisualOffsetZ = +0.025f;
                }
            }
            else if (delta < 0)
            {
                if (selectorMode == SelectorMode.DriveAuto || selectorMode == SelectorMode.Manual)
                {
                    SelectManualGear(Mathf.Clamp(currentGear - 1, 1, MaxForwardGear));
                    lexusSeqVisualOffsetZ = -0.025f;
                }
                // Deliberately do NOT drop from Neutral straight into Reverse via Q/paddle/thumbstick down
            }
        }

        public void ToggleAutoManual()
        {
            if (layoutMode != ShifterLayout.LexusDirectShift10Speed) return;
            if (selectorMode == SelectorMode.DriveAuto)
                SelectManualGear(Mathf.Clamp(currentGear, 1, 10));
            else
                SelectDriveAuto();
        }

        public void PulsePaddleShift(int delta)
        {
            ShiftManualDelta(delta);
            OVRInput.Controller ctrl = delta >= 0 ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch;
            TriggerHaptic(ctrl, 0.34f, 0.045f);
        }

        /// <summary>Called by VRCarController in DriveAuto mode to reflect current auto gear.</summary>
        public void NotifyAutoDriveGear(int activeAutoGear)
        {
            if (selectorMode == SelectorMode.DriveAuto)
                currentGear = Mathf.Clamp(activeAutoGear, 1, MaxForwardGear);
        }

        public void ShiftToGear(int targetGear)
        {
            targetGear = Mathf.Clamp(targetGear, -1, MaxForwardGear);
            keyFlashUntil = Time.unscaledTime + 0.28f;

            if (layoutMode == ShifterLayout.LexusDirectShift10Speed)
            {
                if (targetGear < 0) { SelectReverse(); return; }
                if (targetGear == 0) { SelectNeutral(); return; }
                SelectManualGear(targetGear);
                return;
            }

            if (targetGear == currentGear)
            {
                UpdateGateVisuals(IsGrabbed || IsHovered);
                return;
            }
            currentGear = targetGear;
            UpdateGateVisuals(IsGrabbed || IsHovered);
            NotifyStateChanged();
        }

        private void ApplyLexusSelection(SelectorMode targetMode, int targetGear)
        {
            keyFlashUntil = Time.unscaledTime + 0.28f;
            if (selectorMode == targetMode && currentGear == targetGear)
            {
                UpdateGateVisuals(IsGrabbed || IsHovered);
                return;
            }
            selectorMode = targetMode;
            currentGear = targetGear;
            UpdateGateVisuals(IsGrabbed || IsHovered);
            NotifyStateChanged();
        }

        private void NotifyStateChanged()
        {
            popupRevealUntil = Time.unscaledTime + 2.8f;
            OnGearChanged?.Invoke(currentGear);
            OnSelectorChanged?.Invoke(selectorMode, currentGear);
        }

        public void UpdateShifter(bool inputAllowed, float dt)
        {
            latestInputAllowed = inputAllowed;

            if (hapticClearTime > 0f && Time.unscaledTime >= hapticClearTime)
            {
                hapticClearTime = 0f;
                OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.LTouch);
                OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.RTouch);
            }

            if (Mathf.Abs(lexusSeqVisualOffsetZ) > 0.0005f)
                lexusSeqVisualOffsetZ = Mathf.MoveTowards(lexusSeqVisualOffsetZ, 0f, dt * 0.14f);

            SetISDKInteractablesEnabled(true);

            if (!inputAllowed)
            {
                ReleaseDirectGrab();
                if (!IsGrabbed)
                    SnapVisualToCurrentState(immediate: false, dt: dt);
                else
                    ApplyLeverRotation(leverXZ);
                UpdateGateVisuals(IsGrabbed || IsHovered);
                return;
            }

            AutoResolveHandAnchors();
            UpdateDirectGripGrab();

            bool grabbed = IsGrabbed;
            if (!grabbed)
            {
                neutralHoldTimer = 0f;
                ProcessKeyboardQuickShift();
                ProcessVRControllerShortcuts();
                SnapVisualToCurrentState(immediate: false, dt: dt);
            }
            else
            {
                ApplyLeverRotation(leverXZ);
            }

            UpdateGateVisuals(grabbed || IsHovered);
        }

        private void SetISDKInteractablesEnabled(bool active)
        {
            if (isdkGrabInteractable != null && isdkGrabInteractable.enabled != active)
                isdkGrabInteractable.enabled = active;
            if (isdkHandGrabInteractable != null && isdkHandGrabInteractable.enabled != active)
                isdkHandGrabInteractable.enabled = active;
            if (isdkTouchGrabInteractable != null && isdkTouchGrabInteractable.enabled != active)
                isdkTouchGrabInteractable.enabled = active;
        }

        // --- Lexus Direct-Shift Gate Tracking (R ↖, N ←, D ↙, M → with M+/M- flicks) ---
        private void TrackGrabbedPositionLexus(Vector3 grabWorldPosition)
        {
            Vector3 handDelta = transform.InverseTransformPoint(grabWorldPosition) - grabStartHandLocal;
            float sensX = Mathf.Max(0.6f, vrThrowSensitivityX);
            float sensZ = Mathf.Max(0.6f, vrThrowSensitivityZ);

            float rawX = grabStartLeverXZ.x + handDelta.x * sensX;
            float rawZ = grabStartLeverXZ.y + handDelta.z * sensZ;

            float clampX = Mathf.Clamp(rawX, -0.036f, +0.028f);
            float clampZ = Mathf.Clamp(rawZ, -0.044f, +0.044f);

            if (!Mathf.Approximately(rawX, clampX)) grabStartHandLocal.x += (rawX - clampX) / sensX;
            if (!Mathf.Approximately(rawZ, clampZ)) grabStartHandLocal.z += (rawZ - clampZ) / sensZ;

            // Smooth rail snap: right side (X >= +0.004) = Manual sequential M rail; left side = R / N / D rail
            bool onManualRail = selectorMode == SelectorMode.Manual
                ? clampX >= -0.010f
                : clampX >= +0.004f;

            if (onManualRail)
            {
                leverXZ = new Vector2(+0.022f, clampZ);
                if (selectorMode != SelectorMode.Manual)
                {
                    SelectManualGear(Mathf.Clamp(currentGear, 1, MaxForwardGear));
                    manualSeqArmed = true;
                    TriggerHaptic(grabbedByRight ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch, 0.36f, 0.055f);
                }
                else
                {
                    if (manualSeqArmed && clampZ >= +0.019f)
                    {
                        manualSeqArmed = false;
                        ShiftManualDelta(+1);
                        TriggerHaptic(grabbedByRight ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch, 0.42f, 0.05f);
                    }
                    else if (manualSeqArmed && clampZ <= -0.019f)
                    {
                        manualSeqArmed = false;
                        ShiftManualDelta(-1);
                        TriggerHaptic(grabbedByRight ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch, 0.38f, 0.05f);
                    }
                    else if (!manualSeqArmed && Mathf.Abs(clampZ) <= 0.010f)
                    {
                        manualSeqArmed = true;
                    }
                }
            }
            else
            {
                leverXZ = new Vector2(Mathf.Clamp(clampX, -0.036f, +0.002f), clampZ);
                if (clampZ >= +0.028f && selectorMode != SelectorMode.Reverse)
                {
                    SelectReverse();
                    if (selectorMode == SelectorMode.Reverse)
                        TriggerHaptic(grabbedByRight ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch, 0.38f, 0.05f);
                }
                else if (clampZ <= -0.019f && selectorMode != SelectorMode.DriveAuto)
                {
                    SelectDriveAuto();
                    TriggerHaptic(grabbedByRight ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch, 0.38f, 0.05f);
                }
                else if (Mathf.Abs(clampZ) <= 0.008f && (selectorMode == SelectorMode.Manual || selectorMode == SelectorMode.Reverse || selectorMode == SelectorMode.DriveAuto))
                {
                    // Allow Neutral on deliberate center-left cross; when driving fast (>12 km/h), require holding detent 0.25s so accidental brush never cuts power
                    bool highSpeed = cachedCar != null && Mathf.Abs(cachedCar.CurrentSpeedKmh) > 12f;
                    if (selectorMode != SelectorMode.Neutral && clampX < -0.013f)
                    {
                        if (highSpeed)
                        {
                            neutralHoldTimer += Time.deltaTime;
                            if (neutralHoldTimer >= 0.25f)
                            {
                                neutralHoldTimer = 0f;
                                SelectNeutral();
                                TriggerHaptic(grabbedByRight ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch, 0.20f, 0.035f);
                            }
                        }
                        else
                        {
                            SelectNeutral();
                            TriggerHaptic(grabbedByRight ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch, 0.20f, 0.035f);
                        }
                    }
                    else
                    {
                        neutralHoldTimer = 0f;
                    }
                }
                else
                {
                    neutralHoldTimer = 0f;
                }
            }
        }

        // --- Legacy H-Pattern Tracking ---
        private void TrackGrabbedPositionHPattern(Vector3 grabWorldPosition)
        {
            Vector3 handDelta = transform.InverseTransformPoint(grabWorldPosition) - grabStartHandLocal;
            float sensX = Mathf.Max(0.5f, vrThrowSensitivityX);
            float sensZ = Mathf.Max(0.5f, vrThrowSensitivityZ);

            float rawX = grabStartLeverXZ.x + handDelta.x * sensX;
            float rawZ = grabStartLeverXZ.y + handDelta.z * sensZ;

            float clampX = Mathf.Clamp(rawX, ColumnXs[0], ColumnXs[3]);
            float clampZ = Mathf.Clamp(rawZ, -0.048f, +0.048f);

            if (!Mathf.Approximately(rawX, clampX)) grabStartHandLocal.x += (rawX - clampX) / sensX;
            if (!Mathf.Approximately(rawZ, clampZ)) grabStartHandLocal.z += (rawZ - clampZ) / sensZ;

            int desiredCol = FindNearestColumn(clampX);
            int curCol = FindNearestColumn(leverXZ.x);
            float curColX = ColumnXs[curCol];
            int activeCol = desiredCol;

            bool inNeutralZone = Mathf.Abs(clampZ) <= neutralBandZ;
            bool crossedCenter = (leverXZ.y * clampZ) < -0.00005f;
            bool wantsColumnChange = desiredCol != curCol && Mathf.Abs(clampX - curColX) > 0.017f;

            if (inNeutralZone || crossedCenter)
            {
                activeCol = desiredCol;
                if (activeCol == 0 && clampZ < -0.004f) clampZ = -0.004f;
                leverXZ = new Vector2(clampX, clampZ);
            }
            else if (wantsColumnChange && Mathf.Abs(clampZ) < 0.038f)
            {
                activeCol = desiredCol;
                float crossZ = Mathf.MoveTowards(leverXZ.y, 0f, 0.022f);
                leverXZ = new Vector2(clampX, crossZ);
            }
            else
            {
                activeCol = (Mathf.Abs(leverXZ.y) > 0.030f && Mathf.Abs(clampZ) > 0.030f && !wantsColumnChange) ? curCol : desiredCol;
                float railX = ColumnXs[activeCol];
                if (activeCol == 0 && clampZ < 0f) clampZ = 0f;
                leverXZ = new Vector2(railX, clampZ);
            }

            int detectedGear = EvaluateGateGear(activeCol, leverXZ.y);
            if (detectedGear != currentGear)
            {
                currentGear = detectedGear;
                float strength = detectedGear == 0 ? 0.16f : 0.40f;
                TriggerHaptic(grabbedByRight ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch, strength, 0.055f);
                NotifyStateChanged();
            }
        }

        private int EvaluateGateGear(int colIdx, float zPos)
        {
            if (Mathf.Abs(zPos) < neutralBandZ * 0.85f) return 0;
            if (Mathf.Abs(zPos) < engageThresholdZ) return currentGear;
            return FindSlotGear(colIdx, isFront: zPos > 0f, fallback: currentGear);
        }

        private int EvaluateReleaseSnapGear(Vector2 xz)
        {
            if (Mathf.Abs(xz.y) < releaseEngageThresholdZ) return 0;
            int colIdx = FindNearestColumn(xz.x);
            return FindSlotGear(colIdx, isFront: xz.y > 0f, fallback: 0);
        }

        private static int FindSlotGear(int colIdx, bool isFront, int fallback)
        {
            for (int i = 0; i < HSlots.Length; i++)
            {
                if (HSlots[i].col == colIdx && (HSlots[i].localZ > 0f) == isFront)
                    return HSlots[i].gear;
            }
            return fallback;
        }

        private static int FindNearestColumn(float x)
        {
            int bestIdx = 1;
            float bestDist = float.MaxValue;
            for (int i = 0; i < ColumnXs.Length; i++)
            {
                float d = Mathf.Abs(x - ColumnXs[i]);
                if (d < bestDist) { bestDist = d; bestIdx = i; }
            }
            return bestIdx;
        }

        private static Vector2 GetHSlotPosition(int gear)
        {
            if (gear == 0) return Vector2.zero;
            for (int i = 0; i < HSlots.Length; i++)
                if (HSlots[i].gear == gear) return new Vector2(HSlots[i].localX, HSlots[i].localZ);
            return Vector2.zero;
        }

        private static Vector2 GetLexusRestXZ(SelectorMode mode)
        {
            switch (mode)
            {
                case SelectorMode.Reverse: return new Vector2(-0.026f, +0.032f);
                case SelectorMode.Neutral: return new Vector2(-0.020f, 0f);
                case SelectorMode.DriveAuto: return new Vector2(-0.026f, -0.032f);
                case SelectorMode.Manual: return new Vector2(+0.022f, 0f);
                case SelectorMode.Park: return new Vector2(0f, 0f);
                default: return Vector2.zero;
            }
        }

        private void SnapVisualToCurrentState(bool immediate, float dt)
        {
            Vector2 target = layoutMode == ShifterLayout.LexusDirectShift10Speed
                ? GetLexusRestXZ(selectorMode) + new Vector2(0f, lexusSeqVisualOffsetZ)
                : GetHSlotPosition(currentGear);
            leverXZ = (immediate || dt <= 0f) ? target : Vector2.Lerp(leverXZ, target, dt * 18f);
            ApplyLeverRotation(leverXZ);
        }

        private void ApplyLeverRotation(Vector2 xz)
        {
            if (leverPivot == null) return;
            float pitch = (xz.y / 0.044f) * maxPitchDeg;
            float roll = -(xz.x / 0.036f) * maxRollDeg;
            leverPivot.localRotation = Quaternion.Euler(pitch, 0f, roll);
        }

        private void UpdateGateVisuals(bool highlighted)
        {
            if (consoleActiveGearText != null)
            {
                consoleActiveGearText.text = CurrentGearLabel;
                consoleActiveGearText.color = selectorMode == SelectorMode.Reverse
                    ? new Color(1f, 0.38f, 0.28f, 1f)
                    : (selectorMode == SelectorMode.DriveAuto
                        ? new Color(0.32f, 0.96f, 0.72f, 1f)
                        : (selectorMode == SelectorMode.Neutral || selectorMode == SelectorMode.Park
                            ? new Color(0.55f, 0.92f, 1f, 1f)
                            : new Color(1f, 0.78f, 0.26f, 1f)));
            }

            UpdateHoloGateAndPopup(highlighted);

            if (knobGlowRing != null)
            {
                if (mpb == null) mpb = new MaterialPropertyBlock();
                bool keyFlashing = Time.unscaledTime < keyFlashUntil;
                Color glowCol = IsGrabbed
                    ? new Color(1.0f, 0.76f, 0.22f, 1f)
                    : ((highlighted || keyFlashing)
                        ? new Color(0.32f, 0.95f, 1.0f, 1f)
                        : (selectorMode == SelectorMode.Manual
                            ? new Color(1.0f, 0.66f, 0.18f, 1f)
                            : (selectorMode == SelectorMode.DriveAuto
                                ? new Color(0.28f, 0.92f, 0.68f, 1f)
                                : new Color(0.25f, 0.70f, 0.85f, 1f))));
                mpb.SetColor("_BaseColor", glowCol);
                mpb.SetColor("_EmissionColor", glowCol * (IsGrabbed ? 3.2f : ((highlighted || keyFlashing) ? 2.6f : 1.3f)));
                knobGlowRing.SetPropertyBlock(mpb);
            }

            if (slotLedRenderers != null && slotLedRenderers.Length > 0)
            {
                if (mpb == null) mpb = new MaterialPropertyBlock();
                if (layoutMode == ShifterLayout.LexusDirectShift10Speed)
                {
                    // [0]=P, [1]=R, [2]=N, [3]=D, [4]=M
                    int activeIdx = selectorMode == SelectorMode.Park ? 0
                        : (selectorMode == SelectorMode.Reverse ? 1
                        : (selectorMode == SelectorMode.Neutral ? 2
                        : (selectorMode == SelectorMode.DriveAuto ? 3 : 4)));

                    Color[] modeColors =
                    {
                        new Color(0.85f, 0.95f, 1.0f, 1f),
                        new Color(1.0f, 0.30f, 0.24f, 1f),
                        new Color(0.32f, 0.92f, 1.0f, 1f),
                        new Color(0.28f, 0.96f, 0.68f, 1f),
                        new Color(1.0f, 0.68f, 0.18f, 1f),
                    };

                    for (int i = 0; i < slotLedRenderers.Length && i < 5; i++)
                    {
                        var led = slotLedRenderers[i];
                        if (led == null) continue;
                        bool on = i == activeIdx;
                        Color c = on ? modeColors[i] : new Color(0.14f, 0.24f, 0.32f, 1f);
                        mpb.SetColor("_BaseColor", c);
                        mpb.SetColor("_EmissionColor", c * (on ? 2.8f : 0.35f));
                        led.SetPropertyBlock(mpb);
                    }
                }
                else
                {
                    for (int i = 0; i < slotLedRenderers.Length && i < HSlots.Length; i++)
                    {
                        var led = slotLedRenderers[i];
                        if (led == null) continue;
                        bool active = HSlots[i].gear == currentGear;
                        Color ledCol = active
                            ? (HSlots[i].gear == -1 ? new Color(1f, 0.30f, 0.22f, 1f) : new Color(1f, 0.76f, 0.22f, 1f))
                            : new Color(0.14f, 0.26f, 0.34f, 1f);
                        mpb.SetColor("_BaseColor", ledCol);
                        mpb.SetColor("_EmissionColor", ledCol * (active ? 2.5f : 0.35f));
                        led.SetPropertyBlock(mpb);
                    }
                }
            }
        }

        private void UpdateHoloGateAndPopup(bool highlighted)
        {
            Color modeCol = selectorMode == SelectorMode.Reverse
                ? new Color(1.0f, 0.32f, 0.24f, 1f)
                : (selectorMode == SelectorMode.DriveAuto
                    ? new Color(0.24f, 0.96f, 0.68f, 1f)
                    : (selectorMode == SelectorMode.Manual
                        ? new Color(1.0f, 0.68f, 0.16f, 1f)
                        : new Color(0.24f, 0.88f, 1.0f, 1f)));

            if (holoGateRenderer != null)
            {
                if (mpb == null) mpb = new MaterialPropertyBlock();
                int modeIdx = selectorMode == SelectorMode.Park ? 0
                    : (selectorMode == SelectorMode.Reverse ? 1
                    : (selectorMode == SelectorMode.Neutral ? 2
                    : (selectorMode == SelectorMode.DriveAuto ? 3 : 4)));
                holoGateRenderer.GetPropertyBlock(mpb);
                mpb.SetFloat("_ActiveMode", modeIdx);
                mpb.SetColor("_ActiveColor", modeCol);
                mpb.SetFloat("_HighlightBoost", IsGrabbed ? 1.85f : (highlighted ? 1.50f : 1.05f));
                mpb.SetFloat("_Pulse", Time.unscaledTime);
                holoGateRenderer.SetPropertyBlock(mpb);
            }

            if (holoPopupCanvasGroup != null)
            {
                bool activeFocus = IsGrabbed || highlighted || Time.unscaledTime < popupRevealUntil || selectorMode == SelectorMode.Neutral || selectorMode == SelectorMode.Park;
                float targetAlpha = activeFocus ? 1.0f : 0.28f;
                currentPopupAlpha = Mathf.MoveTowards(currentPopupAlpha, targetAlpha, Time.unscaledDeltaTime * 5.0f);
                holoPopupCanvasGroup.alpha = currentPopupAlpha;

                var cam = Camera.main;
                if (cam != null)
                {
                    Vector3 toCam = cam.transform.position - holoPopupCanvasGroup.transform.position;
                    if (toCam.sqrMagnitude > 0.001f)
                        holoPopupCanvasGroup.transform.rotation = Quaternion.LookRotation(-toCam.normalized, Vector3.up);
                }
            }

            if (holoBracketMat != null)
            {
                holoBracketMat.SetColor("_HoloColor", modeCol);
                holoBracketMat.SetFloat("_Pulse", Time.unscaledTime);
            }

            if (popupGearBadgeText != null)
            {
                popupGearBadgeText.text = CurrentGearLabel;
                popupGearBadgeText.color = modeCol;
            }

            if (popupModeTitleText != null)
            {
                int g = Mathf.Clamp(currentGear, 1, 10);
                string ord = g == 1 ? "1ST" : (g == 2 ? "2ND" : (g == 3 ? "3RD" : $"{g}TH"));
                popupModeTitleText.text = selectorMode switch
                {
                    SelectorMode.Park => "PARK  •  LOCKED",
                    SelectorMode.Reverse => "REVERSE",
                    SelectorMode.Neutral => "NEUTRAL",
                    SelectorMode.DriveAuto => "DRIVE  •  AUTO",
                    SelectorMode.Manual => $"MANUAL {ord}",
                    _ => "NEUTRAL"
                };
            }

            if (popupActionGlyphText != null)
            {
                popupActionGlyphText.text = selectorMode switch
                {
                    SelectorMode.Park or SelectorMode.Neutral => "D",
                    SelectorMode.Reverse => "R",
                    SelectorMode.DriveAuto => "M",
                    SelectorMode.Manual => "+",
                    _ => "+"
                };
                popupActionGlyphText.color = modeCol;
            }

            if (popupHintText != null)
            {
                popupHintText.text = selectorMode switch
                {
                    SelectorMode.Park or SelectorMode.Neutral => "GEAR: NEUTRAL\n<color=#FFB238>BACK-LEFT: DRIVE</color>",
                    SelectorMode.Reverse => "GEAR: REVERSE\n<color=#FFB238>BACK-LEFT: DRIVE</color>",
                    SelectorMode.DriveAuto => "GEAR: DRIVE\n<color=#FFB238>RIGHT: MANUAL</color>",
                    SelectorMode.Manual => $"GEAR: M{Mathf.Clamp(currentGear, 1, 10)}\n<color=#FFB238>SPORT ENGAGED</color>",
                    _ => ""
                };
            }
        }

        private bool DetermineGrabIsRightSide(Vector3 grabWorld)
        {
            if (HasSelectingSide(isdkGrabInteractable, out bool right) ||
                HasSelectingSide(isdkHandGrabInteractable, out right) ||
                HasSelectingSide(isdkTouchGrabInteractable, out right))
                return right;

            if (directGrabActive)
                return directGrabIsRight;

            if (leftHandAnchor != null && rightHandAnchor != null)
                return (grabWorld - rightHandAnchor.position).sqrMagnitude <= (grabWorld - leftHandAnchor.position).sqrMagnitude;

            return true;
        }

        private static bool HasSelectingSide(IInteractableView view, out bool isRight)
        {
            isRight = true;
            if (view == null) return false;
            foreach (var iv in view.SelectingInteractorViews)
            {
                var mb = iv as MonoBehaviour;
                if (mb == null) continue;
                Transform cur = mb.transform;
                while (cur != null)
                {
                    if (cur.name.IndexOf("Right", StringComparison.OrdinalIgnoreCase) >= 0) { isRight = true; return true; }
                    if (cur.name.IndexOf("Left", StringComparison.OrdinalIgnoreCase) >= 0) { isRight = false; return true; }
                    cur = cur.parent;
                }
            }
            return false;
        }

        private void ProcessVRControllerShortcuts()
        {
            if (IsGrabbed) return;

            // Right Thumbstick up/down = sequential gear shift; push left = toggle Auto D / Manual M
            Vector2 rightStick = OVRInput.Get(OVRInput.RawAxis2D.RThumbstick, OVRInput.Controller.Touch);
            if (rightStick.sqrMagnitude <= 0.0025f)
                rightStick = OVRInput.Get(OVRInput.RawAxis2D.RThumbstick, OVRInput.Controller.RTouch);
            if (rightStick.sqrMagnitude <= 0.0025f)
            {
                var rightDev = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.RightHand);
                if (rightDev.isValid &&
                    (rightDev.characteristics & UnityEngine.XR.InputDeviceCharacteristics.Controller) != 0)
                    rightDev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primary2DAxis, out rightStick);
            }

            if (stickNeutralLatch)
            {
                // Right thumbstick up/down shifts ONLY in Manual mode so pressing nearby A/B Nitro never bumps DriveAuto out of D
                if (selectorMode == SelectorMode.Manual && rightStick.y >= 0.85f && Mathf.Abs(rightStick.x) < 0.45f)
                {
                    stickNeutralLatch = false;
                    ShiftManualDelta(+1);
                    TriggerHaptic(OVRInput.Controller.RTouch, 0.35f, 0.05f);
                }
                else if (selectorMode == SelectorMode.Manual && rightStick.y <= -0.85f && Mathf.Abs(rightStick.x) < 0.45f)
                {
                    stickNeutralLatch = false;
                    ShiftManualDelta(-1);
                    TriggerHaptic(OVRInput.Controller.RTouch, 0.35f, 0.05f);
                }
                else if (rightStick.x <= -0.92f && Mathf.Abs(rightStick.y) < 0.28f && layoutMode == ShifterLayout.LexusDirectShift10Speed)
                {
                    stickNeutralLatch = false;
                    ToggleAutoManual();
                    TriggerHaptic(OVRInput.Controller.RTouch, 0.32f, 0.05f);
                }
            }
            else if (rightStick.magnitude < 0.28f)
            {
                stickNeutralLatch = true;
            }

            // Left Controller X / Y = Lexus Steering Paddle Shifter Down / Up
            if (OVRInput.GetDown(OVRInput.RawButton.X, OVRInput.Controller.Touch) ||
                OVRInput.GetDown(OVRInput.RawButton.X, OVRInput.Controller.LTouch))
                PulsePaddleShift(-1);
            if (OVRInput.GetDown(OVRInput.RawButton.Y, OVRInput.Controller.Touch) ||
                OVRInput.GetDown(OVRInput.RawButton.Y, OVRInput.Controller.LTouch))
                PulsePaddleShift(+1);
        }

        private void ProcessKeyboardQuickShift()
        {
#if ENABLE_INPUT_SYSTEM
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null) return;

            if (kb.eKey.wasPressedThisFrame || kb.rightBracketKey.wasPressedThisFrame) ShiftManualDelta(+1);
            else if (kb.qKey.wasPressedThisFrame || kb.leftBracketKey.wasPressedThisFrame) ShiftManualDelta(-1);
            else if (kb.tKey.wasPressedThisFrame || kb.tabKey.wasPressedThisFrame) SelectDriveAuto();
            else if (kb.pKey.wasPressedThisFrame) SelectPark();
            else if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame) SelectManualGear(1);
            else if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame) SelectManualGear(2);
            else if (kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame) SelectManualGear(3);
            else if (kb.digit4Key.wasPressedThisFrame || kb.numpad4Key.wasPressedThisFrame) SelectManualGear(4);
            else if (kb.digit5Key.wasPressedThisFrame || kb.numpad5Key.wasPressedThisFrame) SelectManualGear(5);
            else if (kb.digit6Key.wasPressedThisFrame || kb.numpad6Key.wasPressedThisFrame) SelectManualGear(6);
            else if (kb.digit7Key.wasPressedThisFrame || kb.numpad7Key.wasPressedThisFrame) SelectManualGear(7);
            else if (kb.digit8Key.wasPressedThisFrame || kb.numpad8Key.wasPressedThisFrame) SelectManualGear(8);
            else if (kb.digit9Key.wasPressedThisFrame || kb.numpad9Key.wasPressedThisFrame) SelectManualGear(9);
            else if (kb.digit0Key.wasPressedThisFrame || kb.numpad0Key.wasPressedThisFrame || kb.nKey.wasPressedThisFrame) SelectNeutral();
            else if (kb.rKey.wasPressedThisFrame) SelectReverse();
#endif
        }

        private void AutoResolveHandAnchors()
        {
            var root = transform.root;
            if (leftHandAnchor == null) leftHandAnchor = root.Find("Player/TrackingSpace/LeftHandAnchor");
            if (rightHandAnchor == null) rightHandAnchor = root.Find("Player/TrackingSpace/RightHandAnchor");
            if (leftOvrHand == null)
            {
                var t = root.Find("Player/TrackingSpace/[BuildingBlock] Hand Tracking left");
                if (t != null) leftOvrHand = t.GetComponent<OVRHand>();
            }
            if (rightOvrHand == null)
            {
                var t = root.Find("Player/TrackingSpace/[BuildingBlock] Hand Tracking right");
                if (t != null) rightOvrHand = t.GetComponent<OVRHand>();
            }
            VRSteeringWheel.ResolveControllerGrabLocations(root, ref leftControllerGrabLoc, ref rightControllerGrabLoc, ref resolvedGrabLocations);
        }

        private void UpdateDirectGripGrab()
        {
            if (isdkGrabbable == null) return;

            bool isdkSelected =
                HasSelectingSide(isdkGrabInteractable, out _) ||
                HasSelectingSide(isdkHandGrabInteractable, out _) ||
                HasSelectingSide(isdkTouchGrabInteractable, out _);

            if (isdkSelected)
            {
                ReleaseDirectGrab();
                return;
            }

            if (cachedWheel == null && transform.root != null)
                cachedWheel = transform.root.GetComponentInChildren<VRSteeringWheel>(true);

            Transform targetPt = knobGrabPoint != null ? knobGrabPoint : (leverPivot != null ? leverPivot : transform);
            if (cachedKnobCollider == null && knobGrabPoint != null)
                cachedKnobCollider = knobGrabPoint.GetComponent<SphereCollider>();

            float knobSurface = cachedKnobCollider != null
                ? cachedKnobCollider.radius * Mathf.Max(knobGrabPoint.lossyScale.x, Mathf.Max(knobGrabPoint.lossyScale.y, knobGrabPoint.lossyScale.z))
                : 0.08f;

            if (directGrabActive)
            {
                bool isLeft = !directGrabIsRight;
                Transform anchor = isLeft ? leftHandAnchor : rightHandAnchor;
                Transform grabLoc = isLeft ? leftControllerGrabLoc : rightControllerGrabLoc;
                float grip = VRSteeringWheel.ReadControllerGripValue(isLeft);

                if (anchor == null)
                {
                    ReleaseDirectGrab();
                    return;
                }

                float dist = Vector3.Distance(anchor.position, targetPt.position);
                if (grabLoc != null)
                    dist = Mathf.Min(dist, Vector3.Distance(grabLoc.position, targetPt.position));

                if (grip < 0.35f || dist > 0.50f)
                {
                    ReleaseDirectGrab();
                }
                else
                {
                    int pid = isLeft ? DirectLeftGrabId : DirectRightGrabId;
                    isdkGrabbable.ProcessPointerEvent(new PointerEvent(pid, PointerEventType.Move, new Pose(anchor.position, anchor.rotation), null));
                }
                return;
            }

            // Try Right hand first (center console shifter), then Left hand.
            if (TryStartDirectSideGrab(false, targetPt.position, knobSurface)) return;
            TryStartDirectSideGrab(true, targetPt.position, knobSurface);
        }

        private bool TryStartDirectSideGrab(bool isLeft, Vector3 knobWorld, float knobSurface)
        {
            if (cachedWheel != null && (isLeft ? cachedWheel.IsLeftHandGrabbing : cachedWheel.IsRightHandGrabbing))
                return false;

            Transform anchor = isLeft ? leftHandAnchor : rightHandAnchor;
            if (anchor == null) return false;

            float grip = VRSteeringWheel.ReadControllerGripValue(isLeft);
            if (grip < 0.60f) return false;

            Transform grabLoc = isLeft ? leftControllerGrabLoc : rightControllerGrabLoc;
            float dist = Vector3.Distance(anchor.position, knobWorld);
            if (grabLoc != null)
                dist = Mathf.Min(dist, Vector3.Distance(grabLoc.position, knobWorld));

            if (dist > knobSurface + 0.085f) return false;

            directGrabActive = true;
            directGrabIsRight = !isLeft;
            int pid = isLeft ? DirectLeftGrabId : DirectRightGrabId;
            VRSteeringWheel.SendDirectPointerHoverSelect(isdkGrabbable, pid, new Pose(anchor.position, anchor.rotation));
            return true;
        }

        private void ReleaseDirectGrab()
        {
            if (!directGrabActive || isdkGrabbable == null)
            {
                directGrabActive = false;
                return;
            }

            bool isLeft = !directGrabIsRight;
            Transform anchor = isLeft ? leftHandAnchor : rightHandAnchor;
            Pose pose = anchor != null ? new Pose(anchor.position, anchor.rotation) : Pose.identity;
            int pid = isLeft ? DirectLeftGrabId : DirectRightGrabId;
            VRSteeringWheel.SendDirectPointerRelease(isdkGrabbable, pid, pose);
            directGrabActive = false;
        }

        private void OnDisable()
        {
            ReleaseDirectGrab();
        }

        private void AutoResolveISDK()
        {
            Transform searchRoot = knobGrabPoint != null ? knobGrabPoint : transform;
            if (isdkGrabbable == null) isdkGrabbable = searchRoot.GetComponent<Grabbable>();
            if (isdkGrabInteractable == null) isdkGrabInteractable = searchRoot.GetComponent<GrabInteractable>();
            if (isdkHandGrabInteractable == null) isdkHandGrabInteractable = searchRoot.GetComponent<HandGrabInteractable>();
            if (isdkTouchGrabInteractable == null) isdkTouchGrabInteractable = searchRoot.GetComponent<TouchHandGrabInteractable>();
        }

        private void WireISDKTransformer()
        {
            if (isdkGrabbable == null) return;
            isdkGrabbable.InjectOptionalOneGrabTransformer(this);
        }

        private void TriggerHaptic(OVRInput.Controller ctrl, float strength, float duration)
        {
            OVRInput.SetControllerVibration(0.6f, strength, ctrl);
            hapticClearTime = Time.unscaledTime + duration;
        }
    }
}
