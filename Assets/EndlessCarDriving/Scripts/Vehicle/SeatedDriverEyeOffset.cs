using UnityEngine;
using UnityEngine.XR;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Ensures desktop (non-VR) playtesting sits at seated driver eye level inside the LC 500 cockpit,
    /// while leaving real XR/OVR headset tracking untouched.
    /// </summary>
    public class SeatedDriverEyeOffset : MonoBehaviour
    {
        [SerializeField] private Transform trackingSpace;
        [SerializeField] private Vector3 desktopSeatedOffset = new Vector3(0f, 0.840f, -0.02f);

        private void Awake()
        {
            if (trackingSpace == null)
                trackingSpace = transform.Find("TrackingSpace");
            ApplyIfNoHmd();
        }

        private void Start() => ApplyIfNoHmd();

        private void Update() => ApplyIfNoHmd();

        private void ApplyIfNoHmd()
        {
            if (trackingSpace == null) return;
            if (!XRSettings.isDeviceActive)
                trackingSpace.localPosition = desktopSeatedOffset;
            else if (trackingSpace.localPosition.sqrMagnitude > 0.0001f)
                trackingSpace.localPosition = Vector3.zero;
        }
    }
}
