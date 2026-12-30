using System;
using UnityEngine;
using UnityEngine.XR;
using Oculus.Interaction;
using EndlessCarDriving.Core;
using EndlessCarDriving.UI;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// 4-Wheel Lexus LC 500 5.0L NA V8 VR Car Controller integrating realistic WheelCollider
    /// suspension/grip, Direct-Shift 10-speed Auto (D) + Manual (M1..M10) + P/R/N transmission,
    /// Right Trigger gas (requires grabbing steering wheel), Left Trigger brakes, Right Controller A/B Nitrous,
    /// VR steering wheel grab control, and live cluster + HUD telemetry.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class VRCarController : MonoBehaviour, IVehicleTelemetry
    {
        // Lexus LC 500 Direct-Shift 10-speed ratios indexed by gear + 1: [-1:R, 0:N/P, 1..10:Forward]
        private static readonly float[] GearRatios10 =
        {
            -3.52f, 0f,
            4.85f, 3.24f, 2.38f, 1.88f, 1.56f, 1.35f, 1.21f, 1.13f, 1.07f, 1.02f
        };
        private static readonly float[] GearMaxSpeedKmh10 =
        {
            58f, 0f,
            72f, 108f, 146f, 186f, 224f, 258f, 282f, 300f, 314f, 328f
        };

        // Legacy 6-speed fallback ratios
        private static readonly float[] GearRatios6 = { -3.40f, 0f, 3.82f, 2.36f, 1.68f, 1.28f, 1.00f, 0.82f };
        private static readonly float[] GearMaxSpeedKmh6 = { 52f, 0f, 62f, 102f, 148f, 198f, 248f, 295f };

        [Header("Core Components")]
        [SerializeField] private Rigidbody carRb;
        [SerializeField] private VRSteeringWheel steeringWheel;
        [SerializeField] private VRGearShifter gearShifter;

        [Header("4-Wheel Colliders")]
        [SerializeField] private WheelCollider wheelFL;
        [SerializeField] private WheelCollider wheelFR;
        [SerializeField] private WheelCollider wheelRL;
        [SerializeField] private WheelCollider wheelRR;

        [Header("Visual Wheels & Calipers (Non-Reparented Rigid Transforms)")]
        [SerializeField] private Transform[] visualWheels = new Transform[4];
        [SerializeField] private Transform[] visualCalipers = new Transform[4];

        [Header("LC 500 5.0L V8 Dynamics")]
        [SerializeField] private float peakEngineTorqueNm = 560f;
        [SerializeField] private float finalDriveRatio = 3.20f;
        [SerializeField] private float maxBrakeTorqueNm = 4800f;
        [SerializeField] private float maxFrontSteerAngle = 33f;
        [SerializeField] private float antiRollStiffness = 8600f;
        [SerializeField] private float downforcePerMs = 26f;
        [SerializeField] private float idleRpm = 720f;
        [SerializeField] private float redlineRpm = 7300f;

        [Header("Nitrous Oxide (NOS)")]
        [SerializeField] private float nitroTorqueMult = 1.50f;
        [SerializeField] private float nitroForwardForceN = 4800f;
        [SerializeField] private float nitroDrainPerSec = 0.28f;
        [SerializeField] private float nitroRechargePerSec = 0.11f;

        private EndlessGameManager gm;
        private HorizonSpatialStartUI cockpitUI;
        private Vector3 startPosition;
        private Quaternion startRotation;
        private Vector3[] wheelRestCarPos = new Vector3[4];
        private Vector3[] caliperRestCarPos = new Vector3[4];
        private Quaternion[] wheelRestCarRot = new Quaternion[4];
        private Quaternion[] caliperRestCarRot = new Quaternion[4];
        private float[] wheelRestCenterY = new float[4];
        private float[] wheelSpinAngles = new float[4];
        private bool visualsCached;

        private float currentRpm = 720f;
        private float currentThrottle;
        private float launchThrottleSmoothed;
        private float nitroNormalized = 1f;
        private bool nitroActive;
        private int activeForwardGear = 1;
        private int prevEffectiveGear;
        private float autoShiftCooldownUntil;
        private float shiftCutUntil;
        private float downshiftBlipBoost;
        private GameState lastKnownState = GameState.Menu;
        private RayInteractor[] rigRayInteractors;
        private bool[] rigRayIsLeft;
        private SeatControl seatControl;
        private ControllerSelector[] rigRaySelectors;
        private GameObject[] rigRayVisuals;
        private bool leftRaysActive = true;
        private bool rightRaysActive = true;
        private bool attemptedThrottleWithoutWheel;
        private GameObject[] ctrlFolderSides = new GameObject[2];
        private GameObject[] ctrlNoHandSides = new GameObject[2];
        private GameObject[] ctrlHandSides = new GameObject[2];
        private ActiveStateTracker[] ctrlNoHandTrackers = new ActiveStateTracker[2];
        private ActiveStateTracker[] ctrlHandTrackers = new ActiveStateTracker[2];

        // Optional script-driven test input overrides for deterministic Play Mode physics verification
        private bool manualGears;
        private int runNumber;
        private const float CoolDownBrakeShare = 0.2f;
        private bool overrideInputsActive;
        private float overrideThrottle;
        private float overrideBrake;
        private bool overrideNitro;

        private float currentBrakePressure;
        private float smoothedFrontSteerAngle;
        private float driftIntensity;
        private float currentTireSlip;
        private float currentDriftAngleDeg;
        private bool isDrifting;
        private float nextSkidHapticTime;
        private float brakeHapticClearTime;
        private float skidHapticClearTime;
        private int skidHapticHandsMask;
        private TyreMarks tyreMarks;

        // Hard braking locks the rear tyres (REAL and DRIFT): they stop turning, slide, and the tail steps out a little.
        // The front tyres keep their ABS, so the car can still be steered.
        private const float RearLockPedalFrom = 0.60f, RearLockPedalFull = 0.86f;
        private const float SlidingGrip = 0.62f;         // a locked tyre on dry asphalt holds about 0.8 of its load
        private const float RollingGrip = 1.85f;
        private const float SkidYawPull = 2500f, SkidYawDamping = 34000f;
        private const float BrakingFrontGrip = 1.15f;    // tyres at the braking limit have less left for turning
        private const float Wheelbase = 2.87f;
        private const float SkidAngleReal = 7f, SkidAngleDrift = 13f; // degrees the tail steps out to
        private float rearLock;
        private float skidSide;
        private float lastSkidSide = 1f;
        private float skidTime, skidHeading, skidSize;

        private bool prevLeftXHeld;
        private float nextAllowedPauseToggleTime = -10f;

        /// <summary>What a race does with the car: hold it on the grid with a free throttle, or bring it to a stop after the finish.</summary>
        public enum RaceHold { None, Grid, CoolDown }

        public RaceHold Hold { get; set; }
        public Vector3 StartPosition => startPosition;
        public float CurrentSpeedKmh { get; private set; }
        public float CurrentRpm => currentRpm;
        public float CurrentThrottle => currentThrottle;
        public float NitroNormalized => nitroNormalized;
        public bool IsNitroActive => nitroActive;
        public float NitroTorqueMult => nitroTorqueMult;
        public float NitroDrainPerSec => nitroDrainPerSec;
        public float TireSlipNormalized => currentTireSlip;
        public float DriftAngleDegrees => currentDriftAngleDeg;
        public bool IsDrifting => isDrifting;
        public float CurrentBrakePressure => currentBrakePressure;
        public int CurrentGear => gearShifter != null ? gearShifter.CurrentGear : 0;
        public int EffectiveForwardGear => prevEffectiveGear;

        public string GetDetailedGearLabel()
        {
            if (gearShifter == null) return $"D{activeForwardGear} (DRIVE AUTO {FormatOrdinal(activeForwardGear)})";
            switch (gearShifter.CurrentSelectorMode)
            {
                case VRGearShifter.SelectorMode.Park:
                    return "P (PARK)";
                case VRGearShifter.SelectorMode.Reverse:
                    return "R (REVERSE)";
                case VRGearShifter.SelectorMode.Neutral:
                    return "N (NEUTRAL)";
                case VRGearShifter.SelectorMode.DriveAuto:
                    int dGear = Mathf.Clamp(activeForwardGear, 1, 10);
                    return $"D{dGear} (DRIVE AUTO {FormatOrdinal(dGear)})";
                case VRGearShifter.SelectorMode.Manual:
                    int mGear = Mathf.Clamp(gearShifter.CurrentGear, 1, 10);
                    return $"M{mGear} (MANUAL {FormatOrdinal(mGear)})";
                default:
                    return "N (NEUTRAL)";
            }
        }

        private static string FormatOrdinal(int n)
        {
            if (n == 1) return "1ST";
            if (n == 2) return "2ND";
            if (n == 3) return "3RD";
            return $"{n}TH";
        }

        public event Action<int, int, bool> OnGearShifted;

        public void Configure(
            Rigidbody rb,
            VRSteeringWheel steerCtrl,
            VRGearShifter shifterCtrl,
            WheelCollider fl, WheelCollider fr, WheelCollider rl, WheelCollider rr,
            Transform wFL, Transform wFR, Transform wRL, Transform wRR,
            Transform cFL, Transform cFR, Transform cRL, Transform cRR)
        {
            carRb = rb;
            steeringWheel = steerCtrl;
            gearShifter = shifterCtrl;
            wheelFL = fl; wheelFR = fr; wheelRL = rl; wheelRR = rr;
            visualWheels = new[] { wFL, wFR, wRL, wRR };
            visualCalipers = new[] { cFL, cFR, cRL, cRR };
            CacheInitialTransforms();
        }

        public void SetInputOverrideForTest(bool active, float throttle = 0f, float brake = 0f, bool nitro = false)
        {
            overrideInputsActive = active;
            overrideThrottle = Mathf.Clamp01(throttle);
            overrideBrake = Mathf.Clamp01(brake);
            overrideNitro = nitro;
        }

        private void Awake()
        {
            if (carRb == null) carRb = GetComponent<Rigidbody>();
            if (steeringWheel == null) steeringWheel = GetComponentInChildren<VRSteeringWheel>();
            if (gearShifter == null) gearShifter = GetComponentInChildren<VRGearShifter>();

            ConfigureRigidbody();
            ConfigureWheelSubstepsAndTraction();
            CacheInitialTransforms();
            tyreMarks = TyreMarks.Create(2);
            CacheDrivingRayInteractors();
            CacheControllerGrabRig();
            SyncControllerGrabRig();
        }

        private void Start()
        {
            gm = EndlessGameManager.Instance;
            cockpitUI = FindAnyObjectByType<HorizonSpatialStartUI>();
            if (gm != null) gm.OnGameStateChanged += HandleGameStateChanged;
            manualGears = GameSettings.ManualGears;
            GameSettings.Changed += HandleSettingsChanged;
        }

        private void OnDestroy()
        {
            if (gm != null) gm.OnGameStateChanged -= HandleGameStateChanged;
            GameSettings.Changed -= HandleSettingsChanged;
            if (tyreMarks != null) Destroy(tyreMarks.gameObject);
        }

        // Gear mode changed in the pause menu: keep the gear, only change who shifts. Outside a run it counts from the next start.
        private void HandleSettingsChanged()
        {
            if (manualGears == GameSettings.ManualGears) return;
            manualGears = GameSettings.ManualGears;
            if (gearShifter == null || gm == null || gm.CurrentState != GameState.Paused) return;
            if (manualGears && gearShifter.IsAutoMode) gearShifter.SelectManualGear(gearShifter.CurrentGear);
            else if (!manualGears && gearShifter.IsManualMode) gearShifter.SelectDriveAuto();
        }

        private void Update()
        {
            if (gm == null) gm = EndlessGameManager.Instance;
            if (cockpitUI == null) cockpitUI = FindAnyObjectByType<HorizonSpatialStartUI>();

            bool isPlaying = gm != null && gm.CurrentState == GameState.Playing;
            SyncControllerGrabRig();
            if (seatControl == null) seatControl = GetComponent<SeatControl>();
            SetDrivingRayInteractorsEnabled(!isPlaying || WantsSeatPointer(true), !isPlaying || WantsSeatPointer(false));

            if (gm != null && (gm.CurrentState == GameState.Playing || gm.CurrentState == GameState.Paused) && IsPausePressed())
                gm.TogglePause();

            if (gearShifter != null)
                gearShifter.UpdateShifter(isPlaying, Time.deltaTime);

            bool leftUsedByShifter = gearShifter != null && gearShifter.IsLeftHandGrabbing;
            bool rightUsedByShifter = gearShifter != null && gearShifter.IsRightHandGrabbing;

            float forwardSpeedMs = carRb != null ? Vector3.Dot(carRb.linearVelocity, transform.forward) : 0f;
            if (steeringWheel != null && !overrideInputsActive)
            {
                float steerLoad = Mathf.Clamp01(currentTireSlip * 0.80f + Mathf.Abs(steeringWheel.SteerNormalized) * Mathf.Clamp01(Mathf.Abs(forwardSpeedMs) / 28f) * 0.45f);
                steeringWheel.UpdateSteering(forwardSpeedMs, isPlaying, leftUsedByShifter, rightUsedByShifter, Time.deltaTime, steerLoad);
            }

            if (brakeHapticClearTime > 0f && Time.unscaledTime >= brakeHapticClearTime)
            {
                brakeHapticClearTime = 0f;
                OVRInput.Controller brakeCtrl = GameSettings.GasHand.Value == 0 ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch;
                GameSettings.Vibrate(0f, 0f, brakeCtrl);
            }
            if (skidHapticClearTime > 0f && Time.unscaledTime >= skidHapticClearTime)
            {
                skidHapticClearTime = 0f;
                if ((skidHapticHandsMask & 1) != 0) GameSettings.Vibrate(0f, 0f, OVRInput.Controller.LTouch);
                if ((skidHapticHandsMask & 2) != 0) GameSettings.Vibrate(0f, 0f, OVRInput.Controller.RTouch);
                skidHapticHandsMask = 0;
            }

            if (!isPlaying) return;

            CurrentSpeedKmh = carRb != null ? Vector3.Dot(carRb.linearVelocity, transform.forward) * 3.6f : 0f;
            float deltaKm = Mathf.Max(0f, Mathf.Abs(CurrentSpeedKmh) / 3.6f * Time.deltaTime) / 1000f;
            float deltaScore = Mathf.Max(0f, Mathf.Abs(CurrentSpeedKmh)) * Time.deltaTime * 0.65f;
            gm.AddRunProgress(deltaKm, Mathf.Abs(CurrentSpeedKmh), deltaScore);

            ReadPedalAndNitroInputs(out float throttle, out _, out _);
            bool inNeutralOrPark = gearShifter == null ||
                gearShifter.CurrentSelectorMode == VRGearShifter.SelectorMode.Neutral ||
                gearShifter.CurrentSelectorMode == VRGearShifter.SelectorMode.Park ||
                gearShifter.CurrentGear == 0;
            bool inReverse = gearShifter != null && gearShifter.CurrentSelectorMode == VRGearShifter.SelectorMode.Reverse;
            bool showGrabWheelHint = attemptedThrottleWithoutWheel && !inNeutralOrPark;
            bool showShiftHint = (inNeutralOrPark && (throttle > 0.15f || attemptedThrottleWithoutWheel)) || inReverse || showGrabWheelHint;

            string gearText = "N";
            if (gearShifter != null)
            {
                gearText = gearShifter.CurrentSelectorMode == VRGearShifter.SelectorMode.DriveAuto
                    ? "D" + activeForwardGear
                    : gearShifter.CurrentGearLabel;
            }
            cockpitUI?.UpdateTelemetry(CurrentSpeedKmh, nitroNormalized, gearText, currentRpm / redlineRpm, showShiftHint, nitroActive);
            if (showGrabWheelHint && cockpitUI != null)
            {
                var sh = cockpitUI.transform.Find("WindshieldHUD_Canvas/ShiftHint")?.GetComponent<TMPro.TMP_Text>();
                if (sh != null) sh.text = "GRAB STEERING WHEEL (GRIP) TO DRIVE";
            }
            else if (inReverse && showShiftHint && cockpitUI != null)
            {
                var sh = cockpitUI.transform.Find("WindshieldHUD_Canvas/ShiftHint")?.GetComponent<TMPro.TMP_Text>();
                if (sh != null) sh.text = "REVERSE GEAR (R)  •  PULL SHIFTER DOWN FOR DRIVE (D)";
            }
            else if (inNeutralOrPark && showShiftHint && cockpitUI != null)
            {
                var sh = cockpitUI.transform.Find("WindshieldHUD_Canvas/ShiftHint")?.GetComponent<TMPro.TMP_Text>();
                if (sh != null) sh.text = "SHIFT TO D OR M1  (GRAB SHIFTER WITH GRIP)";
            }
        }

        private void FixedUpdate()
        {
            if (carRb == null || wheelFL == null) return;
            if (!visualsCached) CacheInitialTransforms();

            bool isPlaying = gm != null && gm.CurrentState == GameState.Playing;
            if (!isPlaying)
            {
                ApplyParkHold();
                UpdateVisualWheels(Time.fixedDeltaTime);
                UpdateTyreMarks(0f);
                rearLock = 0f;
                currentThrottle = 0f;
                currentBrakePressure = 0f;
                driftIntensity = 0f;
                currentTireSlip = 0f;
                currentDriftAngleDeg = 0f;
                isDrifting = false;
                currentRpm = Mathf.Lerp(currentRpm, idleRpm, Time.fixedDeltaTime * 6f);
                return;
            }

            float dt = Time.fixedDeltaTime;
            ReadPedalAndNitroInputs(out float throttle, out float brake, out bool nitroBtn);
            bool isCoolDown = Hold == RaceHold.CoolDown;
            if (isCoolDown)
            {
                throttle = 0f;
                nitroBtn = false;
                brake = Mathf.Max(brake, Mathf.Pow(CoolDownBrakeShare / GameSettings.BrakeSensitivity.Value, 1f / 1.5f));
            }
            currentThrottle = throttle;

            if (Hold == RaceHold.Grid)
            {
                ApplyParkHold();
                UpdateTyreMarks(0f);
                rearLock = 0f;
                nitroActive = false;
                currentBrakePressure = 0f;
                driftIntensity = 0f;
                currentTireSlip = 0f;
                isDrifting = false;
                currentRpm = Mathf.MoveTowards(currentRpm, Mathf.Lerp(idleRpm, redlineRpm * 0.7f, throttle), 5800f * dt);
                UpdateVisualWheels(dt);
                return;
            }

            float speedMult = gm != null ? gm.TopSpeedMultiplier : 1f;
            float accelMult = gm != null ? gm.AccelMultiplier : 1f;
            float handleMult = gm != null ? gm.HandlingMultiplier : 1f;

            // 1. Real-life progressive steering curve + speed-sensitive lock + countersteer authority during drift
            float rawSteer = steeringWheel != null ? steeringWheel.SteerNormalized : 0f;
            float absRawSteer = Mathf.Abs(rawSteer);
            float shapedSteer = absRawSteer <= 0.015f ? 0f : Mathf.Lerp(absRawSteer, Mathf.Pow(absRawSteer, 1.38f), 0.72f);
            float steerNorm = Mathf.Sign(rawSteer) * Mathf.Clamp01(shapedSteer * GameSettings.SteeringSensitivity.Value);

            float fwdVel = Vector3.Dot(carRb.linearVelocity, transform.forward);
            float rightVel = Vector3.Dot(carRb.linearVelocity, transform.right);
            float signedSpeedKmh = fwdVel * 3.6f;
            float absSpeedKmh = Mathf.Abs(signedSpeedKmh);

            float highSpeedDamp = Mathf.Lerp(1.0f, 0.36f, Mathf.Pow(Mathf.Clamp01(absSpeedKmh / 235f), 0.85f));
            float driftLockBonus = Mathf.Lerp(1.0f, 1.32f, currentTireSlip);
            float targetSteerAngle = steerNorm * maxFrontSteerAngle * Mathf.Clamp(highSpeedDamp * driftLockBonus, 0.34f, 1.0f) * Mathf.Clamp(handleMult, 0.85f, 1.25f);
            float rackRate = 175f * Mathf.Clamp(GameSettings.SteeringSensitivity.Value, 0.6f, 1.4f);
            smoothedFrontSteerAngle = Mathf.MoveTowards(smoothedFrontSteerAngle, targetSteerAngle, rackRate * dt);
            wheelFL.steerAngle = smoothedFrontSteerAngle;
            wheelFR.steerAngle = smoothedFrontSteerAngle;

            // 2. Smooth hydraulic brake pressure ramp & trail-brake drift dynamics (turning + braking induces controlled drift/skid)
            float pressureRate = brake > currentBrakePressure ? 4.4f : 7.5f;
            currentBrakePressure = isCoolDown ? brake : Mathf.MoveTowards(currentBrakePressure, brake, dt * pressureRate);

            currentDriftAngleDeg = Mathf.Abs(fwdVel) > 1.5f ? Mathf.Atan2(rightVel, Mathf.Abs(fwdVel)) * Mathf.Rad2Deg : 0f;
            int driftMode = GameSettings.DriftMode.Value; // 0 = GRIP/ABS, 1 = REAL, 2 = DRIFT
            float speedFactor = Mathf.Clamp01((absSpeedKmh - 22f) / 72f);
            float turnMag = Mathf.Clamp01((Mathf.Abs(steerNorm) - 0.10f) / 0.65f);
            float targetDrift = (!isCoolDown && driftMode > 0 && currentBrakePressure > 0.16f && turnMag > 0.04f && speedFactor > 0.01f)
                ? Mathf.Clamp01(currentBrakePressure * turnMag * speedFactor * (driftMode == 2 ? 1.45f : 1.08f))
                : 0f;
            if (targetDrift < driftIntensity && Mathf.Abs(currentDriftAngleDeg) > 8f && absSpeedKmh > 24f && throttle > 0.25f && driftMode > 0)
                targetDrift = Mathf.Max(targetDrift, Mathf.Clamp01(Mathf.Abs(currentDriftAngleDeg) / 28f) * 0.65f);
            driftIntensity = Mathf.MoveTowards(driftIntensity, targetDrift, dt * (targetDrift > driftIntensity ? 5.2f : 2.1f));

            float targetLock = isCoolDown || driftMode == 0 || absSpeedKmh < (rearLock > 0f ? 1.5f : 22f)
                ? 0f : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(RearLockPedalFrom, RearLockPedalFull, currentBrakePressure));
            rearLock = Mathf.MoveTowards(rearLock, targetLock, dt * (targetLock > rearLock ? 9f : 6f));
            isDrifting = absSpeedKmh > 20f && (driftIntensity > 0.22f || Mathf.Abs(currentDriftAngleDeg) > 6.5f);

            ApplyLateralGrip(handleMult, driftIntensity, driftMode);

            // 2. Determine Transmission State (P / R / N / D Auto 1..10 / M1..M10)
            bool use10Speed = gearShifter == null || gearShifter.LayoutMode == VRGearShifter.ShifterLayout.LexusDirectShift10Speed;
            float[] ratios = use10Speed ? GearRatios10 : GearRatios6;
            float[] maxKmhArr = use10Speed ? GearMaxSpeedKmh10 : GearMaxSpeedKmh6;
            int maxFwd = use10Speed ? 10 : 6;

            var selMode = gearShifter != null ? gearShifter.CurrentSelectorMode : VRGearShifter.SelectorMode.Neutral;
            int effectiveGear = 0;
            if (selMode == VRGearShifter.SelectorMode.Reverse) effectiveGear = -1;
            else if (selMode == VRGearShifter.SelectorMode.Park || selMode == VRGearShifter.SelectorMode.Neutral) effectiveGear = 0;
            else if (selMode == VRGearShifter.SelectorMode.DriveAuto)
            {
                activeForwardGear = Mathf.Clamp(activeForwardGear, 1, maxFwd);
                EvaluateAutoShift(throttle, Mathf.Abs(signedSpeedKmh), maxFwd, speedMult, maxKmhArr);
                effectiveGear = activeForwardGear;
                gearShifter?.NotifyAutoDriveGear(effectiveGear);
            }
            else
            {
                effectiveGear = Mathf.Clamp(gearShifter != null ? gearShifter.CurrentGear : 0, -1, maxFwd);
                if (effectiveGear > 0) activeForwardGear = effectiveGear;
            }

            if (effectiveGear != prevEffectiveGear)
            {
                bool isDownshift = prevEffectiveGear > 0 && effectiveGear > 0 && effectiveGear < prevEffectiveGear;
                bool isUpshift = prevEffectiveGear > 0 && effectiveGear > 0 && effectiveGear > prevEffectiveGear;
                if (isUpshift) shiftCutUntil = Time.time + 0.09f;
                if (isDownshift) downshiftBlipBoost = 950f;
                OnGearShifted?.Invoke(prevEffectiveGear, effectiveGear, isDownshift);
                prevEffectiveGear = effectiveGear;
            }

            if (downshiftBlipBoost > 1f)
                downshiftBlipBoost = Mathf.MoveTowards(downshiftBlipBoost, 0f, 3400f * dt);

            // 3. Nitrous boost (Right Controller A/B / Shift / Space)
            if (nitroBtn && nitroNormalized > 0.02f && effectiveGear > 0 && throttle > 0.1f)
            {
                nitroActive = true;
                nitroNormalized = Mathf.Max(0f, nitroNormalized - nitroDrainPerSec * dt);
                PulseNitroHaptic();
            }
            else
            {
                nitroActive = false;
                float rechargeBonus = Mathf.Clamp01(Mathf.Abs(signedSpeedKmh) / 140f) * 0.08f;
                nitroNormalized = Mathf.Min(1f, nitroNormalized + (nitroRechargePerSec + rechargeBonus) * dt);
            }

            // 4. Engine RPM & Wheel Drive Physics
            int ratioIdx = Mathf.Clamp(effectiveGear + 1, 0, ratios.Length - 1);
            float ratio = ratios[ratioIdx];
            float gearTopKmh = maxKmhArr[ratioIdx] * speedMult * (nitroActive ? 1.12f : 1f);
            float avgWheelRpm = (wheelFL.rpm + wheelFR.rpm + wheelRL.rpm + wheelRR.rpm) * 0.25f;

            if (selMode == VRGearShifter.SelectorMode.Park)
            {
                ApplyParkHold();
                float targetParkRpm = Mathf.Lerp(idleRpm, redlineRpm * 0.55f, throttle);
                currentRpm = Mathf.MoveTowards(currentRpm, targetParkRpm, 4200f * dt);
            }
            else if (effectiveGear == 0)
            {
                float targetNeutralRpm = Mathf.Lerp(idleRpm, redlineRpm * 0.94f, throttle);
                currentRpm = Mathf.MoveTowards(currentRpm, targetNeutralRpm, (throttle > 0.05f ? 5800f : 2700f) * dt);
                float neutralBrake = ComputeProgressiveBrakeTorque(currentBrakePressure, absSpeedKmh, isCoolDown) + 8f;
                SetAllWheelTorques(0f, neutralBrake, absSpeedKmh, isCoolDown);
            }
            else
            {
                float wheelCoupledRpm = Mathf.Abs(avgWheelRpm) * Mathf.Abs(ratio) * finalDriveRatio;
                float targetRpm = Mathf.Max(idleRpm + throttle * 1250f, wheelCoupledRpm + downshiftBlipBoost);
                currentRpm = Mathf.Lerp(currentRpm, Mathf.Min(redlineRpm + 260f, targetRpm), dt * 11f);

                bool overGearLimit = (effectiveGear > 0 && signedSpeedKmh >= gearTopKmh) || (effectiveGear == -1 && -signedSpeedKmh >= gearTopKmh);
                bool shiftCutting = Time.time < shiftCutUntil;
                float rpmNorm = Mathf.Clamp01(currentRpm / redlineRpm);
                // 5.0L 2UR-GSE high-revving naturally aspirated V8 torque curve
                float torqueCurve = 0.66f + 0.34f * Mathf.Sin(Mathf.Clamp01((rpmNorm - 0.14f) / 0.80f) * Mathf.PI);

                float driveTorquePerWheel = 0f;
                float totalBrakeTorque = ComputeProgressiveBrakeTorque(currentBrakePressure, absSpeedKmh, isCoolDown);

                if (overGearLimit || shiftCutting)
                {
                    // Soft fuel-cut at rev limiter without dragging brakes mid-shift
                    driveTorquePerWheel = 0f;
                    launchThrottleSmoothed = Mathf.MoveTowards(launchThrottleSmoothed, 0f, dt * 16f);
                }
                else if (throttle > 0.02f)
                {
                    // Progressive low-speed clutch/throttle ramp prevents WheelCollider static stick-slip shutter on launch
                    float rampRate = absSpeedKmh < 22f ? 7.5f : 20f;
                    launchThrottleSmoothed = Mathf.MoveTowards(launchThrottleSmoothed, throttle, dt * rampRate);
                    float launchTorqueEnvelope = Mathf.Lerp(0.62f, 1.0f, Mathf.Clamp01(absSpeedKmh / 14f));

                    float engineTq = peakEngineTorqueNm * accelMult * torqueCurve * launchThrottleSmoothed * launchTorqueEnvelope * (nitroActive ? nitroTorqueMult : 1f);
                    float axleTotalTorque = engineTq * ratio * finalDriveRatio;
                    driveTorquePerWheel = axleTotalTorque * 0.25f;
                }
                else
                {
                    launchThrottleSmoothed = Mathf.MoveTowards(launchThrottleSmoothed, 0f, dt * 24f);
                    totalBrakeTorque += Mathf.Abs(ratio) * 6f;
                    if (absSpeedKmh < 1.5f)
                        totalBrakeTorque = Mathf.Max(totalBrakeTorque, 120f);
                }

                SetAllWheelTorques(driveTorquePerWheel, totalBrakeTorque, absSpeedKmh, isCoolDown);

                if (nitroActive && AnyWheelGrounded())
                    carRb.AddForce(transform.forward * nitroForwardForceN, ForceMode.Force);
            }

            ApplyRearSkidYaw(steerNorm, fwdVel, driftMode, dt);

            // 5. Controlled Drift Yaw + Anti-Spin Countersteer Guard + Anti-Roll + Aero Downforce
            bool anyGrounded = AnyWheelGrounded();
            if (anyGrounded && !isCoolDown && absSpeedKmh > 18f)
                ApplyDriftYawStability(steerNorm, absSpeedKmh, speedFactor, driftMode);

            ApplyAntiRollBar(wheelFL, wheelFR);
            ApplyAntiRollBar(wheelRL, wheelRR);
            if (anyGrounded)
                carRb.AddForce(-transform.up * (downforcePerMs * carRb.linearVelocity.magnitude), ForceMode.Force);

            SampleTireSlipAndHaptics(absSpeedKmh, dt);
            UpdateTyreMarks(absSpeedKmh > 2f ? Mathf.Max(rearLock, absSpeedKmh > 15f ? Mathf.Clamp01((currentTireSlip - 0.22f) / 0.4f) : 0f) : 0f);
            UpdateVisualWheels(dt);
        }

        private void EvaluateAutoShift(float throttle, float absSpeedKmh, int maxFwd, float speedMult, float[] maxKmhArr)
        {
            if (Time.time < autoShiftCooldownUntil) return;

            // Aggressive Direct-Shift 10-speed shift map matching Sport S+ behavior
            float upRpmThresh = Mathf.Lerp(3400f, redlineRpm * 0.96f, Mathf.Clamp01(throttle));
            float downRpmThresh = throttle > 0.72f ? 4400f : 1650f;
            float gearTopKmh = maxKmhArr[Mathf.Clamp(activeForwardGear + 1, 2, maxKmhArr.Length - 1)] * speedMult;

            if (activeForwardGear < maxFwd && throttle > 0.08f && (currentRpm >= upRpmThresh || absSpeedKmh >= gearTopKmh * 0.93f))
            {
                activeForwardGear++;
                autoShiftCooldownUntil = Time.time + 0.22f;
            }
            else if (activeForwardGear > 1 && (currentRpm <= downRpmThresh || absSpeedKmh < maxKmhArr[activeForwardGear] * speedMult * 0.42f))
            {
                activeForwardGear--;
                autoShiftCooldownUntil = Time.time + 0.32f;
            }
        }

        private void HandleGameStateChanged(GameState newState)
        {
            if (newState == GameState.Playing && gm.RunNumber != runNumber)
            {
                runNumber = gm.RunNumber;
                if (lastKnownState != GameState.Menu)
                    ResetVehicleForNewRun();
                else
                    ResetVelocitiesAndHoldClearForLaunch();
                // Start every run in gear (D, or M1 when the player chose manual gears) so the gas trigger drives off at once.
                if (GameSettings.ManualGears) gearShifter?.SelectManualGear(1);
                else gearShifter?.SelectDriveAuto();
                SetAllWheelTorques(0f, 0f);
                carRb?.WakeUp();
            }
            else if (newState == GameState.Menu)
            {
                ResetVehicleForNewRun();
                gearShifter?.SelectNeutral();
            }
            lastKnownState = newState;
        }

        public void ResetVehicleForNewRun()
        {
            if (carRb != null)
            {
                carRb.linearVelocity = Vector3.zero;
                carRb.angularVelocity = Vector3.zero;
                carRb.position = startPosition;
                carRb.rotation = startRotation;
            }
            transform.position = startPosition;
            transform.rotation = startRotation;
            nitroNormalized = 1f;
            nitroActive = false;
            currentRpm = idleRpm;
            currentThrottle = 0f;
            currentBrakePressure = 0f;
            smoothedFrontSteerAngle = 0f;
            driftIntensity = 0f;
            currentTireSlip = 0f;
            currentDriftAngleDeg = 0f;
            isDrifting = false;
            launchThrottleSmoothed = 0f;
            activeForwardGear = 1;
            prevEffectiveGear = 0;
            downshiftBlipBoost = 0f;
            CurrentSpeedKmh = 0f;
            for (int i = 0; i < 4; i++) wheelSpinAngles[i] = 0f;
            steeringWheel?.ResetWheel();
            ApplyParkHold();
            UpdateVisualWheels(0f);
            rearLock = 0f;
            skidSide = 0f;
            tyreMarks?.Clear();
        }

        private void ResetVelocitiesAndHoldClearForLaunch()
        {
            if (carRb != null)
            {
                carRb.linearVelocity = Vector3.zero;
                carRb.angularVelocity = Vector3.zero;
            }
            nitroNormalized = 1f;
            nitroActive = false;
            currentRpm = idleRpm;
            currentThrottle = 0f;
            currentBrakePressure = 0f;
            smoothedFrontSteerAngle = 0f;
            driftIntensity = 0f;
            currentTireSlip = 0f;
            currentDriftAngleDeg = 0f;
            isDrifting = false;
            launchThrottleSmoothed = 0f;
            activeForwardGear = 1;
            prevEffectiveGear = 0;
            downshiftBlipBoost = 0f;
            CurrentSpeedKmh = 0f;
            SetAllWheelTorques(0f, 0f);
            rearLock = 0f;
            skidSide = 0f;
            tyreMarks?.Clear();
        }

        private void ApplyParkHold()
        {
            SetAllWheelTorques(0f, maxBrakeTorqueNm);
            smoothedFrontSteerAngle = 0f;
            wheelFL.steerAngle = 0f;
            wheelFR.steerAngle = 0f;
            if (carRb != null && carRb.linearVelocity.sqrMagnitude < 0.25f)
            {
                carRb.linearVelocity = Vector3.zero;
                carRb.angularVelocity = Vector3.zero;
            }
        }

        private float ComputeProgressiveBrakeTorque(float brakePressure, float absSpeedKmh, bool isCoolDown)
        {
            float baseTorque = GameSettings.BrakeShare(brakePressure) * maxBrakeTorqueNm;
            if (isCoolDown) return baseTorque;

            // Real hydraulic deceleration envelope: carries momentum smoothly from highway speeds (~0.85-1.0G)
            // instead of slamming to a sudden stop, and firms up cleanly below 12 km/h for full stop.
            float speedBrakeEnvelope = Mathf.Lerp(1.0f, 0.50f, Mathf.Clamp01((absSpeedKmh - 12f) / 115f));
            // Keep rolling momentum alive during trail-brake drifts instead of stopping dead mid-slide
            float driftMomentumKeep = Mathf.Lerp(1.0f, 0.62f, driftIntensity);
            return baseTorque * speedBrakeEnvelope * driftMomentumKeep;
        }

        private void SetAllWheelTorques(float motorPerWheel, float brakePerWheel, float absSpeedKmh = 0f, bool isCoolDown = false)
        {
            // Balanced AWD-assisted RWD bias (32.5% front / 67.5% rear) prevents straight-line M1 wheelspin drift
            float clampedMotor = Mathf.Clamp(motorPerWheel, -1450f, 1650f);
            wheelFL.motorTorque = clampedMotor * 0.65f;
            wheelFR.motorTorque = clampedMotor * 0.65f;
            wheelRL.motorTorque = clampedMotor * 1.35f;
            wheelRR.motorTorque = clampedMotor * 1.35f;

            // Shift brake bias rearward during trail-brake drift so front steers freely while rear kicks out cleanly
            float frontMult = isCoolDown ? 1.15f : Mathf.Lerp(1.12f, 0.55f, driftIntensity);
            float rearMult = isCoolDown ? 0.85f : Mathf.Lerp(0.88f, 1.22f, driftIntensity);

            float bFL = brakePerWheel * frontMult;
            float bFR = brakePerWheel * frontMult;
            float bRL = brakePerWheel * rearMult;
            float bRR = brakePerWheel * rearMult;

            // Real ABS modulation protects front steering & prevents full wheel lockup at speed
            if (!isCoolDown && absSpeedKmh > 14f && brakePerWheel > 120f)
            {
                if (wheelFL.GetGroundHit(out WheelHit hFL) && Mathf.Abs(hFL.forwardSlip) > 0.34f) bFL *= 0.42f;
                if (wheelFR.GetGroundHit(out WheelHit hFR) && Mathf.Abs(hFR.forwardSlip) > 0.34f) bFR *= 0.42f;
                if (driftIntensity < 0.25f && rearLock <= 0f)
                {
                    if (wheelRL.GetGroundHit(out WheelHit hRL) && Mathf.Abs(hRL.forwardSlip) > 0.36f) bRL *= 0.45f;
                    if (wheelRR.GetGroundHit(out WheelHit hRR) && Mathf.Abs(hRR.forwardSlip) > 0.36f) bRR *= 0.45f;
                }
            }

            // More than a sliding tyre can turn against, so it really stands still
            if (rearLock > 0f) bRL = bRR = Mathf.Max(bRL, rearLock * maxBrakeTorqueNm);

            wheelFL.brakeTorque = bFL;
            wheelFR.brakeTorque = bFR;
            wheelRL.brakeTorque = bRL;
            wheelRR.brakeTorque = bRR;
        }

        private void ApplyLateralGrip(float handleMult, float driftAmount = 0f, int driftMode = 1)
        {
            float baseStiff = 2.45f * Mathf.Clamp(handleMult, 0.85f, 1.35f);
            float frontStiff = Mathf.Min(Mathf.Lerp(baseStiff, baseStiff * 0.90f, driftAmount), Mathf.Lerp(baseStiff, BrakingFrontGrip, rearLock));
            float rearDrop = driftMode == 2 ? 0.30f : (driftMode == 1 ? 0.43f : 0.96f);
            // A locked tyre slides as easily sideways as forwards
            float rearStiff = Mathf.Min(Mathf.Lerp(baseStiff, baseStiff * rearDrop, driftAmount), Mathf.Lerp(baseStiff, SlidingGrip, rearLock));
            float rearForward = Mathf.Lerp(RollingGrip, SlidingGrip, rearLock);

            SetSideStiff(wheelFL, frontStiff);
            SetSideStiff(wheelFR, frontStiff);
            SetSideStiff(wheelRL, rearStiff);
            SetSideStiff(wheelRR, rearStiff);
            SetForwardStiff(wheelRL, rearForward);
            SetForwardStiff(wheelRR, rearForward);
        }

        private static void SetForwardStiff(WheelCollider wc, float stiffness)
        {
            if (wc == null) return;
            var ff = wc.forwardFriction;
            if (Mathf.Abs(ff.stiffness - stiffness) <= 0.02f) return;
            ff.stiffness = stiffness;
            wc.forwardFriction = ff;
        }

        private static void SetSideStiff(WheelCollider wc, float stiffness)
        {
            if (wc == null) return;
            var sf = wc.sidewaysFriction;
            if (Mathf.Abs(sf.stiffness - stiffness) > 0.02f)
            {
                sf.stiffness = stiffness;
                wc.sidewaysFriction = sf;
            }
        }

        /// <summary>
        /// Locked rear tyres no longer keep the tail behind the car. It steps out to the outside of the turn, or to either side
        /// on a straight road, swings back a little past the middle and settles. The front wheels still set the direction, and
        /// steering into the slide catches it at once.
        /// </summary>
        private void ApplyRearSkidYaw(float steerNorm, float forwardSpeedMs, int driftMode, float dt)
        {
            float yaw = transform.eulerAngles.y;
            if (rearLock < 0.05f || !wheelRL.isGrounded && !wheelRR.isGrounded) { skidSide = 0f; return; }
            if (skidSide == 0f)
            {
                skidSide = Mathf.Abs(steerNorm) > 0.03f ? -Mathf.Sign(steerNorm) : -lastSkidSide;
                lastSkidSide = skidSide;
                skidTime = 0f;
                skidHeading = yaw;
                skidSize = UnityEngine.Random.Range(0.8f, 1.15f) * (driftMode == 2 ? SkidAngleDrift : SkidAngleReal);
            }
            skidTime += dt;

            // Where the front wheels lead the car. A sliding car turns less than a rolling one, and no faster than its grip allows.
            float speed = Mathf.Max(0f, forwardSpeedMs);
            float turnRate = 0.7f * speed * Mathf.Tan(smoothedFrontSteerAngle * Mathf.Deg2Rad) / Wheelbase;
            float gripLimit = 5.5f / Mathf.Max(speed, 3f);
            turnRate = Mathf.Clamp(turnRate, -gripLimit, gripLimit);
            skidHeading = Mathf.LerpAngle(skidHeading + turnRate * Mathf.Rad2Deg * dt, yaw, driftIntensity);

            float caught = Mathf.Clamp01(steerNorm * skidSide / 0.25f);
            float swing = 1.6f * Mathf.Exp(-0.9f * skidTime) * Mathf.Sin(skidTime * 2f * Mathf.PI / 2.2f);
            float offset = -skidSide * skidSize * rearLock * swing * (1f - caught) * Mathf.Clamp01((speed - 3f) / 14f);

            float torque = Mathf.DeltaAngle(yaw, skidHeading + offset) * SkidYawPull - (carRb.angularVelocity.y - turnRate) * SkidYawDamping;
            // A drift through a turn has its own balance below
            carRb.AddTorque(transform.up * (Mathf.Clamp(torque, -24000f, 24000f) * (1f - Mathf.Clamp01(driftIntensity * 1.5f))), ForceMode.Force);
        }

        private void ApplyDriftYawStability(float steerNorm, float absSpeedKmh, float speedFactor, int driftMode)
        {
            if (carRb == null || driftMode <= 0) return;

            float maxDriftDeg = driftMode == 2 ? 32f : 20f;
            float absAngle = Mathf.Abs(currentDriftAngleDeg);

            if (driftIntensity > 0.08f && absAngle < maxDriftDeg * 0.85f)
            {
                float initYaw = Mathf.Sign(steerNorm) * driftIntensity * speedFactor * (driftMode == 2 ? 4400f : 3100f);
                carRb.AddTorque(transform.up * initYaw, ForceMode.Force);
            }

            // Countersteer / anti-spin stabilizer keeps VR highway drifts crisp (15-25 deg Real, up to 32 deg Drift)
            if (absAngle > 3.5f)
            {
                float excess = Mathf.Clamp((absAngle - maxDriftDeg * 0.45f) / (maxDriftDeg * 0.55f), 0f, 2.5f); // keeps growing past the limit
                float yawSpeed = carRb.angularVelocity.y;
                // A positive angle means the nose points left of the way the car moves, so turning right straightens it
                float stabilize = Mathf.Sign(currentDriftAngleDeg) * excess * (driftMode == 2 ? 7600f : 8600f)
                                  - yawSpeed * Mathf.Lerp(1600f, 7400f, excess);
                // Turning steering wheel with the slide (countersteering) adds instant recovery bite
                bool counterSteering = steerNorm * currentDriftAngleDeg > 0.04f;
                if (counterSteering)
                    stabilize += steerNorm * Mathf.Clamp01(absAngle / maxDriftDeg) * 3800f;

                carRb.AddTorque(transform.up * stabilize, ForceMode.Force);
            }
        }

        private void SampleTireSlipAndHaptics(float absSpeedKmh, float dt)
        {
            float maxSideSlip = 0f;
            bool absTriggering = false;
            WheelCollider[] cols = { wheelFL, wheelFR, wheelRL, wheelRR };
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] == null || !cols[i].GetGroundHit(out WheelHit hit)) continue;
                float s = Mathf.Abs(hit.sidewaysSlip);
                if (s > maxSideSlip) maxSideSlip = s;
                if (i < 2 && currentBrakePressure > 0.25f && absSpeedKmh > 16f && Mathf.Abs(hit.forwardSlip) > 0.30f)
                    absTriggering = true;
            }

            float kinSlip = absSpeedKmh > 16f ? Mathf.Clamp01((Mathf.Abs(currentDriftAngleDeg) - 4f) / 22f) : 0f;
            float wheelSlip = absSpeedKmh > 16f ? Mathf.Clamp01((maxSideSlip - 0.16f) / 0.42f) : 0f;
            float targetSlip = Mathf.Clamp01(Mathf.Max(kinSlip, driftIntensity * 0.85f, wheelSlip, rearLock * Mathf.Clamp01(absSpeedKmh / 30f) * 0.9f));
            currentTireSlip = Mathf.MoveTowards(currentTireSlip, targetSlip, dt * 10f);

            if (Time.unscaledTime >= nextSkidHapticTime && (currentTireSlip > 0.22f || absTriggering))
            {
                nextSkidHapticTime = Time.unscaledTime + 0.055f;
                if (absTriggering)
                {
                    OVRInput.Controller brakeCtrl = GameSettings.GasHand.Value == 0 ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch;
                    GameSettings.Vibrate(0.28f, 0.20f * currentBrakePressure, brakeCtrl);
                    brakeHapticClearTime = Time.unscaledTime + 0.032f;
                }
                if (currentTireSlip > 0.22f && steeringWheel != null && steeringWheel.IsGrabbed)
                {
                    float amp = Mathf.Lerp(0.06f, 0.28f, currentTireSlip);
                    skidHapticHandsMask = 0;
                    if (steeringWheel.IsLeftHandGrabbing) { GameSettings.Vibrate(0.55f, amp, OVRInput.Controller.LTouch); skidHapticHandsMask |= 1; }
                    if (steeringWheel.IsRightHandGrabbing) { GameSettings.Vibrate(0.55f, amp, OVRInput.Controller.RTouch); skidHapticHandsMask |= 2; }
                    if (skidHapticHandsMask != 0) skidHapticClearTime = Time.unscaledTime + 0.038f;
                }
            }
        }

        private void UpdateTyreMarks(float strength)
        {
            if (tyreMarks == null) return;
            for (int i = 0; i < 2; i++)
            {
                WheelCollider wc = i == 0 ? wheelRL : wheelRR;
                WheelHit hit = default;
                bool grounded = wc != null && wc.GetGroundHit(out hit);
                tyreMarks.Track(i, grounded, hit.point, hit.normal, strength);
            }
        }

        private void ApplyAntiRollBar(WheelCollider left, WheelCollider right)
        {
            if (left == null || right == null) return;
            float travelL = 1f;
            float travelR = 1f;
            bool groundedL = left.GetGroundHit(out WheelHit hitL);
            if (groundedL) travelL = (-left.transform.InverseTransformPoint(hitL.point).y - left.radius) / left.suspensionDistance;
            bool groundedR = right.GetGroundHit(out WheelHit hitR);
            if (groundedR) travelR = (-right.transform.InverseTransformPoint(hitR.point).y - right.radius) / right.suspensionDistance;

            float antiRollForce = (travelL - travelR) * antiRollStiffness;
            if (groundedL) carRb.AddForceAtPosition(left.transform.up * -antiRollForce, left.transform.position);
            if (groundedR) carRb.AddForceAtPosition(right.transform.up * antiRollForce, right.transform.position);
        }

        private void UpdateVisualWheels(float dt)
        {
            WheelCollider[] wcs = { wheelFL, wheelFR, wheelRL, wheelRR };
            for (int i = 0; i < 4; i++)
            {
                if (wcs[i] == null) continue;
                wcs[i].GetWorldPose(out Vector3 wPos, out _);
                Vector3 carSpacePos = transform.InverseTransformPoint(wPos);
                float suspDeltaY = carSpacePos.y - wheelRestCenterY[i];
                float steerDeg = i < 2 ? wcs[i].steerAngle : 0f;
                wheelSpinAngles[i] = (wheelSpinAngles[i] + wcs[i].rpm * 6f * dt) % 360f;

                if (visualWheels != null && i < visualWheels.Length && visualWheels[i] != null)
                {
                    Vector3 targetCarPos = wheelRestCarPos[i] + new Vector3(0f, suspDeltaY, 0f);
                    Quaternion targetCarRot = Quaternion.Euler(0f, steerDeg, 0f) * wheelRestCarRot[i] * Quaternion.Euler(wheelSpinAngles[i], 0f, 0f);
                    visualWheels[i].position = transform.TransformPoint(targetCarPos);
                    visualWheels[i].rotation = transform.rotation * targetCarRot;
                }

                if (visualCalipers != null && i < visualCalipers.Length && visualCalipers[i] != null)
                {
                    Vector3 targetCarPos = caliperRestCarPos[i] + new Vector3(0f, suspDeltaY, 0f);
                    Quaternion targetCarRot = Quaternion.Euler(0f, steerDeg, 0f) * caliperRestCarRot[i];
                    visualCalipers[i].position = transform.TransformPoint(targetCarPos);
                    visualCalipers[i].rotation = transform.rotation * targetCarRot;
                }
            }
        }

        private void ReadPedalAndNitroInputs(out float throttle, out float brake, out bool nitroBtn)
        {
            if (overrideInputsActive)
            {
                attemptedThrottleWithoutWheel = false;
                throttle = overrideThrottle;
                brake = overrideBrake;
                nitroBtn = overrideNitro;
                return;
            }

            // Read RAW Touch axes explicitly across Controller.Touch and individual Touch masks.
            // Never use Controller.Active here: when Natural hand poses coexist on OculusLoader,
            // activeControllerType drops RTouch or resolves RTouch alone where SecondaryIndexTrigger == None
            // and PrimaryIndexTrigger == RIndexTrigger (which would apply full brake on gas press).
            throttle = Mathf.Max(
                OVRInput.Get(OVRInput.RawAxis1D.RIndexTrigger, OVRInput.Controller.Touch),
                OVRInput.Get(OVRInput.RawAxis1D.RIndexTrigger, OVRInput.Controller.RTouch));
            brake = Mathf.Max(
                OVRInput.Get(OVRInput.RawAxis1D.LIndexTrigger, OVRInput.Controller.Touch),
                OVRInput.Get(OVRInput.RawAxis1D.LIndexTrigger, OVRInput.Controller.LTouch));
            nitroBtn =
                OVRInput.Get(OVRInput.RawButton.A, OVRInput.Controller.Touch) ||
                OVRInput.Get(OVRInput.RawButton.A, OVRInput.Controller.RTouch) ||
                OVRInput.Get(OVRInput.RawButton.B, OVRInput.Controller.Touch) ||
                OVRInput.Get(OVRInput.RawButton.B, OVRInput.Controller.RTouch);

            // Un-gated XR InputDevice fallback (guarded by Controller characteristic, NOT HandTracking)
            ReadXRControllerTriggersAndButtons(ref throttle, ref brake, ref nitroBtn);

#if ENABLE_INPUT_SYSTEM
            ReadInputSystemXRTriggers(ref throttle, ref brake);
#endif

            if (GameSettings.GasHand.Value == 0) (throttle, brake) = (brake, throttle);

            throttle = ApplyTriggerDeadzone(throttle, 0.08f);
            brake = ApplyTriggerDeadzone(brake, 0.18f);
            // Suppress accidental resting-finger brake feather while pulling hard on throttle
            if (throttle > 0.55f && brake < 0.24f) brake = 0f;

            float keyThrottle = 0f;
            bool keyNitro = false;
#if ENABLE_INPUT_SYSTEM
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null)
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) keyThrottle = 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) brake = Mathf.Max(brake, 1f);
                keyNitro = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed || kb.spaceKey.isPressed;
            }
