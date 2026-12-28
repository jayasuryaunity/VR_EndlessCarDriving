using EndlessCarDriving.Core;
using EndlessCarDriving.Vehicle;
using UnityEngine;
using UnityEngine.Rendering;

namespace EndlessCarDriving.Environment
{
    /// <summary>
    /// Orchestrates the endless coastal expressway environment:
    /// - Rolling zero-allocation 120m highway scenery chunks (skyscrapers, waterfront towers, pines, palms,
    ///   cobra-head streetlights, steel guardrails, overhead gantry signs) covering [-240m .. +960m].
    /// - Player-tracked world-anchored ocean plane & distant coastal mountain + skyline backdrop.
    /// - Live Skybox, Directional Light, Trilight Ambient, Exponential Fog, ReflectionProbe & Global Shader sync
    ///   for Day ("Coastal Daylight"), Sunset ("Golden Highway"), and Night ("Midnight Neon").
    /// </summary>
    public class HorizonEnvironmentDirector : MonoBehaviour
    {
        public static HorizonEnvironmentDirector Instance { get; private set; }

        private static readonly int EnvNightFactorId = Shader.PropertyToID("_EnvNightFactor");
        private static readonly int EnvCarZId = Shader.PropertyToID("_EnvCarZ");
        private static readonly int EnvSkyHorizonColorId = Shader.PropertyToID("_EnvSkyHorizonColor");
        private static readonly int EnvSkyZenithColorId = Shader.PropertyToID("_EnvSkyZenithColor");

        private static readonly int SkyZenithId = Shader.PropertyToID("_ZenithColor");
        private static readonly int SkyMidId = Shader.PropertyToID("_MidSkyColor");
        private static readonly int SkyHorizonId = Shader.PropertyToID("_HorizonColor");
        private static readonly int SkyGroundId = Shader.PropertyToID("_GroundColor");
        private static readonly int SkySunColId = Shader.PropertyToID("_SunColor");
        private static readonly int SkySunDirId = Shader.PropertyToID("_SunDir");
        private static readonly int SkyCloudLitId = Shader.PropertyToID("_CloudColorLit");
        private static readonly int SkyCloudShadowId = Shader.PropertyToID("_CloudColorShadow");
        private static readonly int SkyCloudCovId = Shader.PropertyToID("_CloudCoverage");
        private static readonly int SkyNightFactorId = Shader.PropertyToID("_NightFactor");
        private static readonly int SkyStarIntensityId = Shader.PropertyToID("_StarIntensity");
        private static readonly int SkyCityGlowColId = Shader.PropertyToID("_CityHorizonGlow");
        private static readonly int SkyCityGlowStrId = Shader.PropertyToID("_CityGlowStrength");

        // Far enough for the distant mountain ranges, which haze hides completely before this
        private const float DistantViewMeters = 3400f;

        [Header("Core References")]
        [SerializeField] private Transform playerCar;
        [SerializeField] private Light sunLight;
        [SerializeField] private Material dynamicSkyboxMaterial;
        [SerializeField] private ReflectionProbe carReflectionProbe;
        [SerializeField] private HorizonProceduralBiomeRuntime proceduralBiomeRuntime;

        [Header("Endless Corridor Chunk Pool")]
        [SerializeField] private float chunkLengthMeters = 120f;
        private Light carCabinLight;
        private Vehicle.CockpitAmbientLight cabinAmbient;
        [SerializeField] private int behindChunkOffset = 2;
        [SerializeField] private Transform[] corridorChunks;

        [Header("World-Locked Backdrop Rig")]
        [SerializeField] private Transform oceanPlaneTransform;
        [SerializeField] private Transform horizonBackdropTransform;
        [SerializeField] private float backdropZOffset = 0f;

        private EndlessGameManager gm;
        private int lastAnchorSlot = int.MinValue;
        private int[] assignedSlots;
        private float lastTerrainZ;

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
                var car = FindAnyObjectByType<VRCarController>();
                if (car != null) playerCar = car.transform;
            }
            if (sunLight == null)
            {
                foreach (var l in FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (l.type == LightType.Directional) { sunLight = l; break; }
                }
            }

