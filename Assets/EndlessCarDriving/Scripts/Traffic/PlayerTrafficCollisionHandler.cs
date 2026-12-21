using EndlessCarDriving.Core;
using EndlessCarDriving.Vehicle;
using UnityEngine;

namespace EndlessCarDriving.Traffic
{
    /// <summary>
    /// Handles physical collisions between PlayerLexusCar and AI traffic vehicles:
    /// light side brushes deflect smoothly and reset near-miss combo; high-speed frontal/rear impacts
    /// trigger shattered glass + red crash vignette, audio/haptics, and Game Over cleanly.
    /// </summary>
    public class PlayerTrafficCollisionHandler : MonoBehaviour
    {
        [Header("Collision Tuning")]
        [SerializeField] private float heavyCrashClosingKmh = 40f;
        [SerializeField] private float heavyCrashCooldownSec = 0.65f;
        [SerializeField] private bool triggerGameOverOnHeavyCrash = true;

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
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (collision == null || collision.collider == null) return;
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

            PulseImpactHaptics(avgNormal, isHeavyCrash ? 1.0f : Mathf.Clamp(closingKmh / 65f, 0.25f, 0.65f));
            if (crashVfx == null) crashVfx = GetComponent<PlayerCrashVFXController>();
            crashVfx?.TriggerPhysicalImpact(hitPoint, avgNormal, closingKmh, agent.Class, isHeavyCrash);

            if (isHeavyCrash)
            {
                if (sfxSource != null && crashClip != null) sfxSource.PlayOneShot(crashClip, 0.9f);
                if (carRb != null)
                {
                    carRb.linearVelocity *= 0.28f;
                    carRb.angularVelocity *= 0.2f;
                }
                if (triggerGameOverOnHeavyCrash && gm != null && Time.timeSinceLevelLoad > heavyCrashCooldownSec)
                    gm.TriggerGameOver();
            }
            else
            {
                if (sfxSource != null && scrapeClip != null) sfxSource.PlayOneShot(scrapeClip, 0.6f);
                // Damp sudden spin-out torque on light VR scraping so tracking stays comfortable
                if (carRb != null)
                    carRb.angularVelocity *= 0.35f;
            }
        }

        private void PulseImpactHaptics(Vector3 contactNormal, float amp)
        {
            float sideDot = Vector3.Dot(contactNormal, transform.right);
            if (sideDot >= -0.35f && OVRInput.IsControllerConnected(OVRInput.Controller.LTouch))
                OVRInput.SetControllerVibration(0.7f, amp, OVRInput.Controller.LTouch);
            if (sideDot <= 0.35f && OVRInput.IsControllerConnected(OVRInput.Controller.RTouch))
                OVRInput.SetControllerVibration(0.7f, amp, OVRInput.Controller.RTouch);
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
