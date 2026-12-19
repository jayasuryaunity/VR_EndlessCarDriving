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
    /// and Left Thumbstick / keyboard assist steering when not grabbed.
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

        private Quaternion baseLocalRotation = Quaternion.identity;
        private Vector3 visualRelPos;
        private Quaternion visualRelRot = Quaternion.identity;
        private bool hasVisualRel;
        private float currentWheelAngle;

        private IGrabbable grabbableRef;
        private bool usingTwoHandTransform;
        private Vector2 prevDir1H = Vector2.up;
        private Vector2 prevHandsVec2H = Vector2.right;
        private bool leftGrabbing;
        private bool rightGrabbing;
        private bool prevLeftGrabbing;
        private bool prevRightGrabbing;
        private bool hasInitialized;
        private bool latestInputAllowed = true;
        private float hapticClearTime;
        private MaterialPropertyBlock mpb;

        public float WheelAngleDegrees => currentWheelAngle;
        public float SteerNormalized => Mathf.Clamp(currentWheelAngle / Mathf.Max(1f, maxWheelRotationDeg), -1f, 1f);
        public float RimRadius => rimRadius;
        public bool IsGrabbed => Application.isPlaying && isdkGrabbable != null && isdkGrabbable.SelectingPointsCount > 0;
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

        public void Initialize(IGrabbable grabbable)
        {
            grabbableRef = grabbable;
            if (!hasInitialized) InitPivot();
        }

        public void BeginTransform()
        {
            if (!hasInitialized) InitPivot();
            if (grabbableRef == null || grabbableRef.GrabPoints == null || grabbableRef.GrabPoints.Count == 0)
            {
                usingTwoHandTransform = false;
                RefreshGrabbingHandsAndHaptics();
                return;
            }

            GetColumnWorldOrientation(out Vector3 wheelPos, out Quaternion colRot);
            var points = grabbableRef.GrabPoints;

            if (points.Count >= 2)
            {
                Vector2 p0 = ToWheelPlane(points[0].position, wheelPos, colRot);
                Vector2 p1 = ToWheelPlane(points[1].position, wheelPos, colRot);
                Vector2 diff = p1 - p0;
                if (diff.sqrMagnitude > 0.0016f)
                {
                    usingTwoHandTransform = true;
                    prevHandsVec2H = diff.normalized;
                    RefreshGrabbingHandsAndHaptics();
                    UpdateHighlightVisual();
                    return;
                }
            }

            usingTwoHandTransform = false;
            Vector2 singlePos = ToWheelPlane(points[0].position, wheelPos, colRot);
            prevDir1H = singlePos.sqrMagnitude > 0.0004f ? singlePos.normalized : Vector2.up;
            RefreshGrabbingHandsAndHaptics();
            UpdateHighlightVisual();
        }

        public void UpdateTransform()
        {
            if (!hasInitialized) InitPivot();
            if (grabbableRef == null || grabbableRef.GrabPoints == null || grabbableRef.GrabPoints.Count == 0)
                return;

            GetColumnWorldOrientation(out Vector3 wheelPos, out Quaternion colRot);
            var points = grabbableRef.GrabPoints;
            float deltaDeg = 0f;

            if (usingTwoHandTransform && points.Count >= 2)
            {
                Vector2 p0 = ToWheelPlane(points[0].position, wheelPos, colRot);
                Vector2 p1 = ToWheelPlane(points[1].position, wheelPos, colRot);
                Vector2 diff = p1 - p0;
                if (diff.sqrMagnitude > 0.0016f)
                {
                    Vector2 curHandsVec = diff.normalized;
                    float signedCcw = Vector2.SignedAngle(prevHandsVec2H, curHandsVec);
                    prevHandsVec2H = curHandsVec;
                    deltaDeg = -signedCcw;
                }
            }
            else
            {
                Vector2 p0 = ToWheelPlane(points[0].position, wheelPos, colRot);
                if (p0.sqrMagnitude >= 0.000625f)
                {
                    Vector2 curDir = p0.normalized;
                    float signedCcw = Vector2.SignedAngle(prevDir1H, curDir);
                    prevDir1H = curDir;
                    if (Mathf.Abs(signedCcw) < 135f)
                        deltaDeg = -signedCcw;
                }
            }

            currentWheelAngle = Mathf.Clamp(currentWheelAngle + deltaDeg, -maxWheelRotationDeg, maxWheelRotationDeg);
            ApplyPivotVisual();
            RefreshGrabbingHandsAndHaptics();
            UpdateHighlightVisual();
        }

        public void EndTransform()
        {
            usingTwoHandTransform = false;
            RefreshGrabbingHandsAndHaptics();
            UpdateHighlightVisual();
        }

        public void ResetWheel()
        {
            currentWheelAngle = 0f;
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
            currentWheelAngle = Mathf.Clamp(degrees, -maxWheelRotationDeg, maxWheelRotationDeg);
            ApplyPivotVisual();
        }

        public void UpdateSteering(float forwardSpeedMs, bool inputAllowed, bool leftBlockedByOtherGrab, bool rightBlockedByOtherGrab, float dt)
        {
            if (!hasInitialized) InitPivot();

            if (hapticClearTime > 0f && Time.unscaledTime >= hapticClearTime)
            {
                hapticClearTime = 0f;
                OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.LTouch);
                OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.RTouch);
            }

            SetISDKInteractablesEnabled(true);

            if (!inputAllowed)
            {
                AutoResolveHandAnchors();
                RefreshGrabbingHandsAndHaptics();
                if (!IsGrabbed)
                    currentWheelAngle = Mathf.MoveTowards(currentWheelAngle, 0f, selfCenterSpeedDeg * dt);
                ApplyPivotVisual();
                UpdateHighlightVisual();
                return;
            }

            AutoResolveHandAnchors();
            RefreshGrabbingHandsAndHaptics();

            if (!IsGrabbed)
            {
                float assistInput = ReadThumbstickAndKeyboardSteer();
                if (Mathf.Abs(assistInput) > 0.04f)
                {
                    float speedFactor = Mathf.Lerp(1.0f, 0.58f, Mathf.Clamp01(Mathf.Abs(forwardSpeedMs) / 65f));
                    float targetDeg = assistInput * maxWheelRotationDeg * speedFactor;
                    currentWheelAngle = Mathf.MoveTowards(currentWheelAngle, targetDeg, assistSteerSpeedDeg * dt);
                }
                else
                {
                    float speedFactor = Mathf.Clamp01(Mathf.Abs(forwardSpeedMs) / 14f);
                    float returnRate = selfCenterSpeedDeg * (0.25f + 0.95f * speedFactor);
                    currentWheelAngle = Mathf.MoveTowards(currentWheelAngle, 0f, returnRate * dt);
                }
            }

            ApplyPivotVisual();
            UpdateHighlightVisual();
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

        private static float ReadThumbstickAndKeyboardSteer()
        {
            float stick = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick).x;
            if (Mathf.Abs(stick) <= 0.05f)
            {
                var leftDev = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.LeftHand);
                if (leftDev.isValid && leftDev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primary2DAxis, out Vector2 xrAxis))
                    stick = xrAxis.x;
            }
            if (Mathf.Abs(stick) > 0.05f) return Mathf.Clamp(stick, -1f, 1f);

#if ENABLE_INPUT_SYSTEM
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
            if (!OVRInput.IsControllerConnected(ctrl)) return;
            OVRInput.SetControllerVibration(0.4f, strength, ctrl);
            hapticClearTime = Time.unscaledTime + duration;
        }
    }
}
