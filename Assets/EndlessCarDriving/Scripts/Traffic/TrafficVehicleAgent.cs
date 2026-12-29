using EndlessCarDriving.Core;
using UnityEngine;

namespace EndlessCarDriving.Traffic
{
    public enum VehicleClass
    {
        Compact = 0,
        Sedan = 1,
        SUV = 2,
        Van = 3,
        Bus = 4,
        Truck = 5
    }

    public enum LaneChangeState
    {
        Cruising = 0,
        PreSignaling = 1,
        ChangingLane = 2
    }

    /// <summary>
    /// Individual highway AI vehicle agent with realistic IDM longitudinal car-following,
    /// pre-signaled lane changes with turn blinkers, brake/hazard lights, wheel rotation,
    /// stopped-hazard handling, near-miss detection, and 4-lane corridor gap preservation.
    /// </summary>
    public class TrafficVehicleAgent : MonoBehaviour
    {
        [Header("Vehicle Metadata")]
        [SerializeField] private string vehicleId;
        [SerializeField] private VehicleClass vehicleClass = VehicleClass.Sedan;
        [SerializeField] private float vehicleWidth = 2.6f;
        [SerializeField] private float vehicleHeight = 1.8f;
        [SerializeField] private float vehicleLength = 5.8f;
        [SerializeField] private float wheelRadius = 0.42f;

        [Header("Rig References")]
        [SerializeField] private Transform visualBody;
        [SerializeField] private Transform[] wheels;
        [SerializeField] private TrafficSignalRig signalRig;
        [SerializeField] private BoxCollider bodyCollider;
        [SerializeField] private Rigidbody rb;

        public string VehicleId => vehicleId;
        public VehicleClass Class => vehicleClass;
        public float VehicleWidth => vehicleWidth;
        public float VehicleHeight => vehicleHeight;
        public float VehicleLength => vehicleLength;
        public float HalfLength => vehicleLength * 0.5f;
        public int CurrentLane { get; private set; }
        public int TargetLane { get; private set; }
        public LaneChangeState LaneState { get; private set; }
        public float CurrentSpeedMs { get; private set; }
        public float CurrentSpeedKmh => CurrentSpeedMs * 3.6f;
        public bool IsStoppedHazard { get; private set; }
        public float PosZ { get; private set; }
        public float PosX { get; private set; }
        public float ZMin => PosZ - HalfLength;
        public float ZMax => PosZ + HalfLength;
        public int PoolIndex { get; private set; }

        private HighwayTrafficDirector director;
        private float desiredCruiseMs;
        private float laneSpeedBaseMs;
        private float maxAccelMs2;
        private float maxBrakeMs2;
        private float timeHeadwaySec;
        private float preSignalTimer;
        private float laneChangeTimer;
        private float laneChangeDuration;
        private float changeStartX;
        private float changeEndX;
        private float postBlinkTimer;
        private float weaveCooldownTimer;
        private float stoppedHazardTimer;
        private float wheelSpinDeg;
        private float smoothedPitchDeg;
        private float smoothedRollDeg;
        private float targetPitchDeg;
        private float targetRollDeg;
        private float prevPlayerRelZ;
        private bool nearMissCheckedThisPass;
        private bool overtakeCountedThisPass;
        private float collisionGraceUntil;

        public void ConfigureMetadata(
            string id,
            VehicleClass vClass,
            float width,
            float height,
            float length,
            float avgWheelRadius,
            Transform visualRoot,
            Transform[] wheelTransforms,
            TrafficSignalRig rig,
            BoxCollider col,
            Rigidbody bodyRb)
        {
            vehicleId = id;
            vehicleClass = vClass;
            vehicleWidth = width;
            vehicleHeight = height;
            vehicleLength = length;
            wheelRadius = Mathf.Max(0.24f, avgWheelRadius);
            visualBody = visualRoot;
            wheels = wheelTransforms;
            signalRig = rig;
            bodyCollider = col;
            rb = bodyRb;
        }

