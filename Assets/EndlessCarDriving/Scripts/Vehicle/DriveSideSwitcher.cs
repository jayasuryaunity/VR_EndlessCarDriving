using UnityEngine;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Moves the driver's seat between the left and the right side of the car. The car model is mirrored with its
    /// labels turned back, and everything held in the hand or read (steering wheel, cluster, menus) moves across without mirroring.
    /// </summary>
    public sealed class DriveSideSwitcher : MonoBehaviour
    {
        private static readonly string[] MovedAcross =
        {
            "CarControlRig/LC500_GearShifter", "CarControlRig/SteeringWheelPivot", "CarControlRig/SteeringWheelGrabHub",
            "CarControlRig/WheelTouchBounds", "CarControlRig/LC500_SportCluster", "CarControlRig/ClusterNitroParticlesFX",
            "CockpitUI/PanoramicStartMenu/DriverPanoramicAnchor", "CockpitUI/PanoramicRetryMenu/RetryPanoramicAnchor",
            "CockpitUI/PanoramicPauseMenu/PausePanoramicAnchor", "CockpitUI/WindshieldHUD_Canvas", "CockpitUI/GameOver_Canvas",
            "CockpitDigitalNavUI/NavCornerHUD_Canvas", "NightCabinDomeLight"
        };

        private const float RightHudNudge = 0.042f; // metres

        private bool rightHandDrive;
        private MirroredLabelFlipper labels;

        public bool RightHandDrive => rightHandDrive;

        public void Apply(bool right)
        {
            if (right == rightHandDrive) return;
            Transform model = transform.Find("Car");
            var wheel = GetComponentInChildren<VRSteeringWheel>(true);
            if (model == null || wheel == null)
            {
                Debug.LogError("[DriveSideSwitcher] Car model or steering wheel not found; the steering side stays as it is.");
                return;
            }
            rightHandDrive = right;

            MirrorScale(model);
            foreach (Transform child in transform)
                if (child.name.StartsWith("VRCarBatch_")) MirrorScale(child); // trims merged by VRInteriorPerformanceCuller

            foreach (string path in MovedAcross)
            {
                Transform t = transform.Find(path);
                if (t == null) continue;
                Vector3 p = t.localPosition;
                t.localPosition = new Vector3(-p.x, p.y, p.z);
                Quaternion q = t.localRotation;
                t.localRotation = new Quaternion(q.x, -q.y, -q.z, q.w);
            }

            // Nudged so that neither the centre mirror nor the right pillar hides a part of the windshield readout
            Transform hud = transform.Find("CockpitUI/WindshieldHUD_Canvas");
            if (hud != null) hud.localPosition += new Vector3(RightHudNudge, 0f, 0f); // also undoes it: mirroring back turned it negative

            // The map mesh holds its place in its vertices, so it is mirrored like the model and its picture turned back
            Transform map = transform.Find("CockpitDigitalNavUI/NavMapScreenMesh");
            if (map != null) MirrorScale(map);

            labels ??= new MirroredLabelFlipper(transform);
            labels.Restore();
            if (right)
            {
                labels.Flip(model, wheel.VisualMesh);
                if (map != null && map.TryGetComponent(out MeshFilter mapMesh)) labels.FlipWhole(mapMesh);
            }

            wheel.HandleDriveSideChanged();
            GetComponent<VRCarController>()?.SwapVisualWheelSides();
            GetComponent<VehicleRearMirrorSystem>()?.SwapSides();
            GetComponent<PlayerCrashVFXController>()?.HandleDriveSideChanged(right);
            GetComponent<CockpitAmbientLight>()?.SetMirrored(right);
        }

        private void OnDestroy() => labels?.Restore();

        private static void MirrorScale(Transform t)
        {
            Vector3 s = t.localScale;
            t.localScale = new Vector3(-s.x, s.y, s.z);
        }
    }
}