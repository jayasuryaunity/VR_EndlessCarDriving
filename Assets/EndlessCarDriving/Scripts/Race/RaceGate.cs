using UnityEngine;

namespace EndlessCarDriving.Race
{
    /// <summary>The start or the finish of a race: gantry, painted line and flags. The start has lights, the finish confetti.</summary>
    public sealed class RaceGate : MonoBehaviour
    {
        [SerializeField] private Renderer[] lamps;
        [SerializeField] private ParticleSystem[] confetti;

        private static readonly int TintId = Shader.PropertyToID("_Tint");
        private static readonly Color Dark = new Color(0.10f, 0.02f, 0.02f);
        private static readonly Color Red = new Color(1f, 0.06f, 0.04f);
        private static readonly Color Green = new Color(0.10f, 1f, 0.25f);

        private MaterialPropertyBlock block;

        /// <summary>Lights this many lamps red, or all of them green.</summary>
        public void SetLights(int red, bool green)
        {
            if (block == null) block = new MaterialPropertyBlock();
            for (int i = 0; i < lamps.Length; i++)
            {
                block.SetColor(TintId, green ? Green : (i < red ? Red : Dark));
                lamps[i].SetPropertyBlock(block);
            }
        }

        public void Celebrate()
        {
            foreach (var ps in confetti) ps.Play();
        }

        public void Clear()
        {
            foreach (var ps in confetti) ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (lamps.Length > 0) SetLights(0, false);
        }
    }
}