        public bool OccupiesLane(int lane)
        {
            if (CurrentLane == lane) return true;
            return LaneState != LaneChangeState.Cruising && TargetLane == lane;
        }

        public void InitializeSpawn(
            HighwayTrafficDirector owner,
            int poolIdx,
            int lane,
            float laneX,
            float zPos,
            float cruiseSpeedMs,
            TimeOfDayMode tod)
        {
            director = owner;
            PoolIndex = poolIdx;
            CurrentLane = lane;
            TargetLane = lane;
            LaneState = LaneChangeState.Cruising;
            PosX = laneX;
            PosZ = zPos;

            laneSpeedBaseMs = cruiseSpeedMs;
            desiredCruiseMs = cruiseSpeedMs;
            CurrentSpeedMs = cruiseSpeedMs;
            IsStoppedHazard = false;
            stoppedHazardTimer = 0f;
            preSignalTimer = 0f;
            laneChangeTimer = 0f;
            postBlinkTimer = 0f;
            collisionGraceUntil = 0f;

            bool isHeavy = vehicleClass == VehicleClass.Bus || vehicleClass == VehicleClass.Truck;
            maxAccelMs2 = isHeavy ? Random.Range(1.7f, 2.3f) : Random.Range(2.8f, 3.9f);
            maxBrakeMs2 = isHeavy ? 8.5f : 11.5f;
            timeHeadwaySec = isHeavy ? Random.Range(1.35f, 1.75f) : Random.Range(0.95f, 1.35f);
            weaveCooldownTimer = Random.Range(1.8f, 6.5f);

            wheelSpinDeg = Random.Range(0f, 360f);
            smoothedPitchDeg = 0f;
            smoothedRollDeg = 0f;
            targetPitchDeg = 0f;
            targetRollDeg = 0f;

            Vector3 spawnPos = new Vector3(PosX, 0f, PosZ);
            if (rb != null)
            {
                rb.isKinematic = true;
                rb.interpolation = RigidbodyInterpolation.None;
                rb.position = spawnPos;
                rb.rotation = Quaternion.identity;
            }
            transform.SetPositionAndRotation(spawnPos, Quaternion.identity);
            if (rb != null)
                rb.interpolation = RigidbodyInterpolation.Interpolate;
            if (visualBody != null) visualBody.localRotation = Quaternion.identity;

            signalRig?.ResetRig(tod);
            ResetNearMissTracking();
        }

        public void ResetNearMissTracking()
        {
            nearMissCheckedThisPass = false;
            overtakeCountedThisPass = false;
            prevPlayerRelZ = director != null ? director.GetPlayerZ() - PosZ : -100f;
        }

        public void NotifyPlayerCollision()
        {
            collisionGraceUntil = Time.time + 1.8f;
            nearMissCheckedThisPass = true;
            overtakeCountedThisPass = true;
            // Brief flash of brake/hazard reaction on heavy bump
            if (!IsStoppedHazard && CurrentSpeedMs > 5f)
                CurrentSpeedMs = Mathf.Max(4f, CurrentSpeedMs * 0.78f);
        }

        public void SetTimeOfDay(TimeOfDayMode tod) => signalRig?.SetTimeOfDay(tod);

        public void ClearHazardAndResetPass()
        {
            if (IsStoppedHazard)
            {
                IsStoppedHazard = false;
                stoppedHazardTimer = 0f;
                desiredCruiseMs = laneSpeedBaseMs;
                if (LaneState == LaneChangeState.Cruising)
                    signalRig?.SetTurnSignal(TurnSignalMode.Off);
            }
            ResetNearMissTracking();
        }

        public void TriggerStoppedHazard(float durationSeconds)
        {
            IsStoppedHazard = true;
            stoppedHazardTimer = Mathf.Max(3.5f, durationSeconds);
            if (LaneState == LaneChangeState.PreSignaling)
                CancelLaneChange();
            signalRig?.SetTurnSignal(TurnSignalMode.Hazard);
        }

