using System;
using EndlessCarDriving.Core;
using EndlessCarDriving.Traffic;
using EndlessCarDriving.Vehicle;
using UnityEngine;
using Random = UnityEngine.Random;

namespace EndlessCarDriving.Race
{
    /// <summary>
    /// The computer driver of a race, in the same car as the player. It accelerates and shifts like the player's car, reacts late
    /// to the green light, looks for the lane that gets it furthest, brakes behind slower cars, saves its nitro for a free road
    /// and makes small mistakes. Far ahead it eases off a little and far behind it pushes, so that the race stays close.
    /// </summary>
    public sealed class RivalCar : MonoBehaviour, IVehicleTelemetry
    {
        public const float HalfLength = 3.05f;
        public const float Width = 2.45f;
        private const float WheelRadius = 0.44f;
        private const float RoadEdgeX = 9.6f;

        [SerializeField] private Rigidbody rb;
        [SerializeField] private Transform body;
        [SerializeField] private Transform[] wheels; // FL, FR, RL, RR
        [SerializeField] private TrafficSignalRig lights;
        [SerializeField] private Renderer paintedBody;
        [SerializeField] private int paintSlot;

        // Full throttle of the player's car, measured in the game: speed in km/h, gain in km/h per second
        private static readonly float[] CurveSpeed = { 0f, 12f, 35f, 58f, 78f, 95f, 112f, 130f, 148f, 168f, 185f, 200f, 220f, 245f };
        private static readonly float[] CurveGain = { 20f, 25f, 26f, 21f, 18.5f, 14f, 12f, 9.5f, 7f, 4.8f, 3.6f, 2.7f, 1.5f, 0f };
        private const float NitroGain = 1.5f;
        private const float NitroDrain = 0.28f, NitroRecharge = 0.17f; // per second, as in the player's car

        private static readonly float[] GearRatios = { 4.85f, 3.24f, 2.38f, 1.88f, 1.56f, 1.35f, 1.21f, 1.13f, 1.07f, 1.02f };
        private const float FinalDrive = 3.2f, IdleRpm = 720f, ShiftUpRpm = 7000f, ShiftDownRpm = 3300f;

        private Material paint;
        private HighwayTrafficDirector traffic;
        private EndlessGameManager gm;
        private Transform player;
        private VRCarController playerCar;

        private bool racing, coolingDown;
        private float reactionTimer;
        private float speed;      // m/s
        private float accel;      // m/s2
        private float sideSpeed;  // m/s, to the right
        private float sideAccel;
        private int targetLane;
        private float decisionTimer, laneHoldTimer;
        private float wanderSeed, mistakeTimer, liftTimer;
        private float pace;
        private float nitro, nitroDelay;
        private int gear;
        private float shiftCutTimer;
        private float wheelSpin, pitch, roll, shownSteer;

        public float PosX { get; private set; }
        public float PosZ { get; private set; }
        public float ZMin => PosZ - HalfLength;
        public float ZMax => PosZ + HalfLength;
        public float SpeedMs => speed;
        public float CurrentSpeedKmh => speed * 3.6f;
        public float CurrentRpm { get; private set; } = IdleRpm;
        public float CurrentThrottle { get; private set; }
        public bool IsNitroActive { get; private set; }
        public event Action<int, int, bool> OnGearShifted;

        /// <summary>Parks the car on the start line.</summary>
        public void PlaceOnGrid(int lane, float z)
        {
            traffic = HighwayTrafficDirector.Instance;
            gm = EndlessGameManager.Instance;
            playerCar = FindAnyObjectByType<VRCarController>();
            player = playerCar != null ? playerCar.transform : null;

            racing = coolingDown = false;
            speed = accel = sideSpeed = sideAccel = 0f;
            pitch = roll = shownSteer = 0f;
            targetLane = lane;
            decisionTimer = laneHoldTimer = liftTimer = 0f;
            wanderSeed = Random.Range(0f, 500f);
            mistakeTimer = Random.Range(9f, 18f);
            pace = Random.Range(0.965f, 1.01f);
            nitro = 1f;
            nitroDelay = Random.Range(0.8f, 2.6f);
            IsNitroActive = false;
            gear = 1;
            shiftCutTimer = 0f;
            CurrentRpm = IdleRpm;
            CurrentThrottle = 0f;

            PosX = LaneX(lane);
            PosZ = z;
            gameObject.SetActive(true);
            // Interpolation would otherwise slide the car over from where the last race ended
            rb.interpolation = RigidbodyInterpolation.None;
            transform.SetPositionAndRotation(new Vector3(PosX, 0f, PosZ), Quaternion.identity);
            rb.position = transform.position;
            rb.rotation = Quaternion.identity;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            foreach (var trail in GetComponentsInChildren<TrailRenderer>(true)) trail.Clear();
            lights.ResetRig(gm != null ? gm.TimeOfDay : TimeOfDayMode.Day);
        }

