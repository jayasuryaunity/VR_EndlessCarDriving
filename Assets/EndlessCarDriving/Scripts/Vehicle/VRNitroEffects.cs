using EndlessCarDriving.Core;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// AAA Racing Speed & Nitrous Oxide VFX pipeline for PlayerLexusCar:
    /// - 4 Volumetric 3D Mach-Diamond Plasma Afterburner Cones aligned to all quad LC 500 exhaust pipes
    /// - Ignition acoustic shockwave ring flash + high-velocity cyan exhaust ember sparks + asphalt diffuser bounce light
    /// - 4 Aerodynamic Wingtip Slipstream Vortex Ribbons (Side Mirrors + Rear Spoiler wingtips)
    /// - 3D Peripheral Cinema Speed-Warp Tunnel + non-XR dynamic speed FOV kick + URP Chromatic/Vignette velocity focus
    /// </summary>
    public class VRNitroEffects : MonoBehaviour
    {
        [Header("Linked Systems")]
        [SerializeField] private VRCarController carController;
        [SerializeField] private Transform eyeAnchor;
        [SerializeField] private Volume globalVolume;

        [Header("AAA Exhaust & Ember Anchors")]
        [SerializeField] private ParticleSystem leftExhaustEmbers;
        [SerializeField] private ParticleSystem rightExhaustEmbers;
        [SerializeField] private Light exhaustGlowLight;
        [SerializeField] private ParticleSystem windStreakParticles;
        private ParticleSystem windStreakParticlesRight;

        [Header("VR Comfort Speed & Boost FX")]
        [SerializeField] [Range(0f, 0.6f)] private float nitroChromaticPeak = 0.28f;
        [SerializeField] [Range(0f, 0.45f)] private float nitroVignetteBoost = 0.14f;
        [SerializeField] [Range(0f, 14f)] private float desktopSpeedFovKick = 9f;
        [SerializeField] private float exhaustBaseScale = 1f;

        [Header("Bundled Shaders (Prevents Quest Stripping)")]
        [SerializeField] private Shader nitroFlameShader;
        [SerializeField] private Shader nitroAeroShader;
        [SerializeField] private Shader nitroWarpShader;
        [SerializeField] private Shader nitroParticleShader;

        private static readonly Vector3[] QuadExhaustLocalOffsets =
        {
            new Vector3(-0.79f, 0.24f, -2.87f),
            new Vector3(-0.61f, 0.24f, -2.87f),
            new Vector3( 0.61f, 0.24f, -2.87f),
            new Vector3( 0.79f, 0.24f, -2.87f)
        };

        private static readonly Vector3[] AeroRibbonLocalOffsets =
        {
            new Vector3(-1.33f, 1.18f,  0.35f), // Left wing mirror tip
            new Vector3( 1.33f, 1.18f,  0.35f), // Right wing mirror tip
            new Vector3(-0.86f, 1.15f, -2.96f), // Left rear spoiler wingtip
            new Vector3( 0.86f, 1.15f, -2.96f)  // Right rear spoiler wingtip
        };

        private IVehicleTelemetry car;
        private bool driverView; // the player sits in this car; the rival of a race has only what shows from outside
        private Transform[] outerFlamePlumes;
        private Transform[] innerFlameCores;
        private Transform[] shockRings;
        private TrailRenderer[] aeroRibbons;
        private MeshRenderer speedWarpRenderer;

        private Material outerFlameMat;
        private Material innerFlameMat;
        private Material aeroRibbonMat;
        private Material speedWarpMat;
        private Material shockRingMat;
        private Material emberGlowMat;
        private Material windStreakMat;

        private Mesh flameConeMesh;
        private Mesh speedTunnelMesh;
        private Mesh shockQuadMesh;
        private Texture2D softGlowTex;
        private Texture2D streakTex;
        private Texture2D shockRingTex;

        private float boostBlend;
        private float speedBlend;
        private float shockWaveTimer = -1f;
        private bool prevBoosting;

        private Camera eyeCamera;
        private float baseEyeFov = 65f;
        private bool hasEyeFov;

        private ChromaticAberration chromAb;
        private Vignette vignette;
        private float origChromIntensity;
        private float origVignetteIntensity;
        private bool chromAdded;
        private bool vigAdded;

        private static readonly int ShaderIdBoost = Shader.PropertyToID("_Boost");
        private static readonly int ShaderIdSpeedNorm = Shader.PropertyToID("_SpeedNorm");
        private static readonly int ShaderIdIntensity = Shader.PropertyToID("_Intensity");
        private static readonly int ShaderIdTint = Shader.PropertyToID("_Color");

        private void Awake()
        {
            if (carController == null) carController = GetComponent<VRCarController>();
            driverView = carController != null;
            car = driverView ? carController : GetComponent<IVehicleTelemetry>();
            if (driverView && eyeAnchor == null)
            {
                var ce = transform.Find("Player/TrackingSpace/CenterEyeAnchor");
                if (ce != null) eyeAnchor = ce;
            }
            if (eyeAnchor != null)
            {
                eyeCamera = eyeAnchor.GetComponent<Camera>();
                if (eyeCamera == null) eyeCamera = eyeAnchor.GetComponentInChildren<Camera>();
                if (eyeCamera != null)
                {
                    baseEyeFov = eyeCamera.fieldOfView;
                    hasEyeFov = true;
                }
            }
            if (driverView && globalVolume == null) globalVolume = FindAnyObjectByType<Volume>();

            EnsureMaterials();
            EnsureExhaustAndSpeedRig();
            SetupVolumeOverrides();
        }

        private void OnDisable()
        {
            RestoreVolumeOverrides();
            if (hasEyeFov && eyeCamera != null && !XRSettings.isDeviceActive)
                eyeCamera.fieldOfView = baseEyeFov;
        }

        private void OnDestroy()
        {
            RestoreVolumeOverrides();
            if (outerFlameMat != null) Destroy(outerFlameMat);
            if (innerFlameMat != null) Destroy(innerFlameMat);
            if (aeroRibbonMat != null) Destroy(aeroRibbonMat);
            if (speedWarpMat != null) Destroy(speedWarpMat);
            if (shockRingMat != null) Destroy(shockRingMat);
            if (emberGlowMat != null) Destroy(emberGlowMat);
            if (windStreakMat != null) Destroy(windStreakMat);
            if (flameConeMesh != null) Destroy(flameConeMesh);
            if (speedTunnelMesh != null) Destroy(speedTunnelMesh);
            if (shockQuadMesh != null) Destroy(shockQuadMesh);
            if (softGlowTex != null) Destroy(softGlowTex);
            if (streakTex != null) Destroy(streakTex);
            if (shockRingTex != null) Destroy(shockRingTex);
        }

        private void Update()
        {
            bool boosting = car != null && car.IsNitroActive;
            float speedKmh = car != null ? Mathf.Abs(car.CurrentSpeedKmh) : 0f;
            float dt = Mathf.Max(Time.deltaTime, 0.0001f);

            if (boosting && !prevBoosting)
                shockWaveTimer = 0f;
            prevBoosting = boosting;

            boostBlend = Mathf.Lerp(boostBlend, boosting ? 1f : 0f, dt * (boosting ? 15f : 7f));
            float rawSpeed = Mathf.Clamp01((speedKmh - 55f) / 185f);
            speedBlend = Mathf.Lerp(speedBlend, rawSpeed, dt * 6f);

            // 1. Quad Volumetric Mach-Diamond Afterburner Cones
            UpdateVolumetricQuadFlames(boosting);

            // 2. Ignition Acoustic Shockwave Ring (0 -> 0.28s punch behind diffuser)
            UpdateIgnitionShockwave(dt);

            // 3. Exhaust High-Velocity Ember Sparks & Asphalt Light Bounce
            UpdateExhaustEmbers(leftExhaustEmbers, boosting);
            UpdateExhaustEmbers(rightExhaustEmbers, boosting);

            if (exhaustGlowLight != null)
            {
                float flicker = 0.86f + 0.14f * Mathf.Sin(Time.time * 48f);
                exhaustGlowLight.intensity = boostBlend * 3.1f * flicker;
                exhaustGlowLight.range = Mathf.Lerp(2.4f, 4.2f, boostBlend);
                exhaustGlowLight.enabled = boostBlend > 0.015f;
            }

            // 4. Mirror & Spoiler Carbon-Wingtip Aerodynamic Vortex Ribbons
            UpdateAeroRibbons(speedKmh, boosting);
            if (!driverView) return;

            // 5. Peripheral 3D Speed-Warp Tunnel + Peripheral Wind Streaks + Desktop FOV Kick
            // Full-screen motion blur costs too much on Quest, so the option streaks the edges of the view instead
            bool edgeBlur = GameSettings.MotionBlur.Value == 1;
            UpdateSpeedWarp(edgeBlur ? Mathf.Clamp01(speedBlend * 2.2f) : speedBlend, edgeBlur ? speedBlend * 0.6f : 0f);

            // 6. VR-Safe Post-Processing Velocity Focus (only engage ChromaticAberration while boosting to save GPU bandwidth)
            if (chromAb != null)
                chromAb.intensity.Override(boostBlend > 0.01f ? Mathf.Lerp(origChromIntensity, nitroChromaticPeak, boostBlend) : origChromIntensity);
            if (vignette != null)
                vignette.intensity.Override(boostBlend > 0.01f ? Mathf.Lerp(origVignetteIntensity, Mathf.Min(0.45f, origVignetteIntensity + nitroVignetteBoost), boostBlend) : origVignetteIntensity);
            if (hasEyeFov && eyeCamera != null && !XRSettings.isDeviceActive)
                eyeCamera.fieldOfView = Mathf.Lerp(eyeCamera.fieldOfView, baseEyeFov + speedBlend * (desktopSpeedFovKick * 0.45f) + boostBlend * desktopSpeedFovKick, dt * 7f);
        }

        private void UpdateVolumetricQuadFlames(bool boosting)
        {
            bool visible = boostBlend > 0.015f;
            float t = Time.time;

            if (outerFlameMat != null)
            {
                outerFlameMat.SetFloat(ShaderIdBoost, boostBlend);
                outerFlameMat.SetFloat(ShaderIdIntensity, Mathf.Lerp(0.8f, 3.6f, boostBlend));
            }
            if (innerFlameMat != null)
            {
                innerFlameMat.SetFloat(ShaderIdBoost, Mathf.Clamp01(boostBlend * 1.15f));
                innerFlameMat.SetFloat(ShaderIdIntensity, Mathf.Lerp(1.2f, 4.8f, boostBlend));
            }

            if (outerFlamePlumes == null) return;
            for (int i = 0; i < outerFlamePlumes.Length; i++)
            {
                float jitter = 0.92f + 0.12f * Mathf.Sin(t * 58f + i * 1.7f) + 0.06f * Mathf.Cos(t * 97f - i);
                float lenMult = Mathf.Lerp(0.18f, 1.08f, boostBlend) * jitter * exhaustBaseScale;
                float radMult = Mathf.Lerp(0.45f, 1.05f, boostBlend) * (0.94f + 0.06f * Mathf.Sin(t * 43f + i)) * exhaustBaseScale;

                if (outerFlamePlumes[i] != null)
                {
                    if (outerFlamePlumes[i].gameObject.activeSelf != visible)
                        outerFlamePlumes[i].gameObject.SetActive(visible);
                    outerFlamePlumes[i].localScale = new Vector3(radMult, radMult, lenMult);
                }
                if (innerFlameCores != null && innerFlameCores[i] != null)
                {
                    if (innerFlameCores[i].gameObject.activeSelf != visible)
                        innerFlameCores[i].gameObject.SetActive(visible);
                    innerFlameCores[i].localScale = new Vector3(radMult * 0.56f, radMult * 0.56f, lenMult * 0.58f);
                }
            }
        }

        private void UpdateIgnitionShockwave(float dt)
        {
            if (shockRings == null) return;
            if (shockWaveTimer < 0f)
            {
                for (int i = 0; i < shockRings.Length; i++)
                    if (shockRings[i] != null && shockRings[i].gameObject.activeSelf)
                        shockRings[i].gameObject.SetActive(false);
                return;
            }

            shockWaveTimer += dt;
            const float duration = 0.22f;
            float u = shockWaveTimer / duration;
            if (u >= 1f)
            {
                shockWaveTimer = -1f;
                for (int i = 0; i < shockRings.Length; i++)
                    if (shockRings[i] != null) shockRings[i].gameObject.SetActive(false);
                return;
            }

            float scale = Mathf.Lerp(0.18f, 0.88f, 1f - Mathf.Pow(1f - u, 2.2f)) * exhaustBaseScale;
            float zKick = -2.90f - u * 0.95f;
            float alpha = Mathf.Pow(1f - u, 1.7f) * 0.78f;
            if (shockRingMat != null)
                shockRingMat.SetColor(ShaderIdTint, new Color(0.35f, 0.94f, 1f, alpha));

            for (int i = 0; i < shockRings.Length; i++)
            {
                if (shockRings[i] == null) continue;
                if (!shockRings[i].gameObject.activeSelf) shockRings[i].gameObject.SetActive(true);
                shockRings[i].localPosition = new Vector3(i == 0 ? -0.70f : 0.70f, 0.24f, zKick);
                shockRings[i].localScale = new Vector3(scale, scale, 1f);
            }
        }

        private void UpdateExhaustEmbers(ParticleSystem ps, bool boosting)
        {
            if (ps == null) return;
            var em = ps.emission;
            em.rateOverTime = boosting ? 110f : 0f;
            var main = ps.main;
            main.startSpeed = Mathf.Lerp(9f, 22f, boostBlend);
            main.startSize = Mathf.Lerp(0.025f, 0.058f, boostBlend) * exhaustBaseScale;

            if (boosting && !ps.isPlaying) ps.Play();
            else if (!boosting && ps.isPlaying) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        private void UpdateAeroRibbons(float speedKmh, bool boosting)
        {
            if (aeroRibbons == null) return;
            if (aeroRibbonMat != null)
                aeroRibbonMat.SetFloat(ShaderIdBoost, boostBlend);

            bool shouldEmit = speedKmh > 78f || boosting;
            float width = Mathf.Lerp(0.018f, 0.048f, Mathf.Max(speedBlend * 0.55f, boostBlend));
            float life = Mathf.Lerp(0.14f, 0.34f, Mathf.Max(speedBlend * 0.6f, boostBlend));

            for (int i = 0; i < aeroRibbons.Length; i++)
            {
                var tr = aeroRibbons[i];
                if (tr == null) continue;
                tr.emitting = shouldEmit;
                tr.startWidth = width;
                tr.time = life;
            }
        }

        private void UpdateSpeedWarp(float speedNorm, float minimumBoost)
        {
            float boost = Mathf.Max(boostBlend, minimumBoost);
            if (speedWarpMat != null)
            {
                speedWarpMat.SetFloat(ShaderIdSpeedNorm, speedNorm);
                speedWarpMat.SetFloat(ShaderIdBoost, boost);
            }
            if (speedWarpRenderer != null)
            {
                bool active = speedNorm > 0.04f || boost > 0.02f;
                if (speedWarpRenderer.enabled != active) speedWarpRenderer.enabled = active;
            }

            float streakRate = speedNorm * 18f + boost * 56f;
            float streakSpeed = Mathf.Lerp(18f, 52f, Mathf.Max(speedNorm * 0.7f, boost));
            Color streakCol = Color.Lerp(new Color(0.75f, 0.93f, 1f, 0.24f), new Color(0.28f, 0.90f, 1f, 0.58f), boost);
            UpdateStreakEmitter(windStreakParticles, streakRate, streakSpeed, streakCol);
            UpdateStreakEmitter(windStreakParticlesRight, streakRate, streakSpeed, streakCol);
        }

        private static void UpdateStreakEmitter(ParticleSystem ps, float rate, float speed, Color col)
        {
            if (ps == null) return;
            var em = ps.emission;
            var main = ps.main;
            em.rateOverTime = rate;
            main.startSpeed = speed;
            main.startColor = col;
            if (rate > 1f && !ps.isPlaying) ps.Play();
            else if (rate <= 1f && ps.isPlaying) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        private void EnsureMaterials()
        {
            Shader flameSh = nitroFlameShader != null ? nitroFlameShader : Shader.Find("EndlessCarDriving/VFX_NitroJetFlame");
            if (flameSh == null) flameSh = Shader.Find("Universal Render Pipeline/Unlit");
            Shader aeroSh = nitroAeroShader != null ? nitroAeroShader : Shader.Find("EndlessCarDriving/VFX_NitroAeroRibbon");
            if (aeroSh == null) aeroSh = Shader.Find("Universal Render Pipeline/Unlit");
            Shader warpSh = nitroWarpShader != null ? nitroWarpShader : Shader.Find("EndlessCarDriving/VFX_SpeedWarpTunnel");
            if (warpSh == null) warpSh = Shader.Find("Universal Render Pipeline/Unlit");
            Shader particleSh = nitroParticleShader != null ? nitroParticleShader : Shader.Find("EndlessCarDriving/VFX_NitroAdditiveParticle");
            if (particleSh == null) particleSh = Shader.Find("Particles/Standard Unlit");

            softGlowTex = BuildSoftRadialTexture(64);
            streakTex = BuildStreakTexture(64, 16);
            shockRingTex = BuildShockRingTexture(128);

            if (outerFlameMat == null)
            {
                outerFlameMat = new Material(flameSh);
                outerFlameMat.SetColor("_CoreColor", new Color(0.72f, 0.98f, 1f, 1f));
                outerFlameMat.SetColor("_MidColor", new Color(0.06f, 0.80f, 1f, 1f));
                outerFlameMat.SetColor("_TipColor", new Color(0.18f, 0.30f, 1f, 1f));
                outerFlameMat.SetFloat("_FlowSpeed", 30f);
            }
            if (innerFlameMat == null)
            {
                innerFlameMat = new Material(flameSh);
                innerFlameMat.SetColor("_CoreColor", new Color(1.0f, 1.0f, 1.0f, 1f));
                innerFlameMat.SetColor("_MidColor", new Color(0.45f, 0.95f, 1f, 1f));
                innerFlameMat.SetColor("_TipColor", new Color(0.12f, 0.72f, 1f, 1f));
                innerFlameMat.SetFloat("_FlowSpeed", 46f);
            }
            if (aeroRibbonMat == null) aeroRibbonMat = new Material(aeroSh);
            if (speedWarpMat == null) speedWarpMat = new Material(warpSh);
            if (shockRingMat == null)
            {
                shockRingMat = new Material(particleSh);
                shockRingMat.SetTexture("_MainTex", shockRingTex);
                shockRingMat.SetColor("_Color", Color.white);
            }
            if (emberGlowMat == null)
            {
                emberGlowMat = new Material(particleSh);
                emberGlowMat.SetTexture("_MainTex", softGlowTex);
                emberGlowMat.SetColor("_Color", Color.white);
            }
            if (windStreakMat == null)
            {
                windStreakMat = new Material(particleSh);
                windStreakMat.SetTexture("_MainTex", streakTex);
                windStreakMat.SetColor("_Color", Color.white);
            }
        }

        private void EnsureExhaustAndSpeedRig()
        {
            Transform fxRoot = transform.Find("NitroVFXRoot");
            if (fxRoot == null)
            {
                var rootGo = new GameObject("NitroVFXRoot");
                rootGo.transform.SetParent(transform, false);
                fxRoot = rootGo.transform;
            }

            // Cleanup legacy twin exhaust sprites if left behind from earlier scene version
            HideLegacyChild(fxRoot, "NitroExhaustJet_L");
            HideLegacyChild(fxRoot, "NitroExhaustJet_R");

            flameConeMesh = BuildTaperedFlameMesh(24, 14);
            speedTunnelMesh = BuildSpeedTunnelMesh(36, 12);
            shockQuadMesh = BuildQuadMesh();

            // 1. Quad Volumetric 3D Flame Cones (all 4 pipes)
            outerFlamePlumes = new Transform[QuadExhaustLocalOffsets.Length];
            innerFlameCores = new Transform[QuadExhaustLocalOffsets.Length];
            for (int i = 0; i < QuadExhaustLocalOffsets.Length; i++)
            {
                outerFlamePlumes[i] = CreateMeshChild(fxRoot, $"QuadFlameOuter_{i}", QuadExhaustLocalOffsets[i], Quaternion.identity, flameConeMesh, outerFlameMat, false);
                innerFlameCores[i] = CreateMeshChild(fxRoot, $"QuadFlameCore_{i}", QuadExhaustLocalOffsets[i], Quaternion.identity, flameConeMesh, innerFlameMat, false);
            }

            // 2. Twin Exhaust Acoustic Ignition Shockwave Rings (Left & Right bumper exits)
            shockRings = new Transform[2];
            shockRings[0] = CreateMeshChild(fxRoot, "NitroShockRing_L", new Vector3(-0.71f, 0.25f, -2.94f), Quaternion.identity, shockQuadMesh, shockRingMat, false);
            shockRings[1] = CreateMeshChild(fxRoot, "NitroShockRing_R", new Vector3( 0.71f, 0.25f, -2.94f), Quaternion.identity, shockQuadMesh, shockRingMat, false);

            // 3. Embers & Light
            if (leftExhaustEmbers == null)
                leftExhaustEmbers = CreateExhaustEmberPS(fxRoot, "NitroExhaustEmbers_L", new Vector3(-0.71f, 0.25f, -2.89f));
            if (rightExhaustEmbers == null)
                rightExhaustEmbers = CreateExhaustEmberPS(fxRoot, "NitroExhaustEmbers_R", new Vector3(0.71f, 0.25f, -2.89f));

            if (exhaustGlowLight == null)
            {
                var lGo = new GameObject("NitroExhaustLight");
                lGo.transform.SetParent(fxRoot, false);
                lGo.transform.localPosition = new Vector3(0f, 0.26f, -3.26f);
                exhaustGlowLight = lGo.AddComponent<Light>();
                exhaustGlowLight.type = LightType.Point;
                exhaustGlowLight.color = new Color(0.16f, 0.84f, 1.0f, 1f);
                exhaustGlowLight.range = 3.5f;
                exhaustGlowLight.intensity = 0f;
                exhaustGlowLight.enabled = false;
            }

            // 4. Mirror & Spoiler Aerodynamic Vortex Trails
            aeroRibbons = new TrailRenderer[AeroRibbonLocalOffsets.Length];
            for (int i = 0; i < AeroRibbonLocalOffsets.Length; i++)
                aeroRibbons[i] = CreateAeroTrail(fxRoot, $"AeroVortexTrail_{i}", AeroRibbonLocalOffsets[i]);

            if (!driverView) return;

            // 5. Peripheral 3D Speed-Warp Tunnel + Strictly Side-Wing Peripheral Wind Streaks
            var warpT = CreateMeshChild(fxRoot, "SpeedWarpTunnelMesh", new Vector3(0f, 1.15f, 1.0f), Quaternion.identity, speedTunnelMesh, speedWarpMat, false);
            speedWarpRenderer = warpT.GetComponent<MeshRenderer>();

            if (windStreakParticles == null)
                windStreakParticles = CreateWindStreakPS(fxRoot, "NitroWindStreaks", new Vector3(-1.68f, 1.25f, 4.0f));
            if (windStreakParticlesRight == null)
                windStreakParticlesRight = CreateWindStreakPS(fxRoot, "NitroWindStreaks_R", new Vector3(1.68f, 1.25f, 4.0f));
        }

        private static void HideLegacyChild(Transform parent, string childName)
        {
            var old = parent.Find(childName);
            if (old != null) old.gameObject.SetActive(false);
        }

        private static Transform CreateMeshChild(Transform parent, string name, Vector3 lpos, Quaternion lrot, Mesh mesh, Material mat, bool startActive)
        {
            var existing = parent.Find(name);
            GameObject go = existing != null ? existing.gameObject : new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = lpos;
            go.transform.localRotation = lrot;
            var mf = go.GetComponent<MeshFilter>();
            if (mf == null) mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.GetComponent<MeshRenderer>();
            if (mr == null) mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            go.SetActive(startActive);
            return go.transform;
        }

        private TrailRenderer CreateAeroTrail(Transform parent, string trailName, Vector3 lpos)
        {
            var existing = parent.Find(trailName);
            GameObject go = existing != null ? existing.gameObject : new GameObject(trailName);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = lpos;

            var tr = go.GetComponent<TrailRenderer>();
            if (tr == null) tr = go.AddComponent<TrailRenderer>();
            tr.sharedMaterial = aeroRibbonMat;
            tr.time = 0.25f;
            tr.minVertexDistance = 0.08f;
            tr.startWidth = 0.036f;
            tr.endWidth = 0.002f;
            tr.emitting = false;
            tr.shadowCastingMode = ShadowCastingMode.Off;
            tr.receiveShadows = false;
            tr.alignment = LineAlignment.View;
            tr.textureMode = LineTextureMode.Stretch;
            tr.numCapVertices = 2;
            return tr;
        }

        private ParticleSystem CreateExhaustEmberPS(Transform parent, string psName, Vector3 localPos)
        {
            var existing = parent.Find(psName);
            var go = existing != null ? existing.gameObject : new GameObject(psName);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

            var ps = go.GetComponent<ParticleSystem>();
            if (ps == null) ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.14f, 0.28f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(14f, 24f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.06f);
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.maxParticles = 96;

            var colGrad = new Gradient();
            colGrad.SetKeys(
                new[] {
                    new GradientColorKey(new Color(0.88f, 0.99f, 1f), 0f),
                    new GradientColorKey(new Color(0.12f, 0.84f, 1f), 0.45f),
                    new GradientColorKey(new Color(0.10f, 0.35f, 1f), 1f)
                },
                new[] {
                    new GradientAlphaKey(0.95f, 0f),
                    new GradientAlphaKey(0.70f, 0.55f),
                    new GradientAlphaKey(0f, 1f)
                });
            var colOverLife = ps.colorOverLifetime;
            colOverLife.enabled = true;
            colOverLife.color = colGrad;

            var szOverLife = ps.sizeOverLifetime;
            szOverLife.enabled = true;
            szOverLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(1f, 0.1f)));

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 11f;
            shape.radius = 0.08f;

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.35f;
            noise.frequency = 6.5f;

            var em = ps.emission;
            em.rateOverTime = 0f;

            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.renderMode = ParticleSystemRenderMode.Stretch;
            pr.lengthScale = 3.2f;
            pr.velocityScale = 0.14f;
            pr.sharedMaterial = emberGlowMat;
            return ps;
        }

        private ParticleSystem CreateWindStreakPS(Transform parent, string psName, Vector3 localPos)
        {
            var existing = parent.Find(psName);
            var go = existing != null ? existing.gameObject : new GameObject(psName);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

            var ps = go.GetComponent<ParticleSystem>();
            if (ps == null) ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.16f, 0.28f);
            main.startSpeed = 38f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.022f);
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.maxParticles = 90;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(0.45f, 1.15f, 0.2f);

            var colOverLife = ps.colorOverLifetime;
            colOverLife.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.35f, 0.90f, 1f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.85f, 0.25f), new GradientAlphaKey(0f, 1f) });
            colOverLife.color = g;

            var em = ps.emission;
            em.rateOverTime = 0f;

            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.renderMode = ParticleSystemRenderMode.Stretch;
            pr.lengthScale = 7.5f;
            pr.velocityScale = 0.16f;
            pr.sharedMaterial = windStreakMat;
            return ps;
        }

        private static Mesh BuildTaperedFlameMesh(int segU, int segV)
        {
            var mesh = new Mesh { name = "VolumetricNitroFlameCone" };
            int vCount = (segU + 1) * (segV + 1);
            var verts = new Vector3[vCount];
            var uvs = new Vector2[vCount];
            var tris = new int[segU * segV * 6];

            const float length = 1.48f;
            const float nozzleR = 0.062f;

            int idx = 0;
            for (int y = 0; y <= segV; y++)
            {
                float v = y / (float)segV;
                float z = -v * length;
                // Nozzle pinch -> slight expansion flare -> sharp supersonic spear taper
                float profile = nozzleR * (1.0f + 0.18f * Mathf.Sin(v * Mathf.PI)) * Mathf.Pow(1.0f - v, 0.72f);
                profile = Mathf.Max(profile, 0.003f);

                for (int x = 0; x <= segU; x++)
                {
                    float u = x / (float)segU;
                    float ang = u * Mathf.PI * 2f;
                    verts[idx] = new Vector3(Mathf.Cos(ang) * profile, Mathf.Sin(ang) * profile, z);
                    uvs[idx] = new Vector2(u, v);
                    idx++;
                }
            }

            int t = 0;
            int stride = segU + 1;
            for (int y = 0; y < segV; y++)
            {
                for (int x = 0; x < segU; x++)
                {
                    int a = y * stride + x;
                    int b = a + 1;
                    int c = a + stride;
                    int d = c + 1;
                    tris[t++] = a; tris[t++] = c; tris[t++] = b;
                    tris[t++] = b; tris[t++] = c; tris[t++] = d;
                }
            }

            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildSpeedTunnelMesh(int segU, int segV)
        {
            var mesh = new Mesh { name = "PeripheralSpeedWarpTunnel" };
            int vCount = (segU + 1) * (segV + 1);
            var verts = new Vector3[vCount];
            var uvs = new Vector2[vCount];
            var tris = new int[segU * segV * 6];

            int idx = 0;
            for (int y = 0; y <= segV; y++)
            {
                float v = y / (float)segV; // 0 rear (-2.8m) .. 1 front (+3.4m)
                float z = Mathf.Lerp(-2.8f, 3.4f, v);
                float r = Mathf.Lerp(2.35f, 1.72f, v);
                for (int x = 0; x <= segU; x++)
                {
                    float u = x / (float)segU;
                    float ang = u * Mathf.PI * 2f;
                    verts[idx] = new Vector3(Mathf.Cos(ang) * r, Mathf.Sin(ang) * r * 0.78f, z);
                    uvs[idx] = new Vector2(u, v);
                    idx++;
                }
            }

            int t = 0;
            int stride = segU + 1;
            for (int y = 0; y < segV; y++)
            {
                for (int x = 0; x < segU; x++)
                {
                    int a = y * stride + x;
                    int b = a + 1;
                    int c = a + stride;
                    int d = c + 1;
                    tris[t++] = a; tris[t++] = b; tris[t++] = c;
                    tris[t++] = b; tris[t++] = d; tris[t++] = c;
                }
            }

            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildQuadMesh()
        {
            var m = new Mesh { name = "ShockwaveRingQuad" };
            m.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3( 0.5f, -0.5f, 0f),
                new Vector3( 0.5f,  0.5f, 0f),
                new Vector3(-0.5f,  0.5f, 0f)
            };
            m.uv = new[]
            {
                new Vector2(0f, 0f), new Vector2(1f, 0f),
                new Vector2(1f, 1f), new Vector2(0f, 1f)
            };
            m.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            m.RecalculateNormals();
            return m;
        }

        private void SetupVolumeOverrides()
        {
            if (!Application.isPlaying || globalVolume == null || globalVolume.sharedProfile == null) return;
            var prof = globalVolume.profile;

            if (!prof.TryGet(out chromAb))
            {
                chromAb = prof.Add<ChromaticAberration>(true);
                chromAb.intensity.Override(0f);
                chromAdded = true;
            }
            else origChromIntensity = chromAb.intensity.value;

            if (!prof.TryGet(out vignette))
            {
                vignette = prof.Add<Vignette>(true);
                vignette.intensity.Override(0f);
                vignette.smoothness.Override(0.42f);
                vigAdded = true;
            }
            else origVignetteIntensity = vignette.intensity.value;
        }

        private void RestoreVolumeOverrides()
        {
            if (chromAb != null)
                chromAb.intensity.Override(chromAdded ? 0f : origChromIntensity);
            if (vignette != null)
                vignette.intensity.Override(vigAdded ? 0f : origVignetteIntensity);
        }

        private static Texture2D BuildSoftRadialTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
                }
            }
            tex.Apply();
            return tex;
        }

        private static Texture2D BuildShockRingTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float ring = Mathf.Exp(-Mathf.Pow((r - 0.68f) / 0.14f, 2f));
                    float outerEdge = Mathf.Clamp01((1f - r) * 4f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, ring * outerEdge));
                }
            }
            tex.Apply();
            return tex;
        }

        private static Texture2D BuildStreakTexture(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            for (int y = 0; y < h; y++)
            {
                float ny = (y - (h - 1) * 0.5f) / ((h - 1) * 0.5f);
                float vy = Mathf.Exp(-ny * ny * 3.5f);
                for (int x = 0; x < w; x++)
                {
                    float nx = x / (float)(w - 1);
                    float vx = Mathf.Sin(nx * Mathf.PI);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, vx * vy));
                }
            }
            tex.Apply();
            return tex;
        }
    }
}
