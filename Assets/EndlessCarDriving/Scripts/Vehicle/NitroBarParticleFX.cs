using UnityEngine;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Emits clustered energy orb/spark particles along Nitro bars and gauge arcs
    /// cleanly scaled in canvas-pixel coordinates for both Increase (recharge) and
    /// Decrease (boost drain) states.
    /// </summary>
    public class NitroBarParticleFX : MonoBehaviour
    {
        public enum EmitterLayout
        {
            ClusterArcAndBar = 0,
            HudSlantedBar = 1
        }

        [Header("Layout & Target")]
        [SerializeField] private EmitterLayout layout = EmitterLayout.ClusterArcAndBar;
        [SerializeField] private Transform particleAnchor;
        [SerializeField] private ParticleSystem ps;
        [SerializeField] private Material particleMaterial;
        [SerializeField] private int targetLayer = 0;

        [Header("Slanted Bar Geometry (Canvas Pixels)")]
        [SerializeField] private Vector2 barCenter = new Vector2(-392f, 94f);
        [SerializeField] private Vector2 barSize = new Vector2(214f, 26f);

        [Header("Speedometer Arc Geometry (Canvas Pixels)")]
        [SerializeField] private float arcRadius = 253.5f;
        [SerializeField] private float arcWidth = 24f;
        [SerializeField] private float arcMinAngleDeg = -44.5f;
        [SerializeField] private float arcMaxAngleDeg = 44.5f;

        [Header("Particle Scale & Emission")]
        [SerializeField] private float emitterUniformScale = 0.000305f;
        [SerializeField] private float baseParticleSizePx = 28f;
        [SerializeField] private float canvasZOffsetPx = -4.5f;
        [SerializeField] private float worldZOffsetMeters = 0.0035f;
        [SerializeField] private float rechargeRate = 48f;
        [SerializeField] private float drainRate = 85f;
        [SerializeField] private bool useOverlayAlwaysOnTop = false;

        private float prevNitro = 1f;
        private float smoothedFlow;
        private bool prevBoosting;
        private float emitAccumulator;
        private bool initialized;

        private static readonly Color BoostCoreColor = new Color(0.75f, 0.99f, 1.00f, 0.96f);
        private static readonly Color BoostEdgeColor = new Color(0.08f, 0.78f, 1.00f, 0.88f);
        private static readonly Color ChargeCoreColor = new Color(0.45f, 1.00f, 0.94f, 0.88f);
        private static readonly Color ChargeEdgeColor = new Color(0.14f, 0.88f, 0.98f, 0.82f);

        private void Awake()
        {
            EnsureEmitterSetup();
        }

        private void LateUpdate()
        {
            SyncAnchorTransform();
        }

        public void EnsureEmitterSetup()
        {
            if (initialized && ps != null) return;

            Transform anchorParent = useOverlayAlwaysOnTop ? transform : (transform.parent != null ? transform.parent : transform);
            if (particleAnchor == null)
            {
                string anchorName = layout == EmitterLayout.ClusterArcAndBar
                    ? "ClusterNitroParticlesFX"
                    : "HUDNitroParticlesFX";
                Transform existing = anchorParent.Find(anchorName);
                if (existing != null)
                {
                    particleAnchor = existing;
                }
                else
                {
                    GameObject go = new GameObject(anchorName);
                    go.layer = targetLayer;
                    go.transform.SetParent(anchorParent, false);
                    particleAnchor = go.transform;
                }
            }

            particleAnchor.gameObject.layer = targetLayer;
            SyncAnchorTransform();

            ps = particleAnchor.GetComponent<ParticleSystem>();
            if (ps == null)
                ps = particleAnchor.gameObject.AddComponent<ParticleSystem>();

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = useOverlayAlwaysOnTop ? ParticleSystemScalingMode.Hierarchy : ParticleSystemScalingMode.Local;
            main.maxParticles = 240;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.28f, 0.56f);
            main.startSpeed = 0f;
            main.startSize = baseParticleSizePx;

            var emission = ps.emission;
            emission.enabled = false;

            var shape = ps.shape;
            shape.enabled = false;

            var sizeOverLife = ps.sizeOverLifetime;
            sizeOverLife.enabled = true;
            AnimationCurve sizeCurve = new AnimationCurve(
                new Keyframe(0.0f, 0.45f),
                new Keyframe(0.18f, 1.00f),
                new Keyframe(1.0f, 0.08f));
            sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);

            var colOverLife = ps.colorOverLifetime;
            colOverLife.enabled = true;
            Gradient grad = new Gradient();
            grad.SetKeys(
                new[] {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(new Color(0.35f, 0.96f, 1f), 0.45f),
                    new GradientColorKey(new Color(0.05f, 0.55f, 1f), 1f)
                },
                new[] {
                    new GradientAlphaKey(0.15f, 0f),
                    new GradientAlphaKey(1.0f, 0.16f),
                    new GradientAlphaKey(0.0f, 1f)
                });
            colOverLife.color = new ParticleSystem.MinMaxGradient(grad);

            var renderer = particleAnchor.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
            {
                renderer.renderMode = ParticleSystemRenderMode.Billboard;
                renderer.alignment = ParticleSystemRenderSpace.Local;
                renderer.sortingOrder = useOverlayAlwaysOnTop ? 50 : 12;
                if (particleMaterial != null)
                {
                    Material matInst = renderer.sharedMaterial;
                    if (matInst == null || matInst.shader != particleMaterial.shader)
                    {
                        matInst = new Material(particleMaterial);
                        matInst.name = particleMaterial.name + "_RuntimeUI";
                    }
                    if (useOverlayAlwaysOnTop)
                        matInst.renderQueue = 3025;
                    else
                        matInst.renderQueue = 3015;
                    renderer.sharedMaterial = matInst;
                }
            }

            initialized = true;
        }

        private void SyncAnchorTransform()
        {
            if (particleAnchor == null) return;
            if (useOverlayAlwaysOnTop)
            {
                particleAnchor.localPosition = new Vector3(0f, 0f, canvasZOffsetPx);
                particleAnchor.localRotation = Quaternion.identity;
                particleAnchor.localScale = Vector3.one;
            }
            else
            {
                // Avoid Canvas lossyScale.z (1.39m!) inflating world offset by stepping directly along world -forward
                particleAnchor.position = transform.position - transform.forward * worldZOffsetMeters;
                particleAnchor.rotation = transform.rotation;
                particleAnchor.localScale = Vector3.one * emitterUniformScale;
            }
        }

        public void SetHudBarBounds(Vector2 centerPx, Vector2 sizePx)
        {
            barCenter = centerPx;
            barSize = sizePx;
            SyncAnchorTransform();
        }

        public void SetNitroState(float nitroNormalized, bool isBoosting, float deltaTime, bool immediate = false)
        {
            EnsureEmitterSetup();
            if (ps == null) return;

            float target = Mathf.Clamp01(nitroNormalized);
            float dt = Mathf.Max(deltaTime, 0.0001f);

            if (immediate)
            {
                prevNitro = target;
                prevBoosting = isBoosting;
                smoothedFlow = 0f;
                return;
            }

            float rawRate = (target - prevNitro) / dt;
            prevNitro = target;

            float dirSignal = isBoosting ? -1.0f : Mathf.Clamp(rawRate * 5.0f, -1.0f, 1.0f);
            smoothedFlow = Mathf.Lerp(smoothedFlow, dirSignal, dt * 12f);

            if (isBoosting && !prevBoosting)
                EmitIgnitionBurst(target);
            prevBoosting = isBoosting;

            bool draining = isBoosting || smoothedFlow < -0.06f;
            bool charging = !draining && smoothedFlow > 0.06f && target < 0.999f;

            float rate = 0f;
            if (draining)
                rate = drainRate * (isBoosting ? 1.0f : Mathf.Clamp01(-smoothedFlow * 1.4f));
            else if (charging)
                rate = rechargeRate * Mathf.Clamp01(smoothedFlow * 1.5f + 0.35f);
            else if (target > 0.02f && target < 0.995f)
                rate = 4.5f;

            if (rate <= 0.01f) return;

            emitAccumulator += rate * dt;
            int burstCount = Mathf.Min(Mathf.FloorToInt(emitAccumulator), 8);
            if (burstCount <= 0) return;
            emitAccumulator -= burstCount;

            for (int i = 0; i < burstCount; i++)
                EmitClusterSample(target, draining, charging);
        }

        private void EmitIgnitionBurst(float nitroNorm)
        {
            int count = layout == EmitterLayout.ClusterArcAndBar ? 18 : 14;
            for (int i = 0; i < count; i++)
            {
                float span = Random.Range(0f, Mathf.Max(0.08f, nitroNorm));
                EmitClusterSample(span, draining: true, charging: false, burstSpeedMult: 1.55f);
            }
        }

        private void EmitClusterSample(float nitroNorm, bool draining, bool charging, float burstSpeedMult = 1f)
        {
            if (layout == EmitterLayout.ClusterArcAndBar)
            {
                bool emitOnArc = Random.value < 0.58f;
                if (emitOnArc)
                    EmitAlongArc(nitroNorm, draining, charging, burstSpeedMult);
                else
                    EmitAlongBar(nitroNorm, draining, charging, burstSpeedMult);
            }
            else
            {
                EmitAlongBar(nitroNorm, draining, charging, burstSpeedMult);
            }
        }

        private void EmitAlongBar(float nitroNorm, bool draining, bool charging, float burstSpeedMult)
        {
            float halfW = barSize.x * 0.5f;
            float halfH = barSize.y * 0.5f;
            float barScale = Mathf.Max(1f, barSize.y / 26f);
            float edgeX = barCenter.x - halfW + nitroNorm * barSize.x;

            float spawnX, spawnY;
            Vector2 vel;

            if (draining)
            {
                spawnX = edgeX + Random.Range(-barSize.x * 0.06f, 4f * barScale);
                spawnY = barCenter.y + Random.Range(-halfH * 0.85f, halfH * 0.85f);
                vel = new Vector2(Random.Range(-64f, -18f), Random.Range(-30f, 30f)) * (barScale * burstSpeedMult);
            }
            else if (charging)
            {
                // Charge clusters coalesce slightly from outside & drift upward/rightward into the leading cell
                spawnX = edgeX + Random.Range(-12f * barScale, 20f * barScale);
                spawnY = barCenter.y + Random.Range(-halfH * 1.25f, halfH * 0.95f);
                vel = new Vector2((edgeX - spawnX) * 1.8f + Random.Range(8f, 26f) * barScale, Random.Range(18f, 46f) * barScale);
            }
            else
            {
                spawnX = edgeX + Random.Range(-6f * barScale, 6f * barScale);
                spawnY = barCenter.y + Random.Range(-halfH * 0.75f, halfH * 0.75f);
                vel = new Vector2(Random.Range(-10f, 10f), Random.Range(8f, 20f)) * barScale;
            }

            EmitSubCluster(new Vector3(spawnX, spawnY, Random.Range(-0.5f, 0.2f)),
                new Vector3(vel.x, vel.y, 0f), draining, charging);
        }

        private void EmitAlongArc(float nitroNorm, bool draining, bool charging, float burstSpeedMult)
        {
            float angDeg = Mathf.Lerp(arcMinAngleDeg, arcMaxAngleDeg, nitroNorm);
            float ang = angDeg * Mathf.Deg2Rad;
            Vector2 radial = new Vector2(-Mathf.Cos(ang), Mathf.Sin(ang));
            Vector2 tangentUp = new Vector2(Mathf.Sin(ang), Mathf.Cos(ang)); // d/d(ang) along -X arc (-44.5 deg -> +44.5 deg)

            float r = arcRadius + Random.Range(-arcWidth * 0.48f, arcWidth * 0.48f);
            Vector2 pos = radial * r;
            Vector2 vel;

            if (draining)
            {
                pos -= tangentUp * Random.Range(0f, 18f);
                vel = (-tangentUp * Random.Range(34f, 76f) + radial * Random.Range(10f, 34f)) * burstSpeedMult;
            }
            else if (charging)
            {
                pos += radial * Random.Range(4f, 22f) - tangentUp * Random.Range(4f, 20f);
                vel = (-radial * Random.Range(14f, 32f) + tangentUp * Random.Range(22f, 48f));
            }
            else
            {
                vel = tangentUp * Random.Range(4f, 12f) + radial * Random.Range(-6f, 6f);
            }

            EmitSubCluster(new Vector3(pos.x, pos.y, Random.Range(-0.5f, 0.2f)),
                new Vector3(vel.x, vel.y, 0f), draining, charging);
        }

        private void EmitSubCluster(Vector3 basePos, Vector3 baseVel, bool draining, bool charging)
        {
            // Spawn 3-4 tight companion droplets per emission so particles visibly form rich glowing clusters
            int subCount = draining ? 4 : 3;
            for (int k = 0; k < subCount; k++)
            {
                float jitterR = baseParticleSizePx * (k == 0 ? 0.14f : 0.62f);
                Vector3 offset = new Vector3(
                    Random.Range(-jitterR, jitterR),
                    Random.Range(-jitterR, jitterR),
                    0f);

                var ep = new ParticleSystem.EmitParams();
                ep.position = basePos + offset;
                ep.velocity = baseVel * Random.Range(0.70f, 1.32f) + new Vector3(Random.Range(-14f, 14f), Random.Range(-14f, 14f), 0f);
                ep.startLifetime = draining ? Random.Range(0.28f, 0.48f) : (charging ? Random.Range(0.36f, 0.62f) : Random.Range(0.32f, 0.54f));
                ep.startSize = baseParticleSizePx * (k == 0 ? Random.Range(0.95f, 1.45f) : Random.Range(0.45f, 0.90f));
                ep.startColor = draining
                    ? Color.Lerp(BoostEdgeColor, BoostCoreColor, k == 0 ? 0.8f : Random.value)
                    : Color.Lerp(ChargeEdgeColor, ChargeCoreColor, k == 0 ? 0.7f : Random.value);
                ep.rotation = Random.Range(0f, 360f);
                ps.Emit(ep, 1);
            }
        }
    }
}