        public void SetPaint(Color color)
        {
            if (paint == null)
            {
                var all = paintedBody.sharedMaterials;
                all[paintSlot] = paint = new Material(all[paintSlot]);
                paintedBody.sharedMaterials = all;
            }
            paint.SetColor("_BaseColor", color);
        }

        private void OnDestroy()
        {
            if (paint != null) Destroy(paint);
        }

        /// <summary>The lights went green. It takes a human moment before the foot is down.</summary>
        public void Launch()
        {
            racing = true;
            reactionTimer = Random.Range(0.16f, 0.42f);
        }

        public void CoolDown() => coolingDown = true;

        /// <summary>The player touched this car. It makes room and carries on.</summary>
        public void NotifyContact(Vector3 playerPosition, float closingMs)
        {
            float side = PosX - playerPosition.x;
            if (Mathf.Abs(side) > 1.2f)
                sideSpeed = Mathf.Sign(side) * Mathf.Max(Mathf.Abs(sideSpeed), 1.6f);
            else if (playerPosition.z < PosZ)
                speed += Mathf.Min(3f, closingMs * 0.3f);
            else
                speed = Mathf.Max(0f, speed - Mathf.Min(4f, closingMs * 0.5f));
            decisionTimer = 0f;
        }

        /// <summary>One physics step. While the lights are red the driver only plays with the throttle.</summary>
        public void Tick(float dt)
        {
            float before = speed;
            if (!racing)
            {
                float t = Time.time * 1.7f + wanderSeed;
                CurrentThrottle = Mathf.Clamp01(Mathf.Sin(t) * 0.7f + Mathf.PerlinNoise(t, 0f) * 0.7f - 0.1f);
                CurrentRpm = Mathf.MoveTowards(CurrentRpm, Mathf.Lerp(IdleRpm, 4300f, CurrentThrottle), 5200f * dt);
                lights.SetBrakeIntensity(1f);
                lights.TickSignals(dt);
                return;
            }

            reactionTimer -= dt;
            if (!coolingDown) ChooseLane(dt);
            Steer(dt);
            Drive(dt);

            PosZ += (before + speed) * 0.5f * dt;
            float yaw = Mathf.Atan2(sideSpeed, Mathf.Max(speed, 6f)) * Mathf.Rad2Deg;
            rb.MovePosition(new Vector3(PosX, 0f, PosZ));
            rb.MoveRotation(Quaternion.Euler(0f, yaw, 0f));

            float toLane = LaneX(targetLane) - PosX;
            lights.SetTurnSignal(Mathf.Abs(toLane) < 1.3f ? TurnSignalMode.Off : (toLane < 0f ? TurnSignalMode.Left : TurnSignalMode.Right));
            lights.SetBrakeIntensity(accel < -1.6f ? 1f : 0f);
            lights.TickSignals(dt);
        }

        // --- Eyes ---

        private float LaneX(int lane) => traffic != null ? traffic.GetLaneX(lane) : -7.9f + 5.27f * lane;