            if (corridorChunks != null)
                assignedSlots = new int[corridorChunks.Length];
        }

        private void OnEnable()
        {
            gm = EndlessGameManager.Instance;
            if (gm != null)
                gm.OnTimeOfDayChanged += ApplyTimeOfDay;
        }

        private void Start()
        {
            if (gm == null)
            {
                gm = EndlessGameManager.Instance;
                if (gm != null) gm.OnTimeOfDayChanged += ApplyTimeOfDay;
            }

            EnsureCameraClipPlanes();
            ApplyTimeOfDay(gm != null ? gm.TimeOfDay : TimeOfDayMode.Sunset);
            ForceRefreshPlacement();
        }

        private void OnDestroy()
        {
            if (gm != null)
                gm.OnTimeOfDayChanged -= ApplyTimeOfDay;
            if (Instance == this) Instance = null;
        }

        private void LateUpdate()
        {
            UpdateEnvironmentPlacement(force: false);
            float pz = playerCar != null ? playerCar.position.z : 0f;
            bool teleported = Mathf.Abs(pz - lastTerrainZ) > chunkLengthMeters; // retry or quit to menu
            UpdateTerrain(wait: teleported);
        }

        public void ForceRefreshPlacement()
        {
            lastAnchorSlot = int.MinValue;
            UpdateEnvironmentPlacement(force: true);
            UpdateTerrain(wait: true);
        }

        private void UpdateTerrain(bool wait)
        {
            float pz = playerCar != null ? playerCar.position.z : 0f;
            lastTerrainZ = pz;
            Shader.SetGlobalFloat(EnvCarZId, pz);
            if (proceduralBiomeRuntime != null) proceduralBiomeRuntime.UpdateTerrain(pz, wait);
        }

        private void UpdateEnvironmentPlacement(bool force)
        {
            float pz = playerCar != null ? playerCar.position.z : 0f;

            if (oceanPlaneTransform != null)
            {
                Vector3 op = oceanPlaneTransform.position;
                oceanPlaneTransform.position = new Vector3(op.x, op.y, pz);
            }

            if (horizonBackdropTransform != null)
            {
                Vector3 bp = horizonBackdropTransform.position;
                horizonBackdropTransform.position = new Vector3(bp.x, bp.y, pz + backdropZOffset);
            }

            if (carReflectionProbe != null && playerCar != null)
            {
                carReflectionProbe.transform.position = playerCar.position + new Vector3(0f, 3.0f, 0f);
            }

            if (corridorChunks == null || corridorChunks.Length == 0 || chunkLengthMeters <= 0.1f) return;

            int n = corridorChunks.Length;
            if (assignedSlots == null || assignedSlots.Length != n)
            {
                assignedSlots = new int[n];
                for (int k = 0; k < n; k++) assignedSlots[k] = int.MinValue;
            }
            int anchorSlot = Mathf.FloorToInt(pz / chunkLengthMeters);
            if (!force && anchorSlot == lastAnchorSlot) return;
            lastAnchorSlot = anchorSlot;

            for (int i = 0; i < n; i++)
            {
                int slot = anchorSlot - behindChunkOffset + i;
                int poolIdx = ((slot % n) + n) % n;
                Transform chunk = corridorChunks[poolIdx];
                if (chunk == null) continue;

                if (force || assignedSlots[poolIdx] != slot)
                {
                    assignedSlots[poolIdx] = slot;
                    Vector3 cp = chunk.position;
                    chunk.position = new Vector3(cp.x, cp.y, slot * chunkLengthMeters);
                    if (proceduralBiomeRuntime == null)
                        proceduralBiomeRuntime = GetComponent<HorizonProceduralBiomeRuntime>();
                    if (proceduralBiomeRuntime != null)
                        proceduralBiomeRuntime.OnChunkSlotAssigned(poolIdx, slot);
                }
            }
        }

        public void ApplyTimeOfDay(TimeOfDayMode mode)
        {
            Color zenith, midSky, horizon, ground, sunCol, cloudLit, cloudShadow, cityGlow, fogCol;
            Color ambientSky, ambientEq, ambientGround;
            Vector3 sunEuler;
            float sunIntensity, fogDensity, nightFactor, starInt, cloudCov, cityGlowStr;

            if (mode == TimeOfDayMode.Day)
            {
                sunEuler = new Vector3(40f, 152f, 0f); // Forward-right sunlight casting highlights toward car & ocean bay
                sunCol = new Color(1.00f, 0.96f, 0.89f);
                sunIntensity = 1.85f;

                zenith = new Color(0.11f, 0.37f, 0.80f);
                midSky = new Color(0.34f, 0.65f, 0.94f);
                horizon = new Color(0.75f, 0.90f, 0.99f);
                ground = new Color(0.24f, 0.42f, 0.54f);
                cloudLit = new Color(1.00f, 0.99f, 0.97f);
                cloudShadow = new Color(0.62f, 0.74f, 0.89f);
                cloudCov = 0.52f;
                nightFactor = 0.04f;
                starInt = 0.0f;
                cityGlow = new Color(0.85f, 0.92f, 1.00f);
                cityGlowStr = 0.10f;

                ambientSky = new Color(0.46f, 0.64f, 0.86f);
                ambientEq = new Color(0.48f, 0.54f, 0.62f);
                ambientGround = new Color(0.20f, 0.24f, 0.28f);

                fogCol = new Color(0.72f, 0.86f, 0.97f);
                fogDensity = 0.00088f;
            }
            else if (mode == TimeOfDayMode.Sunset)
            {
                sunEuler = new Vector3(11f, 158f, 0f); // Low golden coastal sun ahead over highway & ocean bay
                sunCol = new Color(1.00f, 0.66f, 0.34f);
                sunIntensity = 1.55f;

                zenith = new Color(0.14f, 0.18f, 0.44f);
                midSky = new Color(0.62f, 0.34f, 0.48f);
                horizon = new Color(0.99f, 0.56f, 0.29f);
                ground = new Color(0.28f, 0.18f, 0.24f);
                cloudLit = new Color(1.00f, 0.76f, 0.48f);
                cloudShadow = new Color(0.42f, 0.25f, 0.39f);
                cloudCov = 0.55f;
                nightFactor = 0.55f;
                starInt = 0.18f;
                cityGlow = new Color(1.00f, 0.44f, 0.20f);
                cityGlowStr = 0.34f;

                ambientSky = new Color(0.46f, 0.34f, 0.48f);
                ambientEq = new Color(0.55f, 0.38f, 0.34f);
                ambientGround = new Color(0.18f, 0.14f, 0.18f);

                fogCol = new Color(0.78f, 0.49f, 0.39f);
                fogDensity = 0.00105f;
            }
            else // Night ("Midnight Neon") - bright silvery-blue Moonlight illuminating mountains, trees & roads cleanly
            {
                sunEuler = new Vector3(32f, 148f, 0f);
                sunCol = new Color(0.55f, 0.70f, 0.96f);
                sunIntensity = 0.88f;

                zenith = new Color(0.012f, 0.022f, 0.048f);
                midSky = new Color(0.024f, 0.042f, 0.082f);
                horizon = new Color(0.048f, 0.086f, 0.155f);
                ground = new Color(0.018f, 0.030f, 0.055f);
                cloudLit = new Color(0.12f, 0.18f, 0.28f);
                cloudShadow = new Color(0.025f, 0.040f, 0.072f);
                cloudCov = 0.28f;
                nightFactor = 1.00f;
                starInt = 1.65f;
                cityGlow = new Color(0.06f, 0.28f, 0.48f);
                cityGlowStr = 0.18f;

                ambientSky = new Color(0.10f, 0.15f, 0.25f);
                ambientEq = new Color(0.07f, 0.11f, 0.19f);
                ambientGround = new Color(0.04f, 0.06f, 0.10f);

                fogCol = new Color(0.030f, 0.052f, 0.092f);
                fogDensity = 0.00058f;
            }

            if (sunLight != null)
            {
                sunLight.useColorTemperature = false;
                sunLight.transform.rotation = Quaternion.Euler(sunEuler);
                sunLight.color = sunCol;
                sunLight.intensity = sunIntensity;
            }

            // World-space direction TOWARD the sun/light source
            Vector3 sunDir = (Quaternion.Euler(sunEuler) * Vector3.back).normalized;

            if (dynamicSkyboxMaterial != null)
            {
                dynamicSkyboxMaterial.SetColor(SkyZenithId, zenith);
                dynamicSkyboxMaterial.SetColor(SkyMidId, midSky);
                dynamicSkyboxMaterial.SetColor(SkyHorizonId, horizon);
                dynamicSkyboxMaterial.SetColor(SkyGroundId, ground);
                dynamicSkyboxMaterial.SetColor(SkySunColId, sunCol);
                dynamicSkyboxMaterial.SetVector(SkySunDirId, new Vector4(sunDir.x, sunDir.y, sunDir.z, 0f));
                dynamicSkyboxMaterial.SetColor(SkyCloudLitId, cloudLit);
                dynamicSkyboxMaterial.SetColor(SkyCloudShadowId, cloudShadow);
                dynamicSkyboxMaterial.SetFloat(SkyCloudCovId, cloudCov);
                dynamicSkyboxMaterial.SetFloat(SkyNightFactorId, nightFactor);
                dynamicSkyboxMaterial.SetFloat(SkyStarIntensityId, starInt);
                dynamicSkyboxMaterial.SetColor(SkyCityGlowColId, cityGlow);
                dynamicSkyboxMaterial.SetFloat(SkyCityGlowStrId, cityGlowStr);

                RenderSettings.skybox = dynamicSkyboxMaterial;
            }

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = ambientSky;
            RenderSettings.ambientEquatorColor = ambientEq;
            RenderSettings.ambientGroundColor = ambientGround;

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = fogCol;
            RenderSettings.fogDensity = fogDensity;

            Shader.SetGlobalFloat(EnvNightFactorId, nightFactor);
            Shader.SetGlobalColor(EnvSkyHorizonColorId, horizon);
            Shader.SetGlobalColor(EnvSkyZenithColorId, zenith);

            DynamicGI.UpdateEnvironment();
            if (carReflectionProbe != null)
                carReflectionProbe.RenderProbe();

            // Soft interior cabin dome light when Night mode is selected so dashboard/wheel/hands stay clearly visible
            if (playerCar != null)
            {
                if (carCabinLight == null)
                {
                    Transform existing = playerCar.Find("NightCabinDomeLight");
                    if (existing != null) carCabinLight = existing.GetComponent<Light>();
                    if (carCabinLight == null)
                    {
                        GameObject go = new GameObject("NightCabinDomeLight");
                        go.transform.SetParent(playerCar, false);
                        go.transform.localPosition = new Vector3(-0.22f, 1.38f, 0.08f);
                        carCabinLight = go.AddComponent<Light>();
                        carCabinLight.type = LightType.Point;
                        carCabinLight.range = 2.8f;
                        carCabinLight.color = new Color(0.92f, 0.94f, 1.0f);
                        carCabinLight.intensity = 1.65f;
                        carCabinLight.shadows = LightShadows.None;
                    }
                }
                carCabinLight.enabled = false; // Analytical Night dome fill runs directly inside cockpit & glove shaders

                if (cabinAmbient == null) cabinAmbient = playerCar.GetComponentInChildren<Vehicle.CockpitAmbientLight>(true);
                if (cabinAmbient != null) cabinAmbient.SetOn(mode == TimeOfDayMode.Night);
            }
        }

        private static void EnsureCameraClipPlanes()
        {
            foreach (var cam in FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (cam == null) continue;
                // Preserve dedicated short-range UI overlay cameras (farClip <= 12) and mirror cams
                if (cam.farClipPlane >= 500f)
                    cam.farClipPlane = DistantViewMeters;
            }
        }
    }
}