        public void TickAgent(float dt, EndlessGameManager gm)
        {
            if (director == null) return;

            if (IsStoppedHazard)
            {
                stoppedHazardTimer -= dt;
                if (stoppedHazardTimer <= 0f)
                {
                    IsStoppedHazard = false;
                    desiredCruiseMs = laneSpeedBaseMs;
                    if (LaneState == LaneChangeState.Cruising)
                        signalRig?.SetTurnSignal(TurnSignalMode.Off);
                }
            }

            // 1. Evaluate longitudinal headway in CurrentLane and (if changing) TargetLane
            FindLeadObstacle(CurrentLane, out float minGap, out float leadSpeed);
            if (LaneState != LaneChangeState.Cruising && TargetLane != CurrentLane)
            {
                FindLeadObstacle(TargetLane, out float tGap, out float tSpeed);
                if (tGap < minGap)
                {
                    minGap = tGap;
                    leadSpeed = tSpeed;
                }
            }

            float targetMs = IsStoppedHazard ? 0f : desiredCruiseMs;
            float standStillGap = 4.2f + (vehicleClass >= VehicleClass.Bus ? 1.8f : 0f);
            float desiredGap = standStillGap + CurrentSpeedMs * timeHeadwaySec;

            // 2. Compulsory 4-lane corridor invariant check ahead:
            // Never advance abreast of 3 already-occupied lanes within our Z window.
            float lookAheadM = Mathf.Clamp(CurrentSpeedMs * 1.25f + 12f, 12f, 40f);
            float movingCorridorGap = float.MaxValue;
            float movingCorridorSpeed = 0f;
            if (!IsStoppedHazard && director.TryGetCorridorHoldStopZ(this, lookAheadM, out float holdBumperZ, out float holdSpeedMs))
            {
                targetMs = Mathf.Min(targetMs, holdSpeedMs);
                float corridorGap = holdBumperZ - ZMax;
                if (holdSpeedMs < 2.5f)
                {
                    if (corridorGap < minGap)
                    {
                        minGap = corridorGap;
                        leadSpeed = 0f;
                    }
                }
                else
                {
                    movingCorridorGap = corridorGap;
                    movingCorridorSpeed = holdSpeedMs;
                }
            }

            // 3. Smooth IDM-inspired acceleration & braking (same-lane vehicle bumper)
            float desiredAccel = maxAccelMs2 * (1f - Mathf.Pow(CurrentSpeedMs / Mathf.Max(4f, targetMs), 4f));
            if (IsStoppedHazard)
            {
                desiredAccel = -5.8f;
            }
            else
            {
                if (minGap < 95f)
                {
                    float approachRate = Mathf.Max(0f, CurrentSpeedMs - leadSpeed);
                    float dynGap = standStillGap + CurrentSpeedMs * timeHeadwaySec + (CurrentSpeedMs * approachRate) / (2f * Mathf.Sqrt(maxAccelMs2 * 6.5f));
                    if (minGap < dynGap * 1.35f)
                    {
                        float ratio = dynGap / Mathf.Max(0.35f, minGap);
                        float gapAccel = maxAccelMs2 * (1f - ratio * ratio);
                        desiredAccel = Mathf.Min(desiredAccel, gapAccel);
                    }
                    if (minGap < 1.6f)
                    {
                        // Emergency bumper cushion so AI vehicles never overlap in-lane
                        desiredAccel = Mathf.Min(desiredAccel, -maxBrakeMs2);
                        if (minGap < 0.7f && CurrentSpeedMs > leadSpeed)
                            CurrentSpeedMs = Mathf.Max(0f, leadSpeed - 0.5f);
                    }
                }

                // Moving-pack corridor cushion: match slower 80% speed if close, without ever false-braking to 0 km/h
                if (movingCorridorGap < 2.8f)
                {
                    float fallBackSpd = Mathf.Max(10.0f, movingCorridorSpeed * 0.80f);
                    desiredAccel = Mathf.Min(desiredAccel, (fallBackSpd - CurrentSpeedMs) * 2.6f);
                }
            }

            desiredAccel = Mathf.Clamp(desiredAccel, -maxBrakeMs2, maxAccelMs2);
            CurrentSpeedMs = Mathf.Max(0f, CurrentSpeedMs + desiredAccel * dt);
            PosZ += CurrentSpeedMs * dt;

            // 4. Lane Change / Turn Indicator State Machine
            float yawDeg = 0f;
            float rollTargetDeg = 0f;
            UpdateLaneChangeState(dt, minGap, desiredGap, leadSpeed, gm, ref yawDeg, ref rollTargetDeg);

            // 5. Signal lights (brake + turn + headlights) & subtle body suspension tilt
            float brakeLight01 = 0f;
            if (IsStoppedHazard || CurrentSpeedMs < 3.0f || desiredAccel < -0.95f)
                brakeLight01 = IsStoppedHazard || CurrentSpeedMs < 2.5f ? 1.0f : Mathf.Clamp01((-desiredAccel - 0.5f) / 4.2f);
            signalRig?.SetBrakeIntensity(brakeLight01);
            signalRig?.TickSignals(dt);

            targetPitchDeg = Mathf.Clamp(-desiredAccel * 0.24f, -1.6f, 1.3f);
            targetRollDeg = rollTargetDeg;

            Quaternion rootRot = Quaternion.Euler(0f, yawDeg, 0f);
            Vector3 worldPos = new Vector3(PosX, 0f, PosZ);
            if (rb != null && rb.isKinematic)
            {
                if (rb.interpolation != RigidbodyInterpolation.Interpolate)
                    rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.MovePosition(worldPos);
                rb.MoveRotation(rootRot);
            }
            else
            {
                transform.SetPositionAndRotation(worldPos, rootRot);
            }

            // 6. Continuous Near-Miss overtake tracking against player
            EvaluatePlayerNearMiss(gm);
        }

