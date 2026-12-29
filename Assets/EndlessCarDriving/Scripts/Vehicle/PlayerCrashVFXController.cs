using System.Collections.Generic;
using EndlessCarDriving.Core;
using EndlessCarDriving.Traffic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Renders photorealistic randomized VR crash visual effects driven by real collision physics:
    /// 1) GPU procedural fracture synthesizer generating unique, randomized safety-glass spiderwebs,
    ///    crushed PVB bullseyes, Y-branching hairline cracks, and tilted Voronoi shards scaled by
    ///    impact speed, vehicle class, and exact local collision point across windshield & side glass.
    /// 2) Cumulative damage across light bumps/scrapes while keeping unhit glass crystal clear.
    /// 3) 3D tumbling crystal shard burst from the impact point + crimson trauma vignette + SFX.
    /// </summary>
    public class PlayerCrashVFXController : MonoBehaviour
    {
        [Header("Glass Window Renderers (Auto-Resolved if Empty)")]
        [SerializeField] private MeshRenderer[] windowGlassRenderers;
        [SerializeField] private Transform headEyeAnchor;
        [SerializeField] private VehicleRearMirrorSystem mirrorSystem;

        [Header("Fallback Shatter & Normal Maps")]
        [SerializeField] private Texture2D windshieldDataTex;
        [SerializeField] private Texture2D windshieldNormalTex;
        [SerializeField] private Texture2D sideGlassDataTex;
        [SerializeField] private Texture2D sideGlassNormalTex;
        [SerializeField] private Texture2D mirrorDataTex;
        [SerializeField] private Texture2D mirrorNormalTex;

        [Header("Crash Visual Tuning")]
        [SerializeField] private Vector3 defaultImpactCarLocal = new Vector3(-0.38f, 1.24f, 0.56f);
        [SerializeField] private float fullShatterRampSec = 0.11f;
        [SerializeField] private float crashVignetteIntensity = 1.0f;
        [SerializeField] private float glassRefractionStrength = 0.032f;
        [SerializeField] private float glassSpecIntensity = 2.15f;
        [SerializeField] private Shader shatterGlassShader;
        [SerializeField] private Shader crashVignetteShader;
        [SerializeField] private Shader fractureBakeShader;

        private static readonly int RestColorId = Shader.PropertyToID("_RestColor");
        private static readonly int CrackAmountId = Shader.PropertyToID("_CrackAmount");
        private static readonly int ImpactCarPosId = Shader.PropertyToID("_ImpactCarPos");
        private static readonly int GlassZoneId = Shader.PropertyToID("_GlassZone");
        private static readonly int ProceduralModeId = Shader.PropertyToID("_ProceduralMode");
        private static readonly int RearCrackScaleId = Shader.PropertyToID("_RearCrackScale");
        private static readonly int RefractStrengthId = Shader.PropertyToID("_RefractStrength");
        private static readonly int SpecIntensityId = Shader.PropertyToID("_SpecIntensity");
        private static readonly int CarMatRow0Id = Shader.PropertyToID("_CarMatRow0");
        private static readonly int CarMatRow1Id = Shader.PropertyToID("_CarMatRow1");
        private static readonly int CarMatRow2Id = Shader.PropertyToID("_CarMatRow2");
        private static readonly int WindDataTexId = Shader.PropertyToID("_WindDataTex");
        private static readonly int WindNormTexId = Shader.PropertyToID("_WindNormTex");
        private static readonly int SideDataTexId = Shader.PropertyToID("_SideDataTex");
        private static readonly int SideNormTexId = Shader.PropertyToID("_SideNormTex");
        private static readonly int VignetteIntensityId = Shader.PropertyToID("_Intensity");
        private static readonly int VignetteFlashId = Shader.PropertyToID("_FlashBurst");
        private static readonly int BakeWaveMinId = Shader.PropertyToID("_WaveMin");
        private static readonly int BakeWaveMaxId = Shader.PropertyToID("_WaveMax");
        private static readonly int BakeSeedId = Shader.PropertyToID("_Seed");

        private sealed class ActiveBakeWave
        {
            public Mesh mesh;
            public RenderTexture dataRT;
            public RenderTexture normRT;
            public float elapsed;
            public float duration;
            public float prevWaveMax;
            public float seedFloat;
            public bool active;
        }

        private readonly List<Material> glassRuntimeMats = new List<Material>();
        private readonly List<float> glassZones = new List<float>();
        private readonly List<MeshRenderer> glassRenderers = new List<MeshRenderer>();
        private readonly List<ActiveBakeWave> activeWaves = new List<ActiveBakeWave>(4);

        private Material vignetteMat;
        private GameObject vignetteQuad;
        private ParticleSystem shardParticles;
        private Mesh shardMesh;
        private Material shardMat;
        private EndlessGameManager gm;
        private AudioSource shatterSource;
        private AudioClip glassShatterClip;
        private AudioClip chipCrackClip;

        // GPU procedural fracture baker resources
        private ProceduralGlassFractureGenerator fractureGen;
        private Material bakeMat;
        private CommandBuffer bakeCmd;
        private RenderTexture windDataRT;
        private RenderTexture windNormRT;
        private RenderTexture leftDataRT;
        private RenderTexture leftNormRT;
        private RenderTexture rightDataRT;
        private RenderTexture rightNormRT;
        private RenderTexture mirrorDataRT;
        private RenderTexture mirrorNormRT;
        private bool proceduralReady;

        private bool windHasFractures;
        private bool leftHasFractures;
        private bool rightHasFractures;
        private bool mirrorHasFractures;

        private float currentVignette;
        private float targetVignette;
        private float flashBurst;
        private float scrapeDecayTimer;
        private float currentMirrorCrack;
        private float targetMirrorCrack;
        private float rearCrackScale;
        private bool isCrashedState;
        private int impactCounter;
        private int lastCrashSeed;
        private int cachedCollisionHash;

        public float CurrentSeverity01 { get; private set; }
        public Vector2 LastHitUV { get; private set; }
        public int LastSeed => lastCrashSeed;
        public int AccumulatedImpactCount => impactCounter;
        public Texture WindDataTexture => windDataRT != null ? (Texture)windDataRT : windshieldDataTex;

        private void Awake()
        {
            AutoResolveReferences();
            SetupProceduralFractureTargets();
            SetupGlassMaterials();
            SetupVignetteQuad();
            SetupShardParticleBurst();
            SetupAudio();
            ClearAllProceduralTargets();
            ApplyShaderParams();
        }

        private void Start()
        {
            if (proceduralReady)
                mirrorSystem?.SetMirrorCrackTextures(mirrorDataRT, mirrorNormRT);
            else
                mirrorSystem?.SetMirrorCrackTextures(mirrorDataTex, mirrorNormalTex);

            gm = EndlessGameManager.Instance;
            if (gm != null)
            {
                gm.OnGameStateChanged += HandleGameStateChanged;
                HandleGameStateChanged(gm.CurrentState);
            }
        }

        private void OnDestroy()
        {
            if (gm != null)
                gm.OnGameStateChanged -= HandleGameStateChanged;

            for (int i = 0; i < glassRuntimeMats.Count; i++)
                if (glassRuntimeMats[i] != null) Destroy(glassRuntimeMats[i]);
            glassRuntimeMats.Clear();

            for (int i = 0; i < activeWaves.Count; i++)
                if (activeWaves[i].mesh != null) Destroy(activeWaves[i].mesh);
            activeWaves.Clear();

            ReleaseRT(ref windDataRT);
            ReleaseRT(ref windNormRT);
            ReleaseRT(ref leftDataRT);
            ReleaseRT(ref leftNormRT);
            ReleaseRT(ref rightDataRT);
            ReleaseRT(ref rightNormRT);
            ReleaseRT(ref mirrorDataRT);
            ReleaseRT(ref mirrorNormRT);

            if (bakeCmd != null)
            {
                bakeCmd.Release();
                bakeCmd = null;
            }
            if (bakeMat != null) Destroy(bakeMat);

            if (vignetteQuad != null) Destroy(vignetteQuad);
            if (vignetteMat != null) Destroy(vignetteMat);
            if (shardParticles != null) Destroy(shardParticles.gameObject);
            if (shardMesh != null) Destroy(shardMesh);
            if (shardMat != null) Destroy(shardMat);
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;

            if (!isCrashedState && scrapeDecayTimer > 0f)
            {
                scrapeDecayTimer -= dt;
                if (scrapeDecayTimer <= 0f)
                    targetVignette = 0f;
            }

            // Advance active outward procedural fracture propagation waves
            for (int i = 0; i < activeWaves.Count; i++)
            {
                var w = activeWaves[i];
                if (!w.active || w.mesh == null) continue;

                w.elapsed += dt;
                float waveNorm = Mathf.Clamp01(w.elapsed / Mathf.Max(0.03f, w.duration));
                float waveMax = Mathf.Lerp(0.42f, 1.04f, waveNorm);
                if (waveMax > w.prevWaveMax + 0.01f || waveNorm >= 0.999f)
                {
                    float nextMax = waveNorm >= 0.999f ? 1.05f : waveMax;
                    DrawWaveSlice(w.mesh, w.dataRT, w.normRT, w.prevWaveMax, nextMax, w.seedFloat);
                    w.prevWaveMax = nextMax;
                }
                if (waveNorm >= 0.999f)
                    w.active = false;
            }

            bool dirty = false;
            if (Mathf.Abs(currentMirrorCrack - targetMirrorCrack) > 0.001f)
            {
                float mSpeed = targetMirrorCrack > currentMirrorCrack ? (1f / Mathf.Max(0.04f, fullShatterRampSec)) : 12f;
                currentMirrorCrack = Mathf.MoveTowards(currentMirrorCrack, targetMirrorCrack, mSpeed * dt);
                dirty = true;
            }
            if (Mathf.Abs(currentVignette - targetVignette) > 0.001f)
            {
                float vSpeed = targetVignette > currentVignette ? 8.5f : 2.6f;
                currentVignette = Mathf.MoveTowards(currentVignette, targetVignette, vSpeed * dt);
                dirty = true;
            }
            if (flashBurst > 0.001f)
            {
                flashBurst = Mathf.MoveTowards(flashBurst, 0f, 3.2f * dt);
                dirty = true;
            }

            if (dirty) ApplyShaderParams();
        }

        public void TriggerPhysicalImpact(
            Vector3 worldHitPoint,
            Vector3 worldNormal,
            float closingKmh,
            VehicleClass hitClass,
            bool isFatalCrash,
            bool immediateSnap = false)
        {
            Vector3 localHit = transform.InverseTransformPoint(worldHitPoint);
            Vector3 localNormal = transform.InverseTransformDirection(worldNormal.sqrMagnitude > 0.001f ? worldNormal.normalized : -transform.forward);

            float frontalFactor = Mathf.Abs(localNormal.z);
            float sideFactor = Mathf.Abs(localNormal.x);

            // Compute physical severity proportional to closing speed, angle, and vehicle class
            float severity;
            if (isFatalCrash)
            {
                float speedFrac = Mathf.Clamp01((closingKmh - 36f) / 145f);
                float classBoost = (hitClass == VehicleClass.Truck || hitClass == VehicleClass.Bus) ? 0.16f :
                                   (hitClass == VehicleClass.SUV || hitClass == VehicleClass.Van ? 0.06f : 0f);
                severity = Mathf.Clamp(Mathf.Lerp(0.36f, 1.00f, speedFrac) + classBoost, 0.36f, 1.00f);
            }
            else
            {
                // Light taps (< 13 km/h) leave glass intact and only trigger warning pulse
                if (closingKmh < 13f)
                {
                    if (!isCrashedState)
                    {
                        targetVignette = 0.44f;
                        flashBurst = 0.36f;
                        scrapeDecayTimer = 0.32f;
                        ApplyShaderParams();
                    }
                    return;
                }
                float scrapeFrac = Mathf.Clamp01((closingKmh - 12f) / 110f);
                severity = Mathf.Clamp(Mathf.Lerp(0.13f, 0.35f, scrapeFrac) * Mathf.Lerp(0.65f, 1.0f, frontalFactor), 0.12f, 0.35f);
            }

            // Generate guaranteed unique seed per crash/impact
            impactCounter++;
            cachedCollisionHash = (cachedCollisionHash * 397) ^ Mathf.RoundToInt(worldHitPoint.x * 100f) ^ Mathf.RoundToInt(closingKmh * 37f);
            int seed = Time.frameCount * 7919 ^ Mathf.RoundToInt(Time.realtimeSinceStartup * 10000f) ^ (impactCounter * 265443576) ^ cachedCollisionHash;
            if (seed == 0) seed = 1337 + impactCounter;
            lastCrashSeed = seed;

            var seedRng = new System.Random(seed);
            float jitterU = ((float)seedRng.NextDouble() - 0.5f) * 0.10f;
            float jitterV = ((float)seedRng.NextDouble() - 0.5f) * 0.12f;

            // Map car-local collision coordinates onto full [0..1] metric windshield UV (width 1.76m, height 0.95m)
            float clampedX = Mathf.Clamp(localHit.x * 0.80f, -0.78f, 0.78f);
            float hitU = Mathf.Clamp((clampedX + 0.88f) / 1.76f + jitterU, 0.09f, 0.91f);

            float classBaseV = (hitClass == VehicleClass.Truck || hitClass == VehicleClass.Bus) ? 0.58f :
                               (hitClass == VehicleClass.SUV || hitClass == VehicleClass.Van ? 0.44f : 0.32f);
            float hitV = Mathf.Clamp(classBaseV + severity * 0.15f + jitterV, 0.14f, 0.85f);

            LastHitUV = new Vector2(hitU, hitV);
            CurrentSeverity01 = severity;

            // Bias longer fracture spears outward from collision impulse vector
            Vector2 biasDir = new Vector2(-localNormal.x * 0.9f + ((float)seedRng.NextDouble() - 0.5f) * 0.5f,
                                          0.35f + severity * 0.4f);

            // Sync shard emitter to the real windshield hit spot
            float impactCarX = hitU * 1.76f - 0.88f;
            float impactCarY = Mathf.Lerp(1.20f, 1.48f, hitV);
            float impactCarZ = Mathf.Lerp(0.92f, 0.24f, hitV);
            Vector4 legacyImpactVec = new Vector4(impactCarX, impactCarY, impactCarZ, 0f);
            SetGlassVector(ImpactCarPosId, legacyImpactVec);
            if (shardParticles != null)
                shardParticles.transform.localPosition = new Vector3(impactCarX, impactCarY, Mathf.Max(0.28f, impactCarZ - 0.06f));

            // Always bake front windshield fracture scaled to impact force & location
            windHasFractures = true;
            QueueProceduralImpactBake(0, windDataRT, windNormRT, new Vector2(hitU, hitV), 1.76f, 0.95f, severity, biasDir, seed, immediateSnap);

            // Door windows only crack on direct side hits or extreme-force frontal impacts near A-pillar
            bool directLeftHit = sideFactor > 0.32f && localHit.x < -0.45f;
            bool directRightHit = sideFactor > 0.32f && localHit.x > 0.45f;
            bool spillLeft = isFatalCrash && severity >= 0.62f && hitU < 0.72f;
            bool spillRight = isFatalCrash && severity >= 0.62f && hitU > 0.28f;

            if (directLeftHit || spillLeft)
            {
                leftHasFractures = true;
                float sU = directLeftHit ? Mathf.Clamp((localHit.z + 0.84f) / 1.40f, 0.14f, 0.92f) : Mathf.Lerp(0.76f, 0.92f, (float)seedRng.NextDouble());
                float sV = directLeftHit ? Mathf.Clamp((localHit.y - 1.10f) / 0.45f, 0.20f, 0.82f) : Mathf.Lerp(0.25f, 0.62f, (float)seedRng.NextDouble());
                float sSev = directLeftHit ? Mathf.Clamp(severity * 1.15f, 0.18f, 0.82f) : Mathf.Clamp((severity - 0.50f) * 0.88f, 0.18f, 0.65f);
                QueueProceduralImpactBake(1, leftDataRT, leftNormRT, new Vector2(sU, sV), 1.40f, 0.45f, sSev, new Vector2(-0.7f, 0.25f), seed ^ 0x5A17, immediateSnap);
            }

            if (directRightHit || spillRight)
            {
                rightHasFractures = true;
                float sU = directRightHit ? Mathf.Clamp((localHit.z + 0.84f) / 1.40f, 0.14f, 0.92f) : Mathf.Lerp(0.76f, 0.92f, (float)seedRng.NextDouble());
                float sV = directRightHit ? Mathf.Clamp((localHit.y - 1.10f) / 0.45f, 0.20f, 0.82f) : Mathf.Lerp(0.25f, 0.62f, (float)seedRng.NextDouble());
                float sSev = directRightHit ? Mathf.Clamp(severity * 1.15f, 0.18f, 0.82f) : Mathf.Clamp((severity - 0.50f) * 0.88f, 0.18f, 0.65f);
                QueueProceduralImpactBake(2, rightDataRT, rightNormRT, new Vector2(sU, sV), 1.40f, 0.45f, sSev, new Vector2(-0.7f, 0.25f), seed ^ 0x9E31, immediateSnap);
            }

            // Rear backglass remains untouched unless massive catastrophic collision
            rearCrackScale = (isFatalCrash && severity >= 0.86f) ? Mathf.Clamp01((severity - 0.86f) * 2.4f) : 0f;

            if (isFatalCrash)
            {
                bool firstCrashTrigger = !isCrashedState;
                isCrashedState = true;
                targetVignette = Mathf.Lerp(0.76f, crashVignetteIntensity, severity);
                flashBurst = immediateSnap ? 0.30f : Mathf.Lerp(0.68f, 1.0f, severity);

                mirrorHasFractures = true;
                targetMirrorCrack = Mathf.Clamp(severity * 0.95f, 0.32f, 1.0f);
                Vector2 mirUV = new Vector2(Mathf.Lerp(0.22f, 0.78f, (float)seedRng.NextDouble()), Mathf.Lerp(0.25f, 0.75f, (float)seedRng.NextDouble()));
                QueueProceduralImpactBake(3, mirrorDataRT, mirrorNormRT, mirUV, 0.24f, 0.14f, severity, biasDir, seed ^ 0x3C6B, immediateSnap);

                if (immediateSnap)
                {
                    currentMirrorCrack = targetMirrorCrack;
                    currentVignette = targetVignette;
                }
                else if (firstCrashTrigger)
                {
                    PlayGlassShatterSfx(1.0f);
                    SpawnShardBurst(Mathf.RoundToInt(Mathf.Lerp(14f, 46f, severity)));
                }
            }
            else if (!isCrashedState)
            {
                // Minor localized crack: warning pulse & tiny splinter burst while driving continues
                targetVignette = Mathf.Lerp(0.45f, 0.64f, severity);
                flashBurst = Mathf.Lerp(0.38f, 0.56f, severity);
                scrapeDecayTimer = 0.38f;

                if (sideFactor > 0.42f && closingKmh >= 24f)
                {
                    mirrorHasFractures = true;
                    targetMirrorCrack = Mathf.Max(targetMirrorCrack, 0.26f);
                    Vector2 mirUV = new Vector2(Mathf.Lerp(0.28f, 0.72f, (float)seedRng.NextDouble()), Mathf.Lerp(0.28f, 0.72f, (float)seedRng.NextDouble()));
                    QueueProceduralImpactBake(3, mirrorDataRT, mirrorNormRT, mirUV, 0.24f, 0.14f, severity, biasDir, seed ^ 0x3C6B, immediateSnap);
                }

                if (!immediateSnap)
                {
                    PlayChipCrackSfx(Mathf.Lerp(0.50f, 0.82f, severity));
                    SpawnShardBurst(Mathf.RoundToInt(Mathf.Lerp(4f, 10f, severity)));
                }
            }

            ApplyShaderParams();
        }

        public void TriggerImpactPulse(Vector3 worldHitPoint, bool isFatalCrash)
        {
            TriggerPhysicalImpact(worldHitPoint, -transform.forward, isFatalCrash ? 115f : 26f, VehicleClass.Sedan, isFatalCrash, immediateSnap: false);
        }

        public void TriggerFullCrashEffect(bool immediateSnap = false, bool playFx = true)
        {
            var rng = new System.Random(Time.frameCount * 6151 ^ Mathf.RoundToInt(Time.realtimeSinceStartup * 10000f) ^ (impactCounter + 1));
            float fakeLocalX = Mathf.Lerp(-0.62f, 0.62f, (float)rng.NextDouble());
            float speedKmh = Mathf.Lerp(82f, 155f, (float)rng.NextDouble());
            Vector3 worldPt = transform.TransformPoint(new Vector3(fakeLocalX, 1.25f, 1.85f));
            TriggerPhysicalImpact(worldPt, -transform.forward, speedKmh, VehicleClass.Sedan, isFatalCrash: true, immediateSnap: immediateSnap);

            if (!playFx && shardParticles != null)
                shardParticles.Clear(true);
        }

        public void ResetCrashEffects()
        {
            isCrashedState = false;
            windHasFractures = false;
            leftHasFractures = false;
            rightHasFractures = false;
            mirrorHasFractures = false;
            CurrentSeverity01 = 0f;
            rearCrackScale = 0f;
            targetMirrorCrack = 0f;
            currentMirrorCrack = 0f;
            targetVignette = 0f;
            currentVignette = 0f;
            flashBurst = 0f;
            scrapeDecayTimer = 0f;

            for (int i = 0; i < activeWaves.Count; i++)
                activeWaves[i].active = false;

            ClearAllProceduralTargets();
            SetGlassVector(ImpactCarPosId, new Vector4(defaultImpactCarLocal.x, defaultImpactCarLocal.y, defaultImpactCarLocal.z, 0f));
            if (shardParticles != null)
                shardParticles.Clear(true);
            ApplyShaderParams();
        }

        private void HandleGameStateChanged(GameState newState)
        {
            if (newState == GameState.GameOver)
            {
                var gm = EndlessGameManager.Instance;
                if (!isCrashedState && (gm == null || gm.RunEndedInCrash))
                    TriggerFullCrashEffect(immediateSnap: false, playFx: true);
            }
            else if (newState == GameState.Playing || newState == GameState.Menu)
            {
                ResetCrashEffects();
            }
        }

        private void QueueProceduralImpactBake(
            int slotIndex,
            RenderTexture dataRT,
            RenderTexture normRT,
            Vector2 hitUV,
            float paneW,
            float paneH,
            float severity,
            Vector2 biasDir,
            int seed,
            bool immediateSnap)
        {
            if (!proceduralReady || dataRT == null || normRT == null) return;

            while (activeWaves.Count <= slotIndex)
                activeWaves.Add(new ActiveBakeWave());

            var wave = activeWaves[slotIndex];
            wave.mesh = fractureGen.BuildImpactMesh(wave.mesh, hitUV, paneW, paneH, severity, biasDir, seed);
            wave.dataRT = dataRT;
            wave.normRT = normRT;
            wave.elapsed = 0f;
            wave.duration = Mathf.Lerp(0.065f, Mathf.Max(0.07f, fullShatterRampSec), severity);
            wave.seedFloat = (seed & 0xFFFF) * 0.013f;

            if (immediateSnap)
            {
                DrawWaveSlice(wave.mesh, dataRT, normRT, 0f, 1.05f, wave.seedFloat);
                wave.prevWaveMax = 1.05f;
                wave.active = false;
            }
            else
            {
                const float initialSlice = 0.42f;
                DrawWaveSlice(wave.mesh, dataRT, normRT, 0f, initialSlice, wave.seedFloat);
                wave.prevWaveMax = initialSlice;
                wave.active = true;
            }
        }

        private void SetupProceduralFractureTargets()
        {
            Shader bake = fractureBakeShader != null ? fractureBakeShader : Shader.Find("Hidden/EndlessCarDriving/BakeGlassFracture");
            if (bake == null)
            {
                proceduralReady = false;
                return;
            }

            fractureGen = new ProceduralGlassFractureGenerator();
            bakeMat = new Material(bake) { name = "RuntimeMat_BakeGlassFracture" };
            bakeCmd = new CommandBuffer { name = "BakeGlassFracture" };

            windDataRT = CreateLinearRT(2048, 1024, "RT_WindshieldFractureData");
            windNormRT = CreateLinearRT(2048, 1024, "RT_WindshieldFractureNorm");
            leftDataRT = CreateLinearRT(1024, 512, "RT_LeftWindowFractureData");
            leftNormRT = CreateLinearRT(1024, 512, "RT_LeftWindowFractureNorm");
            rightDataRT = CreateLinearRT(1024, 512, "RT_RightWindowFractureData");
            rightNormRT = CreateLinearRT(1024, 512, "RT_RightWindowFractureNorm");
            mirrorDataRT = CreateLinearRT(512, 512, "RT_MirrorFractureData");
            mirrorNormRT = CreateLinearRT(512, 512, "RT_MirrorFractureNorm");

            proceduralReady = true;
        }

        private static RenderTexture CreateLinearRT(int w, int h, string rtName)
        {
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
            {
                name = rtName,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                anisoLevel = 4,
                useMipMap = false,
                autoGenerateMips = false
            };
            rt.Create();
            return rt;
        }

        private void ClearAllProceduralTargets()
        {
            if (!proceduralReady || bakeCmd == null) return;

            ClearPair(windDataRT, windNormRT);
            ClearPair(leftDataRT, leftNormRT);
            ClearPair(rightDataRT, rightNormRT);
            ClearPair(mirrorDataRT, mirrorNormRT);
        }

        private void ClearPair(RenderTexture dataRT, RenderTexture normRT)
        {
            if (dataRT == null || normRT == null) return;
            bakeCmd.Clear();
            bakeCmd.SetRenderTarget(dataRT);
            bakeCmd.ClearRenderTarget(false, true, Color.clear);
            bakeCmd.SetRenderTarget(normRT);
            bakeCmd.ClearRenderTarget(false, true, new Color(0.5f, 0.5f, 1.0f, 1.0f));
            Graphics.ExecuteCommandBuffer(bakeCmd);
        }

        private void DrawWaveSlice(Mesh mesh, RenderTexture dataRT, RenderTexture normRT, float waveMin, float waveMax, float seedFloat)
        {
            if (!proceduralReady || mesh == null || bakeMat == null || bakeCmd == null) return;

            bakeMat.SetFloat(BakeWaveMinId, waveMin);
            bakeMat.SetFloat(BakeWaveMaxId, waveMax);
            bakeMat.SetFloat(BakeSeedId, seedFloat);

            Matrix4x4 proj = GL.GetGPUProjectionMatrix(Matrix4x4.Ortho(0f, 1f, 0f, 1f, -1f, 1f), true);

            bakeCmd.Clear();
            bakeCmd.SetViewProjectionMatrices(Matrix4x4.identity, proj);
            bakeCmd.SetRenderTarget(dataRT);
            bakeCmd.DrawMesh(mesh, Matrix4x4.identity, bakeMat, 0, 0);
            bakeCmd.SetRenderTarget(normRT);
            bakeCmd.DrawMesh(mesh, Matrix4x4.identity, bakeMat, 0, 1);
            Graphics.ExecuteCommandBuffer(bakeCmd);
        }

        private static void ReleaseRT(ref RenderTexture rt)
        {
            if (rt == null) return;
            if (rt.IsCreated()) rt.Release();
            Destroy(rt);
            rt = null;
        }

        private void AutoResolveReferences()
        {
            if (mirrorSystem == null)
                mirrorSystem = GetComponent<VehicleRearMirrorSystem>();

            if (headEyeAnchor == null)
            {
                var found = transform.Find("Player/TrackingSpace/CenterEyeAnchor");
                if (found == null) found = GameObject.Find("CenterEyeAnchor")?.transform;
                headEyeAnchor = found;
            }

            if (windowGlassRenderers == null || windowGlassRenderers.Length == 0)
            {
                var list = new List<MeshRenderer>(4);
                var mrs = GetComponentsInChildren<MeshRenderer>(true);
                for (int i = 0; i < mrs.Length; i++)
                {
                    string n = mrs[i].name;
                    if (n == "Object_178" || n == "Object_241" || n == "Object_320")
                        list.Add(mrs[i]);
                }
                windowGlassRenderers = list.ToArray();
            }
        }

        private void SetupGlassMaterials()
        {
            Shader shatterShader = shatterGlassShader != null ? shatterGlassShader : Shader.Find("EndlessCarDriving/URP_ShatteredCarGlass");
            if (shatterShader == null || windowGlassRenderers == null) return;

            for (int i = 0; i < windowGlassRenderers.Length; i++)
            {
                var mr = windowGlassRenderers[i];
                if (mr == null) continue;

                Color restCol = new Color(0.259f, 0.457f, 0.562f, 0.09f);
                if (mr.sharedMaterial != null && mr.sharedMaterial.HasProperty("_BaseColor"))
                    restCol = mr.sharedMaterial.GetColor("_BaseColor");

                float zone = GlassZone(mr, mirrored: false);

                var mat = new Material(shatterShader);
                mat.name = $"RuntimeMat_ShatterGlass_{mr.name}";
                mat.SetColor(RestColorId, restCol);
                mat.SetFloat(CrackAmountId, 0f);
                mat.SetFloat(ProceduralModeId, proceduralReady ? 1f : 0f);
                mat.SetFloat(RearCrackScaleId, 0f);
                mat.SetFloat(RefractStrengthId, glassRefractionStrength);
                mat.SetFloat(SpecIntensityId, glassSpecIntensity);
                mat.SetVector(ImpactCarPosId, new Vector4(defaultImpactCarLocal.x, defaultImpactCarLocal.y, defaultImpactCarLocal.z, 0f));

                if (!proceduralReady)
                {
                    if (windshieldDataTex != null) mat.SetTexture(WindDataTexId, windshieldDataTex);
                    if (windshieldNormalTex != null) mat.SetTexture(WindNormTexId, windshieldNormalTex);
                }

                if (sideGlassDataTex != null) mat.SetTexture(SideDataTexId, sideGlassDataTex);
                if (sideGlassNormalTex != null) mat.SetTexture(SideNormTexId, sideGlassNormalTex);
                BindGlassToCar(mr, mat, zone);

                mr.sharedMaterial = mat;
                glassRuntimeMats.Add(mat);
                glassZones.Add(zone);
                glassRenderers.Add(mr);
            }
        }

        // 0 = windshield, 1 = left door glass, 2 = right door glass
        private static float GlassZone(MeshRenderer mr, bool mirrored)
        {
            if (mr.name == "Object_241") return mirrored ? 2f : 1f;
            if (mr.name == "Object_320") return mirrored ? 1f : 2f;
            return 0f;
        }

        private void BindGlassToCar(MeshRenderer mr, Material mat, float zone)
        {
            if (proceduralReady)
            {
                mat.SetTexture(WindDataTexId, zone < 0.5f ? windDataRT : (zone < 1.5f ? leftDataRT : rightDataRT));
                mat.SetTexture(WindNormTexId, zone < 0.5f ? windNormRT : (zone < 1.5f ? leftNormRT : rightNormRT));
            }
            mat.SetFloat(GlassZoneId, zone);

            Matrix4x4 carFromObj = transform.worldToLocalMatrix * mr.transform.localToWorldMatrix;
            mat.SetVector(CarMatRow0Id, carFromObj.GetRow(0));
            mat.SetVector(CarMatRow1Id, carFromObj.GetRow(1));
            mat.SetVector(CarMatRow2Id, carFromObj.GetRow(2));
        }

        /// <summary>The car model was mirrored: the door glasses changed sides, and the mirrors have new materials.</summary>
        public void HandleDriveSideChanged(bool mirrored)
        {
            for (int i = 0; i < glassRenderers.Count; i++)
            {
                if (glassRenderers[i] == null || glassRuntimeMats[i] == null) continue;
                glassZones[i] = GlassZone(glassRenderers[i], mirrored);
                BindGlassToCar(glassRenderers[i], glassRuntimeMats[i], glassZones[i]);
            }
            if (proceduralReady) mirrorSystem?.SetMirrorCrackTextures(mirrorDataRT, mirrorNormRT);
            else mirrorSystem?.SetMirrorCrackTextures(mirrorDataTex, mirrorNormalTex);
            ApplyShaderParams();
        }

        private void SetupVignetteQuad()
        {
            if (headEyeAnchor == null) return;
            Shader vigShader = crashVignetteShader != null ? crashVignetteShader : Shader.Find("EndlessCarDriving/URP_CrashRedVignette");
            if (vigShader == null) return;

            vignetteMat = new Material(vigShader) { name = "RuntimeMat_CrashRedVignette" };

            vignetteQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            vignetteQuad.name = "CrashRedVignetteOverlay";
            Destroy(vignetteQuad.GetComponent<Collider>());
            vignetteQuad.layer = 0;
            vignetteQuad.transform.SetParent(headEyeAnchor, false);
            vignetteQuad.transform.localPosition = new Vector3(0f, 0f, 0.25f);
            vignetteQuad.transform.localRotation = Quaternion.identity;
            vignetteQuad.transform.localScale = new Vector3(1.25f, 0.78f, 1f);

            var mr = vignetteQuad.GetComponent<MeshRenderer>();
            mr.sharedMaterial = vignetteMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            vignetteQuad.SetActive(false);
        }

        private void SetupShardParticleBurst()
        {
            var go = new GameObject("CrashGlassShardsFX");
            go.layer = 0;
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(-0.30f, 1.33f, 0.56f);
            go.transform.localRotation = Quaternion.LookRotation(new Vector3(0f, -0.25f, -1f));

            shardParticles = go.AddComponent<ParticleSystem>();
            var main = shardParticles.main;
            main.playOnAwake = false;
            main.loop = false;
            main.useUnscaledTime = true;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.85f, 1.65f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.1f, 3.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.008f, 0.022f);
            main.startRotation3D = true;
            main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = 0.85f;
            main.maxParticles = 64;
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.82f, 0.94f, 0.98f, 0.82f),
                new Color(0.96f, 0.99f, 1.0f, 0.94f));

            var emission = shardParticles.emission;
            emission.enabled = false;

            var shape = shardParticles.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(0.45f, 0.22f, 0.10f);

            var rotOverLife = shardParticles.rotationOverLifetime;
            rotOverLife.enabled = true;
            rotOverLife.separateAxes = true;
            rotOverLife.x = new ParticleSystem.MinMaxCurve(-9f, 9f);
            rotOverLife.y = new ParticleSystem.MinMaxCurve(-9f, 9f);
            rotOverLife.z = new ParticleSystem.MinMaxCurve(-9f, 9f);

            var sizeOverLife = shardParticles.sizeOverLifetime;
            sizeOverLife.enabled = true;
            sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.15f));

            shardMesh = CreateGlassShardMesh();
            Shader litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Simple Lit");
            shardMat = new Material(litShader) { name = "RuntimeMat_GlassShardCrystal" };
            if (shardMat.HasProperty("_Surface")) shardMat.SetFloat("_Surface", 1f);
            if (shardMat.HasProperty("_BaseColor")) shardMat.SetColor("_BaseColor", new Color(0.82f, 0.94f, 0.98f, 0.72f));
            if (shardMat.HasProperty("_Smoothness")) shardMat.SetFloat("_Smoothness", 0.96f);
            if (shardMat.HasProperty("_Metallic")) shardMat.SetFloat("_Metallic", 0.25f);
            shardMat.SetOverrideTag("RenderType", "Transparent");
            shardMat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            shardMat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            shardMat.SetInt("_ZWrite", 0);
            shardMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            shardMat.renderQueue = 3018;

            var psr = go.GetComponent<ParticleSystemRenderer>();
            psr.renderMode = ParticleSystemRenderMode.Mesh;
            psr.mesh = shardMesh;
            psr.sharedMaterial = shardMat;
            psr.shadowCastingMode = ShadowCastingMode.Off;
            psr.receiveShadows = false;
        }

        private void SpawnShardBurst(int count)
        {
            if (shardParticles != null && count > 0)
                shardParticles.Emit(count);
        }

        private void SetupAudio()
        {
            shatterSource = gameObject.AddComponent<AudioSource>();
            shatterSource.playOnAwake = false;
            shatterSource.spatialBlend = 0f;
            shatterSource.volume = 0.85f;
            glassShatterClip = CreateProceduralGlassShatterClip(duration: 0.58f, seed: 0x517CC1B7u);
            chipCrackClip = CreateProceduralGlassShatterClip(duration: 0.20f, seed: 0x7A2F11B3u);
        }

        private void PlayGlassShatterSfx(float vol)
        {
            if (shatterSource != null && glassShatterClip != null)
                shatterSource.PlayOneShot(glassShatterClip, Mathf.Clamp(vol * 0.88f, 0.2f, 0.95f) * GameSettings.EffectsVolume.Value);
        }

        private void PlayChipCrackSfx(float vol)
        {
            if (shatterSource != null && chipCrackClip != null)
                shatterSource.PlayOneShot(chipCrackClip, Mathf.Clamp(vol * 0.65f, 0.2f, 0.72f) * GameSettings.EffectsVolume.Value);
        }

        private void SetGlassVector(int propId, Vector4 value)
        {
            for (int i = 0; i < glassRuntimeMats.Count; i++)
                if (glassRuntimeMats[i] != null) glassRuntimeMats[i].SetVector(propId, value);
        }

        private void ApplyShaderParams()
        {
            for (int i = 0; i < glassRuntimeMats.Count; i++)
            {
                var mat = glassRuntimeMats[i];
                if (mat == null) continue;

                float zone = i < glassZones.Count ? glassZones[i] : 0f;
                float crackAmt;
                if (proceduralReady)
                {
                    crackAmt = zone < 0.5f ? (windHasFractures ? 1f : 0f)
                             : zone < 1.5f ? (leftHasFractures ? 1f : 0f)
                             : (rightHasFractures ? 1f : 0f);
                }
                else
                {
                    crackAmt = isCrashedState ? 1f : 0f;
                }

                mat.SetFloat(CrackAmountId, crackAmt);
                mat.SetFloat(RearCrackScaleId, rearCrackScale);
            }

            mirrorSystem?.SetMirrorCrackAmount(mirrorHasFractures ? currentMirrorCrack : 0f);

            if (vignetteMat != null && vignetteQuad != null)
            {
                bool active = currentVignette > 0.004f || flashBurst > 0.004f;
                if (vignetteQuad.activeSelf != active) vignetteQuad.SetActive(active);
                if (active)
                {
                    vignetteMat.SetFloat(VignetteIntensityId, currentVignette);
                    vignetteMat.SetFloat(VignetteFlashId, flashBurst);
                }
            }
        }

        private static Mesh CreateGlassShardMesh()
        {
            var m = new Mesh { name = "GlassShardCrystalMesh" };
            Vector3[] v =
            {
                new Vector3(0.0f, 0.55f, 0.03f),
                new Vector3(-0.38f, -0.45f, 0.03f),
                new Vector3(0.46f, -0.18f, 0.03f),
                new Vector3(0.0f, 0.55f, -0.03f),
                new Vector3(-0.38f, -0.45f, -0.03f),
                new Vector3(0.46f, -0.18f, -0.03f),
            };
            int[] tris =
            {
                0, 1, 2,
                3, 5, 4,
                0, 3, 4, 0, 4, 1,
                1, 4, 5, 1, 5, 2,
                2, 5, 3, 2, 3, 0
            };
            m.vertices = v;
            m.triangles = tris;
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        private static AudioClip CreateProceduralGlassShatterClip(float duration, uint seed)
        {
            const int sampleRate = 22050;
            int samples = Mathf.Max(256, Mathf.RoundToInt(sampleRate * duration));
            float[] data = new float[samples];
            uint rng = seed != 0u ? seed : 0x517CC1B7u;
            float prev = 0f;

            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / samples;
                rng ^= rng << 13;
                rng ^= rng >> 17;
                rng ^= rng << 5;
                float white = (rng & 0xFFFF) / 32768f - 1f;
                float hp = white - prev * 0.72f;
                prev = white;

                float tinkle = 0f;
                if ((i % 420) < 180)
                    tinkle = Mathf.Sin(i * 0.62f) * Mathf.Exp(-((i % 420) / 48f)) * 0.45f;

                float env = t < 0.018f ? (t / 0.018f) : Mathf.Pow(1f - t, 1.45f);
                data[i] = Mathf.Clamp((hp * 0.85f + tinkle) * env, -1f, 1f);
            }

            var clip = AudioClip.Create("WindshieldShatterSFX", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
