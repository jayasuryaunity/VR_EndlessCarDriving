using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EndlessCarDriving.UI
{
    /// <summary>
    /// Adds high-intensity luminous border glow and subtle scale feedback when hovered
    /// by mouse or VR controller pointer via CurvedUIBridge.
    /// </summary>
    public class SpatialButtonHoverGlow : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        [SerializeField] private Graphic hoverGlowOverlay;
        [SerializeField] private float hoverScale = 1.035f;
        [SerializeField] private float transitionSpeed = 14f;
        [SerializeField] private float idleAlpha = 0f;
        [SerializeField] private float hoveredAlpha = 1f;

        private bool isHovered;
        private Vector3 baseScale = Vector3.one;
        private float currentAlpha;
        private Selectable cachedSelectable;

        private void Awake()
        {
            baseScale = transform.localScale;
            cachedSelectable = GetComponent<Selectable>();
            currentAlpha = idleAlpha;
            ApplyVisuals(0f);
        }

        public void Configure(Graphic overlay, float idleA = 0f, float hoverA = 1f, float targetHoverScale = 1.035f)
        {
            hoverGlowOverlay = overlay;
            idleAlpha = idleA;
            hoveredAlpha = hoverA;
            hoverScale = targetHoverScale;
            currentAlpha = idleAlpha;
            ApplyVisuals(0f);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (cachedSelectable != null && !cachedSelectable.interactable)
            {
                isHovered = false;
                return;
            }
            isHovered = true;
        }

        public void OnPointerExit(PointerEventData eventData) => isHovered = false;

        private void OnDisable()
        {
            isHovered = false;
            currentAlpha = idleAlpha;
            ApplyVisuals(0f);
        }

        private void Update()
        {
            if (cachedSelectable != null && !cachedSelectable.interactable)
                isHovered = false;
            float targetA = isHovered ? hoveredAlpha : idleAlpha;
            float targetT = isHovered ? 1f : 0f;
            currentAlpha = Mathf.MoveTowards(currentAlpha, targetA, Time.unscaledDeltaTime * transitionSpeed);
            ApplyVisuals(Mathf.Lerp(transform.localScale.x > baseScale.x ? 1f : 0f, targetT, Time.unscaledDeltaTime * transitionSpeed));
        }

        private void ApplyVisuals(float scaleBlend)
        {
            if (hoverGlowOverlay != null)
            {
                Color c = hoverGlowOverlay.color;
                c.a = currentAlpha;
                hoverGlowOverlay.color = c;
                hoverGlowOverlay.enabled = currentAlpha > 0.005f;
            }
            float s = Mathf.Lerp(1f, hoverScale, isHovered ? 1f : scaleBlend);
            transform.localScale = baseScale * (isHovered ? hoverScale : 1f);
        }
    }
}