        private void Update()
        {
            if (director == null) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            var gm = EndlessGameManager.Instance;
            if (gm != null && gm.CurrentState == GameState.Paused) return;

            smoothedPitchDeg = Mathf.Lerp(smoothedPitchDeg, targetPitchDeg, dt * 8f);
            smoothedRollDeg = Mathf.Lerp(smoothedRollDeg, targetRollDeg, dt * 7f);
            if (visualBody != null)
                visualBody.localRotation = Quaternion.Euler(smoothedPitchDeg, 0f, smoothedRollDeg);

            // Spin separated wheels cleanly in render frames for smooth visual motion
            SpinWheels(dt);
        }

        private void FindLeadObstacle(int lane, out float bestGap, out float bestSpeed)
        {
            bestGap = 999f;
            bestSpeed = 60f;
            var active = director.ActiveVehicles;
            for (int i = 0; i < active.Count; i++)
            {
                var other = active[i];
                if (other == null || other == this || !other.OccupiesLane(lane)) continue;
                if (other.PosZ <= PosZ) continue;
                float bumperGap = other.ZMin - ZMax;
                if (bumperGap < bestGap && bumperGap > -HalfLength)
                {
                    bestGap = bumperGap;
                    bestSpeed = other.CurrentSpeedMs;
                }
            }

            // Rear-approaching traffic treats PlayerLexusCar as a real vehicle ahead:
            // signals to overtake into open adjacent lane, or brakes cleanly behind player bumper!
            if (director.PlayerTransform != null)
            {
                float pZ = director.GetPlayerZ();
                if (pZ > PosZ)
                {
                    float laneX = director.GetLaneX(lane);
                    float latSep = Mathf.Abs(director.GetPlayerX() - laneX);
                    if (latSep < director.PlayerWidth * 0.5f + vehicleWidth * 0.5f + 0.45f)
                    {
                        float pGap = (pZ - director.PlayerHalfLength) - ZMax;
                        if (pGap < bestGap && pGap > -HalfLength)
                        {
                            bestGap = pGap;
                            bestSpeed = Mathf.Max(0f, director.PlayerSpeedKmh / 3.6f);
                        }
                    }
                }
            }

            var rival = director.Rival;
            if (rival != null && rival.PosZ > PosZ && Mathf.Abs(rival.PosX - director.GetLaneX(lane)) < (Race.RivalCar.Width + vehicleWidth) * 0.5f + 0.45f)
            {
                float rivalGap = rival.ZMin - ZMax;
                if (rivalGap < bestGap && rivalGap > -HalfLength)
                {
                    bestGap = rivalGap;
                    bestSpeed = rival.SpeedMs;
                }
            }
        }

