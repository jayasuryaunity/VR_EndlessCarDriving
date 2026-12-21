using UnityEngine;
using UnityEngine.EventSystems;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Allows VR index-finger poke, VR ray click, or Windows mouse click directly on
    /// steering paddle shifters (- / +) or the console Park [P] button.
    /// </summary>
    public class LC500PaddleAndParkTrigger : MonoBehaviour, IPointerClickHandler
    {
        public enum TriggerAction
        {
            TogglePark,
            PaddleDownshift,
            PaddleUpshift
        }

        [SerializeField] private VRGearShifter shifter;
        [SerializeField] private TriggerAction action = TriggerAction.TogglePark;
        [SerializeField] private float touchRadius = 0.045f;
        [SerializeField] private float cooldownSec = 0.28f;

        private Transform leftHand;
        private Transform rightHand;
        private VRCarController carController;
        private VRSteeringWheel steeringWheel;
        private float lastTriggerTime = -10f;
        private bool wasTouching;

        public void Configure(VRGearShifter targetShifter, TriggerAction triggerAction, float radius = 0.032f)
        {
            shifter = targetShifter;
            action = triggerAction;
            touchRadius = radius;
        }

        private void Awake()
        {
            var root = transform.root;
            leftHand = root.Find("Player/TrackingSpace/LeftHandAnchor");
            rightHand = root.Find("Player/TrackingSpace/RightHandAnchor");
            if (shifter == null) shifter = root.GetComponentInChildren<VRGearShifter>();
            carController = root.GetComponentInChildren<VRCarController>();
            steeringWheel = root.GetComponentInChildren<VRSteeringWheel>();
        }

        private void Update()
        {
            if (shifter == null) return;

            // Never let accidental hand proximity toggle Park while driving above walking speed
            if (action == TriggerAction.TogglePark && carController != null && Mathf.Abs(carController.CurrentSpeedKmh) > 5f)
            {
                wasTouching = false;
                return;
            }

            float rSq = touchRadius * touchRadius;
            bool nearLeft = leftHand != null && (leftHand.position - transform.position).sqrMagnitude <= rSq;
            bool nearRight = rightHand != null && (rightHand.position - transform.position).sqrMagnitude <= rSq;
            bool touching = nearLeft || nearRight;

            if (touching && !wasTouching && (Time.unscaledTime - lastTriggerTime) >= cooldownSec)
            {
                bool triggersPulled =
                    Mathf.Max(
                        OVRInput.Get(OVRInput.RawAxis1D.LIndexTrigger, OVRInput.Controller.Touch),
                        OVRInput.Get(OVRInput.RawAxis1D.LIndexTrigger, OVRInput.Controller.LTouch)) >= 0.25f ||
                    Mathf.Max(
                        OVRInput.Get(OVRInput.RawAxis1D.RIndexTrigger, OVRInput.Controller.Touch),
                        OVRInput.Get(OVRInput.RawAxis1D.RIndexTrigger, OVRInput.Controller.RTouch)) >= 0.25f;

                bool grabbingWheelWithTouchingHand = steeringWheel != null &&
                    ((nearLeft && steeringWheel.IsLeftHandGrabbing) ||
                     (nearRight && steeringWheel.IsRightHandGrabbing));

                // Never fire accidental paddle or Park shifts from steering wheel grip or gas/brake triggers
                bool intent = !triggersPulled && (action == TriggerAction.TogglePark || !grabbingWheelWithTouchingHand);
                if (intent) ExecuteAction();
            }
            wasTouching = touching;
        }

        public void OnPointerClick(PointerEventData eventData) => ExecuteAction();

        public void ExecuteAction()
        {
            if (shifter == null || (Time.unscaledTime - lastTriggerTime) < cooldownSec) return;
            if (action == TriggerAction.TogglePark && carController != null && Mathf.Abs(carController.CurrentSpeedKmh) > 5f) return;
            lastTriggerTime = Time.unscaledTime;

            switch (action)
            {
                case TriggerAction.TogglePark:
                    if (shifter.IsParked) shifter.SelectNeutral();
                    else shifter.SelectPark();
                    break;
                case TriggerAction.PaddleDownshift:
                    shifter.PulsePaddleShift(-1);
                    break;
                case TriggerAction.PaddleUpshift:
                    shifter.PulsePaddleShift(+1);
                    break;
            }
        }
    }
}