        /// <summary>The nearest car ahead whose side would touch this one at the given x. It counts as "leaving" while this car is moving away from it.</summary>
        private void LookAhead(float x, out float gap, out float leadSpeed)
        {
            gap = 999f;
            leadSpeed = 90f;
            if (traffic != null)
                foreach (var v in traffic.ActiveVehicles)
                    if (v != null) Consider(x, v.PosX, v.VehicleWidth, v.ZMin, v.ZMax, v.CurrentSpeedMs, ref gap, ref leadSpeed);
            if (player != null)
                Consider(x, player.position.x, traffic != null ? traffic.PlayerWidth : 2.4f, player.position.z - HalfLength, player.position.z + HalfLength,
                    playerCar.CurrentSpeedKmh / 3.6f, ref gap, ref leadSpeed);
        }

        private void Consider(float x, float otherX, float otherWidth, float otherMin, float otherMax, float otherSpeed, ref float gap, ref float leadSpeed)
        {
            if (otherMax < PosZ || Mathf.Abs(otherX - x) > (otherWidth + Width) * 0.5f + 0.3f) return;
            float g = otherMin - ZMax;
            if (g >= gap) return;
            gap = g;
            leadSpeed = otherSpeed;
        }

        private bool IsSideFree(int lane)
        {
            float x = LaneX(lane);
            if (traffic != null)
                foreach (var v in traffic.ActiveVehicles)
                {
                    if (v == null) continue;
                    bool there = Mathf.Abs(v.PosX - x) < (v.VehicleWidth + Width) * 0.5f + 0.3f || v.OccupiesLane(lane);
                    if (there && !HasRoom(v.ZMin, v.ZMax, v.CurrentSpeedMs)) return false;
                }
            if (player != null && Mathf.Abs(player.position.x - x) < Width + 0.7f)
                return HasRoom(player.position.z - HalfLength, player.position.z + HalfLength, playerCar.CurrentSpeedKmh / 3.6f);
            return true;
        }

        private bool HasRoom(float otherMin, float otherMax, float otherSpeed)
        {
            float ahead = otherMin - ZMax, behind = ZMin - otherMax;
            return ahead > 2.5f + Mathf.Max(0f, speed - otherSpeed) * 0.85f || behind > 2.5f + Mathf.Max(0f, otherSpeed - speed) * 0.9f;
        }

        // --- Hands ---

        private void ChooseLane(float dt)
        {
            laneHoldTimer -= dt;
            decisionTimer -= dt;
            if (decisionTimer > 0f || speed < 6f) return;
            decisionTimer = Random.Range(0.10f, 0.22f);

            int here = 0;
            for (int i = 1; i < HighwayTrafficDirector.LaneCount; i++)
                if (Mathf.Abs(LaneX(i) - PosX) < Mathf.Abs(LaneX(here) - PosX)) here = i;

            float stay = LaneValue(targetLane) + 5f + Mathf.Max(0f, laneHoldTimer) * 9f;
            if (targetLane != here && !IsSideFree(targetLane))
            {
                // Somebody took the gap: back to the lane it still is in
                targetLane = here;
                stay = LaneValue(here);
            }

            int best = targetLane;
            foreach (int step in new[] { -1, 1 })
            {
                for (int lane = here + step; lane >= 0 && lane < HighwayTrafficDirector.LaneCount; lane += step)
                {
                    if (!IsSideFree(lane)) break;
                    float value = LaneValue(lane) - 6f * Mathf.Abs(lane - here);
                    if (value <= stay) continue;
                    stay = value;
                    best = lane;
                }
            }
            if (best == targetLane) return;
            targetLane = best;
            laneHoldTimer = 1.6f;
        }

        // How far it would get in this lane within the next seconds
        private float LaneValue(int lane)
        {
            const float seconds = 4.5f;
            LookAhead(LaneX(lane), out float gap, out float leadSpeed);
            float free = (speed + 4f) * seconds;
            return Mathf.Min(free, Mathf.Max(0f, gap - 5f) + leadSpeed * seconds);
        }