        private void UpdateLaneChangeState(
            float dt,
            float leadGap,
            float desiredGap,
            float leadSpeed,
            EndlessGameManager gm,
            ref float yawDeg,
            ref float rollTargetDeg)
        {
            if (postBlinkTimer > 0f)
            {
                postBlinkTimer -= dt;
                if (postBlinkTimer <= 0f && LaneState == LaneChangeState.Cruising && !IsStoppedHazard)
                    signalRig?.SetTurnSignal(TurnSignalMode.Off);
            }

            if (LaneState == LaneChangeState.Cruising)
            {
                if (IsStoppedHazard) return;

                weaveCooldownTimer -= dt;
                bool blockedBySlower = leadGap < desiredGap * 2.0f && leadSpeed < desiredCruiseMs - 3.0f && CurrentSpeedMs > 4.0f;
                float diff = gm != null ? Mathf.Clamp01(gm.DistanceKm / 8f) : 0f;
                bool ambientWeave = weaveCooldownTimer <= 0f && Random.value < (0.38f + diff * 0.32f);

                if (blockedBySlower || ambientWeave)
                {
                    if (!TryStartPreSignal(blockedBySlower, diff))
                        weaveCooldownTimer = Random.Range(2.4f, 5.2f);
                }
                else if (weaveCooldownTimer <= 0f)
                {
                    weaveCooldownTimer = Random.Range(4.5f, 9.5f);
                }
                return;
            }

            if (LaneState == LaneChangeState.PreSignaling)
            {
                if (IsStoppedHazard || !director.IsLaneEnterSafe(this, TargetLane, ZMin, ZMax, CurrentSpeedMs))
                {
                    CancelLaneChange();
                    return;
                }

                preSignalTimer -= dt;
                if (preSignalTimer <= 0f)
                {
                    LaneState = LaneChangeState.ChangingLane;
                    laneChangeTimer = 0f;
                    bool isHeavy = vehicleClass == VehicleClass.Bus || vehicleClass == VehicleClass.Truck;
                    laneChangeDuration = isHeavy ? 2.25f : 1.65f;
                    changeStartX = PosX;
                    changeEndX = director.GetLaneX(TargetLane);
                }
                return;
            }

            if (LaneState == LaneChangeState.ChangingLane)
            {
                laneChangeTimer += dt;
                float u = Mathf.Clamp01(laneChangeTimer / Mathf.Max(0.2f, laneChangeDuration));
                // Smooth quintic transition curve (zero lateral jerk at start and end)
                float s = u * u * u * (u * (u * 6f - 15f) + 10f);
                float ds = 30f * u * u * (1f - u) * (1f - u) / Mathf.Max(0.2f, laneChangeDuration);

                PosX = Mathf.Lerp(changeStartX, changeEndX, s);
                float vx = (changeEndX - changeStartX) * ds;
                float fwd = Mathf.Max(CurrentSpeedMs, 7.5f);
                yawDeg = Mathf.Clamp(Mathf.Atan2(vx, fwd) * Mathf.Rad2Deg, -8.5f, 8.5f);
                rollTargetDeg = Mathf.Clamp(-vx * 0.42f, -2.4f, 2.4f);

                if (u >= 1f)
                {
                    CurrentLane = TargetLane;
                    PosX = changeEndX;
                    LaneState = LaneChangeState.Cruising;
                    desiredCruiseMs = director.ComputeTargetSpeedForLane(CurrentLane, vehicleClass);
                    postBlinkTimer = 0.30f; // Finish blink cleanly after settling in lane
                    weaveCooldownTimer = Random.Range(6.0f, 13.5f);
                }
            }
        }

