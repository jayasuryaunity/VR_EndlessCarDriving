using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace EndlessCarDriving.UI
{
    /// <summary>
    /// Controls the static 3D-look isometric car image on the Right Wing UI panel
    /// (masked body-paint recoloring with zero 3D rotation) and synchronizes exterior paint colors
    /// with the player Mercedes-AMG A45 S model.
    /// </summary>
    public class HologramCarPreview : MonoBehaviour
    {
        private static readonly int BaseColorProp = Shader.PropertyToID("_BaseColor");
        private static readonly int PaintColorProp = Shader.PropertyToID("_PaintColor");
        private static readonly int PulseBoostProp = Shader.PropertyToID("_PulseBoost");

        [Header("2D Isometric UI Preview")]
        [SerializeField] private Image uiCarImage;
        [SerializeField] private Material uiCarMaterial;

        [Header("Actual Player Car Paint Targets (Body Paint Only)")]
        [SerializeField] private GameObject playerCarModelRoot;
        [SerializeField] private string paintMaterialNameFilter = "CSR2_CarPaint";

        private readonly List<Material> playerPaintMats = new List<Material>();
        private Material runtimeUiCarMat;
        private float currentPulse;
        private Color lastColor = new Color(0.22f, 0.72f, 0.96f, 1f);

        public void ConfigureUI(Image carImage, Material carMaterial, GameObject playerModelRoot)
        {
            uiCarImage = carImage;
            uiCarMaterial = carMaterial;
            playerCarModelRoot = playerModelRoot;
            playerPaintMats.Clear();
            EnsureRuntimeUiMaterial();
            CachePlayerPaintMaterials();
            ApplyColor(lastColor);
        }

        private void Awake()
        {
            if (uiCarImage == null) uiCarImage = GetComponent<Image>();
            EnsureRuntimeUiMaterial();
            CachePlayerPaintMaterials();
        }

        private void OnEnable()
        {
            if (Core.EndlessGameManager.Instance != null)
                Core.EndlessGameManager.Instance.OnCarColorChanged += ApplyColor;
        }

        private void Start()
        {
            if (Core.EndlessGameManager.Instance != null)
            {
                Core.EndlessGameManager.Instance.OnCarColorChanged -= ApplyColor;
                Core.EndlessGameManager.Instance.OnCarColorChanged += ApplyColor;
            }
        }

        private void OnDisable()
        {
            if (Core.EndlessGameManager.Instance != null)
                Core.EndlessGameManager.Instance.OnCarColorChanged -= ApplyColor;
        }

        private void Update()
        {
            if (currentPulse > 0.001f)
            {
                currentPulse = Mathf.MoveTowards(currentPulse, 0f, 3.2f * Time.deltaTime);
                if (runtimeUiCarMat != null && runtimeUiCarMat.HasProperty(PulseBoostProp))
                    runtimeUiCarMat.SetFloat(PulseBoostProp, currentPulse);
            }
        }

        private void OnDestroy()
        {
            if (runtimeUiCarMat != null)
            {
                if (Application.isPlaying) Destroy(runtimeUiCarMat);
                else DestroyImmediate(runtimeUiCarMat);
            }
        }

        public void TriggerSpinOrReset()
        {
            // Gentle visual confirmation pulse on the UI car when cycling tune presets (no car rotation)
            currentPulse = 0.85f;
            if (runtimeUiCarMat != null && runtimeUiCarMat.HasProperty(PulseBoostProp))
                runtimeUiCarMat.SetFloat(PulseBoostProp, currentPulse);
        }

        public void ApplyColor(Color selected)
        {
            lastColor = selected;
            EnsureRuntimeUiMaterial();

            Material targetUiMat = runtimeUiCarMat != null ? runtimeUiCarMat : uiCarMaterial;
            if (targetUiMat != null && targetUiMat.HasProperty(PaintColorProp))
                targetUiMat.SetColor(PaintColorProp, selected);

            if (playerPaintMats.Count == 0 && playerCarModelRoot != null)
                CachePlayerPaintMaterials();

            foreach (var mat in playerPaintMats)
            {
                if (mat != null && mat.HasProperty(BaseColorProp))
                    mat.SetColor(BaseColorProp, selected);
            }
        }

        private void EnsureRuntimeUiMaterial()
        {
            if (!Application.isPlaying) return;
            if (runtimeUiCarMat == null && uiCarImage != null)
            {
                Material src = uiCarMaterial != null ? uiCarMaterial : uiCarImage.material;
                if (src != null)
                {
                    runtimeUiCarMat = new Material(src);
                    runtimeUiCarMat.SetColor(PaintColorProp, lastColor);
                    uiCarImage.material = runtimeUiCarMat;
                }
            }
        }

        private void CachePlayerPaintMaterials()
        {
            playerPaintMats.Clear();
            if (playerCarModelRoot == null) return;

            string[] filters = string.IsNullOrEmpty(paintMaterialNameFilter)
                ? new[] { "CSR2_CarPaint" }
                : paintMaterialNameFilter.Split(',');

            foreach (var rend in playerCarModelRoot.GetComponentsInChildren<Renderer>(true))
            {
                var shared = rend.sharedMaterials;
                bool hasPaintMatch = false;
                for (int i = 0; i < shared.Length; i++)
                {
                    if (shared[i] == null) continue;
                    string matName = shared[i].name;
                    for (int f = 0; f < filters.Length; f++)
                    {
                        string tok = filters[f].Trim();
                        if (!string.IsNullOrEmpty(tok) && matName.Contains(tok))
                        {
                            hasPaintMatch = true;
                            break;
                        }
                    }
                    if (hasPaintMatch) break;
                }
                if (!hasPaintMatch) continue;

                var mats = rend.materials;
                bool touched = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;
                    string matName = mats[i].name;
                    bool matched = false;
                    for (int f = 0; f < filters.Length; f++)
                    {
                        string tok = filters[f].Trim();
                        if (!string.IsNullOrEmpty(tok) && matName.Contains(tok)) { matched = true; break; }
                    }
                    if (matched)
                    {
                        playerPaintMats.Add(mats[i]);
                        touched = true;
                    }
                }
                if (touched) rend.materials = mats;
            }
        }
    }
}
