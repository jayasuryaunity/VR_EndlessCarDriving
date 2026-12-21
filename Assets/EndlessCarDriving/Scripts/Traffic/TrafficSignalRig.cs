using EndlessCarDriving.Core;
using UnityEngine;

namespace EndlessCarDriving.Traffic
{
    public enum TurnSignalMode
    {
        Off = 0,
        Left = 1,
        Right = 2,
        Hazard = 3
    }

    /// <summary>
    /// Drives HDR URP automotive turn indicators, brake lights, taillights, and headlights via MaterialPropertyBlock.
    /// </summary>
    public class TrafficSignalRig : MonoBehaviour
    {
        [Header("Light Renderers")]
        [SerializeField] private Renderer[] leftTurnRenderers;
        [SerializeField] private Renderer[] rightTurnRenderers;
        [SerializeField] private Renderer[] brakeRenderers;
        [SerializeField] private Renderer[] headlightRenderers;
        [SerializeField] private GameObject[] headlightBeamObjects;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private static readonly Color AmberOffBase = new Color(0.24f, 0.11f, 0.01f, 1f);
        private static readonly Color AmberOnBase = new Color(1.00f, 0.68f, 0.12f, 1f);
        private static readonly Color AmberOnEmission = new Color(1.00f, 0.54f, 0.03f, 1f) * 5.5f;

        private static readonly Color RedOffBase = new Color(0.32f, 0.025f, 0.025f, 1f);
        private static readonly Color RedOnBase = new Color(1.00f, 0.16f, 0.10f, 1f);
        private static readonly Color RedTailEmission = new Color(0.95f, 0.05f, 0.03f, 1f);

        private static readonly Color HeadOffBase = new Color(0.82f, 0.86f, 0.92f, 1f);
        private static readonly Color HeadOnBase = new Color(0.98f, 0.99f, 1.00f, 1f);
        private static readonly Color HeadOnEmission = new Color(0.92f, 0.96f, 1.00f, 1f);

        private MaterialPropertyBlock mpb;
        private TurnSignalMode signalMode = TurnSignalMode.Off;
        private float signalTimer;
        private float hazardPhaseOffset;
        private float brakeIntensity;
        private TimeOfDayMode timeOfDay = TimeOfDayMode.Day;
        private bool dirtyLights = true;

        private float prevAmberL = -1f;
        private float prevAmberR = -1f;
        private float prevBrake = -1f;
        private float prevHead = -1f;

        private void Awake()
        {
            mpb = new MaterialPropertyBlock();
            hazardPhaseOffset = Random.Range(0f, 0.54f);
            ApplyAll(force: true);
        }

        public void ResetRig(TimeOfDayMode tod)
        {
            signalMode = TurnSignalMode.Off;
            signalTimer = 0f;
            brakeIntensity = 0f;
            timeOfDay = tod;
            prevAmberL = prevAmberR = prevBrake = prevHead = -1f;
            dirtyLights = true;
            ApplyAll(force: true);
        }

        public void SetTurnSignal(TurnSignalMode mode)
        {
            if (signalMode == mode) return;
            signalMode = mode;
            // Start cleanly on the ON pulse immediately when driver flicks the turn stalk
            signalTimer = mode == TurnSignalMode.Hazard ? hazardPhaseOffset : 0.02f;
            dirtyLights = true;
        }

        public TurnSignalMode CurrentSignalMode => signalMode;

        public void SetBrakeIntensity(float intensity01)
        {
            float clamped = Mathf.Clamp01(intensity01);
            if (Mathf.Abs(clamped - brakeIntensity) > 0.02f)
            {
                brakeIntensity = clamped;
                dirtyLights = true;
            }
        }

        public void SetTimeOfDay(TimeOfDayMode tod)
        {
            if (timeOfDay == tod) return;
            timeOfDay = tod;
            dirtyLights = true;
        }

        public void TickSignals(float dt)
        {
            if (signalMode != TurnSignalMode.Off)
            {
                signalTimer += dt;
                dirtyLights = true;
            }
            if (dirtyLights)
            {
                ApplyAll(force: false);
                dirtyLights = signalMode != TurnSignalMode.Off;
            }
        }