#endif

            bool wheelGrabbed = steeringWheel != null && steeringWheel.IsGrabbed;
            if (!wheelGrabbed)
            {
                attemptedThrottleWithoutWheel = throttle > 0.15f && (seatControl == null || !seatControl.IsOpen); // the trigger clicks the seat popup
                throttle = 0f;
                nitroBtn = false;
            }
            else
            {
                attemptedThrottleWithoutWheel = false;
            }

            // On Windows the keyboard drives the car without a hand on the wheel, so it can be tested without a headset.
            // Controller triggers still need the wheel grabbed, and Quest builds keep that rule for every input.
#if UNITY_EDITOR || UNITY_STANDALONE
            const bool keyboardNeedsWheel = false;
#else
            const bool keyboardNeedsWheel = true;
#endif
            if (wheelGrabbed || !keyboardNeedsWheel)
            {
                throttle = Mathf.Max(throttle, keyThrottle);
                nitroBtn |= keyNitro;
                if (keyThrottle > 0f) attemptedThrottleWithoutWheel = false;
            }
        }

        private static bool IsPhysicalXRController(UnityEngine.XR.InputDevice dev)
        {
            if (!dev.isValid) return false;
            var ch = dev.characteristics;
            return (ch & InputDeviceCharacteristics.Controller) != 0 &&
                   (ch & InputDeviceCharacteristics.HandTracking) == 0;
        }

        private static void ReadXRControllerTriggersAndButtons(ref float throttle, ref float brake, ref bool nitroBtn)
        {
            var rightDev = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if (IsPhysicalXRController(rightDev))
            {
                if (rightDev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.trigger, out float xrThrottle))
                    throttle = Mathf.Max(throttle, xrThrottle);
                if (rightDev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton, out bool xrNitroA) && xrNitroA)
                    nitroBtn = true;
                if (rightDev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.secondaryButton, out bool xrNitroB) && xrNitroB)
                    nitroBtn = true;
            }

            var leftDev = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            if (IsPhysicalXRController(leftDev) && leftDev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.trigger, out float xrBrake))
                brake = Mathf.Max(brake, xrBrake);
        }

