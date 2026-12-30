using UnityEngine;
using Oculus.Interaction;
using Oculus.Interaction.HandGrab;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Interactive VR steering wheel powered by Meta XR Interaction SDK (Grabbable, GrabInteractable,
    /// HandGrabInteractable, TouchHandGrabInteractable) as a custom ITransformer.
    /// Supports 1-hand and 2-hand physical wheel rim rotation around the tilted steering column axis,
    /// hover/grab rim glow & controller haptics, realistic speed-dependent self-centering caster torque,
    /// and Windows/Editor keyboard assist steering when not grabbed.
    /// </summary>
    public class VRSteeringWheel : MonoBehaviour, ITransformer
    {
        [Header("Steering Geometry")]
        [SerializeField] private Transform steeringWheelPivot;
        [SerializeField] private Transform visualMeshTransform;
        [SerializeField] private float maxWheelRotationDeg = 400f;
        [SerializeField] private float rimRadius = 0.19f;

        [Header("Feel & Assist")]
        [SerializeField] private float selfCenterSpeedDeg = 420f;
        [SerializeField] private float assistSteerSpeedDeg = 540f;

        [Header("Meta ISDK Grab Components")]
        [SerializeField] private Grabbable isdkGrabbable;
        [SerializeField] private GrabInteractable isdkGrabInteractable;
        [SerializeField] private HandGrabInteractable isdkHandGrabInteractable;
        [SerializeField] private TouchHandGrabInteractable isdkTouchGrabInteractable;
        [SerializeField] private Renderer rimHighlightRenderer;

        [Header("VR Hand References")]
        [SerializeField] private Transform leftHandAnchor;
        [SerializeField] private Transform rightHandAnchor;
        [SerializeField] private OVRHand leftOvrHand;
        [SerializeField] private OVRHand rightOvrHand;

        private const float ReturnStep = 0.01f;           // seconds: keeps the return the same at any frame rate
        private const float MaxReturnSpeedDeg = 900f;     // a real rack does not spin back faster than this

        private Quaternion baseLocalRotation = Quaternion.identity;
        private Vector3 visualRelPos;
        private Quaternion visualRelRot = Quaternion.identity;
        private bool hasVisualRel;
        private float currentWheelAngle;
        private float targetWheelAngle;
        private float wheelAngularVelDeg;
        private int prevTransformPointsCount;
        private float hapticAngleAccum;
        private bool lockStopHapticArmed = true;
        private float currentCornerLoadNorm;

        private IGrabbable grabbableRef;
        private bool usingTwoHandTransform;
        private Vector2 prevDir1H = Vector2.up;
        private Vector2 prevHandsVec2H = Vector2.right;
        private bool leftGrabbing;
        private bool rightGrabbing;
        private bool prevLeftGrabbing;
        private bool prevRightGrabbing;
        private const int DirectLeftGrabId = -1910001;
        private const int DirectRightGrabId = -1910002;

        private bool hasInitialized;
        private bool latestInputAllowed = true;
        private float hapticClearTimeLeft;
        private float hapticClearTimeRight;
        private MaterialPropertyBlock mpb;
        private bool directLeftGrabbing;
        private bool directRightGrabbing;
        private SphereCollider[] cachedRimColliders;
        private Transform leftControllerGrabLoc;
        private Transform rightControllerGrabLoc;
        private bool resolvedGrabLocations;

        public float MaxWheelRotationDeg => Application.isPlaying ? Core.GameSettings.SteeringLockDegrees : maxWheelRotationDeg;
        public float WheelAngleDegrees => currentWheelAngle;
        public float SteerNormalized => Mathf.Clamp(currentWheelAngle / Mathf.Max(1f, MaxWheelRotationDeg), -1f, 1f);
        public float RimRadius => rimRadius;
        public bool IsGrabbed => Application.isPlaying && (
            directLeftGrabbing || directRightGrabbing ||
            (isdkGrabbable != null && isdkGrabbable.SelectingPointsCount > 0));
        public bool IsLeftHandGrabbing => leftGrabbing;
        public bool IsRightHandGrabbing => rightGrabbing;
        public int GrabCount => Application.isPlaying && isdkGrabbable != null ? isdkGrabbable.SelectingPointsCount : 0;
        public bool IsHovered => Application.isPlaying && (
            (isdkGrabInteractable != null && isdkGrabInteractable.State == InteractableState.Hover) ||
            (isdkHandGrabInteractable != null && isdkHandGrabInteractable.State == InteractableState.Hover) ||
            (isdkTouchGrabInteractable != null && isdkTouchGrabInteractable.State == InteractableState.Hover));

        public void Configure(
            Transform wheelPivot,
            Transform visualMesh,
            Transform leftAnchor,
            Transform rightAnchor,
            OVRHand leftHand = null,
            OVRHand rightHand = null)
        {
            steeringWheelPivot = wheelPivot;
            visualMeshTransform = visualMesh;
            leftHandAnchor = leftAnchor;
            rightHandAnchor = rightAnchor;
            leftOvrHand = leftHand;
            rightOvrHand = rightHand;
            AutoResolveISDK();
            InitPivot();
        }

        public void ConfigureISDK(
            Grabbable grabbable,
            GrabInteractable grabInteractable,
            HandGrabInteractable handGrabInteractable,
            TouchHandGrabInteractable touchGrabInteractable = null,
            Renderer highlightRenderer = null)
        {
            isdkGrabbable = grabbable;
            isdkGrabInteractable = grabInteractable;
            isdkHandGrabInteractable = handGrabInteractable;
            isdkTouchGrabInteractable = touchGrabInteractable;
            if (highlightRenderer != null) rimHighlightRenderer = highlightRenderer;
            WireISDKTransformers();
            UpdateHighlightVisual();
        }

        private void Awake()
        {
            mpb = new MaterialPropertyBlock();
            InitPivot();
            AutoResolveHandAnchors();
            AutoResolveISDK();
            WireISDKTransformers();
            UpdateHighlightVisual();
        }

        private void LateUpdate()
        {
            // Keep visual mesh locked to SteeringWheelPivot even across physics/ISDK update ordering
            if (Application.isPlaying && hasInitialized)
                ApplyPivotVisual();
        }

        private void InitPivot()
        {
            if (steeringWheelPivot == null) steeringWheelPivot = transform;
            baseLocalRotation = steeringWheelPivot.localRotation;
            if (visualMeshTransform != null && visualMeshTransform != steeringWheelPivot)
            {
                // Ensure pivot is at rest when caching relative rigid-body offset
                steeringWheelPivot.localRotation = baseLocalRotation;
                visualRelPos = steeringWheelPivot.InverseTransformPoint(visualMeshTransform.position);
                visualRelRot = Quaternion.Inverse(steeringWheelPivot.rotation) * visualMeshTransform.rotation;
                hasVisualRel = true;
            }
            hasInitialized = true;
        }

        public Transform VisualMesh => visualMeshTransform;

        /// <summary>The car model around the wheel was mirrored: mirror the wheel mesh back, so its logo and buttons read right.</summary>
        public void HandleDriveSideChanged()
        {
            if (visualMeshTransform == null || visualMeshTransform == steeringWheelPivot) return;
            Vector3 s = visualMeshTransform.localScale;
            visualMeshTransform.localScale = new Vector3(-s.x, s.y, s.z);
            ApplyPivotVisual();
        }

        public void Initialize(IGrabbable grabbable)
        {
            grabbableRef = grabbable;
            if (!hasInitialized) InitPivot();
        }

        public void BeginTransform()
        {
            if (!hasInitialized) InitPivot();
            targetWheelAngle = currentWheelAngle;
            hapticAngleAccum = 0f;
            lockStopHapticArmed = Mathf.Abs(currentWheelAngle) < MaxWheelRotationDeg - 8f;

            if (grabbableRef == null || grabbableRef.GrabPoints == null || grabbableRef.GrabPoints.Count == 0)
            {
                usingTwoHandTransform = false;
                prevTransformPointsCount = 0;
                RefreshGrabbingHandsAndHaptics();
                return;
            }

            GetColumnWorldOrientation(out Vector3 wheelPos, out Quaternion colRot);
            var points = grabbableRef.GrabPoints;
            prevTransformPointsCount = points.Count;
            BaselineTransformVectors(points, wheelPos, colRot);
            RefreshGrabbingHandsAndHaptics();
            UpdateHighlightVisual();
        }

        private void BaselineTransformVectors(System.Collections.Generic.IReadOnlyList<Pose> points, Vector3 wheelPos, Quaternion colRot)
        {
            if (points.Count >= 2)
            {
                Vector2 p0 = ToWheelPlane(points[0].position, wheelPos, colRot);
                Vector2 p1 = ToWheelPlane(points[1].position, wheelPos, colRot);
                Vector2 diff = p1 - p0;
                if (diff.sqrMagnitude > 0.0020f)
                {
                    usingTwoHandTransform = true;
                    prevHandsVec2H = diff.normalized;
                    return;
                }
            }

            usingTwoHandTransform = false;
            Vector2 singlePos = ToWheelPlane(points[0].position, wheelPos, colRot);
            prevDir1H = singlePos.sqrMagnitude > 0.0020f ? singlePos.normalized : Vector2.up;
        }

        public void UpdateTransform()
        {
            if (!hasInitialized) InitPivot();
            if (grabbableRef == null || grabbableRef.GrabPoints == null || grabbableRef.GrabPoints.Count == 0)
                return;

            GetColumnWorldOrientation(out Vector3 wheelPos, out Quaternion colRot);
            var points = grabbableRef.GrabPoints;

            // Re-baseline cleanly on 1-hand <-> 2-hand transition frame so letting go of one hand never kicks the wheel
            if (points.Count != prevTransformPointsCount)
            {
                prevTransformPointsCount = points.Count;
                BaselineTransformVectors(points, wheelPos, colRot);
                ApplyPivotVisual();
                RefreshGrabbingHandsAndHaptics();
                UpdateHighlightVisual();
                return;
            }

            float deltaDeg = 0f;

            if (usingTwoHandTransform && points.Count >= 2)
            {
                Vector2 p0 = ToWheelPlane(points[0].position, wheelPos, colRot);
                Vector2 p1 = ToWheelPlane(points[1].position, wheelPos, colRot);
                Vector2 diff = p1 - p0;
                if (diff.sqrMagnitude > 0.0025f)
                {
                    Vector2 curHandsVec = diff.normalized;
                    float signedCcw = Vector2.SignedAngle(prevHandsVec2H, curHandsVec);
                    prevHandsVec2H = curHandsVec;
                    if (Mathf.Abs(signedCcw) < 75f)
                        deltaDeg = -signedCcw;
                }
            }
            else
            {
                Vector2 p0 = ToWheelPlane(points[0].position, wheelPos, colRot);
                float sqMag = p0.sqrMagnitude;
                if (sqMag >= 0.0020f)
                {
                    // Attenuate angular rate close to the steering hub so crossing spokes never spins wildly
                    float leverGain = Mathf.Clamp01((Mathf.Sqrt(sqMag) - 0.045f) / 0.065f);
                    Vector2 curDir = p0.normalized;
                    float signedCcw = Vector2.SignedAngle(prevDir1H, curDir);
                    prevDir1H = curDir;
                    if (Mathf.Abs(signedCcw) < 75f)
                        deltaDeg = -signedCcw * leverGain;
                }
            }

            float maxDeg = MaxWheelRotationDeg;
            targetWheelAngle = Mathf.Clamp(targetWheelAngle + deltaDeg, -maxDeg, maxDeg);
            targetWheelAngle = Mathf.Clamp(targetWheelAngle, currentWheelAngle - 52f, currentWheelAngle + 52f);
            ApplyPivotVisual();
            RefreshGrabbingHandsAndHaptics();
            UpdateHighlightVisual();
        }

        public void EndTransform()
        {
            usingTwoHandTransform = false;
            prevTransformPointsCount = 0;
            targetWheelAngle = currentWheelAngle;
            RefreshGrabbingHandsAndHaptics();
            UpdateHighlightVisual();
        }

        public void ResetWheel()
        {
            currentWheelAngle = 0f;
            targetWheelAngle = 0f;
            wheelAngularVelDeg = 0f;
            hapticAngleAccum = 0f;
            lockStopHapticArmed = true;
            prevTransformPointsCount = 0;
            leftGrabbing = false;
            rightGrabbing = false;
            prevLeftGrabbing = false;
            prevRightGrabbing = false;
            usingTwoHandTransform = false;
            ApplyPivotVisual();
            UpdateHighlightVisual();
        }

        public void SetWheelAngleForTest(float degrees)
        {
            if (!hasInitialized) InitPivot();
            float maxDeg = MaxWheelRotationDeg;
            currentWheelAngle = Mathf.Clamp(degrees, -maxDeg, maxDeg);
            targetWheelAngle = currentWheelAngle;
            wheelAngularVelDeg = 0f;
            ApplyPivotVisual();
        }

        public void UpdateSteering(
            float forwardSpeedMs,
            bool inputAllowed,
            bool leftBlockedByOtherGrab,
            bool rightBlockedByOtherGrab,
            float dt,
            float lateralLoad = 0f)
        {
            latestInputAllowed = inputAllowed;
            if (!hasInitialized) InitPivot();

            float maxDeg = MaxWheelRotationDeg;
            currentWheelAngle = Mathf.Clamp(currentWheelAngle, -maxDeg, maxDeg);
            targetWheelAngle = Mathf.Clamp(targetWheelAngle, -maxDeg, maxDeg);
            currentCornerLoadNorm = Mathf.Clamp01(lateralLoad);

            if (hapticClearTimeLeft > 0f && Time.unscaledTime >= hapticClearTimeLeft)
            {
                hapticClearTimeLeft = 0f;
                Core.GameSettings.Vibrate(0f, 0f, OVRInput.Controller.LTouch);
            }
            if (hapticClearTimeRight > 0f && Time.unscaledTime >= hapticClearTimeRight)
            {
                hapticClearTimeRight = 0f;
                Core.GameSettings.Vibrate(0f, 0f, OVRInput.Controller.RTouch);
            }

            SetISDKInteractablesEnabled(true);

            if (!inputAllowed)
            {
                AutoResolveHandAnchors();
                ReleaseDirectGrabs();
                RefreshGrabbingHandsAndHaptics();
                if (!IsGrabbed)
                {
                    wheelAngularVelDeg = 0f;
                    currentWheelAngle = Mathf.MoveTowards(currentWheelAngle, 0f, selfCenterSpeedDeg * 0.6f * dt);
                    targetWheelAngle = currentWheelAngle;
                }
                ApplyPivotVisual();
                UpdateHighlightVisual();
                return;
            }

            AutoResolveHandAnchors();
            UpdateDirectGripGrab(leftBlockedByOtherGrab, rightBlockedByOtherGrab);
            RefreshGrabbingHandsAndHaptics();

            float safeDt = Mathf.Max(dt, 0.0001f);
            float weight = Core.GameSettings.SteeringWeight.Value;

            if (IsGrabbed)
            {
                // Weighted column damping & speed-loaded rack resistance removes loose floating/twitchiness
                float maxTurnRate = Mathf.Lerp(920f, 390f, weight) * Mathf.Lerp(1.0f, 0.78f, currentCornerLoadNorm);
                float followStiff = Mathf.Lerp(28f, 11.5f, weight);
                float prevAngle = currentWheelAngle;
                float smoothed = Mathf.Lerp(currentWheelAngle, targetWheelAngle, 1f - Mathf.Exp(-followStiff * safeDt));
                currentWheelAngle = Mathf.Clamp(Mathf.MoveTowards(currentWheelAngle, smoothed, maxTurnRate * safeDt), -maxDeg, maxDeg);
                wheelAngularVelDeg = (currentWheelAngle - prevAngle) / safeDt;

                float stepMoved = Mathf.Abs(currentWheelAngle - prevAngle);
                hapticAngleAccum += stepMoved;
                if (hapticAngleAccum >= 30f)
                {
                    hapticAngleAccum %= 30f;
                    float tickAmp = 0.045f + 0.085f * weight + 0.065f * currentCornerLoadNorm;
                    PulseGrabHandsHaptic(tickAmp, 0.022f);
                }
                if (Mathf.Abs(currentWheelAngle) >= maxDeg - 1.5f)
                {
                    if (lockStopHapticArmed)
                    {
                        lockStopHapticArmed = false;
                        PulseGrabHandsHaptic(0.28f, 0.055f);
                    }
                }
                else if (Mathf.Abs(currentWheelAngle) < maxDeg - 12f)
                {
                    lockStopHapticArmed = true;
                }
            }
            else
            {
                float assistInput = ReadKeyboardSteerOnly();
                if (Mathf.Abs(assistInput) > 0.04f)
                {
                    // Multi-turn keyboard assist scales lock smoothly with speed & weight so corners feel composed
                    float speedFactor = Mathf.Clamp(52f / Mathf.Max(1f, forwardSpeedMs * forwardSpeedMs), 0.07f, 1f);
                    float targetDeg = assistInput * maxDeg * speedFactor;
                    float rate = assistSteerSpeedDeg * Mathf.Lerp(0.30f, 1f, speedFactor) * Mathf.Lerp(1.1f, 0.72f, weight);
                    currentWheelAngle = Mathf.MoveTowards(currentWheelAngle, targetDeg, rate * safeDt);
                    wheelAngularVelDeg = 0f;
                }
                else
                {
                    // A released wheel is pulled straight by the front tyres: not at all when the car stands, briskly once it
                    // rolls. Damped just enough to stop in the middle without swinging past it.
                    float rolling = Mathf.Clamp01((forwardSpeedMs - 1.1f) / 12f);
                    float pull = forwardSpeedMs > 1.1f
                        ? Mathf.Lerp(3.2f, 8.5f, rolling) * Mathf.Lerp(1.12f, 0.92f, weight) * Mathf.Lerp(1f, 0.8f, currentCornerLoadNorm)
                        : 0f;
                    float damping = pull > 0f ? 1.9f * pull : 10f;
                    for (float left = Mathf.Min(safeDt, 0.1f); left > 0f; left -= ReturnStep)
                    {
                        float step = Mathf.Min(left, ReturnStep);
                        wheelAngularVelDeg += (-currentWheelAngle * pull * pull - wheelAngularVelDeg * damping) * step;
                        wheelAngularVelDeg = Mathf.Clamp(wheelAngularVelDeg, -MaxReturnSpeedDeg, MaxReturnSpeedDeg);
                        currentWheelAngle = Mathf.Clamp(currentWheelAngle + wheelAngularVelDeg * step, -maxDeg, maxDeg);
                    }
                    if (Mathf.Abs(currentWheelAngle) < 0.4f && Mathf.Abs(wheelAngularVelDeg) < 6f && forwardSpeedMs > 1.1f)
                    {
                        currentWheelAngle = 0f;
                        wheelAngularVelDeg = 0f;
                    }
                }
                targetWheelAngle = currentWheelAngle;
            }

            ApplyPivotVisual();
            UpdateHighlightVisual();
        }

        private void PulseGrabHandsHaptic(float strength, float duration)
        {
            if (leftGrabbing) PulseHaptic(OVRInput.Controller.LTouch, strength, duration);
            if (rightGrabbing) PulseHaptic(OVRInput.Controller.RTouch, strength, duration);
        }

        private bool IsTransformInputAllowed()
        {
            if (!latestInputAllowed) return false;
            var gm = Core.EndlessGameManager.Instance;
            return gm == null || gm.CurrentState == Core.GameState.Playing;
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

        private void GetColumnWorldOrientation(out Vector3 wheelPos, out Quaternion colRot)
        {
            wheelPos = steeringWheelPivot != null ? steeringWheelPivot.position : transform.position;
            colRot = steeringWheelPivot != null && steeringWheelPivot.parent != null
                ? steeringWheelPivot.parent.rotation * baseLocalRotation
                : baseLocalRotation;
        }

        private static Vector2 ToWheelPlane(Vector3 worldPos, Vector3 wheelPos, Quaternion colRot)
        {
            Vector3 inPlane = Quaternion.Inverse(colRot) * (worldPos - wheelPos);
            return new Vector2(inPlane.x, inPlane.y);
        }

        private void RefreshGrabbingHandsAndHaptics()
        {
            bool lGrab = false;
            bool rGrab = false;

            InspectSelectingInteractors(isdkGrabInteractable, ref lGrab, ref rGrab);
            InspectSelectingInteractors(isdkHandGrabInteractable, ref lGrab, ref rGrab);
            InspectSelectingInteractors(isdkTouchGrabInteractable, ref lGrab, ref rGrab);

            if (directLeftGrabbing) lGrab = true;
            if (directRightGrabbing) rGrab = true;

            if (!lGrab && !rGrab && IsGrabbed && grabbableRef != null && grabbableRef.GrabPoints != null)
            {
                foreach (var pt in grabbableRef.GrabPoints)
                {
                    if (IsPoseCloserToLeft(pt.position)) lGrab = true;
                    else rGrab = true;
                }
            }

            leftGrabbing = lGrab;
            rightGrabbing = rGrab;

            if (leftGrabbing && !prevLeftGrabbing)
                PulseHaptic(OVRInput.Controller.LTouch, 0.16f, 0.045f);
            if (rightGrabbing && !prevRightGrabbing)
                PulseHaptic(OVRInput.Controller.RTouch, 0.16f, 0.045f);

            prevLeftGrabbing = leftGrabbing;
            prevRightGrabbing = rightGrabbing;
        }

        private void InspectSelectingInteractors(IInteractableView view, ref bool lGrab, ref bool rGrab)
        {
            if (view == null) return;
            foreach (var iv in view.SelectingInteractorViews)
            {
                var mb = iv as MonoBehaviour;
                if (mb == null) continue;
                if (DetermineInteractorSide(mb.transform, out bool isLeft))
                {
                    if (isLeft) lGrab = true;
                    else rGrab = true;
                }
            }
        }

        private bool DetermineInteractorSide(Transform t, out bool isLeft)
        {
            Transform cur = t;
            while (cur != null)
            {
                string n = cur.name;
                if (n.IndexOf("Left", System.StringComparison.OrdinalIgnoreCase) >= 0) { isLeft = true; return true; }
                if (n.IndexOf("Right", System.StringComparison.OrdinalIgnoreCase) >= 0) { isLeft = false; return true; }
                cur = cur.parent;
            }
            isLeft = IsPoseCloserToLeft(t.position);
            return true;
        }

        private bool IsPoseCloserToLeft(Vector3 worldPos)
        {
            if (leftHandAnchor != null && rightHandAnchor != null)
                return (worldPos - leftHandAnchor.position).sqrMagnitude <= (worldPos - rightHandAnchor.position).sqrMagnitude;

            Vector3 localPos = steeringWheelPivot != null ? steeringWheelPivot.InverseTransformPoint(worldPos) : transform.InverseTransformPoint(worldPos);
            return localPos.x <= 0f;
        }

        private void UpdateHighlightVisual()
        {
            if (rimHighlightRenderer == null) return;
            if (mpb == null) mpb = new MaterialPropertyBlock();

            bool grabbed = IsGrabbed;
            bool hovered = !grabbed && IsHovered;

            if (!grabbed && !hovered)
            {
                rimHighlightRenderer.enabled = false;
                return;
            }

            rimHighlightRenderer.enabled = true;
            Color col = grabbed
                ? new Color(1.0f, 0.78f, 0.22f, 0.72f)
                : new Color(0.28f, 0.94f, 1.0f, 0.58f);
            float emissionMul = grabbed ? 2.4f : 2.0f;

            mpb.SetColor("_BaseColor", col);
            mpb.SetColor("_EmissionColor", new Color(col.r, col.g, col.b, 1f) * emissionMul);
            rimHighlightRenderer.SetPropertyBlock(mpb);
        }

        private void ApplyPivotVisual()
        {
            if (steeringWheelPivot == null) return;
            steeringWheelPivot.localRotation = baseLocalRotation * Quaternion.AngleAxis(-currentWheelAngle, Vector3.forward);

            if (hasVisualRel && visualMeshTransform != null)
            {
                visualMeshTransform.position = steeringWheelPivot.TransformPoint(visualRelPos);
                visualMeshTransform.rotation = steeringWheelPivot.rotation * visualRelRot;
            }
        }

        private static float ReadKeyboardSteerOnly()
        {
#if (UNITY_EDITOR || UNITY_STANDALONE) && ENABLE_INPUT_SYSTEM
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null)
            {
                float k = 0f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) k -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) k += 1f;
                return k;
            }
#endif
            return 0f;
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
            ResolveControllerGrabLocations(root, ref leftControllerGrabLoc, ref rightControllerGrabLoc, ref resolvedGrabLocations);
        }

        internal static void ResolveControllerGrabLocations(
            Transform root,
            ref Transform leftGrabLoc,
            ref Transform rightGrabLoc,
            ref bool resolved)
        {
            if (resolved || root == null) return;
            resolved = true;

            Transform fallbackLeft = null;
            Transform fallbackRight = null;
            var all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i];
                if (t == null || t.name != "ControllerGrabLocation") continue;

                bool isLeft = false;
                bool isRight = false;
                bool isPreferred = false;
                Transform cur = t.parent;
                while (cur != null && cur != root)
                {
                    string n = cur.name;
                    if (n.IndexOf("Left", System.StringComparison.OrdinalIgnoreCase) >= 0) isLeft = true;
                    if (n.IndexOf("Right", System.StringComparison.OrdinalIgnoreCase) >= 0) isRight = true;
                    if (n.IndexOf("Controller and No Hand", System.StringComparison.OrdinalIgnoreCase) >= 0) isPreferred = true;
                    cur = cur.parent;
                }

                if (isLeft && !isRight)
                {
                    if (isPreferred) leftGrabLoc = t;
                    else if (fallbackLeft == null) fallbackLeft = t;
                }
                else if (isRight && !isLeft)
                {
                    if (isPreferred) rightGrabLoc = t;
                    else if (fallbackRight == null) fallbackRight = t;
                }
            }

            if (leftGrabLoc == null) leftGrabLoc = fallbackLeft;
            if (rightGrabLoc == null) rightGrabLoc = fallbackRight;
        }

        internal static float ReadControllerGripValue(bool isLeft)
        {
            float grip = OVRInput.Get(
                isLeft ? OVRInput.RawAxis1D.LHandTrigger : OVRInput.RawAxis1D.RHandTrigger,
                OVRInput.Controller.Touch);
            if (grip < 0.05f)
            {
                grip = Mathf.Max(grip, OVRInput.Get(
                    isLeft ? OVRInput.RawAxis1D.LHandTrigger : OVRInput.RawAxis1D.RHandTrigger,
                    isLeft ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch));
            }
            if (grip < 0.05f)
            {
                var dev = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(
                    isLeft ? UnityEngine.XR.XRNode.LeftHand : UnityEngine.XR.XRNode.RightHand);
                if (dev.isValid &&
                    (dev.characteristics & UnityEngine.XR.InputDeviceCharacteristics.Controller) != 0 &&
                    (dev.characteristics & UnityEngine.XR.InputDeviceCharacteristics.HandTracking) == 0 &&
                    dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.grip, out float xrGrip))
                {
                    grip = Mathf.Max(grip, xrGrip);
                }
            }
            return grip;
        }

        private void UpdateDirectGripGrab(bool leftBlocked, bool rightBlocked)
        {
            if (isdkGrabbable == null) return;

            bool isdkLeft = false;
            bool isdkRight = false;
            InspectSelectingInteractors(isdkGrabInteractable, ref isdkLeft, ref isdkRight);
            InspectSelectingInteractors(isdkHandGrabInteractable, ref isdkLeft, ref isdkRight);
            InspectSelectingInteractors(isdkTouchGrabInteractable, ref isdkLeft, ref isdkRight);

            UpdateDirectSideGrip(
                true, DirectLeftGrabId, leftHandAnchor, leftControllerGrabLoc,
                leftBlocked, isdkLeft, ref directLeftGrabbing);
            UpdateDirectSideGrip(
                false, DirectRightGrabId, rightHandAnchor, rightControllerGrabLoc,
                rightBlocked, isdkRight, ref directRightGrabbing);
        }

        private void UpdateDirectSideGrip(
            bool isLeft,
            int pointerId,
            Transform handAnchor,
            Transform grabLocation,
            bool blockedByOtherGrab,
            bool isdkSelectedThisSide,
            ref bool directGrabbing)
        {
            if (isdkSelectedThisSide || blockedByOtherGrab || handAnchor == null)
            {
                if (directGrabbing)
                {
                    Pose endPose = handAnchor != null
                        ? new Pose(handAnchor.position, handAnchor.rotation)
                        : Pose.identity;
                    SendDirectPointerRelease(isdkGrabbable, pointerId, endPose);
                    directGrabbing = false;
                }
                return;
            }

            float grip = ReadControllerGripValue(isLeft);
            Pose grabPose = new Pose(handAnchor.position, handAnchor.rotation);

            if (directGrabbing)
            {
                float distToRim = GetClosestRimDistance(handAnchor.position);
                if (grabLocation != null)
                    distToRim = Mathf.Min(distToRim, GetClosestRimDistance(grabLocation.position));

                if (grip < 0.35f || distToRim > 0.78f)
                {
                    SendDirectPointerRelease(isdkGrabbable, pointerId, grabPose);
                    directGrabbing = false;
                }
                else
                {
                    isdkGrabbable.ProcessPointerEvent(new PointerEvent(pointerId, PointerEventType.Move, grabPose, null));
                }
                return;
            }

            // Healthy ISDK GrabInteractor triggers at ~0.55; fallback engages at >= 0.60 if ISDK did not select.
            if (grip < 0.60f) return;

            float reachDist = GetClosestRimDistance(handAnchor.position);
            if (grabLocation != null)
                reachDist = Mathf.Min(reachDist, GetClosestRimDistance(grabLocation.position));

            if (reachDist <= 0.085f)
            {
                SendDirectPointerHoverSelect(isdkGrabbable, pointerId, grabPose);
                directGrabbing = true;
            }
        }

        internal static void SendDirectPointerHoverSelect(Grabbable grabbable, int pointerId, Pose pose)
        {
            if (grabbable == null) return;
            grabbable.ProcessPointerEvent(new PointerEvent(pointerId, PointerEventType.Hover, pose, null));
            grabbable.ProcessPointerEvent(new PointerEvent(pointerId, PointerEventType.Select, pose, null));
        }

        internal static void SendDirectPointerRelease(Grabbable grabbable, int pointerId, Pose pose)
        {
            if (grabbable == null) return;
            grabbable.ProcessPointerEvent(new PointerEvent(pointerId, PointerEventType.Unselect, pose, null));
            grabbable.ProcessPointerEvent(new PointerEvent(pointerId, PointerEventType.Unhover, pose, null));
        }

        private float GetClosestRimDistance(Vector3 worldPos)
        {
            if (cachedRimColliders == null || cachedRimColliders.Length == 0)
                cachedRimColliders = GetComponents<SphereCollider>();

            float minSurfaceDist = float.MaxValue;
            if (cachedRimColliders != null)
            {
                for (int i = 0; i < cachedRimColliders.Length; i++)
                {
                    SphereCollider col = cachedRimColliders[i];
                    if (col == null || !col.enabled) continue;
                    Vector3 centerW = col.transform.TransformPoint(col.center);
                    float scale = Mathf.Max(col.transform.lossyScale.x, Mathf.Max(col.transform.lossyScale.y, col.transform.lossyScale.z));
                    float surfaceDist = Vector3.Distance(worldPos, centerW) - (col.radius * scale);
                    if (surfaceDist < minSurfaceDist) minSurfaceDist = surfaceDist;
                }
            }

            if (minSurfaceDist < float.MaxValue) return Mathf.Max(0f, minSurfaceDist);

            GetColumnWorldOrientation(out Vector3 wheelPos, out Quaternion colRot);
            Vector3 local = Quaternion.Inverse(colRot) * (worldPos - wheelPos);
            float radialErr = Mathf.Abs(new Vector2(local.x, local.y).magnitude - rimRadius);
            return Mathf.Sqrt(radialErr * radialErr + local.z * local.z);
        }

        private void ReleaseDirectGrabs()
        {
            if (isdkGrabbable == null) return;
            if (directLeftGrabbing)
            {
                Pose p = leftHandAnchor != null ? new Pose(leftHandAnchor.position, leftHandAnchor.rotation) : Pose.identity;
                SendDirectPointerRelease(isdkGrabbable, DirectLeftGrabId, p);
                directLeftGrabbing = false;
            }
            if (directRightGrabbing)
            {
                Pose p = rightHandAnchor != null ? new Pose(rightHandAnchor.position, rightHandAnchor.rotation) : Pose.identity;
                SendDirectPointerRelease(isdkGrabbable, DirectRightGrabId, p);
                directRightGrabbing = false;
            }
        }

        private void OnDisable()
        {
            ReleaseDirectGrabs();
        }

        private void AutoResolveISDK()
        {
            if (isdkGrabbable == null) isdkGrabbable = GetComponent<Grabbable>();
            if (isdkGrabInteractable == null) isdkGrabInteractable = GetComponent<GrabInteractable>();
            if (isdkHandGrabInteractable == null) isdkHandGrabInteractable = GetComponent<HandGrabInteractable>();
            if (isdkTouchGrabInteractable == null) isdkTouchGrabInteractable = GetComponent<TouchHandGrabInteractable>();
        }

        private void WireISDKTransformers()
        {
            if (isdkGrabbable == null) return;
            isdkGrabbable.InjectOptionalOneGrabTransformer(this);
            isdkGrabbable.InjectOptionalTwoGrabTransformer(this);
        }

        private void PulseHaptic(OVRInput.Controller ctrl, float strength, float duration)
        {
            Core.GameSettings.Vibrate(0.4f, strength, ctrl);
            float clearAt = Time.unscaledTime + duration;
            if (ctrl == OVRInput.Controller.LTouch) hapticClearTimeLeft = clearAt;
            else hapticClearTimeRight = clearAt;
        }
    }
}
