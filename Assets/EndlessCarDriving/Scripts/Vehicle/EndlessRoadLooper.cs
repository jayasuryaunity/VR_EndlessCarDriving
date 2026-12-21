using UnityEngine;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Keeps the proving-ground highway deck and barriers centered under the player car along Z
    /// (snapped to the exact asphalt stripe repeat length) so the car never drives off a cliff
    /// forward or backward and roadside guide posts give unmistakable visual motion cues.
    /// </summary>
    public class EndlessRoadLooper : MonoBehaviour
    {
        [SerializeField] private Transform targetCar;
        [SerializeField] private float snapStepMeters = 20f;

        private void Start()
        {
            if (targetCar == null)
            {
                var car = FindAnyObjectByType<VRCarController>();
                if (car != null) targetCar = car.transform;
            }
        }

        private void FixedUpdate() => SnapRoad();

        private void LateUpdate() => SnapRoad();

        private void SnapRoad()
        {
            if (targetCar == null || snapStepMeters <= 0.01f) return;
            float snappedZ = Mathf.Floor(targetCar.position.z / snapStepMeters) * snapStepMeters;
            if (!Mathf.Approximately(transform.position.z, snappedZ))
                transform.position = new Vector3(transform.position.x, transform.position.y, snappedZ);
        }
    }
}