        private void Steer(float dt)
        {
            // Nobody holds the exact middle of a lane
            float wander = (Mathf.PerlinNoise(wanderSeed, Time.time * 0.22f) - 0.5f) * 0.9f;
            float wantedX = Mathf.Clamp(LaneX(targetLane) + wander, -RoadEdgeX, RoadEdgeX);
            float dx = wantedX - PosX;
            float limit = Mathf.Min(5.4f, speed * 0.16f);
            float wanted = Mathf.Sign(dx) * Mathf.Min(limit, Mathf.Abs(dx) * 2.4f, Mathf.Sqrt(9f * Mathf.Abs(dx)));
            float old = sideSpeed;
            sideSpeed = Mathf.MoveTowards(sideSpeed, wanted, 7.5f * dt);
            sideAccel = Mathf.Lerp(sideAccel, (sideSpeed - old) / dt, dt * 12f);
            PosX = Mathf.Clamp(PosX + sideSpeed * dt, -RoadEdgeX, RoadEdgeX);
        }

        // --- Feet ---

        private void Drive(float dt)
        {
            LookAhead(PosX, out float gap, out float leadSpeed);
            float closing = speed - leadSpeed;
            // Already swinging out: only what cannot be cleared in time matters
            float left = Mathf.Abs(LaneX(targetLane) - PosX);
            bool swingingOut = left > 0.8f && gap > 1.5f && closing > 0f && gap / closing > Mathf.Min(left, 2.8f) / Mathf.Max(1.2f, Mathf.Abs(sideSpeed)) + 0.2f;
            if (swingingOut)
            {
                LookAhead(LaneX(targetLane), out gap, out leadSpeed);
                closing = speed - leadSpeed;
            }

            float kmh = speed * 3.6f;
            float topScale = gm != null ? gm.TopSpeedMultiplier : 1f, gainScale = gm != null ? gm.AccelMultiplier : 1f;
            Rhythm(dt, out float throttle, out float push);

            UseNitro(dt, gap, throttle);
            float gain = Sample(kmh / (topScale * push * (IsNitroActive ? 1.12f : 1f))) / 3.6f * gainScale * push * (IsNitroActive ? NitroGain : 1f);
            float wantedAccel = Mathf.Lerp(-1.3f, gain, throttle);

            if (shiftCutTimer > 0f)
            {
                shiftCutTimer -= dt;
                wantedAccel = Mathf.Min(wantedAccel, -0.4f);
            }
            if (reactionTimer > 0f) wantedAccel = throttle = 0f;
            if (coolingDown)
            {
                throttle = 0f;
                wantedAccel = -6.5f;
            }

            // Brake as late as a racing driver dares, then sit in the slipstream
            float room = gap - 3f;
            if (closing > 0f && room < closing * closing / (2f * 5.5f) + closing * 0.35f)
            {
                wantedAccel = Mathf.Min(wantedAccel, -Mathf.Clamp(closing * closing / (2f * Mathf.Max(0.6f, room)), 1.5f, 10.5f));
                throttle = 0f;
            }
            else if (gap < 4f + speed * 0.16f)
            {
                wantedAccel = Mathf.Min(wantedAccel, Mathf.Clamp(-closing * 1.5f - 0.6f, -6f, 1f));
                throttle = Mathf.Min(throttle, 0.4f);
            }

            accel = Mathf.MoveTowards(accel, wantedAccel, (wantedAccel < accel ? 60f : 30f) * dt);
            speed = Mathf.Max(0f, speed + accel * dt);
            if (gap < 0.8f && speed > leadSpeed) speed = Mathf.Max(0f, leadSpeed - 0.5f);
            CurrentThrottle = Mathf.MoveTowards(CurrentThrottle, throttle, 6f * dt);
            Shift(dt, throttle);
        }

        /// <summary>How hard it drives now: small lifts, mistakes, and the distance to the player.</summary>
        private void Rhythm(float dt, out float throttle, out float push)
        {
            throttle = 1f;
            push = pace * (0.985f + 0.03f * Mathf.PerlinNoise(Time.time * 0.3f, wanderSeed));
            liftTimer -= dt;
            mistakeTimer -= dt;
            if (mistakeTimer <= 0f)
            {
                mistakeTimer = Random.Range(10f, 22f);
                liftTimer = Random.Range(0.25f, 0.7f);
            }
            if (liftTimer > 0f) throttle = 0.35f;
            if (player == null) return;

            float lead = PosZ - player.position.z;
            if (lead > 15f)
            {
                // Relaxed in front: a little faster than the player at first, and no longer once the lead is big
                float mood = (Mathf.PerlinNoise(wanderSeed * 2f, Time.time * 0.16f) - 0.5f) * 9f;
                float limit = Mathf.Max(26f + mood, playerCar.CurrentSpeedKmh / 3.6f + mood + Mathf.Lerp(7f, -4f, (lead - 15f) / 75f));
                throttle = Mathf.Min(throttle, Mathf.Clamp01((limit - speed) / 2.5f + 0.15f));
            }
            else if (lead < -12f)
            {
                push *= Mathf.Lerp(1f, 1.18f, (-lead - 12f) / 80f);
            }
        }

