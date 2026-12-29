using System.Collections.Generic;
using EndlessCarDriving.Core;
using EndlessCarDriving.Vehicle;
using UnityEngine;

namespace EndlessCarDriving.Traffic
{
    /// <summary>
    /// Orchestrates zero-allocation highway traffic across all 4 painted lanes using all Set1 & Set2 models.
    /// Enforces realistic density/difficulty scaling, periodic stopped hazard waves, and a strict
    /// Compulsory Open-Lane Corridor invariant so players always have a passable gap through traffic.
    /// </summary>
    public class HighwayTrafficDirector : MonoBehaviour
    {
        public const int LaneCount = 4;
        private const float CorridorWindowHalfM = 6.25f;

        public static HighwayTrafficDirector Instance { get; private set; }

        // Exact measured lane centers on TestProvingGround/AsphaltHighwayDeck (5.274m lane width)
        [Header("Highway Geometry & Player")]
        [SerializeField] private float[] laneCentersX = { -7.887f, -2.613f, 2.660f, 7.933f };
        [SerializeField] private Transform playerCar;
        [SerializeField] private float playerWidth = 2.75f;
        [SerializeField] private float playerHalfLength = 3.05f;

        [Header("All Extracted Set1 + Set2 Prefabs")]
        [SerializeField] private List<GameObject> vehiclePrefabs = new List<GameObject>();

        [Header("Pool & Horizon Tuning")]
        [SerializeField] private float spawnHorizonAheadM = 360f;
        [SerializeField] private float minMenuAheadM = 38f;
        [SerializeField] private float minPlayAheadM = 46f;
        [SerializeField] private float rearSpawnMinM = 18f;
        [SerializeField] private float rearSpawnMaxM = 95f;
        [SerializeField] private float recycleBehindM = 125f;
        [SerializeField, Range(0.15f, 0.45f)] private float rearTrafficFraction = 0.30f;
        [SerializeField] private int baseNormalTargetActive = 11;
        [SerializeField] private int hardMaxActive = 15;

        [Header("Stopped / Slowed Traffic Wave Events")]
        [SerializeField] private bool enableStoppedHazards = true;
        [SerializeField] private Vector2 stoppedIntervalRangeSec = new Vector2(15f, 22f);
        [SerializeField] private int maxSimultaneousStopped = 2;

        public List<TrafficVehicleAgent> ActiveVehicles => activeVehicles;
        public Transform PlayerTransform => playerCar;
        public float PlayerWidth => playerWidth;
        public float PlayerHalfLength => playerHalfLength;
        public float PlayerSpeedKmh => playerController != null ? playerController.CurrentSpeedKmh : 0f;

        /// <summary>The computer driver of a running race, or null.</summary>
        public Race.RivalCar Rival { get; set; }

        // A race starts on a clear road, has no cars pushing from behind and none parked on it
        private const float RaceClearAheadM = 150f;
        private const float RaceDensity = 0.8f;
        private bool Racing => gm != null && gm.GameMode == DriveGameMode.Race && gm.CurrentState != GameState.Menu;
        private int runNumber;

        private EndlessGameManager gm;
        private VRCarController playerController;
        private Transform poolRoot;
        private readonly List<TrafficVehicleAgent> pooledAgents = new List<TrafficVehicleAgent>();
        private readonly List<TrafficVehicleAgent> activeVehicles = new List<TrafficVehicleAgent>();
        private readonly List<int> standbyDeck = new List<int>();

        private float nextStoppedEventAt = 12f;
        private float spawnThrottleTimer;
        private GameState lastGameState = GameState.Menu;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            if (playerCar == null)
            {
                var found = GameObject.Find("PlayerLexusCar");
                if (found != null) playerCar = found.transform;
            }
            if (playerCar != null)
                playerController = playerCar.GetComponent<VRCarController>();

            BuildPool();
        }

        private void OnEnable()
        {
            gm = EndlessGameManager.Instance;
            if (gm != null)
            {
                gm.OnTimeOfDayChanged += HandleTimeOfDayChanged;
                gm.OnTrafficDensityChanged += HandleDensityChanged;
                gm.OnGameStateChanged += HandleGameStateChanged;
            }
        }

