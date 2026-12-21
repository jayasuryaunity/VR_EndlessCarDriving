using System.Collections.Generic;
using EndlessCarDriving.Core;
using UnityEngine;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Renders photorealistic VR crash visual effects on impact & Game Over:
    /// 1) True refractive & specular Voronoi shattered glass across Front Windshield, Rear Glass,
    ///    Tempered Side Windows, and Rearview/Side Mirrors (via URP Opaque Refraction + 2K Normal Maps).
    /// 2) 3D tumbling crystalline glass micro-shard burst inside the cabin on heavy crash.
    /// 3) Deep arterial crimson trauma vignette around viewport edges + glass shatter SFX + clean Retry reset.
    /// </summary>
    public class PlayerCrashVFXController : MonoBehaviour
    {
        [Header("Glass Window Renderers (Auto-Resolved if Empty)")]
        [SerializeField] private MeshRenderer[] windowGlassRenderers;
        [SerializeField] private Transform headEyeAnchor;
        [SerializeField] private VehicleRearMirrorSystem mirrorSystem;

        [Header("Photorealistic Shatter & Normal Maps")]
        [SerializeField] private Texture2D windshieldDataTex;
        [SerializeField] private Texture2D windshieldNormalTex;
        [SerializeField] private Texture2D sideGlassDataTex;
        [SerializeField] private Texture2D sideGlassNormalTex;
        [SerializeField] private Texture2D mirrorDataTex;
        [SerializeField] private Texture2D mirrorNormalTex;

        [Header("Crash Visual Tuning")]
        [SerializeField] private Vector3 defaultImpactCarLocal = new Vector3(-0.34f, 1.35f, 0.54f);
        [SerializeField] private float fullShatterRampSec = 0.14f;
        [SerializeField] private float crashVignetteIntensity = 1.0f;
        [SerializeField] private float glassRefractionStrength = 0.026f;
        [SerializeField] private float glassSpecIntensity = 1.65f;

        private static readonly int RestColorId = Shader.PropertyToID("_RestColor");
        private static readonly int CrackAmountId = Shader.PropertyToID("_CrackAmount");
        private static readonly int ImpactCarPosId = Shader.PropertyToID("_ImpactCarPos");
        private static readonly int GlassZoneId = Shader.PropertyToID("_GlassZone");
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

        private readonly List<Material> glassRuntimeMats = new List<Material>();
        private Material vignetteMat;
        private GameObject vignetteQuad;
        private ParticleSystem shardParticles;
        private Mesh shardMesh;
        private Material shardMat;
        private EndlessGameManager gm;
        private AudioSource shatterSource;
        private AudioClip glassShatterClip;

        private float currentCrack;
        private float targetCrack;
        private float currentVignette;
        private float targetVignette;
        private float flashBurst;
        private float scrapeDecayTimer;
        private bool isCrashedState;

        private void Awake()
        {
            AutoResolveReferences();
            SetupGlassMaterials();
            SetupVignetteQuad();
            SetupShardParticleBurst();
            SetupAudio();
            ApplyShaderParams();
        }

        private void Start()
        {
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

            bool dirty = false;
            if (Mathf.Abs(currentCrack - targetCrack) > 0.001f)
            {
                float speed = targetCrack > currentCrack ? (1f / Mathf.Max(0.04f, fullShatterRampSec)) : 12f;
                currentCrack = Mathf.MoveTowards(currentCrack, targetCrack, speed * dt);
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

        public void TriggerImpactPulse(Vector3 worldHitPoint, bool isFatalCrash)
        {
            Vector3 localHit = transform.InverseTransformPoint(worldHitPoint);
            float biasX = Mathf.Clamp(localHit.x * 0.35f, -0.52f, 0.16f);
            Vector3 impactCarPos = new Vector3(
                Mathf.Lerp(defaultImpactCarLocal.x, biasX, 0.40f),
                defaultImpactCarLocal.y,
                defaultImpactCarLocal.z);

            Vector4 impactVec = new Vector4(impactCarPos.x, impactCarPos.y, impactCarPos.z, 0f);
            SetGlassVector(ImpactCarPosId, impactVec);

            if (isFatalCrash)
            {
                TriggerFullCrashEffect(immediateSnap: false, playFx: true);
            }
            else if (!isCrashedState)
            {
                // Quick warning edge flash on minor side scrape without breaking glass
                targetVignette = 0.58f;
                flashBurst = 0.48f;
                scrapeDecayTimer = 0.36f;
                ApplyShaderParams();
            }
        }

        public void TriggerFullCrashEffect(bool immediateSnap = false, bool playFx = true)
        {
            bool firstCrashTrigger = !isCrashedState;
            isCrashedState = true;
            targetCrack = 1.0f;
            targetVignette = crashVignetteIntensity;
            flashBurst = immediateSnap ? 0.30f : 1.0f;

            if (immediateSnap)
            {
                currentCrack = 1.0f;
                currentVignette = crashVignetteIntensity;
            }
            else if (playFx && firstCrashTrigger)
            {
                PlayGlassShatterSfx();
                SpawnShardBurst();
            }
            ApplyShaderParams();
        }

        public void ResetCrashEffects()
        {
            isCrashedState = false;
            targetCrack = 0f;
            currentCrack = 0f;
            targetVignette = 0f;
            currentVignette = 0f;
            flashBurst = 0f;
            scrapeDecayTimer = 0f;
            SetGlassVector(ImpactCarPosId, new Vector4(defaultImpactCarLocal.x, defaultImpactCarLocal.y, defaultImpactCarLocal.z, 0f));
            if (shardParticles != null)
                shardParticles.Clear(true);
            ApplyShaderParams();
        }

        private void HandleGameStateChanged(GameState newState)
        {
            if (newState == GameState.GameOver)
            {
                if (!isCrashedState)
                    TriggerFullCrashEffect(immediateSnap: false, playFx: true);
            }
            else if (newState == GameState.Playing || newState == GameState.Menu)
            {
                ResetCrashEffects();
            }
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
                    // Inside-facing cabin glass shells: Front Windshield+Backglass+Roof (Object_178), Left Window (Object_241), Right Window (Object_320)
                    if (n == "Object_178" || n == "Object_241" || n == "Object_320")
                        list.Add(mrs[i]);
                }
                windowGlassRenderers = list.ToArray();
            }
        }

        private void SetupGlassMaterials()
        {
            Shader shatterShader = Shader.Find("EndlessCarDriving/URP_ShatteredCarGlass");
            if (shatterShader == null || windowGlassRenderers == null) return;

            for (int i = 0; i < windowGlassRenderers.Length; i++)
            {
                var mr = windowGlassRenderers[i];
                if (mr == null) continue;

                Color restCol = new Color(0.259f, 0.457f, 0.562f, 0.09f);
                if (mr.sharedMaterial != null && mr.sharedMaterial.HasProperty("_BaseColor"))
                    restCol = mr.sharedMaterial.GetColor("_BaseColor");

                var mat = new Material(shatterShader);
                mat.name = $"RuntimeMat_ShatterGlass_{mr.name}";
                mat.SetColor(RestColorId, restCol);
                mat.SetFloat(CrackAmountId, 0f);
                mat.SetFloat(RefractStrengthId, glassRefractionStrength);
                mat.SetFloat(SpecIntensityId, glassSpecIntensity);
                mat.SetVector(ImpactCarPosId, new Vector4(defaultImpactCarLocal.x, defaultImpactCarLocal.y, defaultImpactCarLocal.z, 0f));

                if (windshieldDataTex != null) mat.SetTexture(WindDataTexId, windshieldDataTex);
                if (windshieldNormalTex != null) mat.SetTexture(WindNormTexId, windshieldNormalTex);
                if (sideGlassDataTex != null) mat.SetTexture(SideDataTexId, sideGlassDataTex);
                if (sideGlassNormalTex != null) mat.SetTexture(SideNormTexId, sideGlassNormalTex);

                float zone = 0f;
                if (mr.name == "Object_241") zone = 1f;
                else if (mr.name == "Object_320") zone = 2f;
                mat.SetFloat(GlassZoneId, zone);

                Matrix4x4 carFromObj = transform.worldToLocalMatrix * mr.transform.localToWorldMatrix;
                mat.SetVector(CarMatRow0Id, carFromObj.GetRow(0));
                mat.SetVector(CarMatRow1Id, carFromObj.GetRow(1));
                mat.SetVector(CarMatRow2Id, carFromObj.GetRow(2));

                mr.sharedMaterial = mat;
                glassRuntimeMats.Add(mat);
            }
        }

        private void SetupVignetteQuad()
        {
            if (headEyeAnchor == null) return;
            Shader vigShader = Shader.Find("EndlessCarDriving/URP_CrashRedVignette");
            if (vigShader == null) return;

            vignetteMat = new Material(vigShader);
            vignetteMat.name = "RuntimeMat_CrashRedVignette";

            vignetteQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            vignetteQuad.name = "CrashRedVignetteOverlay";
            Destroy(vignetteQuad.GetComponent<Collider>());
            vignetteQuad.layer = 0; // Default layer -> renders below Layer 5 UI overlay (GAME OVER card stays crisp on top)
            vignetteQuad.transform.SetParent(headEyeAnchor, false);
            vignetteQuad.transform.localPosition = new Vector3(0f, 0f, 0.25f);
            vignetteQuad.transform.localRotation = Quaternion.identity;
            vignetteQuad.transform.localScale = new Vector3(1.25f, 0.78f, 1f);

            var mr = vignetteQuad.GetComponent<MeshRenderer>();
            mr.sharedMaterial = vignetteMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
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
            main.startSize = new ParticleSystem.MinMaxCurve(0.009f, 0.024f);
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
            shape.scale = new Vector3(0.75f, 0.28f, 0.14f);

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
            shardMat = new Material(litShader);
            shardMat.name = "RuntimeMat_GlassShardCrystal";
            if (shardMat.HasProperty("_Surface")) shardMat.SetFloat("_Surface", 1f); // Transparent
            if (shardMat.HasProperty("_BaseColor")) shardMat.SetColor("_BaseColor", new Color(0.82f, 0.94f, 0.98f, 0.72f));
            if (shardMat.HasProperty("_Smoothness")) shardMat.SetFloat("_Smoothness", 0.96f);
            if (shardMat.HasProperty("_Metallic")) shardMat.SetFloat("_Metallic", 0.25f);
            shardMat.SetOverrideTag("RenderType", "Transparent");
            shardMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            shardMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            shardMat.SetInt("_ZWrite", 0);
            shardMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            shardMat.renderQueue = 3018;

            var psr = go.GetComponent<ParticleSystemRenderer>();
            psr.renderMode = ParticleSystemRenderMode.Mesh;
            psr.mesh = shardMesh;
            psr.sharedMaterial = shardMat;
            psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            psr.receiveShadows = false;
        }

        private void SpawnShardBurst()
        {
            if (shardParticles != null)
                shardParticles.Emit(38);
        }

        private void SetupAudio()
        {
            shatterSource = gameObject.AddComponent<AudioSource>();
            shatterSource.playOnAwake = false;
            shatterSource.spatialBlend = 0f;
            shatterSource.volume = 0.85f;
            glassShatterClip = CreateProceduralGlassShatterClip();
        }

        private void PlayGlassShatterSfx()
        {
            if (shatterSource != null && glassShatterClip != null)
                shatterSource.PlayOneShot(glassShatterClip, 0.88f);
        }

        private void SetGlassFloat(int propId, float value)
        {
            for (int i = 0; i < glassRuntimeMats.Count; i++)
                if (glassRuntimeMats[i] != null) glassRuntimeMats[i].SetFloat(propId, value);

            if (windowGlassRenderers == null) return;
            for (int i = 0; i < windowGlassRenderers.Length; i++)
            {
                var mr = windowGlassRenderers[i];
                if (mr != null && mr.sharedMaterial != null && mr.sharedMaterial.HasProperty(propId))
                    mr.sharedMaterial.SetFloat(propId, value);
            }
        }

        private void SetGlassVector(int propId, Vector4 value)
        {
            for (int i = 0; i < glassRuntimeMats.Count; i++)
                if (glassRuntimeMats[i] != null) glassRuntimeMats[i].SetVector(propId, value);

            if (windowGlassRenderers == null) return;
            for (int i = 0; i < windowGlassRenderers.Length; i++)
            {
                var mr = windowGlassRenderers[i];
                if (mr != null && mr.sharedMaterial != null && mr.sharedMaterial.HasProperty(propId))
                    mr.sharedMaterial.SetVector(propId, value);
            }
        }

        private void ApplyShaderParams()
        {
            SetGlassFloat(CrackAmountId, currentCrack);

            mirrorSystem?.SetMirrorCrackAmount(currentCrack);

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
            // Thin jagged wedge prism (back + front faces for crisp specular flashes as it tumbles)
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

        private static AudioClip CreateProceduralGlassShatterClip()
        {
            const int sampleRate = 22050;
            const float dur = 0.58f;
            int samples = Mathf.RoundToInt(sampleRate * dur);
            float[] data = new float[samples];
            uint rng = 0x517CC1B7u;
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