        private void UseNitro(float dt, float gap, float throttle)
        {
            bool freeRoad = gap > 45f + speed * 0.9f && Mathf.Abs(sideSpeed) < 1.5f;
            bool canBoost = !coolingDown && reactionTimer <= 0f && throttle > 0.8f && speed > 9f;
            if (IsNitroActive)
            {
                nitro -= NitroDrain * dt;
                if (nitro <= 0.02f || !canBoost || gap < 14f + speed * 0.4f)
                {
                    IsNitroActive = false;
                    nitroDelay = Random.Range(1f, 5f);
                }
                return;
            }
            nitro = Mathf.Min(1f, nitro + NitroRecharge * dt);
            nitroDelay -= dt;
            bool wants = nitro > 0.92f || (nitro > 0.55f && player != null && player.position.z > PosZ + 8f);
            if (canBoost && freeRoad && wants && nitroDelay <= 0f) IsNitroActive = true;
        }

        private static float Sample(float kmh)
        {
            for (int i = 1; i < CurveSpeed.Length; i++)
                if (kmh < CurveSpeed[i])
                    return Mathf.Lerp(CurveGain[i - 1], CurveGain[i], Mathf.InverseLerp(CurveSpeed[i - 1], CurveSpeed[i], kmh));
            return -1f;
        }

        private void Shift(float dt, float throttle)
        {
            float wheelRpm = speed / (2f * Mathf.PI * WheelRadius) * 60f;
            float coupled = wheelRpm * GearRatios[gear - 1] * FinalDrive;
            int old = gear;
            if (shiftCutTimer <= 0f)
            {
                if (coupled > (throttle > 0.5f ? ShiftUpRpm : 5200f) && gear < GearRatios.Length) gear++;
                else if (coupled < ShiftDownRpm && gear > 1) gear--;
            }
            if (gear != old)
            {
                bool down = gear < old;
                shiftCutTimer = down ? 0.16f : 0.09f;
                OnGearShifted?.Invoke(old, gear, down);
            }
            float target = Mathf.Max(IdleRpm + throttle * 1250f, wheelRpm * GearRatios[gear - 1] * FinalDrive);
            CurrentRpm = Mathf.Lerp(CurrentRpm, Mathf.Min(7500f, target), dt * 11f);
        }

        // --- What it looks like ---

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            pitch = Mathf.Lerp(pitch, Mathf.Clamp(-accel * 0.17f, -1.5f, 1.9f), dt * 7f);
            roll = Mathf.Lerp(roll, Mathf.Clamp(sideAccel * 0.28f, -2.2f, 2.2f), dt * 6f);
            // A little shake from the running engine and the road
            float shake = (Mathf.PerlinNoise(Time.time * 9f, wanderSeed) - 0.5f) * 0.0022f * Mathf.Clamp(speed * 0.1f, 1f, 4f);
            body.localRotation = Quaternion.Euler(pitch, 0f, roll);
            body.localPosition = new Vector3(0f, shake, 0f);

            wheelSpin = (wheelSpin + speed / WheelRadius * Mathf.Rad2Deg * dt) % 360f;
            float steer = speed > 1f ? Mathf.Clamp(sideAccel * 40f / Mathf.Max(12f, speed), -14f, 14f) : 0f;
            shownSteer = Mathf.Lerp(shownSteer, steer, dt * 9f);
            for (int i = 0; i < wheels.Length; i++)
                wheels[i].localRotation = Quaternion.Euler(0f, i < 2 ? shownSteer : 0f, 0f) * Quaternion.Euler(wheelSpin, 0f, 0f);
        }
    }
}