using EndlessCarDriving.Core;
using EndlessCarDriving.Vehicle;
using UnityEngine;

namespace EndlessCarDriving.Traffic
{
    /// <summary>
    /// Handles physical collisions between PlayerLexusCar and AI traffic vehicles:
    /// light side brushes deflect smoothly and reset near-miss combo; high-speed frontal/rear impacts
    /// trigger shattered glass + red crash vignette, audio/haptics, and Game Over cleanly.
    /// The roadside dividers damage the car the same way, and are made too tall and smooth to climb.
    /// </summary>
    public class PlayerTrafficCollisionHandler : MonoBehaviour
    {
        [Header("Collision Tuning")]
        [SerializeField] private float heavyCrashClosingKmh = 40f;
        [SerializeField] private float heavyCrashCooldownSec = 0.65f;
        [SerializeField] private bool triggerGameOverOnHeavyCrash = true;

        [Header("Roadside Dividers")]
        [SerializeField] private float dividerMinDamageKmh = 3f;
        [SerializeField, Range(0f, 0.4f)] private float dividerScrapeSpeedShare = 0.3f;
        [SerializeField, Range(1f, 4f)] private float dividerLightHitBoost = 2f;
        [SerializeField] private float dividerDamageCooldownSec = 0.45f;
        [SerializeField] private float dividerReboundMs = 0.6f;

        // The dividers get a built-in layer of their own (their renderers are off), so that the bumper meets nothing else
        private const int DividerLayer = 1;
        private static readonly string[] DividerNames = { "HighwayBarrier_L", "HighwayBarrier_R" };
        private readonly Collider[] dividers = new Collider[DividerNames.Length];
        private PhysicsMaterial dividerMaterial;
        private float lastDividerDamageTime = -10f;
        private float nextScrapeFxTime;
        private float rideHeightY;

        private EndlessGameManager gm;
        private Rigidbody carRb;
        private PlayerCrashVFXController crashVfx;
        private AudioSource sfxSource;
        private AudioClip scrapeClip;
        private AudioClip crashClip;
        private float lastImpactTime = -10f;

        private void Awake()
        {
            carRb = GetComponent<Rigidbody>();
            crashVfx = GetComponent<PlayerCrashVFXController>();
            sfxSource = gameObject.AddComponent<AudioSource>();
            sfxSource.playOnAwake = false;
            sfxSource.spatialBlend = 0f;
            sfxSource.volume = 0.75f;
            scrapeClip = CreateProceduralImpactClip(duration: 0.24f, freqStart: 220f, freqEnd: 85f, noiseMix: 0.65f);
            crashClip = CreateProceduralImpactClip(duration: 0.55f, freqStart: 130f, freqEnd: 38f, noiseMix: 0.85f);
        }

        private void Start()
        {
            gm = EndlessGameManager.Instance;
            rideHeightY = transform.position.y;
            SetupDividers();
        }

        private void OnDestroy()
        {
            if (dividerMaterial != null) Destroy(dividerMaterial);
        }

        /// <summary>
        /// The divider colliders are only 0.9 m tall and the wheels stand wider than the body collider, so a wheel could
        /// ride up onto them. Here they become tall smooth walls, and a bumper wider than the wheels touches them first.
        /// </summary>
        private void SetupDividers()
        {
            const float bottom = -0.5f, top = 5f, thickness = 2f;
            dividerMaterial = new PhysicsMaterial("DividerSmooth")
            {
                dynamicFriction = 0f,
                staticFriction = 0f,
                bounciness = 0f,
                frictionCombine = PhysicsMaterialCombine.Minimum,
                bounceCombine = PhysicsMaterialCombine.Minimum
            };

            bool any = false;
            for (int i = 0; i < DividerNames.Length; i++)
            {
                var go = GameObject.Find(DividerNames[i]);
                var box = go != null ? go.GetComponent<BoxCollider>() : null;
                if (box == null) continue;

                // Keep the face toward the road where it is, and grow the box upward and away from the road
                Bounds b = box.bounds;
                float outward = Mathf.Sign(b.center.x);
                float centreX = b.center.x - outward * b.extents.x + outward * thickness * 0.5f;
                Vector3 scale = go.transform.lossyScale;
                box.center = go.transform.InverseTransformPoint(new Vector3(centreX, (bottom + top) * 0.5f, b.center.z));
                box.size = new Vector3(thickness / scale.x, (top - bottom) / scale.y, box.size.z);
                box.sharedMaterial = dividerMaterial;
                go.layer = DividerLayer;
                dividers[i] = box;
                any = true;
            }

            if (!any)
            {
                Debug.LogWarning("PlayerTrafficCollisionHandler: no HighwayBarrier colliders found, dividers will not damage the car.");
                return;
            }
            if (carRb == null) return;

            // Adding a collider would change how the car turns and leans, so its inertia is put back afterwards
            Vector3 inertia = carRb.inertiaTensor;
            Quaternion inertiaRotation = carRb.inertiaTensorRotation;
            var bumper = new GameObject("DividerBumper") { layer = 2 };
            bumper.transform.SetParent(transform, false);
            var bumperBox = bumper.AddComponent<BoxCollider>();
            bumperBox.center = new Vector3(0f, 0.62f, 0.02f);
            bumperBox.size = new Vector3(2.22f, 0.5f, 4.97f);
            bumperBox.sharedMaterial = dividerMaterial;
            bumperBox.excludeLayers = ~(1 << DividerLayer);
            carRb.inertiaTensor = inertia;
            carRb.inertiaTensorRotation = inertiaRotation;
        }

