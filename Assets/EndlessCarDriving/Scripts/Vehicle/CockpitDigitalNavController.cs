using System;
using EndlessCarDriving.Core;
using EndlessCarDriving.Environment;
using EndlessCarDriving.Traffic;
using TMPro;
using UnityEngine;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Drives the 10.3-inch Lexus LC 500 infotainment monitor as a live 3D perspective GPS navigation display
    /// using single-pass shader globals (zero secondary camera overhead) synced to player lane/steering,
    /// live HighwayTrafficDirector vehicles, biome/tunnel/bridge zones, and EndlessGameManager telemetry.
    /// </summary>
    [ExecuteAlways]
    public sealed class CockpitDigitalNavController : MonoBehaviour
    {
        private const float ChunkLengthMeters = 120f;
        private const int MaxShaderTraffic = 12;

        [Header("Scene Telemetry References")]
        [SerializeField] private VRCarController carController;
        [SerializeField] private VRSteeringWheel steeringWheel;
        [SerializeField] private Transform carRoot;

        [Header("Top Corner Overlay Readouts (Flush WorldSpace Canvas)")]
        [SerializeField] private TMP_Text topLeftMainText;
        [SerializeField] private TMP_Text topLeftSubText;
        [SerializeField] private TMP_Text topRightMainText;
        [SerializeField] private TMP_Text topRightSubText;

        private static readonly int NavScrollZId       = Shader.PropertyToID("_NavScrollZ");
        private static readonly int NavCarLaneXId      = Shader.PropertyToID("_NavCarLaneX");
        private static readonly int NavSteerYawId      = Shader.PropertyToID("_NavSteerYaw");
        private static readonly int NavCongestionId    = Shader.PropertyToID("_NavCongestion");
        private static readonly int NavBiomeKindId     = Shader.PropertyToID("_NavBiomeKind");
        private static readonly int NavLandmarkTypeId  = Shader.PropertyToID("_NavLandmarkType");
        private static readonly int NavLandmarkDistMId = Shader.PropertyToID("_NavLandmarkDistM");
        private static readonly int NavTrafficCountId  = Shader.PropertyToID("_NavTrafficCount");
        private static readonly int NavTrafficArrId    = Shader.PropertyToID("_NavTraffic");

        private readonly Vector4[] trafficBuffer = new Vector4[MaxShaderTraffic];
        private EndlessGameManager gm;
        private HighwayTrafficDirector trafficDirector;

        private float virtualPreviewZ;
        private float smoothedLaneX = 2.66f;
        private float smoothedSteer;
        private int lastMinute = -1;
        private int lastSpeedInt = -1;
        private int lastDistTenths = -1;
        private int shownUnits;
        private int lastNextBucket = -1;
        private string lastZoneLabel;
        private string lastLandmarkLabel;

        private void Awake()
        {
            ResolveReferences();
            ApplyInitialDefaults();
        }

        private void OnEnable()
        {
            ResolveReferences();
            ApplyInitialDefaults();
            PushShaderGlobals(false);
        }

        private void ResolveReferences()
        {
            if (carRoot == null)
                carRoot = transform.parent != null ? transform.parent : transform;
            if (carController == null && carRoot != null)
                carController = carRoot.GetComponent<VRCarController>();
            if (steeringWheel == null && carRoot != null)
                steeringWheel = carRoot.GetComponentInChildren<VRSteeringWheel>(true);
        }

        private void ApplyInitialDefaults()
        {
            if (carRoot != null)
                smoothedLaneX = Mathf.Clamp(carRoot.position.x, -9.5f, 9.5f);
            Shader.SetGlobalFloat(NavScrollZId, 0f);
            Shader.SetGlobalFloat(NavCarLaneXId, smoothedLaneX);
            Shader.SetGlobalFloat(NavSteerYawId, 0f);
            Shader.SetGlobalFloat(NavCongestionId, 0.15f);
            Shader.SetGlobalFloat(NavBiomeKindId, 0f);
            Shader.SetGlobalFloat(NavLandmarkTypeId, 0f);
            Shader.SetGlobalFloat(NavLandmarkDistMId, 999f);

            // Seed realistic preview blips in Edit Mode / startup so monitor looks alive before vehicles populate
            trafficBuffer[0] = new Vector4(-2.61f, 38f, 0.85f, 0f);
            trafficBuffer[1] = new Vector4(2.66f, 84f, 0.65f, 0f);
            trafficBuffer[2] = new Vector4(-7.88f, 145f, 0.90f, 0f);
            trafficBuffer[3] = new Vector4(7.93f, 210f, 0.55f, 0f);
            Shader.SetGlobalFloat(NavTrafficCountId, 4f);
            Shader.SetGlobalVectorArray(NavTrafficArrId, trafficBuffer);
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying)
                return;

            if (gm == null) gm = EndlessGameManager.Instance;
            if (trafficDirector == null) trafficDirector = HighwayTrafficDirector.Instance;

            PushShaderGlobals(true);
            UpdateCornerReadouts();
        }

        private void PushShaderGlobals(bool livePlayMode)
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            float carZ = carRoot != null ? carRoot.position.z : 0f;
            float carX = carRoot != null ? Mathf.Clamp(carRoot.position.x, -9.8f, 9.8f) : 2.66f;

            // Keep gentle slow cruise preview while still in Menu parked state
            bool isDriving = livePlayMode && gm != null && gm.CurrentState == GameState.Playing;
            float scrollZ = carZ;
            if (livePlayMode && !isDriving)
            {
                virtualPreviewZ += dt * 11f;
                scrollZ = carZ + virtualPreviewZ;
            }

            float targetSteer = steeringWheel != null ? steeringWheel.SteerNormalized : 0f;
            smoothedLaneX = Mathf.Lerp(smoothedLaneX, carX, dt * 12f);
            smoothedSteer = Mathf.Lerp(smoothedSteer, targetSteer, dt * 10f);

            int curSlot = Mathf.FloorToInt(carZ / ChunkLengthMeters);
            int curCycle = WrapCycle(curSlot);
            HorizonProceduralBiomeRuntime.BiomeKind curBiome = GetBiomeForCycle(curCycle);

            // Detect current & next major landmark (Red Bridge: cycle 7..9, Tunnel: cycle 29..31, Forest: 14, Desert: 37)
            EvaluateNavigationZone(curSlot, carZ, out int landmarkType, out float landmarkDistM, out string zoneName, out string nextName);

            // Populate live AI traffic vehicles ahead of player
            int tCount = 0;
            float congestionSum = 0f;
            if (livePlayMode && trafficDirector != null && trafficDirector.ActiveVehicles != null)
            {
                var list = trafficDirector.ActiveVehicles;
                for (int i = 0; i < list.Count && tCount < MaxShaderTraffic; i++)
                {
                    var agent = list[i];
                    if (agent == null || !agent.gameObject.activeInHierarchy) continue;
                    float relZ = agent.PosZ - carZ;
                    if (relZ < 4f || relZ > 360f) continue;

                    float speedNorm = Mathf.Clamp01(agent.CurrentSpeedKmh / 110f);
                    float isHazard = (agent.IsStoppedHazard || agent.CurrentSpeedKmh < 18f) ? 1f : 0f;
                    trafficBuffer[tCount++] = new Vector4(agent.PosX, relZ, speedNorm, isHazard);

                    if (relZ < 140f)
                        congestionSum += (isHazard > 0.5f ? 0.55f : (1f - speedNorm) * 0.25f);
                }
            }
            else if (!livePlayMode)
            {
                tCount = 4;
            }

            float congestion = Mathf.Clamp01(congestionSum);

            Shader.SetGlobalFloat(NavScrollZId, scrollZ);
            Shader.SetGlobalFloat(NavCarLaneXId, smoothedLaneX);
            Shader.SetGlobalFloat(NavSteerYawId, smoothedSteer);
            Shader.SetGlobalFloat(NavCongestionId, congestion);
            Shader.SetGlobalFloat(NavBiomeKindId, (float)curBiome);
            Shader.SetGlobalFloat(NavLandmarkTypeId, landmarkType);
            Shader.SetGlobalFloat(NavLandmarkDistMId, landmarkDistM);
            Shader.SetGlobalFloat(NavTrafficCountId, tCount);
            Shader.SetGlobalVectorArray(NavTrafficArrId, trafficBuffer);

            lastZoneLabel = zoneName;
            lastLandmarkLabel = nextName;
        }

        private void UpdateCornerReadouts()
        {
            int units = GameSettings.SpeedUnits.Value * 2 + GameSettings.DistanceUnits.Value;
            if (units != shownUnits)
            {
                shownUnits = units;
                lastMinute = lastDistTenths = -1;
            }
            DateTime now = DateTime.Now;
            int min = now.Hour * 60 + now.Minute;
            int speedInt = carController != null ? Mathf.RoundToInt(GameSettings.Speed(carController.CurrentSpeedKmh)) : 0;
            if (min != lastMinute || speedInt != lastSpeedInt)
            {
                lastMinute = min;
                lastSpeedInt = speedInt;
                if (topLeftMainText != null)
                    topLeftMainText.text = $"{now.Hour:00}:{now.Minute:00}  •  {speedInt} {GameSettings.SpeedUnit}";
            }

            if (topLeftSubText != null && !string.IsNullOrEmpty(lastZoneLabel) && topLeftSubText.text != lastZoneLabel)
                topLeftSubText.text = lastZoneLabel;

            float distKm = gm != null ? GameSettings.Distance(gm.DistanceKm) : 0f;
            int distTenths = Mathf.RoundToInt(distKm * 10f);
            if (distTenths != lastDistTenths)
            {
                lastDistTenths = distTenths;
                if (topRightMainText != null)
                    topRightMainText.text = $"{distKm:0.0} {GameSettings.DistanceUnit}";
            }

            if (topRightSubText != null && !string.IsNullOrEmpty(lastLandmarkLabel) && topRightSubText.text != lastLandmarkLabel)
                topRightSubText.text = lastLandmarkLabel;
        }

        private void EvaluateNavigationZone(int curSlot, float carZ, out int landmarkType, out float landmarkDistM, out string zoneName, out string nextName)
        {
            int c = WrapCycle(curSlot);
            bool inBridge = (c >= 7 && c <= 9);
            bool inTunnel = (c >= 29 && c <= 31);

            if (inBridge) zoneName = "RED BRIDGE";
            else if (inTunnel) zoneName = "MTN TUNNEL";
            else
            {
                switch (GetBiomeForCycle(c))
                {
                    case HorizonProceduralBiomeRuntime.BiomeKind.Forest:   zoneName = "FOREST HWY"; break;
                    case HorizonProceduralBiomeRuntime.BiomeKind.Mountain: zoneName = "ALPINE PASS"; break;
                    case HorizonProceduralBiomeRuntime.BiomeKind.Desert:   zoneName = c >= 44 ? "HIGH DESERT" : "DESERT CANYON"; break;
                    case HorizonProceduralBiomeRuntime.BiomeKind.Coast:    zoneName = "PALM COAST"; break;
                    case HorizonProceduralBiomeRuntime.BiomeKind.Redwood:  zoneName = "REDWOOD HWY"; break;
                    default:                                             zoneName = "CITY EXPRESS"; break;
                }
            }

            // Scan upcoming slots (0..14 ahead) for next landmark or biome entrance
            landmarkType = inBridge ? 1 : (inTunnel ? 2 : 0);
            landmarkDistM = (inBridge || inTunnel) ? 0f : 999f;
            nextName = zoneName;
            int foundBucket = 0;

            for (int off = 0; off <= 14; off++)
            {
                int slot = curSlot + off;
                int sc = WrapCycle(slot);
                float slotStartZ = slot * ChunkLengthMeters;
                float dM = Mathf.Max(0f, slotStartZ - carZ);

                if (sc == 7 && !inBridge)
                {
                    landmarkType = 1;
                    landmarkDistM = dM;
                    foundBucket = Mathf.RoundToInt(dM / 20f) * 20;
                    if (foundBucket != lastNextBucket) lastNextBucket = foundBucket;
                    nextName = dM < 10f ? "ON BRIDGE" : $"BRIDGE {foundBucket}m";
                    return;
                }
                if (sc == 29 && !inTunnel)
                {
                    landmarkType = 2;
                    landmarkDistM = dM;
                    foundBucket = Mathf.RoundToInt(dM / 20f) * 20;
                    if (foundBucket != lastNextBucket) lastNextBucket = foundBucket;
                    nextName = dM < 10f ? "IN TUNNEL" : $"TUNNEL {foundBucket}m";
                    return;
                }
                if (off > 0 && GetBiomeForCycle(sc) != GetBiomeForCycle(c))
                {
                    foundBucket = Mathf.RoundToInt(dM / 20f) * 20;
                    string bLbl = GetBiomeForCycle(sc) switch
                    {
                        HorizonProceduralBiomeRuntime.BiomeKind.Forest   => "FOREST",
                        HorizonProceduralBiomeRuntime.BiomeKind.Mountain => "MOUNTAIN",
                        HorizonProceduralBiomeRuntime.BiomeKind.Desert   => "DESERT",
                        HorizonProceduralBiomeRuntime.BiomeKind.Coast    => "COAST",
                        HorizonProceduralBiomeRuntime.BiomeKind.Redwood  => "REDWOOD",
                        _                                                => "CITY"
                    };
                    nextName = $"{bLbl} {foundBucket}m";
                    return;
                }
            }
        }

        private static int WrapCycle(int slot) => HorizonProceduralBiomeRuntime.WrapSlot(slot);

        private static HorizonProceduralBiomeRuntime.BiomeKind GetBiomeForCycle(int cycle) => HorizonProceduralBiomeRuntime.BiomeForCycle(cycle);
    }
}
