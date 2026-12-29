using UnityEngine;

namespace EndlessCarDriving.UI
{
    /// <summary>Lets the pointer hit only the visible ring slice of a settings wheel segment, not its whole square image.</summary>
    public sealed class SettingsWheelSegment : MonoBehaviour, ICanvasRaycastFilter
    {
        // The slice in settings wheel art: 1024 px square, pointing up
        private const float InnerRadius = 216f / 512f, OuterRadius = 458f / 512f, HalfAngle = 29f;

        public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera)
        {
            var rect = (RectTransform)transform;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, screenPoint, eventCamera, out Vector2 p)) return false;
            float r = p.magnitude / (rect.rect.width * 0.5f);
            return r >= InnerRadius && r <= OuterRadius && Vector2.Angle(Vector2.up, p) <= HalfAngle;
        }
    }
}