        private bool IsDivider(Collider col)
        {
            for (int i = 0; i < dividers.Length; i++)
                if (dividers[i] != null && dividers[i] == col) return true;
            return false;
        }

        private Vector3 DividerNormal(Collider divider) =>
            divider.bounds.center.x > transform.position.x ? Vector3.left : Vector3.right;

        /// <summary>Damage grows with the speed into the divider, plus a small share of the speed along it.</summary>
        private void HandleDividerHit(Collision collision)
        {
            if (gm == null) gm = EndlessGameManager.Instance;
            if (gm != null && gm.CurrentState != GameState.Playing) return;

            Vector3 normal = DividerNormal(collision.collider);
            KeepOnRoad(normal, dividerReboundMs);

            float intoKmh = Mathf.Abs(Vector3.Dot(collision.relativeVelocity, normal)) * 3.6f;
            if (intoKmh < dividerMinDamageKmh || Time.time - lastDividerDamageTime < dividerDamageCooldownSec) return;
            lastDividerDamageTime = Time.time;
            nextScrapeFxTime = Time.time + 0.35f;

            gm?.ResetNearMissCombo();
            bool isHeavyCrash = intoKmh >= heavyCrashClosingKmh;
            float speedKmh = collision.relativeVelocity.magnitude * 3.6f;
            float impactKmh = isHeavyCrash ? intoKmh + speedKmh * 0.14f : intoKmh * dividerLightHitBoost + speedKmh * dividerScrapeSpeedShare;
            // Dividers are met at a slant: lean the hit toward the nose, so the windshield cracks as well as the door glass
            Vector3 damageNormal = (normal * 0.55f - transform.forward * 0.85f).normalized;
            Vector3 hitPoint = collision.contactCount > 0 ? collision.GetContact(0).point : transform.position - normal;
            ApplyImpact(hitPoint, damageNormal, impactKmh, VehicleClass.Sedan, isHeavyCrash);
        }

        private void OnCollisionStay(Collision collision)
        {
            if (collision == null || !IsDivider(collision.collider)) return;
            if (gm == null || gm.CurrentState != GameState.Playing || carRb == null) return;

            Vector3 normal = DividerNormal(collision.collider);
            KeepOnRoad(normal, 0f);

            // Rubbing along the divider slows the car a little and keeps grinding
            Vector3 v = carRb.linearVelocity;
            if (Mathf.Abs(v.z) < 5f) return;
            carRb.linearVelocity = new Vector3(v.x, v.y, v.z * (1f - 0.25f * Time.fixedDeltaTime));
            if (Time.time < nextScrapeFxTime) return;
            nextScrapeFxTime = Time.time + 0.22f;
            PulseImpactHaptics(normal, 0.25f);
            if (sfxSource != null && scrapeClip != null) sfxSource.PlayOneShot(scrapeClip, 0.3f * GameSettings.EffectsVolume.Value);
        }

        /// <summary>Takes out any motion into or up the divider, and any roll or pitch from the hit.</summary>
        private void KeepOnRoad(Vector3 normal, float reboundMs)
        {
            if (carRb == null) return;
            Vector3 v = carRb.linearVelocity;
            float away = Vector3.Dot(v, normal);
            if (away < reboundMs) v += normal * (reboundMs - away);
            // Only above its normal ride height: lower down, the suspension has to be free to push the car back up
            if (transform.position.y > rideHeightY + 0.05f) v.y = Mathf.Min(v.y, 0f);
            carRb.linearVelocity = v;

            Vector3 spin = transform.InverseTransformDirection(carRb.angularVelocity);
            carRb.angularVelocity = transform.TransformDirection(new Vector3(spin.x * 0.3f, spin.y, spin.z * 0.3f));
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (collision == null || collision.collider == null) return;
            if (IsDivider(collision.collider))
            {
                HandleDividerHit(collision);
                return;
            }
            var rival = collision.collider.GetComponentInParent<Race.RivalCar>();
            if (rival != null)
            {
                HandleRivalHit(collision, rival);
                return;
            }
            var agent = collision.collider.GetComponentInParent<TrafficVehicleAgent>();
            if (agent == null) return;

            if (gm == null) gm = EndlessGameManager.Instance;
            if (gm != null && gm.CurrentState != GameState.Playing) return;

            agent.NotifyPlayerCollision();

            if (Time.time - lastImpactTime < 0.22f) return;
            lastImpactTime = Time.time;

            gm?.ResetNearMissCombo();

            Vector3 relVel = collision.relativeVelocity;
            float closingKmh = relVel.magnitude * 3.6f;

            Vector3 avgNormal = Vector3.zero;
            int count = collision.contactCount;
            for (int i = 0; i < count; i++)
                avgNormal += collision.GetContact(i).normal;
            if (count > 0) avgNormal /= count;

            float frontalDot = Mathf.Abs(Vector3.Dot(avgNormal.normalized, transform.forward));
            bool isHeavyCrash = closingKmh >= heavyCrashClosingKmh && frontalDot >= 0.35f;
            Vector3 hitPoint = count > 0 ? collision.GetContact(0).point : transform.position + transform.forward * 2.5f;

            ApplyImpact(hitPoint, avgNormal, closingKmh, agent.Class, isHeavyCrash);
        }

