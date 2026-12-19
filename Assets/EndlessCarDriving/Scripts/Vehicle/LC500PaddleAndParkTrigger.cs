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
        private float lastTriggerTime = -10f;
        private bool wasTouching;

        public void Configure(VRGearShifter targetShifter, TriggerAction triggerAction, float radius = 0.045f)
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
        }

        private void Update()
        {
            if (shifter == null) return;
            float rSq = touchRadius * touchRadius;
            bool nearLeft = leftHand != null && (leftHand.position - transform.position).sqrMagnitude <= rSq;
            bool nearRight = rightHand != null && (rightHand.position - transform.position).sqrMagnitude <= rSq;
            bool touching = nearLeft || nearRight;

            if (touching && !wasTouching && (Time.unscaledTime - lastTriggerTime) >= cooldownSec)
            {
                // Require deliberate poke (either trigger/pinch pressed or direct proximity tap on button/paddle)
                bool intent = OVRInput.Get(OVRInput.Button.PrimaryIndexTrigger) ||
                              OVRInput.Get(OVRInput.Button.SecondaryIndexTrigger) ||
                              OVRInput.Get(OVRInput.Button.PrimaryHandTrigger) ||
                              OVRInput.Get(OVRInput.Button.SecondaryHandTrigger) ||
                              action != TriggerAction.TogglePark;
                if (intent) ExecuteAction();
            }
            wasTouching = touching;
        }

        public void OnPointerClick(PointerEventData eventData) => ExecuteAction();

        public void ExecuteAction()
        {
            if (shifter == null || (Time.unscaledTime - lastTriggerTime) < cooldownSec) return;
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
