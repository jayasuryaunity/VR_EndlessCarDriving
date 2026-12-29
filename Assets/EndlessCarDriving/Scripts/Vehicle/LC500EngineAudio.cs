using UnityEngine;
using EndlessCarDriving.Core;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Authentic Lexus LC 500 5.0L Naturally Aspirated V8 (2UR-GSE) procedural multi-layer sound synthesizer:
    /// blends Idle burble, Low Growl, Mid Bark, and 7,300 RPM Titanium Exhaust Scream, plus upshift snap,
    /// downshift throttle blip, Sport S+ lift-off exhaust crackles/pops, nitrous boost, and shifter notch click.
    /// </summary>
    public class LC500EngineAudio : MonoBehaviour
    {
        [Header("Linked Systems")]
        [SerializeField] private VRCarController carController;
        [SerializeField] private VRGearShifter gearShifter;

        [Header("V8 Engine Clips")]
        [SerializeField] private AudioClip idleClip;
        [SerializeField] private AudioClip lowGrowlClip;
        [SerializeField] private AudioClip midBarkClip;
        [SerializeField] private AudioClip highScreamClip;

        [Header("Exhaust & Shifter One-Shots / Boost")]
        [SerializeField] private AudioClip upshiftBarkClip;
        [SerializeField] private AudioClip cracklePopClip;
        [SerializeField] private AudioClip nitroLoopClip;
        [SerializeField] private AudioClip nitroStartClip;
        [SerializeField] private AudioClip nitroReleaseClip;
        [SerializeField] private AudioClip shifterClickClip;

        [Header("Pre-Built Audio Voices")]
        [SerializeField] private AudioSource idleSrc;
        [SerializeField] private AudioSource lowSrc;
        [SerializeField] private AudioSource midSrc;
        [SerializeField] private AudioSource highSrc;
        [SerializeField] private AudioSource nitroSrc;
        [SerializeField] private AudioSource sfxSrc;
        [SerializeField] private AudioSource skidSrc;
        [SerializeField] private AudioLowPassFilter[] voiceFilters;

        [Header("Mix Levels")]
        [SerializeField] [Range(0f, 1.5f)] private float masterVolume = 0.85f;
        private float Volume => masterVolume * Core.GameSettings.EngineVolume.Value;
        private IVehicleTelemetry car;
        private AudioClip proceduralSkidClip;

        private float prevThrottle;
        private bool prevNitroActive;
        private float nextCrackleAllowedTime;
        private int crackleBurstLeft;
        private float nextBurstSubPopTime;
        private float smoothedRpm = 720f;
        private EndlessGameManager gm;

        public bool AreSourcesPlaying =>
            idleSrc != null && idleSrc.isPlaying &&
            lowSrc != null && lowSrc.isPlaying &&
            midSrc != null && midSrc.isPlaying &&
            highSrc != null && highSrc.isPlaying;

        public void Configure(
            VRCarController car,
            VRGearShifter shifter,
            AudioClip idle,
            AudioClip lowGrowl,
            AudioClip midBark,
            AudioClip highScream,
            AudioClip upshiftBark,
            AudioClip cracklePop,
            AudioClip nitroLoop,
            AudioClip shifterClick)
        {
            carController = car;
            gearShifter = shifter;
            idleClip = idle;
            lowGrowlClip = lowGrowl;
            midBarkClip = midBark;
            highScreamClip = highScream;
            upshiftBarkClip = upshiftBark;
            cracklePopClip = cracklePop;
            nitroLoopClip = nitroLoop;
            shifterClickClip = shifterClick;
            BuildAudioVoices();
        }

        private void Awake()
        {
            if (carController == null) carController = GetComponentInParent<VRCarController>();
            car = carController != null ? carController : GetComponentInParent<IVehicleTelemetry>();
            if (gearShifter == null && carController != null) gearShifter = carController.GetComponentInChildren<VRGearShifter>();

            if (idleSrc == null || lowSrc == null || midSrc == null || highSrc == null || sfxSrc == null)
                BuildAudioVoices();
            if (carController != null && skidSrc == null)
            {
                proceduralSkidClip = CreateProceduralSkidClip();
                skidSrc = CreateVoiceChild("Voice_TireSkid", proceduralSkidClip, loop: true, priority: 58, out _);
            }
        }

        private void OnDestroy()
        {
            if (proceduralSkidClip != null) Destroy(proceduralSkidClip);
        }

        private void OnEnable()
        {
            if (car != null) car.OnGearShifted += HandleGearShifted;
            if (gearShifter != null) gearShifter.OnGearChanged += HandleConsoleShiftClick;
        }

        private void OnDisable()
        {
            if (car != null) car.OnGearShifted -= HandleGearShifted;
            if (gearShifter != null) gearShifter.OnGearChanged -= HandleConsoleShiftClick;
        }

        private void BuildAudioVoices()
        {
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                GameObject ch = transform.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(ch);
                else DestroyImmediate(ch);
            }
            foreach (var oldLpf in GetComponents<AudioLowPassFilter>())
            {
                if (Application.isPlaying) Destroy(oldLpf);
                else DestroyImmediate(oldLpf);
            }
            foreach (var oldSrc in GetComponents<AudioSource>())
            {
                if (Application.isPlaying) Destroy(oldSrc);
                else DestroyImmediate(oldSrc);
            }

            idleSrc = CreateVoiceChild("Voice_Idle", idleClip, loop: true, priority: 40, out AudioLowPassFilter lpf0);
            lowSrc = CreateVoiceChild("Voice_LowGrowl", lowGrowlClip, loop: true, priority: 42, out AudioLowPassFilter lpf1);
            midSrc = CreateVoiceChild("Voice_MidBark", midBarkClip, loop: true, priority: 44, out AudioLowPassFilter lpf2);
            highSrc = CreateVoiceChild("Voice_HighScream", highScreamClip, loop: true, priority: 46, out AudioLowPassFilter lpf3);
            nitroSrc = CreateVoiceChild("Voice_Nitro", nitroLoopClip, loop: true, priority: 64, out _);
            sfxSrc = CreateVoiceChild("Voice_SFX", upshiftBarkClip, loop: false, priority: 32, out _);
            voiceFilters = new[] { lpf0, lpf1, lpf2, lpf3 };
        }

        private AudioSource CreateVoiceChild(string childName, AudioClip clip, bool loop, int priority, out AudioLowPassFilter lpf)
        {
            var child = new GameObject(childName);
            child.transform.SetParent(transform, false);
            child.SetActive(false);

            var src = child.AddComponent<AudioSource>();
            src.clip = clip;
            src.loop = loop;
            src.playOnAwake = false;
            src.volume = loop ? 0f : 1f;
            src.pitch = 1f;
            // The player hears this car from inside, and a rival from where it is on the road
            bool fromOutside = carController == null;
            src.spatialBlend = fromOutside ? 1f : 0.18f;
            src.minDistance = fromOutside ? 4f : 2f;
            src.maxDistance = fromOutside ? 140f : 25f;
            src.dopplerLevel = fromOutside ? 0.4f : 1f;
            src.priority = fromOutside ? priority + 40 : priority;

            lpf = null;
            if (loop && priority <= 46 && !fromOutside)
            {
                lpf = child.AddComponent<AudioLowPassFilter>();
                lpf.cutoffFrequency = 18000f;
                lpf.lowpassResonanceQ = 1.15f;
            }

            child.SetActive(true);
            return src;
        }

        private void Start()
        {
            gm = EndlessGameManager.Instance;
            EnsureLoopsRunning();
        }

        private void EnsureLoopsRunning()
        {
            if (!Application.isPlaying) return;
            EnsureOne(idleSrc);
            EnsureOne(lowSrc);
            EnsureOne(midSrc);
            EnsureOne(highSrc);
            EnsureOne(nitroSrc);
            EnsureOne(skidSrc);
        }

        private static void EnsureOne(AudioSource s)
        {
            if (s != null && s.clip != null && s.isActiveAndEnabled && !s.isPlaying)
                s.Play();
        }

        private void Update()
        {
            if (gm == null) gm = EndlessGameManager.Instance;
            EnsureLoopsRunning();

            bool paused = gm != null && gm.CurrentState == GameState.Paused;
            if (paused)
            {
                MuteAllLoops();
                return;
            }

            float targetRpm = car != null ? car.CurrentRpm : 720f;
            float throttle = car != null ? car.CurrentThrottle : 0f;
            bool nitroActive = car != null && car.IsNitroActive;
            bool isPlaying = gm != null && gm.CurrentState == GameState.Playing;

            smoothedRpm = Mathf.Lerp(smoothedRpm, targetRpm, Time.deltaTime * 16f);
            float rpm = Mathf.Clamp(smoothedRpm, 600f, 7800f);

            float wIdle = Mathf.Clamp01(1f - (rpm - 950f) / 1450f);
            float wLow = Mathf.Clamp01((rpm - 850f) / 1100f) * Mathf.Clamp01(1f - (rpm - 3100f) / 1600f);
            float wMid = Mathf.Clamp01((rpm - 2300f) / 1500f) * Mathf.Clamp01(1f - (rpm - 5400f) / 1600f);
            float wHigh = Mathf.Clamp01((rpm - 4300f) / 1900f);

            float sum = Mathf.Max(0.001f, wIdle + wLow + wMid + wHigh);
            wIdle /= sum; wLow /= sum; wMid /= sum; wHigh /= sum;

            float loadGain = Mathf.Lerp(0.56f, 1.08f, throttle) * Volume * (isPlaying ? 1.0f : 0.42f);

            if (idleSrc != null) { idleSrc.volume = wIdle * loadGain * 0.85f; idleSrc.pitch = Mathf.Clamp(rpm / 820f, 0.72f, 2.2f); }
            if (lowSrc != null)  { lowSrc.volume = wLow * loadGain * 0.95f;   lowSrc.pitch = Mathf.Clamp(rpm / 2250f, 0.55f, 1.95f); }
            if (midSrc != null)  { midSrc.volume = wMid * loadGain * 1.00f;   midSrc.pitch = Mathf.Clamp(rpm / 4400f, 0.55f, 1.75f); }
            if (highSrc != null) { highSrc.volume = wHigh * loadGain * 1.05f; highSrc.pitch = Mathf.Clamp(rpm / 6400f, 0.65f, 1.45f); }

            if (voiceFilters != null)
            {
                float targetCut = Mathf.Lerp(2600f, 18500f, Mathf.Max(throttle, (rpm - 1200f) / 6000f * 0.75f));
                if (nitroActive) targetCut = Mathf.Max(targetCut, 16500f);
                for (int i = 0; i < voiceFilters.Length; i++)
                {
                    if (voiceFilters[i] != null)
                        voiceFilters[i].cutoffFrequency = Mathf.Lerp(voiceFilters[i].cutoffFrequency, targetCut, Time.deltaTime * 12f);
                }
            }

            // Crisp N2O solenoid ignition whoosh/pop on boost start + sustained pressurized jet layer
            if (isPlaying && nitroActive && !prevNitroActive)
            {
                if (sfxSrc != null && nitroStartClip != null)
                {
                    sfxSrc.pitch = Random.Range(0.98f, 1.04f);
                    sfxSrc.PlayOneShot(nitroStartClip, 1.0f * Volume);
                }
                if (nitroSrc != null && nitroSrc.clip != null)
                {
                    nitroSrc.time = 0f;
                    if (!nitroSrc.isPlaying) nitroSrc.Play();
                    nitroSrc.volume = 0.54f * Volume;
                }
            }
            else if (isPlaying && !nitroActive && prevNitroActive)
            {
                if (sfxSrc != null && nitroReleaseClip != null)
                {
                    sfxSrc.pitch = Random.Range(0.96f, 1.05f);
                    sfxSrc.PlayOneShot(nitroReleaseClip, 0.85f * Volume);
                }
            }
            prevNitroActive = isPlaying && nitroActive;

            if (nitroSrc != null)
            {
                float targetNitroVol = nitroActive ? 0.90f * Volume : 0f;
                nitroSrc.volume = Mathf.Lerp(nitroSrc.volume, targetNitroVol, Time.deltaTime * (nitroActive ? 14f : 9f));
                nitroSrc.pitch = Mathf.Lerp(0.96f, 1.48f, Mathf.Clamp01(rpm / 7300f)) + (nitroActive ? 0.08f : 0f);
            }

            if (skidSrc != null && carController != null)
            {
                float slip = isPlaying ? Mathf.Clamp01((carController.TireSlipNormalized - 0.16f) / 0.84f) : 0f;
                float targetSkidVol = slip * 0.42f * masterVolume * Core.GameSettings.EffectsVolume.Value;
                skidSrc.volume = Mathf.Lerp(skidSrc.volume, targetSkidVol, Time.deltaTime * 14f);
                skidSrc.pitch = Mathf.Lerp(0.84f, 1.26f, carController.TireSlipNormalized);
            }

            if (isPlaying && prevThrottle > 0.42f && throttle < 0.14f && rpm > 3300f && Time.time >= nextCrackleAllowedTime)
            {
                nextCrackleAllowedTime = Time.time + 1.15f;
                crackleBurstLeft = Random.Range(2, 5);
                nextBurstSubPopTime = Time.time + 0.04f;
            }
            if (crackleBurstLeft > 0 && Time.time >= nextBurstSubPopTime)
            {
                crackleBurstLeft--;
                nextBurstSubPopTime = Time.time + Random.Range(0.055f, 0.135f);
                if (sfxSrc != null && cracklePopClip != null)
                {
                    sfxSrc.pitch = Random.Range(0.84f, 1.24f);
                    sfxSrc.PlayOneShot(cracklePopClip, Random.Range(0.42f, 0.74f) * Volume);
                }
            }
            prevThrottle = throttle;
        }

        private void MuteAllLoops()
        {
            if (idleSrc != null) idleSrc.volume = 0f;
            if (lowSrc != null) lowSrc.volume = 0f;
            if (midSrc != null) midSrc.volume = 0f;
            if (highSrc != null) highSrc.volume = 0f;
            if (nitroSrc != null) nitroSrc.volume = 0f;
            if (skidSrc != null) skidSrc.volume = 0f;
        }

        private static AudioClip CreateProceduralSkidClip()
        {
            const int sr = 22050;
            int len = sr * 3 / 5; // 0.6s seamless loop
            float[] data = new float[len];
            uint rng = 0x9E3779B9u;
            float lp = 0f, hp = 0f, prev = 0f;
            for (int i = 0; i < len; i++)
            {
                rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
                float n = ((rng & 0xFFFFu) / 32767.5f) - 1f;
                float t = i / (float)sr;
                // Seamless integer cycle frequencies over 0.6s (multiple of 5/3 Hz)
                float squeal = Mathf.Sin(2f * Mathf.PI * 695f * t) * 0.24f + Mathf.Sin(2f * Mathf.PI * 1140f * t) * 0.14f;
                lp = lp * 0.78f + n * 0.22f;
                hp = lp - prev * 0.92f;
                prev = lp;
                float env = 0.85f + 0.15f * Mathf.Sin(2f * Mathf.PI * (5f / 3f) * t);
                data[i] = Mathf.Clamp((hp * 1.15f + squeal * (0.65f + 0.35f * Mathf.Abs(lp * 2f))) * env * 0.45f, -0.95f, 0.95f);
            }
            // Crossfade 400-sample loop seam for clickless playback
            for (int i = 0; i < 400; i++)
            {
                float w = i / 400f;
                int tail = len - 400 + i;
                float m = Mathf.Lerp(data[tail], data[i], w);
                data[i] = m;
                data[tail] = m;
            }
            var clip = AudioClip.Create("ProceduralTireSkid", len, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private void HandleGearShifted(int oldGear, int newGear, bool isDownshift)
        {
            if (sfxSrc == null) return;
            if (isDownshift)
            {
                if (cracklePopClip != null)
                {
                    sfxSrc.pitch = Random.Range(0.92f, 1.12f);
                    sfxSrc.PlayOneShot(cracklePopClip, 0.58f * Volume);
                }
            }
            else if (newGear > 0 && upshiftBarkClip != null)
            {
                sfxSrc.pitch = Random.Range(0.96f, 1.08f);
                sfxSrc.PlayOneShot(upshiftBarkClip, 0.78f * Volume);
            }
        }

        private void HandleConsoleShiftClick(int newGear)
        {
            if (sfxSrc != null && shifterClickClip != null)
            {
                sfxSrc.pitch = Random.Range(0.95f, 1.06f);
                sfxSrc.PlayOneShot(shifterClickClip, 0.52f * Volume);
            }
        }
    }
}