        /// <summary>Racing cars may touch: it leaves marks, but never ends the race.</summary>
        private void HandleRivalHit(Collision collision, Race.RivalCar rival)
        {
            if (gm != null && gm.CurrentState != GameState.Playing) return;
            float closing = collision.relativeVelocity.magnitude;
            rival.NotifyContact(transform.position, closing);
            if (Time.time - lastImpactTime < 0.5f) return;
            lastImpactTime = Time.time;
            bool hasContact = collision.contactCount > 0;
            Vector3 point = hasContact ? collision.GetContact(0).point : transform.position + transform.forward * 2.5f;
            Vector3 normal = hasContact ? collision.GetContact(0).normal : -transform.forward;
            ApplyImpact(point, normal, Mathf.Min(closing * 3.6f, 60f), VehicleClass.Sedan, false);
        }

        /// <summary>Haptics, glass damage and sound of one hit. A heavy one also ends the run.</summary>
        private void ApplyImpact(Vector3 hitPoint, Vector3 normal, float closingKmh, VehicleClass hitClass, bool isHeavyCrash)
        {
            PulseImpactHaptics(normal, isHeavyCrash ? 1.0f : Mathf.Clamp(closingKmh / 65f, 0.25f, 0.65f));
            if (crashVfx == null) crashVfx = GetComponent<PlayerCrashVFXController>();
            crashVfx?.TriggerPhysicalImpact(hitPoint, normal, closingKmh, hitClass, isHeavyCrash);

            if (isHeavyCrash)
            {
                if (sfxSource != null && crashClip != null) sfxSource.PlayOneShot(crashClip, 0.9f * GameSettings.EffectsVolume.Value);
                if (carRb != null)
                {
                    carRb.linearVelocity *= 0.28f;
                    carRb.angularVelocity *= 0.2f;
                }
                // Rolling out after the finish, a crash no longer changes the result of the race
                bool raceDecided = Race.RaceDirector.Instance != null && Race.RaceDirector.Instance.Phase == Race.RacePhase.Finished;
                if (triggerGameOverOnHeavyCrash && !raceDecided && gm != null && Time.timeSinceLevelLoad > heavyCrashCooldownSec)
                    gm.TriggerGameOver();
            }
            else
            {
                if (sfxSource != null && scrapeClip != null) sfxSource.PlayOneShot(scrapeClip, 0.6f * GameSettings.EffectsVolume.Value);
                // Damp sudden spin-out torque on light VR scraping so tracking stays comfortable
                if (carRb != null)
                    carRb.angularVelocity *= 0.35f;
            }
        }

        private void PulseImpactHaptics(Vector3 contactNormal, float amp)
        {
            float sideDot = Vector3.Dot(contactNormal, transform.right);
            if (sideDot >= -0.35f && OVRInput.IsControllerConnected(OVRInput.Controller.LTouch))
                GameSettings.Vibrate(0.7f, amp, OVRInput.Controller.LTouch);
            if (sideDot <= 0.35f && OVRInput.IsControllerConnected(OVRInput.Controller.RTouch))
                GameSettings.Vibrate(0.7f, amp, OVRInput.Controller.RTouch);
        }

        private static AudioClip CreateProceduralImpactClip(float duration, float freqStart, float freqEnd, float noiseMix)
        {
            const int sampleRate = 22050;
            int samples = Mathf.Max(256, Mathf.RoundToInt(sampleRate * duration));
            float[] data = new float[samples];
            float phase = 0f;
            uint rng = 0x9E3779B9u;

            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / samples;
                float env = Mathf.Pow(1f - t, 1.85f);
                float freq = Mathf.Lerp(freqStart, freqEnd, Mathf.Sqrt(t));
                phase += (2f * Mathf.PI * freq) / sampleRate;
                float thud = Mathf.Sin(phase);

                rng ^= rng << 13;
                rng ^= rng >> 17;
                rng ^= rng << 5;
                float noise = ((rng & 0xFFFF) / 32768f - 1f);

                data[i] = Mathf.Clamp((thud * (1f - noiseMix) + noise * noiseMix) * env, -1f, 1f);
            }

            var clip = AudioClip.Create("TrafficImpactSFX", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