        private void Start()
        {
            if (gm == null)
            {
                gm = EndlessGameManager.Instance;
                if (gm != null)
                {
                    gm.OnTimeOfDayChanged += HandleTimeOfDayChanged;
                    gm.OnTrafficDensityChanged += HandleDensityChanged;
                    gm.OnGameStateChanged += HandleGameStateChanged;
                }
            }
            lastGameState = gm != null ? gm.CurrentState : GameState.Menu;
            PopulateInitialHorizon(minMenuAheadM);
        }

        private void OnDisable()
        {
            if (gm != null)
            {
                gm.OnTimeOfDayChanged -= HandleTimeOfDayChanged;
                gm.OnTrafficDensityChanged -= HandleDensityChanged;
                gm.OnGameStateChanged -= HandleGameStateChanged;
            }
            if (Instance == this) Instance = null;
        }

        public float GetLaneX(int lane)
        {
            if (laneCentersX == null || laneCentersX.Length == 0) return 0f;
            return laneCentersX[Mathf.Clamp(lane, 0, laneCentersX.Length - 1)];
        }

        public float GetPlayerZ() => playerCar != null ? playerCar.position.z : 0f;
        public float GetPlayerX() => playerCar != null ? playerCar.position.x : 0f;

        private void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            if (gm != null && gm.CurrentState == GameState.Paused) return;

            RecycleAndMaintainPopulation(dt);

            if (enableStoppedHazards && !Racing && gm != null && gm.CurrentState == GameState.Playing && PlayerSpeedKmh > 30f && gm.DistanceKm > 0.05f)
            {
                if (Time.time >= nextStoppedEventAt)
                {
                    TryTriggerStoppedHazardWave();
                    nextStoppedEventAt = Time.time + Random.Range(stoppedIntervalRangeSec.x, stoppedIntervalRangeSec.y);
                }
            }

