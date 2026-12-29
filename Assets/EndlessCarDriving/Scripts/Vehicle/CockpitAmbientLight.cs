using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Ambient light of the cabin at night: LED lines along the dashboard, doors and console, and the light they throw on the
    /// interior. That light is baked by CockpitAmbientBuilder into a small 3D texture that moves with the car, so
    /// URP_CarInteriorSmooth needs one texture read for all the lines together instead of real-time lights.
    /// </summary>
    public sealed class CockpitAmbientLight : MonoBehaviour
    {
        [ColorUsage(false)] public Color color = new Color(0.04f, 0.30f, 1.00f);
        [Range(0f, 3f)] public float cabinStrength = 1f;
        [SerializeField, Range(0.1f, 5f)] private float switchOnSeconds = 1.8f;

        [Header("Written by CockpitAmbientBuilder")]
        [SerializeField] private int partLayer; // the layer of the car body, which the mirrors leave out
        [SerializeField] private Mesh lineMesh;
        [SerializeField] private Mesh glowMesh;
        [SerializeField] private Material lineMaterial;
        [SerializeField] private Material glowMaterial;
        [SerializeField] private Texture3D volume;
        [SerializeField] private Vector3 volumeMin;
        [SerializeField] private Vector3 volumeSize = Vector3.one;

        private static readonly int ColorId = Shader.PropertyToID("_CabinAmbientColor");
        private static readonly int RevealId = Shader.PropertyToID("_CabinAmbientReveal");
        private static readonly int StrengthId = Shader.PropertyToID("_CabinAmbientStrength");
        private static readonly int VolumeId = Shader.PropertyToID("_CabinAmbientVolume");
        private static readonly int ToVolumeId = Shader.PropertyToID("_CabinAmbientToVolume");
        private static readonly int ToWorldId = Shader.PropertyToID("_CabinAmbientToWorld");

        private MeshRenderer lines, glow;
        private bool on;
        private bool mirrored;
        private float progress; // 0 = off, 1 = fully on

#if UNITY_EDITOR
        public void SetBake(int layer, Mesh line, Mesh halo, Material lineMat, Material glowMat, Texture3D light, Vector3 min, Vector3 size)
        {
            partLayer = layer; lineMesh = line; glowMesh = halo; lineMaterial = lineMat; glowMaterial = glowMat;
            volume = light; volumeMin = min; volumeSize = size;
        }
#endif

        public void SetOn(bool value) => on = value;

        /// <summary>Right-hand drive: the baked lines and light follow the mirrored car model.</summary>
        public void SetMirrored(bool value)
        {
            mirrored = value;
            var scale = new Vector3(value ? -1f : 1f, 1f, 1f);
            if (lines != null) lines.transform.localScale = scale;
            if (glow != null) glow.transform.localScale = scale;
        }

        private void OnEnable()
        {
            if (lineMesh == null || glowMesh == null || volume == null) { enabled = false; return; }
            if (lines == null)
            {
                lines = NewPart("AmbientLines", lineMesh, lineMaterial);
                glow = NewPart("AmbientGlow", glowMesh, glowMaterial);
            }
            Shader.SetGlobalTexture(VolumeId, volume);
            progress = 0f;
            Apply();
            RenderPipelineManager.beginContextRendering += PlaceVolume;
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginContextRendering -= PlaceVolume;
            Shader.SetGlobalColor(ColorId, Color.clear);
            if (lines != null) lines.enabled = false;
            if (glow != null) glow.enabled = false;
        }

        private MeshRenderer NewPart(string partName, Mesh mesh, Material material)
        {
            var go = new GameObject(partName) { layer = partLayer };
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = material;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return mr;
        }

        private void Update()
        {
            // Unscaled, because the time of day can change in the pause menu
            float target = on ? 1f : 0f;
            if (!Mathf.Approximately(progress, target))
                progress = Mathf.MoveTowards(progress, target, Mathf.Min(Time.unscaledDeltaTime, 0.05f) / (on ? switchOnSeconds : 0.4f));
            Apply();
        }

        private void Apply()
        {
            bool visible = progress > 0f;
            if (lines.enabled != visible) { lines.enabled = visible; glow.enabled = visible; }
            Color c = color.linear;
            c.a = Mathf.SmoothStep(0f, 1f, on ? progress * 1.6f : progress);
            Shader.SetGlobalVector(ColorId, c);
            Shader.SetGlobalFloat(StrengthId, cabinStrength);
            Shader.SetGlobalFloat(RevealId, on ? Mathf.SmoothStep(0f, 1.2f, progress) : 1.2f);
        }

        // Right before the cameras draw: at road speed the car moves half a metre per frame, so an older position would show
        private void PlaceVolume(ScriptableRenderContext context, List<Camera> cameras)
        {
            if (progress <= 0f) return;
            Matrix4x4 mirror = Matrix4x4.Scale(new Vector3(mirrored ? -1f : 1f, 1f, 1f));
            Matrix4x4 toCar = mirror * transform.worldToLocalMatrix;
            var s = new Vector3(1f / volumeSize.x, 1f / volumeSize.y, 1f / volumeSize.z);
            Shader.SetGlobalMatrix(ToVolumeId, Matrix4x4.Scale(s) * Matrix4x4.Translate(-volumeMin) * toCar);
            Shader.SetGlobalMatrix(ToWorldId, transform.localToWorldMatrix * mirror);
        }
    }
}
