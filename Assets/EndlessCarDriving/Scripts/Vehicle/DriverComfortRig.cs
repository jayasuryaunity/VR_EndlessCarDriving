using EndlessCarDriving.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Places the driver's view: steering side, seat position, recentring and horizon lock, and draws the comfort vignette.
    /// It is the only script that moves the Player rig, so these offsets never fight each other.
    /// </summary>
    [DefaultExecutionOrder(150)] // after the car has moved, before CockpitVisibilitySet looks at the head
    public sealed class DriverComfortRig : MonoBehaviour
    {
        private const float VignetteRadius = 1.6f; // metres; far enough that both eyes see it in the same place
        private static readonly int EdgeId = Shader.PropertyToID("_Edge");
        private static readonly int StrengthId = Shader.PropertyToID("_Strength");

        private Transform player, trackingSpace, eye;
        private VRCarController car;
        private VRSteeringWheel wheel;
        private DriveSideSwitcher side;
        private Vector3 seatBase;
        private Vector3 recentrePos;
        private Quaternion recentreRot = Quaternion.identity;
        private Material vignetteMat;
        private Mesh vignetteMesh;
        private MeshRenderer vignette;
        private float vignetteAmount;
        private OVRDisplay display;

        private const float SeatGlideSpeed = 0.07f; // metres per second, for a new position from a slider or a stored place
        private const float HeadGlideSpeed = 0.12f;
        // From the eyes to where the head turns: looking to the side moves the eyes, but not this point
        private static readonly Vector3 NeckFromEyes = new Vector3(0f, -0.075f, -0.08f);
        private Vector2 seatNow;        // x forward, y up
        private bool seatDriven;
        private Vector3 recentreGoal;
        private float longestReach;     // metres from the shoulder to a hand, as seen so far

        public float VignetteAmount => vignetteAmount;
        public bool RightHandDrive => side != null && side.RightHandDrive;

        /// <summary>Where the seat is right now, in metres from the standard position: x forward, y up.</summary>
        public Vector2 SeatPosition => seatNow;

        /// <summary>Moves the seat directly, until ReleaseSeat lets it settle on the setting again.</summary>
        public void DriveSeat(Vector2 position)
        {
            seatDriven = true;
            seatNow = position;
        }

        public void ReleaseSeat() => seatDriven = false;

        private void Awake()
        {
            player = transform.Find("Player");
            if (player == null) { enabled = false; return; }
            trackingSpace = player.Find("TrackingSpace");
            eye = player.Find("TrackingSpace/CenterEyeAnchor");
            car = GetComponent<VRCarController>();
            wheel = GetComponentInChildren<VRSteeringWheel>(true);
            seatBase = player.localPosition;
            side = gameObject.AddComponent<DriveSideSwitcher>();
            seatNow = new Vector2(GameSettings.SeatForward.Value, GameSettings.SeatHeight.Value);
            gameObject.AddComponent<SeatControl>();
            BuildVignette();
        }

        private void Start()
        {
            GameSettings.Changed += ApplySettings;
            ApplySettings();
            display = OVRManager.display;
            if (display != null) display.RecenteredPose += ClearRecentre;
        }

        private void OnDestroy()
        {
            GameSettings.Changed -= ApplySettings;
            if (display != null) display.RecenteredPose -= ClearRecentre;
            if (vignetteMat != null) Destroy(vignetteMat);
            if (vignetteMesh != null) Destroy(vignetteMesh);
        }

        private void ApplySettings()
        {
            AudioListener.volume = GameSettings.MasterVolume.Value;
            side.Apply(GameSettings.RightHandDrive);
            PlaceRig();
        }

        /// <summary>Puts the head back at the driver's seat, looking straight ahead.</summary>
        public void Recentre()
        {
            player.GetComponent<SeatedDriverEyeOffset>()?.ResetDesktopLook();
            if (eye == null || trackingSpace == null) return;
            Vector3 headPos = player.InverseTransformPoint(eye.position);
            Vector3 forward = player.InverseTransformDirection(eye.forward);
            forward.y = 0f;
            float yaw = forward.sqrMagnitude > 0.0001f ? Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg : 0f;
            recentreRot = Quaternion.Euler(0f, -yaw, 0f);
            recentrePos = recentreGoal = -(recentreRot * headPos);
            PlaceRig();
        }

        /// <summary>
        /// Brings the head to the driver's place while the player may look anywhere, so the view keeps its direction.
        /// It glides there, because a jump of the whole car is unpleasant in VR.
        /// </summary>
        public void FitHead()
        {
            if (eye == null) return;
            Vector3 neck = player.InverseTransformPoint(eye.TransformPoint(NeckFromEyes));
            recentreGoal = NeckFromEyes - recentreRot * neck;
        }

        /// <summary>
        /// How far forward the seat suits the player's arms: a hand on the wheel should be at about three quarters of the longest
        /// reach seen so far. Zero, the standard place, as long as the player has not stretched an arm yet.
        /// </summary>
        public float ForwardForArms()
        {
            if (longestReach < 0.5f || wheel == null) return 0f;
            Vector3 shoulder = new Vector3(seatBase.x, seatBase.y - 0.23f, seatBase.z - 0.08f);
            Vector3 rim = transform.InverseTransformPoint(wheel.transform.position);
            if (side.RightHandDrive) rim.x = -rim.x;
            return Mathf.Clamp(Vector3.Distance(shoulder, rim) - 0.75f * longestReach, -0.06f, 0.06f);
        }

        private void MeasureReach()
        {
            if (eye == null || trackingSpace == null) return;
            Vector3 neck = trackingSpace.InverseTransformPoint(eye.TransformPoint(NeckFromEyes));
            Vector3 right = trackingSpace.InverseTransformDirection(eye.right);
            right.y = 0f;
            right.Normalize();
            Measure(OVRInput.Controller.LTouch, neck - right * 0.17f + Vector3.down * 0.15f);
            Measure(OVRInput.Controller.RTouch, neck + right * 0.17f + Vector3.down * 0.15f);
        }

        private void Measure(OVRInput.Controller hand, Vector3 shoulder)
        {
            if (!OVRInput.GetControllerPositionTracked(hand)) return;
            float reach = Vector3.Distance(shoulder, OVRInput.GetLocalControllerPosition(hand));
            if (reach < 0.8f) longestReach = Mathf.Max(longestReach, reach); // longer is a controller out of the hand
        }

        // The headset's own recentre already moved the tracking origin
        private void ClearRecentre()
        {
            recentreRot = Quaternion.identity;
            recentrePos = recentreGoal = Vector3.zero;
        }

        private void LateUpdate()
        {
            float dt = Time.unscaledDeltaTime;
            if (!seatDriven) seatNow = Vector2.MoveTowards(seatNow, new Vector2(GameSettings.SeatForward.Value, GameSettings.SeatHeight.Value), SeatGlideSpeed * dt);
            recentrePos = Vector3.MoveTowards(recentrePos, recentreGoal, HeadGlideSpeed * dt);
            MeasureReach();
            PlaceRig();
            UpdateVignette();
        }

        private void PlaceRig()
        {
            Quaternion level = Quaternion.identity;
            var gm = EndlessGameManager.Instance;
            if (GameSettings.HorizonLock.Value == 0 && gm != null && (gm.CurrentState == GameState.Playing || gm.CurrentState == GameState.Paused))
            {
                Vector3 forward = transform.forward;
                forward.y = 0f;
                if (forward.sqrMagnitude > 0.01f && transform.up.y > 0.5f)
                    level = Quaternion.Inverse(transform.rotation) * Quaternion.LookRotation(forward);
            }

            Vector3 seat = seatBase + new Vector3(0f, seatNow.y, seatNow.x);
            if (side.RightHandDrive) seat.x = -seat.x;
            player.localPosition = seat + level * recentrePos;
            player.localRotation = level * recentreRot;
        }

        private void BuildVignette()
        {
            var shader = Resources.Load<Shader>("SettingsUI/ComfortVignette");
            if (shader == null || eye == null) return;
            vignetteMat = new Material(shader) { name = "RuntimeMat_ComfortVignette" };

            // Part of a sphere around the eyes, open in front. uv.x is the angle from straight ahead, in degrees.
            const int around = 48, rings = 6;
            const float from = 14f, to = 78f;
            var verts = new Vector3[(around + 1) * (rings + 1)];
            var uvs = new Vector2[verts.Length];
            var tris = new int[around * rings * 6];
            for (int r = 0, v = 0; r <= rings; r++)
            {
                float angle = Mathf.Lerp(from, to, r / (float)rings);
                for (int a = 0; a <= around; a++, v++)
                {
                    float roll = a / (float)around * 360f;
                    verts[v] = Quaternion.Euler(0f, 0f, roll) * (Quaternion.Euler(0f, angle, 0f) * new Vector3(0f, 0f, VignetteRadius));
                    uvs[v] = new Vector2(angle, 0f);
                }
            }
            for (int r = 0, t = 0; r < rings; r++)
                for (int a = 0; a < around; a++, t += 6)
                {
                    int i = r * (around + 1) + a, j = i + around + 1;
                    tris[t] = i; tris[t + 1] = j; tris[t + 2] = i + 1;
                    tris[t + 3] = i + 1; tris[t + 4] = j; tris[t + 5] = j + 1;
                }
            vignetteMesh = new Mesh { name = "ComfortVignette", vertices = verts, uv = uvs, triangles = tris };
            vignetteMesh.RecalculateBounds();

            var go = new GameObject("ComfortVignette") { layer = eye.gameObject.layer };
            go.transform.SetParent(eye, false);
            go.AddComponent<MeshFilter>().sharedMesh = vignetteMesh;
            vignette = go.AddComponent<MeshRenderer>();
            vignette.sharedMaterial = vignetteMat;
            vignette.shadowCastingMode = ShadowCastingMode.Off;
            vignette.receiveShadows = false;
            vignette.lightProbeUsage = LightProbeUsage.Off;
            vignette.reflectionProbeUsage = ReflectionProbeUsage.Off;
            vignette.enabled = false;
        }

        private void UpdateVignette()
        {
            if (vignette == null) return;
            var gm = EndlessGameManager.Instance;
            int mode = GameSettings.Vignette.Value;
            float target = 0f;
            if (mode > 0 && car != null && gm != null && gm.CurrentState == GameState.Playing)
            {
                bool high = mode == 2;
                float kmh = Mathf.Abs(car.CurrentSpeedKmh);
                float speed = Mathf.InverseLerp(high ? 25f : 60f, high ? 120f : 190f, kmh);
                float turn = wheel != null ? Mathf.Clamp01(Mathf.Abs(wheel.SteerNormalized) * 5f) * Mathf.Clamp01(kmh / 70f) : 0f;
                target = Mathf.Clamp01(Mathf.Max(speed, turn));
            }
            vignetteAmount = Mathf.MoveTowards(vignetteAmount, target, Time.unscaledDeltaTime * 1.6f);

            bool visible = vignetteAmount > 0.01f && mode > 0;
            if (vignette.enabled != visible) vignette.enabled = visible;
            if (!visible) return;
            // The clear centre shrinks with speed: LOW only darkens the outer rim, HIGH closes in further
            Vector2 edge = mode == 2
                ? new Vector2(Mathf.Lerp(40f, 19f, vignetteAmount), Mathf.Lerp(62f, 40f, vignetteAmount))
                : new Vector2(Mathf.Lerp(44f, 28f, vignetteAmount), Mathf.Lerp(66f, 52f, vignetteAmount));
            vignetteMat.SetVector(EdgeId, edge);
            vignetteMat.SetFloat(StrengthId, Mathf.Clamp01(vignetteAmount * 2f) * (mode == 2 ? 0.96f : 0.72f));
        }
    }
}