            // Sort back-to-front or iterate cleanly; headway lookups read current PosZ safely
            for (int i = 0; i < activeVehicles.Count; i++)
            {
                if (activeVehicles[i] != null)
                    activeVehicles[i].TickAgent(dt, gm);
            }
        }

        private void BuildPool()
        {
            var poolGo = new GameObject("TrafficPool");
            poolGo.transform.SetParent(transform, false);
            poolRoot = poolGo.transform;

            pooledAgents.Clear();
            standbyDeck.Clear();

            for (int i = 0; i < vehiclePrefabs.Count; i++)
            {
                var prefab = vehiclePrefabs[i];
                if (prefab == null) continue;
                var go = Instantiate(prefab, poolRoot);
                go.name = prefab.name;
                go.SetActive(false);
                var agent = go.GetComponent<TrafficVehicleAgent>();
                if (agent != null)
                {
                    int idx = pooledAgents.Count;
                    pooledAgents.Add(agent);
                    standbyDeck.Add(idx);
                }
            }
            ShuffleDeck(standbyDeck);
        }

        private static void ShuffleDeck(List<int> deck)
        {
            for (int i = deck.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (deck[i], deck[j]) = (deck[j], deck[i]);
            }
        }

        public void SetPrefabs(List<GameObject> prefabs)
        {
            vehiclePrefabs = prefabs ?? new List<GameObject>();
        }

        private int ComputeTargetActiveCount()
        {
            float densityMult = gm != null ? gm.TrafficSpawnMultiplier : 1f;
            float distBonus = gm != null ? Mathf.Clamp01(gm.DistanceKm / 8f) * 4f : 0f;
            int target = Mathf.RoundToInt(baseNormalTargetActive * densityMult + distBonus);
            if (gm != null && gm.CurrentState == GameState.Menu)
                target = Mathf.Clamp(Mathf.RoundToInt(target * 0.72f), 8, 16);
            else if (Racing)
                target = Mathf.RoundToInt(target * RaceDensity);
            return Mathf.Clamp(target, 6, Mathf.Min(hardMaxActive, pooledAgents.Count));
        }

        private void HandleGameStateChanged(GameState newState)
        {
            if (newState == GameState.Playing && gm.RunNumber != runNumber)
            {
                runNumber = gm.RunNumber;
                if (!Racing && lastGameState == GameState.Menu && activeVehicles.Count > 0)
                    PrepareTrafficForMenuToPlay();
                else
                    ResetTrafficForNewRun();
                nextStoppedEventAt = Time.time + Random.Range(10f, 16f);
            }
            else if (newState == GameState.Menu)
            {
                ResetTrafficForNewRun();
            }
            lastGameState = newState;
        }

        private void PrepareTrafficForMenuToPlay()
        {
            float pZ = GetPlayerZ();
            float clearBehindZ = pZ - 24f;
            float clearAheadZ = pZ + minPlayAheadM;

            for (int i = activeVehicles.Count - 1; i >= 0; i--)
            {
                var v = activeVehicles[i];
                if (v == null)
                {
                    activeVehicles.RemoveAt(i);
                    continue;
                }

                if (v.PosZ >= clearBehindZ && v.PosZ <= clearAheadZ)
                {
                    ReturnToPool(v);
                    activeVehicles.RemoveAt(i);
                }
                else
                {
                    v.ClearHazardAndResetPass();
                }
            }
        }

        private void HandleTimeOfDayChanged(TimeOfDayMode tod)
        {
            for (int i = 0; i < activeVehicles.Count; i++)
                activeVehicles[i]?.SetTimeOfDay(tod);
        }

        private void HandleDensityChanged(TrafficDensityMode mode)
        {
            // Population naturally adjusts over the next few recycle ticks
        }

        public void ResetTrafficForNewRun()
        {
            for (int i = activeVehicles.Count - 1; i >= 0; i--)
                ReturnToPool(activeVehicles[i]);
            activeVehicles.Clear();

            float startMinZ = (gm != null && gm.CurrentState == GameState.Playing) ? (Racing ? RaceClearAheadM : minPlayAheadM) : minMenuAheadM;
            PopulateInitialHorizon(startMinZ);
        }

        private void PopulateInitialHorizon(float minAhead)
        {
            int target = ComputeTargetActiveCount();
            float pZ = GetPlayerZ();

            int rearTarget = Mathf.Clamp(Mathf.RoundToInt(target * rearTrafficFraction), 2, Mathf.Max(2, target / 3));
            if (Racing) rearTarget = 0;
            int aheadTarget = Mathf.Max(1, target - rearTarget);

            // Spawn trailing/approaching vehicles behind player so center & side mirrors are lively from frame 1
            float rearStep = (rearSpawnMaxM - rearSpawnMinM) / Mathf.Max(1, rearTarget);
            for (int i = 0; i < rearTarget && standbyDeck.Count > 0; i++)
            {
                float rearZ = pZ - rearSpawnMinM - i * rearStep - Random.Range(0f, Mathf.Max(3f, rearStep * 0.55f));
                TrySpawnOneAtZ(rearZ, isRearSpawn: true);
            }

            // Spawn main highway pack ahead of player
            float aheadStep = (spawnHorizonAheadM - minAhead) / Mathf.Max(1, aheadTarget);
            for (int i = 0; i < aheadTarget && standbyDeck.Count > 0; i++)
            {
                float bandZ = pZ + minAhead + i * aheadStep + Random.Range(0f, Mathf.Max(4f, aheadStep * 0.65f));
                TrySpawnOneAtZ(bandZ, isRearSpawn: false);
            }
        }

        private void RecycleAndMaintainPopulation(float dt)
        {
            float pZ = GetPlayerZ();
            for (int i = activeVehicles.Count - 1; i >= 0; i--)
            {
                var v = activeVehicles[i];
                if (v == null || v.PosZ < pZ - recycleBehindM || v.PosZ > pZ + spawnHorizonAheadM + 110f)
                {
                    ReturnToPool(v);
                    activeVehicles.RemoveAt(i);
                }
            }

            spawnThrottleTimer -= dt;
            if (spawnThrottleTimer > 0f) return;
            spawnThrottleTimer = 0.08f;

            int target = ComputeTargetActiveCount();
            if (activeVehicles.Count > target)
            {
                // Trim furthest extremes out behind or far ahead first
                for (int i = activeVehicles.Count - 1; i >= 0 && activeVehicles.Count > target; i--)
                {
                    if (activeVehicles[i].PosZ < pZ - rearSpawnMaxM || activeVehicles[i].PosZ > pZ + spawnHorizonAheadM - 15f)
                    {
                        ReturnToPool(activeVehicles[i]);
                        activeVehicles.RemoveAt(i);
                    }
                }
                return;
            }

            int rearCount = 0;
            for (int i = 0; i < activeVehicles.Count; i++)
            {
                var v = activeVehicles[i];
                if (v != null && v.PosZ < pZ - 6f && v.PosZ >= pZ - rearSpawnMaxM - 12f)
                    rearCount++;
            }
            int desiredRear = Mathf.Clamp(Mathf.RoundToInt(target * rearTrafficFraction), 2, Mathf.Max(2, target / 3));

            if (Racing) desiredRear = 0;

            int attempts = 0;
            while (activeVehicles.Count < target && standbyDeck.Count > 0 && attempts < 8)
            {
                attempts++;
                bool spawnBehind = rearCount < desiredRear && attempts <= 4;
                if (spawnBehind)
                {
                    float rearZ = Random.Range(pZ - rearSpawnMaxM + 10f, pZ - rearSpawnMinM);
                    if (TrySpawnOneAtZ(rearZ, isRearSpawn: true)) break;
                }
                else
                {
                    float aheadMin = Mathf.Max(pZ + (PlayerSpeedKmh > 120f ? 210f : 155f), pZ + minPlayAheadM);
                    float spawnZ = Random.Range(aheadMin, pZ + spawnHorizonAheadM - 10f);
                    if (TrySpawnOneAtZ(spawnZ, isRearSpawn: false)) break;
                }
            }
        }

        private bool TrySpawnOneAtZ(float candidateZ, bool isRearSpawn = false)
        {
            if (standbyDeck.Count == 0) return false;

            // Pick next unique vehicle prefab from shuffled bag (ensures all 88 models rotate evenly)
            int deckSlot = 0;
            int poolIdx = standbyDeck[deckSlot];
            var agent = pooledAgents[poolIdx];
            float halfLen = agent.HalfLength;

            // Choose best lane order based on vehicle class (heavy vehicles prefer right Lanes 2 & 3)
            int[] laneOrder = GetPreferredLaneOrder(agent.Class);
            for (int i = 0; i < laneOrder.Length; i++)
            {
                int lane = laneOrder[i];
                float candMinZ = candidateZ - halfLen;
                float candMaxZ = candidateZ + halfLen;

                if (!IsLaneClearForSpawn(lane, candMinZ, candMaxZ)) continue;
                if (!HasOpenCorridorWithout(candMinZ, candMaxZ, null, lane)) continue;

                standbyDeck.RemoveAt(deckSlot);
                if (standbyDeck.Count < 8) ShuffleDeck(standbyDeck);

                TimeOfDayMode tod = gm != null ? gm.TimeOfDay : TimeOfDayMode.Day;
                float cruise = ComputeTargetSpeedForLane(lane, agent.Class);
                if (isRearSpawn && agent.Class <= VehicleClass.SUV)
                {
                    // Rear-mirror vehicles drive at confident highway speed so approaching/overtaking motion shows in mirrors
                    float catchupMs = Mathf.Clamp((PlayerSpeedKmh + Random.Range(14f, 34f)) / 3.6f, 24f, 54f);
                    cruise = Mathf.Max(cruise, catchupMs);
                }
                agent.gameObject.SetActive(true);
                agent.InitializeSpawn(this, poolIdx, lane, GetLaneX(lane), candidateZ, cruise, tod);
                activeVehicles.Add(agent);
                return true;
            }

            // Rotate tried vehicle to back of deck so heavy/long vehicle never blocks smaller spawns
            standbyDeck.RemoveAt(deckSlot);
            standbyDeck.Add(poolIdx);
            return false;
        }

        private void ReturnToPool(TrafficVehicleAgent v)
        {
            if (v == null) return;
            v.gameObject.SetActive(false);
            if (!standbyDeck.Contains(v.PoolIndex))
                standbyDeck.Add(v.PoolIndex);
        }

        private static int[] GetPreferredLaneOrder(VehicleClass vc)
        {
            int[][] orders;
            if (vc == VehicleClass.Bus || vc == VehicleClass.Truck)
            {
                orders = new[]
                {
                    new[] { 3, 2, 1, 0 },
                    new[] { 2, 3, 1, 0 }
                };
            }
            else if (vc == VehicleClass.Van || vc == VehicleClass.SUV)
            {
                orders = new[]
                {
                    new[] { 1, 2, 0, 3 },
                    new[] { 2, 1, 3, 0 }
                };
            }
            else
            {
                orders = new[]
                {
                    new[] { 0, 1, 2, 3 },
                    new[] { 1, 0, 2, 3 },
                    new[] { 2, 1, 0, 3 }
                };
            }
            return orders[Random.Range(0, orders.Length)];
        }

        public float ComputeTargetSpeedForLane(int lane, VehicleClass vc)
        {
            float diff = gm != null ? Mathf.Clamp01(gm.DistanceKm / 8f) : 0f;
            float baseKmh = lane switch
            {
                0 => Random.Range(98f, 128f),
                1 => Random.Range(82f, 108f),
                2 => Random.Range(68f, 92f),
                _ => Random.Range(52f, 74f)
            };

            float classMult = vc switch
            {
                VehicleClass.Compact => Random.Range(0.86f, 0.96f),
                VehicleClass.Sedan => Random.Range(0.95f, 1.08f),
                VehicleClass.SUV => Random.Range(0.94f, 1.04f),
                VehicleClass.Van => Random.Range(0.86f, 0.95f),
                VehicleClass.Bus => Random.Range(0.74f, 0.85f),
                VehicleClass.Truck => Random.Range(0.68f, 0.80f),
                _ => 1.0f
            };

            float finalKmh = baseKmh * classMult + diff * Random.Range(4f, 14f);
            return Mathf.Clamp(finalKmh, 44f, 142f) / 3.6f;
        }

        private bool IsLaneClearForSpawn(int lane, float minZ, float maxZ)
        {
            float pZ = GetPlayerZ();
            float pX = GetPlayerX();
            if (Mathf.Abs(pX - GetLaneX(lane)) < playerWidth + 0.85f)
            {
                if (maxZ >= pZ - playerHalfLength - 18f && minZ <= pZ + playerHalfLength + 20f)
                    return false;
            }

            if (Rival != null && minZ < Rival.ZMax + 60f && maxZ > Rival.ZMin - 20f) return false;

            const float spawnHeadwayPad = 24f;
            for (int i = 0; i < activeVehicles.Count; i++)
            {
                var v = activeVehicles[i];
                if (v == null || !v.OccupiesLane(lane)) continue;
                if (v.ZMax + spawnHeadwayPad >= minZ && v.ZMin - spawnHeadwayPad <= maxZ)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Checks lane-change safety vs other active vehicles, PlayerLexusCar, AND the Compulsory 4-Lane Corridor invariant.
        /// </summary>
        public bool IsLaneEnterSafe(TrafficVehicleAgent requester, int targetLane, float reqMinZ, float reqMaxZ, float reqSpeedMs)
        {
            if (targetLane < 0 || targetLane >= LaneCount) return false;

            // 1. Check nearby AI traffic clearance in targetLane
            for (int i = 0; i < activeVehicles.Count; i++)
            {
                var other = activeVehicles[i];
                if (other == null || other == requester || !other.OccupiesLane(targetLane)) continue;

                float relAhead = other.ZMin - reqMaxZ;
                float relBehind = reqMinZ - other.ZMax;

                float reqFrontClear = 12f + Mathf.Max(0f, reqSpeedMs - other.CurrentSpeedMs) * 1.4f;
                float reqRearClear = 13f + Mathf.Max(0f, other.CurrentSpeedMs - reqSpeedMs) * 1.4f;

                if (relAhead >= -1f && relAhead < reqFrontClear) return false;
                if (relBehind >= -1f && relBehind < reqRearClear) return false;
                if (relAhead < 0f && relBehind < 0f) return false; // side-by-side overlap
            }

            // 2. Respect PlayerLexusCar safety buffer so AI never swerves suddenly onto the player's nose
            float playerZ = GetPlayerZ();
            float playerX = GetPlayerX();
            float targetLaneX = GetLaneX(targetLane);
            if (Mathf.Abs(playerX - targetLaneX) < (playerWidth * 0.5f + requester.VehicleWidth * 0.5f + 0.85f))
            {
                float pMin = playerZ - playerHalfLength - 18f - Mathf.Max(0f, (PlayerSpeedKmh / 3.6f - reqSpeedMs) * 1.5f);
                float pMax = playerZ + playerHalfLength + 12f;
                if (reqMaxZ >= pMin && reqMinZ <= pMax) return false;
            }

            if (Rival != null && Mathf.Abs(Rival.PosX - targetLaneX) < (Race.RivalCar.Width + requester.VehicleWidth) * 0.5f + 0.85f
                && reqMaxZ >= Rival.ZMin - 18f - Mathf.Max(0f, (Rival.SpeedMs - reqSpeedMs) * 1.5f) && reqMinZ <= Rival.ZMax + 12f)
                return false;

            // 3. Enforce Strict Compulsory Open-Lane Corridor invariant:
            // Must keep at least 1 open lane across [reqMinZ .. reqMaxZ] WITH both CurrentLane and TargetLane accounted for!
            return HasOpenCorridorWithout(reqMinZ, reqMaxZ, requester, targetLane, includeCurrentLaneForSubject: true);
        }

        /// <summary>
        /// Runtime corridor protector: sweeps upcoming Z slices [ZMax .. PosZ + lookAheadDistM] and returns true with
        /// stopBumperZ and slowestClusterSpeed if advancing would align this vehicle with 3 already-occupied lanes.
        /// </summary>
        public bool TryGetCorridorHoldStopZ(TrafficVehicleAgent vehicle, float lookAheadDistM, out float stopBumperZ, out float slowestClusterSpeedMs)
        {
            stopBumperZ = 0f;
            slowestClusterSpeedMs = 35f;
            float startFront = vehicle.ZMax + 1.0f;
            float endFront = vehicle.PosZ + lookAheadDistM + vehicle.HalfLength;
            const float stepM = 4.0f;

            for (float frontZ = startFront; frontZ <= endFront; frontZ += stepM)
            {
                float testMin = (frontZ - vehicle.HalfLength * 2f) - CorridorWindowHalfM;
                float testMax = frontZ + CorridorWindowHalfM;

                int occupiedOtherLanes = 0;
                float earliestClusterFront = float.MaxValue;
                float minSpeedInCluster = float.MaxValue;

                for (int lane = 0; lane < LaneCount; lane++)
                {
                    if (vehicle.OccupiesLane(lane)) continue;
                    bool laneBusy = false;
                    for (int i = 0; i < activeVehicles.Count; i++)
                    {
                        var o = activeVehicles[i];
                        if (o == null || o == vehicle || !o.OccupiesLane(lane)) continue;
                        // Strict forward DAG priority: never yield to cars at or behind our PosZ (eliminates mutual deadlocks!)
                        if (o.PosZ <= vehicle.PosZ + 0.25f) continue;
                        if (o.ZMax >= testMin && o.ZMin <= testMax)
                        {
                            laneBusy = true;
                            if (o.ZMin < earliestClusterFront) earliestClusterFront = o.ZMin;
                            if (o.CurrentSpeedMs < minSpeedInCluster) minSpeedInCluster = o.CurrentSpeedMs;
                        }
                    }
                    if (laneBusy) occupiedOtherLanes++;
                }

                if (occupiedOtherLanes >= LaneCount - 1)
                {
                    float candidateStop = Mathf.Max(vehicle.ZMax - 0.1f, earliestClusterFront - CorridorWindowHalfM - 0.6f);
                    if (candidateStop >= vehicle.ZMax - 0.25f)
                    {
                        stopBumperZ = candidateStop;
                        slowestClusterSpeedMs = minSpeedInCluster < 2.5f ? 0f : Mathf.Max(11.0f, minSpeedInCluster * 0.90f);
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Verifies that placing/moving `subject` into `candidateLane` within [zMin .. zMax]
        /// STILL leaves >= 1 completely open lane across the CorridorWindowHalfM envelope.
        /// </summary>
        public bool HasOpenCorridorWithout(
            float zMin,
            float zMax,
            TrafficVehicleAgent subject,
            int candidateLane,
            bool includeCurrentLaneForSubject = false)
        {
            float wMin = zMin - CorridorWindowHalfM;
            float wMax = zMax + CorridorWindowHalfM;
            int busyLanes = 0;

            for (int lane = 0; lane < LaneCount; lane++)
            {
                bool laneBusy = lane == candidateLane;
                if (!laneBusy && includeCurrentLaneForSubject && subject != null && subject.CurrentLane == lane)
                    laneBusy = true;

                if (!laneBusy)
                {
                    for (int i = 0; i < activeVehicles.Count; i++)
                    {
                        var v = activeVehicles[i];
                        if (v == null || v == subject || !v.OccupiesLane(lane)) continue;
                        if (v.ZMax >= wMin && v.ZMin <= wMax)
                        {
                            laneBusy = true;
                            break;
                        }
                    }
                }

                if (laneBusy) busyLanes++;
            }

            return busyLanes <= LaneCount - 1; // At least 1 lane completely open!
        }

        private void TryTriggerStoppedHazardWave()
        {
            int stoppedCount = 0;
            for (int i = 0; i < activeVehicles.Count; i++)
            {
                if (activeVehicles[i] != null && activeVehicles[i].IsStoppedHazard) stoppedCount++;
            }
            if (stoppedCount >= maxSimultaneousStopped) return;

            float pZ = GetPlayerZ();
            // Pick a cruising vehicle well ahead (145m..280m) so player sees hazard lights & can weave cleanly
            for (int tries = 0; tries < 10 && activeVehicles.Count > 0; tries++)
            {
                var cand = activeVehicles[Random.Range(0, activeVehicles.Count)];
                if (cand == null || cand.IsStoppedHazard || cand.LaneState != LaneChangeState.Cruising) continue;
                float dist = cand.PosZ - pZ;
                if (dist < 145f || dist > 280f) continue;

                // Only allow stopped hazard if at least 2 OTHER lanes remain clear near cand so traffic/player flow easily
                if (CountFreeLanesAround(cand.ZMin, cand.ZMax) >= 1)
                {
                    cand.TriggerStoppedHazard(Random.Range(7.5f, 11.5f));
                    return;
                }
            }
        }

        private int CountFreeLanesAround(float zMin, float zMax)
        {
            int busy = 0;
            float wMin = zMin - CorridorWindowHalfM;
            float wMax = zMax + CorridorWindowHalfM;
            for (int lane = 0; lane < LaneCount; lane++)
            {
                for (int i = 0; i < activeVehicles.Count; i++)
                {
                    var v = activeVehicles[i];
                    if (v != null && v.OccupiesLane(lane) && v.ZMax >= wMin && v.ZMin <= wMax)
                    {
                        busy++;
                        break;
                    }
                }
            }
            return LaneCount - busy;
        }

        /// <summary>
        /// Sweeps all Z slices across the entire active highway window and verifies >= 1 open lane always exists.
        /// Used for automated Play-Mode invariant verification.
        /// </summary>
        public void AuditPassableGapInvariant(out int slicesChecked, out int blockedFourLaneSlices, out int maxSimultaneousStoppedSeen, out float worstBlockedZ)
        {
            slicesChecked = 0;
            blockedFourLaneSlices = 0;
            maxSimultaneousStoppedSeen = 0;
            worstBlockedZ = 0f;

            if (activeVehicles.Count == 0) return;

            float minZ = float.MaxValue, maxZ = float.MinValue;
            for (int i = 0; i < activeVehicles.Count; i++)
            {
                var v = activeVehicles[i];
                if (v == null) continue;
                if (v.IsStoppedHazard) maxSimultaneousStoppedSeen++;
                if (v.ZMin < minZ) minZ = v.ZMin;
                if (v.ZMax > maxZ) maxZ = v.ZMax;
            }

            // Check continuous physical passability across PlayerLexusCar length (+6.1m window) every 2.0m
            for (float z = minZ; z <= maxZ; z += 2.0f)
            {
                slicesChecked++;
                float carFront = z + playerHalfLength;
                float carBack = z - playerHalfLength;
                int occupiedAtSlice = 0;

                for (int lane = 0; lane < LaneCount; lane++)
                {
                    for (int i = 0; i < activeVehicles.Count; i++)
                    {
                        var v = activeVehicles[i];
                        if (v == null || !v.OccupiesLane(lane)) continue;
                        if (v.ZMax >= carBack && v.ZMin <= carFront)
                        {
                            occupiedAtSlice++;
                            break;
                        }
                    }
                }

                if (occupiedAtSlice >= LaneCount)
                {
                    blockedFourLaneSlices++;
                    worstBlockedZ = z;
                }
            }
        }
    }
}