        private float EvaluateBlinkFactor(float t)
        {
            const float cycle = 0.54f; // ~1.85 Hz crisp automotive relay cadence
            float phase = (t % cycle) / cycle;
            if (phase < 0.06f) return Mathf.Clamp01(phase / 0.06f);
            if (phase < 0.52f) return 1f;
            if (phase < 0.62f) return 1f - Mathf.Clamp01((phase - 0.52f) / 0.10f);
            return 0f;
        }

        private void ApplyAll(bool force)
        {
            if (mpb == null) mpb = new MaterialPropertyBlock();

            float blink = signalMode != TurnSignalMode.Off ? EvaluateBlinkFactor(signalTimer) : 0f;
            float leftVal = (signalMode == TurnSignalMode.Left || signalMode == TurnSignalMode.Hazard) ? blink : 0f;
            float rightVal = (signalMode == TurnSignalMode.Right || signalMode == TurnSignalMode.Hazard) ? blink : 0f;

            float tailBase = timeOfDay == TimeOfDayMode.Night ? 0.34f : (timeOfDay == TimeOfDayMode.Sunset ? 0.22f : 0.04f);
            float brakeLevel = Mathf.Clamp01(Mathf.Max(tailBase, brakeIntensity));

            float headLevel = timeOfDay == TimeOfDayMode.Night ? 1.00f : (timeOfDay == TimeOfDayMode.Sunset ? 0.65f : 0.14f);

            if (force || Mathf.Abs(leftVal - prevAmberL) > 0.01f)
            {
                ApplyAmber(leftTurnRenderers, leftVal);
                prevAmberL = leftVal;
            }
            if (force || Mathf.Abs(rightVal - prevAmberR) > 0.01f)
            {
                ApplyAmber(rightTurnRenderers, rightVal);
                prevAmberR = rightVal;
            }
            if (force || Mathf.Abs(brakeLevel - prevBrake) > 0.01f)
            {
                ApplyBrake(brakeRenderers, brakeLevel);
                prevBrake = brakeLevel;
            }
            if (force || Mathf.Abs(headLevel - prevHead) > 0.01f)
            {
                ApplyHeadlights(headLevel);
                prevHead = headLevel;
            }
        }

        private void ApplyAmber(Renderer[] renderers, float level)
        {
            if (renderers == null || renderers.Length == 0) return;
            Color baseCol = Color.Lerp(AmberOffBase, AmberOnBase, level);
            Color emissCol = AmberOnEmission * level;
            mpb.SetColor(BaseColorId, baseCol);
            mpb.SetColor(EmissionColorId, emissCol);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null) renderers[i].SetPropertyBlock(mpb);
            }
        }

        private void ApplyBrake(Renderer[] renderers, float level)
        {
            if (renderers == null || renderers.Length == 0) return;
            Color baseCol = Color.Lerp(RedOffBase, RedOnBase, level);
            float hdrMult = level <= 0.36f ? level * 3.2f : Mathf.Lerp(1.2f, 5.8f, (level - 0.36f) / 0.64f);
            Color emissCol = RedTailEmission * hdrMult;
            mpb.SetColor(BaseColorId, baseCol);
            mpb.SetColor(EmissionColorId, emissCol);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null) renderers[i].SetPropertyBlock(mpb);
            }
        }

        private void ApplyHeadlights(float level)
        {
            bool beamActive = timeOfDay == TimeOfDayMode.Night;
            if (headlightBeamObjects != null)
            {
                for (int i = 0; i < headlightBeamObjects.Length; i++)
                {
                    if (headlightBeamObjects[i] != null && headlightBeamObjects[i].activeSelf != beamActive)
                        headlightBeamObjects[i].SetActive(beamActive);
                }
            }
            if (headlightRenderers == null || headlightRenderers.Length == 0) return;
            Color baseCol = Color.Lerp(HeadOffBase, HeadOnBase, level);
            Color emissCol = HeadOnEmission * (level * 4.4f);
            mpb.SetColor(BaseColorId, baseCol);
            mpb.SetColor(EmissionColorId, emissCol);
            for (int i = 0; i < headlightRenderers.Length; i++)
            {
                if (headlightRenderers[i] != null) headlightRenderers[i].SetPropertyBlock(mpb);
            }
        }
    }
}
