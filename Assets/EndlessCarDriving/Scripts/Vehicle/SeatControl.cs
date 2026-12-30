using EndlessCarDriving.Core;
using EndlessCarDriving.UI;
using UnityEngine;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// The power seat of the standing car. A hand at the switches beside the seat opens a popup with a live view of hand and
    /// switches; holding the grip and pushing the hand moves the seat like the real switch does, and letting go stops it.
    /// The left stick does the same without reaching down. AUTO FIT, three saved positions and the memory buttons in the door
    /// move it to a stored place. The position itself lives in GameSettings, so the sliders of the settings menu always agree.
    /// </summary>
    [DefaultExecutionOrder(160)] // after DriverComfortRig has placed the seat
    public sealed class SeatControl : MonoBehaviour
    {
        public enum SeatState { Ready, Moving, Limit, HandLost }

        public const int SlotCount = 3;

        // In the space of the car, for a driver on the left; mirrored for a driver on the right
        private static readonly Vector3 Switches = new Vector3(-0.835f, 0.417f, 0.13f);
        private static readonly Vector3[] DoorButtons = // SET, 1, 2, 3
        {
            new Vector3(-0.9014f, 0.8681f, 0.3961f), new Vector3(-0.9035f, 0.8688f, 0.3753f),
            new Vector3(-0.9057f, 0.8677f, 0.3524f), new Vector3(-0.9076f, 0.8678f, 0.3294f)
        };

        // Wide, because the player's real chair or armrest can keep the hand from the exact place
        private const float EnterRadius = 0.19f, LeaveRadius = 0.28f;
        private const float OpenDelay = 0.25f, StickOpenDelay = 0.35f, CloseDelay = 2f;
        private const float MaxSpeedKmh = 2f;
        private const float HandDeadzone = 0.012f, HandFullPush = 0.05f; // metres away from where the grip was closed
        private const float StickDeadzone = 0.3f;
        private const float SeatSpeed = 0.045f;      // metres per second at full push
        private const float LostAfter = 0.3f;
        private const float MaxHoverSeconds = 8f;    // a pointer that only rests on the popup does not keep it open for longer
        private const float ButtonTouch = 0.016f, ButtonRelease = 0.03f, SetSeconds = 5f;

        private static readonly Renderer[] NoRenderers = new Renderer[0];

        private sealed class Hand
        {
            public OVRInput.Controller controller;
            public bool left;
            public Transform anchor, palm, indexTip;
            public OVRHand tracked;
            public Renderer[] parts = NoRenderers;
        }

        private readonly Hand leftHand = new Hand { controller = OVRInput.Controller.LTouch, left = true };
        private readonly Hand rightHand = new Hand { controller = OVRInput.Controller.RTouch };

        private DriverComfortRig rig;
        private VRCarController car;
        private VRSteeringWheel wheel;
        private SeatPopupUI popup;
        private SeatLiveView view;
        private bool partsMissing;

        private Vector2 live;            // forward, up: the seat while a hand or the stick moves it
        private bool driving, gripping;
        private Vector3 gripStart;
        private float nearSince = -1f, stickSince = -1f, lastUse, hoverSince = -1f, lostSince = -1f;
        private int touchedButton = -1;
        private float setUntil;
        private float hapticUntil;
        private Hand hapticHand;
        private bool atLimit;
        private AudioSource motor;
        private AudioClip motorClip;

        public bool IsOpen { get; private set; }
        public SeatState State { get; private set; }
        /// <summary>Where the seat moves: x forward, y up.</summary>
        public Vector2 Direction { get; private set; }
        /// <summary>The seat now, in metres from the standard position: x forward, y up.</summary>
        public Vector2 Position => rig.SeatPosition;
        /// <summary>The seat when the popup opened.</summary>
        public Vector2 Before { get; private set; }
        public bool Mirrored => rig.RightHandDrive;
        public bool SavingToDoorButton => Time.unscaledTime < setUntil;
        public Vector3 HandPosition { get; private set; }
        public bool HandIsNear { get; private set; }

        /// <summary>The free hand may use its ray while the popup is open, unless it steers.</summary>
        public bool WantsPointer(bool leftHandSide) =>
            IsOpen && leftHandSide == Mirrored && (wheel == null || !(leftHandSide ? wheel.IsLeftHandGrabbing : wheel.IsRightHandGrabbing));

        private void Awake()
        {
            rig = GetComponent<DriverComfortRig>();
            car = GetComponent<VRCarController>();
            wheel = GetComponentInChildren<VRSteeringWheel>(true);
            FindHand(leftHand, "Left", "left");
            FindHand(rightHand, "Right", "right");
        }

        private void OnDestroy()
        {
            view?.Release();
            if (motorClip != null) Destroy(motorClip);
        }

        private void OnDisable()
        {
            if (IsOpen) Close();
        }

        private void FindHand(Hand hand, string side, string sideLower)
        {
            Transform player = transform.Find("Player");
            if (player == null) return;
            hand.anchor = player.Find($"TrackingSpace/{side}HandAnchor");
            Transform tracking = player.Find($"TrackingSpace/{side}HandAnchor/[BuildingBlock] Hand Tracking {sideLower}");
            if (tracking == null) tracking = player.Find($"TrackingSpace/[BuildingBlock] Hand Tracking {sideLower}");
            if (tracking != null) hand.tracked = tracking.GetComponent<OVRHand>();

            var parts = new System.Collections.Generic.List<Renderer>();
            Transform interaction = player.Find("[BuildingBlock] OVRComprehensiveInteractionRig");
            foreach (string visual in new[] { "OVRHandVisual", "OVRControllerVisual" })
            {
                Transform root = interaction != null ? interaction.Find(visual + side) : null;
                if (root != null) parts.AddRange(root.GetComponentsInChildren<SkinnedMeshRenderer>(true));
                if (root == null || visual != "OVRHandVisual") continue;
                foreach (Transform bone in root.GetComponentsInChildren<Transform>(true))
                {
                    if (bone.name == "XRHand_Palm") hand.palm = bone;
                    else if (bone.name == "XRHand_IndexTip") hand.indexTip = bone;
                }
            }
            hand.parts = parts.ToArray();
        }

        // --- Every frame ---

        private void LateUpdate()
        {
            float now = Time.unscaledTime, dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            if (hapticHand != null && now >= hapticUntil)
            {
                GameSettings.Vibrate(0f, 0f, hapticHand.controller);
                hapticHand = null;
            }

            var gm = EndlessGameManager.Instance;
            bool allowed = !partsMissing && gm != null && gm.CurrentState == GameState.Playing && car != null && Mathf.Abs(car.CurrentSpeedKmh) < MaxSpeedKmh;
            if (!allowed)
            {
                if (IsOpen) Close();
                nearSince = stickSince = -1f;
                return;
            }

            Hand hand = Mirrored ? rightHand : leftHand;
            ReadHand(hand, out Vector3 palm, out Vector3 finger, out float grip, out bool tracked);
            bool steers = wheel != null && (hand.left ? wheel.IsLeftHandGrabbing : wheel.IsRightHandGrabbing);
            Vector3 seat = new Vector3(0f, Position.y, Position.x);
            Vector3 palmInCar = transform.InverseTransformPoint(palm);
            HandPosition = palm;
            HandIsNear = tracked && !steers && (palmInCar - seat - Side(Switches)).magnitude < (IsOpen ? LeaveRadius : EnterRadius);

            if (tracked && !steers) CheckDoorButtons(hand, transform.InverseTransformPoint(finger), now);

            Vector2 stick = ReadStick();
            bool stickUsed = stick != Vector2.zero;
            if (!IsOpen)
            {
                nearSince = HandIsNear ? (nearSince < 0f ? now : nearSince) : -1f;
                stickSince = stickUsed ? (stickSince < 0f ? now : stickSince) : -1f;
                if ((nearSince >= 0f && now - nearSince >= OpenDelay) || (stickSince >= 0f && now - stickSince >= StickOpenDelay)) Open(hand);
                if (!IsOpen) return;
            }

            // The hand is measured from the seat, so it does not chase itself when the seat carries the player along
            Vector3 handOnSeat = palmInCar - seat;
            bool wasGripping = gripping;
            gripping = !steers && (gripping ? grip > 0.35f : grip > 0.6f && HandIsNear);
            if (gripping && !wasGripping) Pulse(hand, 0.18f, 0.04f);
            if (gripping && (!wasGripping || lostSince >= 0f)) gripStart = handOnSeat; // also where the headset finds the hand again
            lostSince = gripping && !tracked ? (lostSince < 0f ? now : lostSince) : -1f;

            Vector2 push = stickUsed ? stick : gripping && tracked ? HandPush(handOnSeat - gripStart) : Vector2.zero;
            MoveSeat(hand, push, dt);

            bool hovering = popup.IsPointedAt;
            hoverSince = hovering ? (hoverSince < 0f ? now : hoverSince) : -1f;
            if (HandIsNear || gripping || stickUsed || State == SeatState.Moving || (hovering && now - hoverSince < MaxHoverSeconds)) lastUse = Mathf.Max(lastUse, now);
            if (lostSince >= 0f && now - lostSince > LostAfter) State = SeatState.HandLost;

            if (now - lastUse > CloseDelay)
            {
                Close();
                return;
            }
            view.Render(transform, seat, Mirrored, tracked ? hand.parts : NoRenderers);
            popup.Show(now);
        }

        private Vector3 Side(Vector3 leftSide) => Mirrored ? new Vector3(-leftSide.x, leftSide.y, leftSide.z) : leftSide;

        private void ReadHand(Hand hand, out Vector3 palm, out Vector3 finger, out float grip, out bool tracked)
        {
#if UNITY_EDITOR || UNITY_STANDALONE
            if (ReadDesktopHand(hand, out palm, out finger, out grip, out tracked)) return;
#endif
            palm = finger = hand.anchor != null ? hand.anchor.position : transform.position;
            grip = 0f;
            tracked = false;
            if (hand.anchor == null) return;

            if (OVRInput.IsControllerConnected(hand.controller))
            {
                tracked = OVRInput.GetControllerPositionTracked(hand.controller);
                grip = VRSteeringWheel.ReadControllerGripValue(hand.left);
            }
            else if (hand.tracked != null && hand.tracked.IsTracked)
            {
                tracked = true;
                grip = Mathf.Max(hand.tracked.GetFingerPinchStrength(OVRHand.HandFinger.Index), hand.tracked.GetFingerPinchStrength(OVRHand.HandFinger.Middle));
            }
            else return;

            finger = hand.anchor.TransformPoint(0f, 0f, 0.08f);
            if (hand.palm == null || !hand.palm.gameObject.activeInHierarchy) return;
            palm = hand.palm.position;
            if (hand.indexTip != null) finger = hand.indexTip.position;
        }

        /// <summary>The direction follows the arrows of the popup: to the side the seat faces is forward, up is up.</summary>
        private Vector2 ReadStick()
        {
            Vector2 stick = OVRInput.Get(OVRInput.RawAxis2D.LThumbstick, OVRInput.Controller.Touch);
#if UNITY_EDITOR || UNITY_STANDALONE
            stick += desktopStick;
#endif
            stick.x = Mirrored ? stick.x : -stick.x;
            return Shape(stick, StickDeadzone, 0.95f);
        }

        private static Vector2 HandPush(Vector3 moved) => Shape(new Vector2(moved.z, moved.y), HandDeadzone, HandFullPush);

        /// <summary>Speed share per direction. A push that is mostly one way moves the seat only that way.</summary>
        private static Vector2 Shape(Vector2 v, float from, float to)
        {
            float x = Mathf.Abs(v.x), y = Mathf.Abs(v.y);
            if (x < y * 0.5f) x = 0f;
            else if (y < x * 0.5f) y = 0f;
            return new Vector2(Mathf.Sign(v.x) * Mathf.InverseLerp(from, to, x), Mathf.Sign(v.y) * Mathf.InverseLerp(from, to, y));
        }

        private void MoveSeat(Hand hand, Vector2 push, float dt)
        {
            if (push == Vector2.zero)
            {
                if (driving)
                {
                    driving = false;
                    rig.ReleaseSeat();
                }
                atLimit = false;
                // After AUTO FIT or a saved position the seat still travels on its own
                Vector2 way = Target - Position;
                Direction = new Vector2(Mathf.Abs(way.x) > 0.001f ? Mathf.Sign(way.x) : 0f, Mathf.Abs(way.y) > 0.001f ? Mathf.Sign(way.y) : 0f);
                State = Direction != Vector2.zero ? SeatState.Moving : SeatState.Ready;
                SetMotor(State == SeatState.Moving ? 0.8f : 0f);
                return;
            }

            if (!driving)
            {
                driving = true;
                live = Position;
            }
            Vector2 before = live, wanted = live + push * (SeatSpeed * dt);
            live.x = Mathf.Clamp(wanted.x, GameSettings.SeatForward.Min, GameSettings.SeatForward.Max);
            live.y = Mathf.Clamp(wanted.y, GameSettings.SeatHeight.Min, GameSettings.SeatHeight.Max);
            rig.DriveSeat(live);
            GameSettings.SeatForward.Value = live.x;
            GameSettings.SeatHeight.Value = live.y;

            bool stopped = (live - before).sqrMagnitude < 1e-12f;
            Direction = new Vector2(push.x != 0f ? Mathf.Sign(push.x) : 0f, push.y != 0f ? Mathf.Sign(push.y) : 0f);
            State = stopped ? SeatState.Limit : SeatState.Moving;
            if (stopped && !atLimit) Pulse(hand, 0.55f, 0.12f);
            else if (Mathf.RoundToInt(before.x * 100f) != Mathf.RoundToInt(live.x * 100f) || Mathf.RoundToInt(before.y * 100f) != Mathf.RoundToInt(live.y * 100f))
                Pulse(hand, 0.12f, 0.02f);
            atLimit = stopped;
            SetMotor(stopped ? 0f : Mathf.Lerp(0.5f, 1f, push.magnitude));
        }

        private static Vector2 Target => new Vector2(GameSettings.SeatForward.Value, GameSettings.SeatHeight.Value);

        // --- Open and close ---

        private void Open(Hand hand)
        {
            if (popup == null && !CreateParts()) return;
            IsOpen = true;
            gripping = driving = atLimit = false;
            lostSince = hoverSince = -1f;
            lastUse = Time.unscaledTime;
            Before = Position;
            SetSkinning(hand, true);
            popup.Open();
            Pulse(hand, 0.2f, 0.05f);
        }

        private void Close()
        {
            IsOpen = false;
            if (driving) rig.ReleaseSeat();
            gripping = driving = false;
            nearSince = stickSince = -1f;
            setUntil = 0f;
            State = SeatState.Ready;
            Direction = Vector2.zero;
            SetMotor(0f);
            SetSkinning(leftHand, false);
            SetSkinning(rightHand, false);
            if (popup != null) popup.Close();
            GameSettings.Save();
        }

        private bool CreateParts()
        {
            view = SeatLiveView.Create();
            if (view != null) popup = SeatPopupUI.Create(transform, this, view.Texture);
            partsMissing = popup == null;
            return !partsMissing;
        }

        // The hand is usually below the player's view, where Unity would stop moving its fingers
        private static void SetSkinning(Hand hand, bool always)
        {
            foreach (Renderer part in hand.parts)
                if (part is SkinnedMeshRenderer skin && skin != null) skin.updateWhenOffscreen = always;
        }

        // --- Stored positions ---

        private static string SlotKey(int slot, string axis) => $"EndlessVR_SeatSlot{slot + 1}_{axis}";

        public bool HasSlot(int slot) => PlayerPrefs.HasKey(SlotKey(slot, "H"));

        public bool IsAtSlot(int slot) => HasSlot(slot)
            && Mathf.Abs(PlayerPrefs.GetFloat(SlotKey(slot, "H")) - GameSettings.SeatHeight.Value) < 0.005f
            && Mathf.Abs(PlayerPrefs.GetFloat(SlotKey(slot, "F")) - GameSettings.SeatForward.Value) < 0.005f;

        /// <summary>Moves the seat to a saved position. An empty one is filled with the position of now.</summary>
        public void UseSlot(int slot)
        {
            if (!HasSlot(slot))
            {
                SaveSlot(slot);
                return;
            }
            Touched();
            GameSettings.SeatHeight.Value = PlayerPrefs.GetFloat(SlotKey(slot, "H"));
            GameSettings.SeatForward.Value = PlayerPrefs.GetFloat(SlotKey(slot, "F"));
        }

        public void SaveSlot(int slot)
        {
            Touched();
            PlayerPrefs.SetFloat(SlotKey(slot, "H"), GameSettings.SeatHeight.Value);
            PlayerPrefs.SetFloat(SlotKey(slot, "F"), GameSettings.SeatForward.Value);
            GameSettings.Save();
            if (popup != null) popup.NoteSaved(slot);
        }

        /// <summary>Head to the driver's eye point, and the seat as far from the wheel as the player's arms like it.</summary>
        public void AutoFit()
        {
            Touched();
            rig.FitHead();
            GameSettings.SeatHeight.Value = 0f;
            GameSettings.SeatForward.Value = rig.ForwardForArms();
        }

        private void Touched()
        {
            hoverSince = lastUse = Time.unscaledTime;
            if (!driving) return;
            driving = gripping = false;
            rig.ReleaseSeat();
        }

        private void CheckDoorButtons(Hand hand, Vector3 fingerInCar, float now)
        {
            int nearest = 0;
            float distance = float.MaxValue;
            for (int i = 0; i < DoorButtons.Length; i++)
            {
                float d = (fingerInCar - Side(DoorButtons[i])).magnitude;
                if (d >= distance) continue;
                distance = d;
                nearest = i;
            }
            if (distance > ButtonRelease) touchedButton = -1;
            if (distance > ButtonTouch || touchedButton >= 0) return;

            touchedButton = nearest;
            if (!IsOpen) Open(hand);
            if (!IsOpen) return;
            Pulse(hand, 0.35f, 0.05f);
            if (nearest == 0)
            {
                lastUse = now + SetSeconds - CloseDelay;
                setUntil = now + SetSeconds;
                return;
            }
            if (now < setUntil) SaveSlot(nearest - 1);
            else UseSlot(nearest - 1);
            setUntil = 0f;
            lastUse = now + 1f;
        }

        // --- Vibration and motor sound ---

        private void Pulse(Hand hand, float strength, float seconds)
        {
            GameSettings.Vibrate(0.5f, strength, hand.controller);
            hapticHand = hand;
            hapticUntil = Time.unscaledTime + seconds;
        }

        private void SetMotor(float speed)
        {
            if (speed <= 0f)
            {
                if (motor != null && motor.isPlaying) motor.Stop();
                return;
            }
            if (motor == null)
            {
                motorClip = CreateMotorClip();
                motor = gameObject.AddComponent<AudioSource>();
                motor.clip = motorClip;
                motor.loop = true;
                motor.playOnAwake = false;
                motor.spatialBlend = 0f;
            }
            motor.volume = 0.16f * GameSettings.EffectsVolume.Value;
            motor.pitch = Mathf.Lerp(0.85f, 1.1f, speed);
            if (!motor.isPlaying) motor.Play();
        }

        /// <summary>The hum of a small electric motor, one second that repeats without a click.</summary>
        private static AudioClip CreateMotorClip()
        {
            const int rate = 22050;
            var samples = new float[rate];
            for (int i = 0; i < rate; i++)
            {
                float t = i / (float)rate * 2f * Mathf.PI;
                float ripple = 1f + 0.18f * Mathf.Sin(t * 11f);
                samples[i] = ripple * (0.40f * Mathf.Sin(t * 118f) + 0.26f * Mathf.Sin(t * 236f) + 0.14f * Mathf.Sin(t * 471f) + 0.07f * Mathf.Sin(t * 943f));
            }
            var clip = AudioClip.Create("SeatMotor", rate, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

#if UNITY_EDITOR || UNITY_STANDALONE
        // --- Without a headset: B puts a hand on the switches, I J K L push them ---

        private bool desktopHand;
        private GameObject desktopGlove;
        private Hand desktopGloveHand;
        private Transform desktopWrist;
        private Vector3 desktopPush;
        private Vector2 desktopStick;

        /// <summary>For tests: puts the desktop hand on the switches and pushes it, in metres, or moves the stick.</summary>
        public void SetDesktopHand(bool on, Vector3 push, Vector2 stick)
        {
            desktopHand = on;
            desktopPush = push;
            desktopStick = stick;
        }

        private void Update()
        {
            if (UnityEngine.XR.XRSettings.isDeviceActive) return;
#if ENABLE_INPUT_SYSTEM
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null) return;
            if (kb.bKey.wasPressedThisFrame) SetDesktopHand(!desktopHand, Vector3.zero, Vector2.zero);
            bool keys = kb.iKey.isPressed || kb.jKey.isPressed || kb.kKey.isPressed || kb.lKey.isPressed;
            if (!desktopHand || (!keys && !desktopKeys)) return;
            desktopKeys = keys;
            desktopPush = new Vector3(0f, (kb.iKey.isPressed ? 0.04f : 0f) - (kb.kKey.isPressed ? 0.04f : 0f), (kb.jKey.isPressed ? 0.04f : 0f) - (kb.lKey.isPressed ? 0.04f : 0f));
#endif
        }

        private bool desktopKeys;

        private bool ReadDesktopHand(Hand hand, out Vector3 palm, out Vector3 finger, out float grip, out bool tracked)
        {
            palm = finger = Vector3.zero;
            grip = 0f;
            tracked = false;
            if (UnityEngine.XR.XRSettings.isDeviceActive) return false;
            if (!desktopHand)
            {
                if (desktopGlove != null) desktopGlove.SetActive(false);
                return true;
            }
            tracked = true;
            grip = desktopPush != Vector3.zero || gripping && desktopStick == Vector2.zero ? 1f : 0f;
            Vector3 seat = new Vector3(0f, Position.y, Position.x);
            // The first grip closes at rest, the push follows from the next frame on
            Vector3 push = gripping ? desktopPush : Vector3.zero;
            palm = finger = transform.TransformPoint(seat + Side(Switches + new Vector3(-0.05f, 0.03f, 0.005f)) + push);
            ShowDesktopGlove(hand, palm);
            return true;
        }

        private void ShowDesktopGlove(Hand hand, Vector3 palm)
        {
            if (desktopGlove != null && desktopGloveHand != hand) Destroy(desktopGlove);
            if (desktopGlove == null || desktopGloveHand != hand)
            {
                desktopGloveHand = hand;
                SkinnedMeshRenderer glove = null;
                foreach (Renderer part in hand.parts)
                    if (part != null && part.sharedMaterial != null && part.sharedMaterial.name.StartsWith("Mat_RacingGlove")) glove = (SkinnedMeshRenderer)part;
                if (glove == null) return;
                desktopGlove = Instantiate(glove.transform.parent.gameObject, transform);
                desktopGlove.name = "DesktopSeatHand";
                var copy = desktopGlove.GetComponentInChildren<SkinnedMeshRenderer>(true);
                copy.gameObject.SetActive(true);
                copy.enabled = copy.updateWhenOffscreen = true;
                foreach (Transform bone in copy.bones)
                {
                    if (bone.name == "XRHand_Wrist") desktopWrist = bone;
                    bool thumb = bone.name.Contains("Thumb");
                    float bend = bone.name.EndsWith("Proximal") ? (thumb ? 12f : 34f) : bone.name.EndsWith("Intermediate") ? 38f : bone.name.EndsWith("Distal") ? (thumb ? 12f : 20f) : 0f;
                    bone.localRotation *= Quaternion.Euler(bend, 0f, 0f);
                }
                var shown = new System.Collections.Generic.List<Renderer>(hand.parts);
                shown.Insert(0, copy);
                hand.parts = shown.ToArray();
            }
            desktopGlove.SetActive(true);
            float side = Mirrored ? -1f : 1f;
            desktopGlove.transform.rotation = transform.rotation * Quaternion.LookRotation(new Vector3(0.12f * side, -0.92f, 0.38f), new Vector3(-side, -0.1f, 0.1f));
            if (desktopWrist != null) desktopGlove.transform.position += palm + transform.TransformVector(new Vector3(-0.02f * side, 0.08f, 0.02f)) - desktopWrist.position;
        }
#endif
    }
}