#if ENABLE_INPUT_SYSTEM
        private static void ReadInputSystemXRTriggers(ref float throttle, ref float brake)
        {
            var devices = UnityEngine.InputSystem.InputSystem.devices;
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i] is not UnityEngine.InputSystem.XR.XRController xrc || !xrc.added) continue;
                var trig = xrc.TryGetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("trigger");
                if (trig == null) continue;
                float val = trig.ReadValue();
                if (val <= 0.01f) continue;

                var usages = xrc.usages;
                for (int u = 0; u < usages.Count; u++)
                {
                    if (usages[u] == UnityEngine.InputSystem.CommonUsages.RightHand)
                    {
                        throttle = Mathf.Max(throttle, val);
                        break;
                    }
                    if (usages[u] == UnityEngine.InputSystem.CommonUsages.LeftHand)
                    {
                        brake = Mathf.Max(brake, val);
                        break;
                    }
                }
            }
        }
#endif

        private static float ApplyTriggerDeadzone(float raw, float deadzone)
        {
            if (raw <= deadzone) return 0f;
            return Mathf.Clamp01((raw - deadzone) / Mathf.Max(0.01f, 1f - deadzone));
        }

        private bool IsPausePressed()
        {
            if (Time.unscaledTime < nextAllowedPauseToggleTime)
            {
                prevLeftXHeld = ReadLeftXControllerButtonHeld();
                return false;
            }

            bool pressed =
                OVRInput.GetDown(OVRInput.RawButton.X, OVRInput.Controller.Touch) ||
                OVRInput.GetDown(OVRInput.RawButton.X, OVRInput.Controller.LTouch) ||
                OVRInput.GetDown(OVRInput.Button.Three) ||
                OVRInput.GetDown(OVRInput.RawButton.Start, OVRInput.Controller.Touch) ||
                OVRInput.GetDown(OVRInput.RawButton.Start, OVRInput.Controller.LTouch);

            bool xrLeftXHeld = ReadLeftXControllerButtonHeld();
            if (xrLeftXHeld && !prevLeftXHeld)
                pressed = true;
            prevLeftXHeld = xrLeftXHeld;

#if ENABLE_INPUT_SYSTEM
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame) pressed = true;
#endif
            if (pressed)
                nextAllowedPauseToggleTime = Time.unscaledTime + 0.35f;
            return pressed;
        }

        private static bool ReadLeftXControllerButtonHeld()
        {
            if (OVRInput.Get(OVRInput.RawButton.X, OVRInput.Controller.Touch) ||
                OVRInput.Get(OVRInput.RawButton.X, OVRInput.Controller.LTouch))
                return true;

            var leftDev = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.LeftHand);
            if (leftDev.isValid &&
                (leftDev.characteristics & UnityEngine.XR.InputDeviceCharacteristics.Controller) != 0 &&
                (leftDev.characteristics & UnityEngine.XR.InputDeviceCharacteristics.HandTracking) == 0 &&
                leftDev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton, out bool xPressed))
            {
                return xPressed;
            }
            return false;
        }

        private void CacheDrivingRayInteractors()
        {
            var root = transform.root;
            rigRayInteractors = root.GetComponentsInChildren<RayInteractor>(true);
            int n = rigRayInteractors != null ? rigRayInteractors.Length : 0;
            rigRaySelectors = new ControllerSelector[n];
            rigRayVisuals = new GameObject[n];
            rigRayIsLeft = new bool[n];
            for (int i = 0; i < n; i++)
            {
                var r = rigRayInteractors[i];
                if (r == null) continue;
                rigRaySelectors[i] = r.GetComponentInChildren<ControllerSelector>(true);
                for (Transform t = r.transform; t != null && !rigRayIsLeft[i]; t = t.parent)
                    rigRayIsLeft[i] = t.name == "ComprehensiveInteractorsLeft";
                var vis = r.transform.Find("Visuals");
                if (vis != null) rigRayVisuals[i] = vis.gameObject;
            }
        }

        private bool WantsSeatPointer(bool left) => seatControl != null && seatControl.WantsPointer(left);

        private void SetDrivingRayInteractorsEnabled(bool allowLeft, bool allowRight)
        {
            if (leftRaysActive == allowLeft && rightRaysActive == allowRight) return;
            leftRaysActive = allowLeft;
            rightRaysActive = allowRight;
            if (rigRayInteractors == null) return;
            for (int i = 0; i < rigRayInteractors.Length; i++)
            {
                bool allowRays = rigRayIsLeft[i] ? allowLeft : allowRight;
                if (rigRayInteractors[i] != null) rigRayInteractors[i].enabled = allowRays;
                if (rigRaySelectors[i] != null) rigRaySelectors[i].enabled = allowRays;
                if (rigRayVisuals[i] != null) rigRayVisuals[i].SetActive(allowRays);
            }
        }

        private void CacheControllerGrabRig()
        {
            var rig = transform.root.Find("Player/[BuildingBlock] OVRComprehensiveInteractionRig");
            if (rig == null) return;

            string[] sides = { "ComprehensiveInteractorsLeft", "ComprehensiveInteractorsRight" };
            for (int i = 0; i < sides.Length; i++)
            {
                var sideT = rig.Find(sides[i]);
                if (sideT == null) continue;
                ctrlFolderSides[i] = sideT.Find("Interactors/Controller")?.gameObject;
                ctrlNoHandSides[i] = sideT.Find("Interactors/Controller and No Hand")?.gameObject;
                ctrlHandSides[i] = sideT.Find("Interactors/Controller and Hand")?.gameObject;
                ctrlNoHandTrackers[i] = sideT.Find("Interactors/ActiveStatesTrackers/Controller and No Hand")?.GetComponent<ActiveStateTracker>();
                ctrlHandTrackers[i] = sideT.Find("Interactors/ActiveStatesTrackers/Controller and Hand")?.GetComponent<ActiveStateTracker>();

                // Widen grab sphere slightly for comfortable cockpit wheel/shifter grabbing
                var grabLocCol = sideT.Find("Interactors/Controller and No Hand/ControllerGrabInteractor/ControllerGrabLocation")?.GetComponent<SphereCollider>();
                if (grabLocCol != null && grabLocCol.radius < 0.065f)
                    grabLocCol.radius = 0.065f;
            }
        }

        private void SyncControllerGrabRig()
        {
            // Keep Grip-button ControllerGrabInteractor active whenever Controllers are tracked, even when
            // Natural VR hand poses coexist, and keep HandGrabAPI Controller-and-Hand disabled so Triggers
            // stay strictly dedicated to Accelerate / Brake.
            for (int i = 0; i < 2; i++)
            {
                if (ctrlNoHandTrackers[i] != null && ctrlNoHandTrackers[i].enabled)
                    ctrlNoHandTrackers[i].enabled = false;
                if (ctrlHandTrackers[i] != null && ctrlHandTrackers[i].enabled)
                    ctrlHandTrackers[i].enabled = false;
                if (ctrlHandSides[i] != null && ctrlHandSides[i].activeSelf)
                    ctrlHandSides[i].SetActive(false);

                if (ctrlFolderSides[i] != null && ctrlNoHandSides[i] != null)
                {
                    bool shouldBeActive = ctrlFolderSides[i].activeSelf;
                    if (ctrlNoHandSides[i].activeSelf != shouldBeActive)
                        ctrlNoHandSides[i].SetActive(shouldBeActive);
                }
            }
        }

        private bool AnyWheelGrounded() =>
            (wheelFL != null && wheelFL.isGrounded) ||
            (wheelFR != null && wheelFR.isGrounded) ||
            (wheelRL != null && wheelRL.isGrounded) ||
            (wheelRR != null && wheelRR.isGrounded);

        private void ConfigureRigidbody()
        {
            if (carRb == null) return;
            carRb.mass = 1935f; // Lexus LC 500 curb weight ~1935 kg
            carRb.linearDamping = 0.03f;
            carRb.angularDamping = 1.6f;
            carRb.centerOfMass = new Vector3(0f, 0.34f, 0.10f);
            carRb.interpolation = RigidbodyInterpolation.Interpolate;
            carRb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            carRb.solverIterations = 8;
            carRb.solverVelocityIterations = 2;
        }

        private void ConfigureWheelSubstepsAndTraction()
        {
            WheelCollider[] wcs = { wheelFL, wheelFR, wheelRL, wheelRR };
            for (int i = 0; i < wcs.Length; i++)
            {
                var wc = wcs[i];
                if (wc == null) continue;
                wc.ConfigureVehicleSubsteps(12f, 8, 4);
                WheelFrictionCurve fwd = wc.forwardFriction;
                fwd.extremumSlip = 0.42f;
                fwd.extremumValue = 1.42f;
                fwd.asymptoteSlip = 0.95f;
                fwd.asymptoteValue = 1.28f;
                fwd.stiffness = RollingGrip;
                wc.forwardFriction = fwd;
            }
        }

        private void CacheInitialTransforms()
        {
            startPosition = transform.position;
            startRotation = transform.rotation;

            WheelCollider[] wcs = { wheelFL, wheelFR, wheelRL, wheelRR };
            for (int i = 0; i < 4; i++)
            {
                wheelRestCenterY[i] = wcs[i] != null ? wcs[i].transform.localPosition.y - wcs[i].suspensionDistance * 0.5f : 0.4386f;
                if (visualWheels != null && i < visualWheels.Length && visualWheels[i] != null)
                {
                    wheelRestCarPos[i] = transform.InverseTransformPoint(visualWheels[i].position);
                    wheelRestCarRot[i] = Quaternion.Inverse(transform.rotation) * visualWheels[i].rotation;
                }
                if (visualCalipers != null && i < visualCalipers.Length && visualCalipers[i] != null)
                {
                    caliperRestCarPos[i] = transform.InverseTransformPoint(visualCalipers[i].position);
                    caliperRestCarRot[i] = Quaternion.Inverse(transform.rotation) * visualCalipers[i].rotation;
                }
            }
            visualsCached = true;
        }

        /// <summary>The mirrored car model has its left wheels on the right, so they follow the other colliders.</summary>
        public void SwapVisualWheelSides()
        {
            for (int i = 0; i < 4; i += 2)
            {
                (visualWheels[i], visualWheels[i + 1]) = (visualWheels[i + 1], visualWheels[i]);
                (visualCalipers[i], visualCalipers[i + 1]) = (visualCalipers[i + 1], visualCalipers[i]);
            }
        }

        private static void PulseNitroHaptic()
        {
            GameSettings.Vibrate(0.8f, 0.25f, OVRInput.Controller.RTouch);
        }
    }
}