        private bool TryStartPreSignal(bool urgencyOvertake, float difficulty)
        {
            if (director == null) return false;
            bool preferLeft = urgencyOvertake || CurrentLane > 1;
            int firstDir = preferLeft ? -1 : 1;
            int[] dirs = { firstDir, -firstDir };

            for (int i = 0; i < 2; i++)
            {
                int cand = CurrentLane + dirs[i];
                if (cand < 0 || cand >= HighwayTrafficDirector.LaneCount) continue;

                // Keep Buses/Semis out of Left Fast Overtake Lane 0 unless escaping a stopped obstacle
                if (cand == 0 && (vehicleClass == VehicleClass.Bus || vehicleClass == VehicleClass.Truck) && !urgencyOvertake)
                    continue;

                if (!director.IsLaneEnterSafe(this, cand, ZMin, ZMax, CurrentSpeedMs))
                    continue;

                TargetLane = cand;
                LaneState = LaneChangeState.PreSignaling;
                preSignalTimer = Mathf.Lerp(1.20f, 0.95f, difficulty);
                postBlinkTimer = 0f;
                signalRig?.SetTurnSignal(cand < CurrentLane ? TurnSignalMode.Left : TurnSignalMode.Right);
                return true;
            }
            return false;
        }

        private void CancelLaneChange()
        {
            LaneState = LaneChangeState.Cruising;
            TargetLane = CurrentLane;
            preSignalTimer = 0f;
            postBlinkTimer = 0f;
            if (!IsStoppedHazard) signalRig?.SetTurnSignal(TurnSignalMode.Off);
            weaveCooldownTimer = Random.Range(2.5f, 6.0f);
        }

        private void SpinWheels(float dt)
        {
            if (wheels == null || wheels.Length == 0 || CurrentSpeedMs <= 0.01f) return;
            float degDelta = (CurrentSpeedMs / wheelRadius) * Mathf.Rad2Deg * dt;
            wheelSpinDeg = (wheelSpinDeg + degDelta) % 360f;
            Quaternion q = Quaternion.Euler(wheelSpinDeg, 0f, 0f);
            for (int i = 0; i < wheels.Length; i++)
            {
                if (wheels[i] != null) wheels[i].localRotation = q;
            }
        }

        private void EvaluatePlayerNearMiss(EndlessGameManager gm)
        {
            if (director == null) return;
            float playerZ = director.GetPlayerZ();
            float relZ = playerZ - PosZ;

            if (gm != null && gm.CurrentState == GameState.Playing)
            {
                if (Time.time > collisionGraceUntil && prevPlayerRelZ < 0f && relZ >= 0f)
                {
                    float dx = Mathf.Abs(director.GetPlayerX() - PosX);
                    float edgeGap = dx - (director.PlayerWidth * 0.5f + vehicleWidth * 0.5f);
                    if (!overtakeCountedThisPass && edgeGap > 0.02f && director.PlayerSpeedKmh >= 25f)
                    {
                        overtakeCountedThisPass = true;
                        gm.RegisterOvertake();
                    }
                    if (!nearMissCheckedThisPass && director.PlayerSpeedKmh >= 55f && edgeGap > 0.02f && edgeGap <= 2.35f)
                    {
                        nearMissCheckedThisPass = true;
                        gm.RegisterNearMiss(250f);
                    }
                }
            }

            if (relZ < -12f)
            {
                nearMissCheckedThisPass = false;
                overtakeCountedThisPass = false;
            }
            prevPlayerRelZ = relZ;
        }
    }
}
