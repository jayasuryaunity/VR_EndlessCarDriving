using EndlessCarDriving.Core;
using UnityEngine;
using UnityEngine.XR;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Desktop (no headset) testing rig: keeps the camera at the seated driver eye, adds mouse look,
    /// starts a run from the keyboard and shows the key list. Real XR head tracking is left untouched.
    /// </summary>
    public class SeatedDriverEyeOffset : MonoBehaviour
    {
        [SerializeField] private Transform trackingSpace;
        // The rig root already sits at the driver's eye (tracking origin is EyeLevel), so no lift is needed.
        [SerializeField] private Vector3 desktopEyeOffset = Vector3.zero;

        private bool desktopLookApplied;

        private void Awake()
        {
            if (trackingSpace == null)
                trackingSpace = transform.Find("TrackingSpace");
            ApplyIfNoHmd();
        }

        private void Start() => ApplyIfNoHmd();

        private void Update()
        {
#if (UNITY_EDITOR || UNITY_STANDALONE) && ENABLE_INPUT_SYSTEM
            if (!XRSettings.isDeviceActive) ReadDesktopControls();
#endif
            ApplyIfNoHmd();
        }

        public void ResetDesktopLook()
        {
#if UNITY_EDITOR || UNITY_STANDALONE
            lookYaw = 0f;
            lookPitch = 0f;
#endif
            ApplyIfNoHmd();
        }

        private void ApplyIfNoHmd()
        {
            if (trackingSpace == null) return;
            if (!XRSettings.isDeviceActive)
            {
                trackingSpace.localPosition = desktopEyeOffset;
#if UNITY_EDITOR || UNITY_STANDALONE
                trackingSpace.localRotation = Quaternion.Euler(lookPitch, lookYaw + glanceYaw, 0f);
                desktopLookApplied = true;
#endif
                return;
            }

            if (trackingSpace.localPosition.sqrMagnitude > 0.0001f)
                trackingSpace.localPosition = Vector3.zero;
            if (desktopLookApplied)
            {
                trackingSpace.localRotation = Quaternion.identity;
                desktopLookApplied = false;
            }
        }

#if UNITY_EDITOR || UNITY_STANDALONE
        private const float MouseLookDegPerPixel = 0.14f;
        private const float GlanceYawDeg = 62f;
        private const float GlanceSpeedDeg = 420f;

        private const string HelpText =
            "WINDOWS TEST KEYS\n" +
            "Enter                start drive\n" +
            "W / Up             accelerate\n" +
            "S / Down         brake\n" +
            "A D / Left Right   steer\n" +
            "Shift / Space   nitro\n" +
            "T Drive   R Reverse   N Neutral   P Park\n" +
            "E / Q   gear up / down     1-9 manual gear\n" +
            "Right mouse drag   look around\n" +
            "Z / X (hold)   look left / right     C  centre view\n" +
            "B   hand on seat switches (standing car)\n" +
            "I K  J L   seat up / down, forward / back\n" +
            "Esc   pause\n" +
            "H   hide / show this list";

        private float lookYaw;
        private float lookPitch;
        private float glanceYaw;
        private bool showHelp = true;
        private bool helpHiddenForDrive;
        private GUIStyle helpStyle;

#if ENABLE_INPUT_SYSTEM
        private void ReadDesktopControls()
        {
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse != null && mouse.rightButton.isPressed)
            {
                Vector2 delta = mouse.delta.ReadValue();
                lookYaw = Mathf.Clamp(lookYaw + delta.x * MouseLookDegPerPixel, -170f, 170f);
                lookPitch = Mathf.Clamp(lookPitch - delta.y * MouseLookDegPerPixel, -80f, 80f);
            }

            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null) return;

            float glanceTarget = (kb.xKey.isPressed ? GlanceYawDeg : 0f) - (kb.zKey.isPressed ? GlanceYawDeg : 0f);
            glanceYaw = Mathf.MoveTowards(glanceYaw, glanceTarget, GlanceSpeedDeg * Time.unscaledDeltaTime);

            if (kb.cKey.wasPressedThisFrame) { lookYaw = 0f; lookPitch = 0f; }
            if (kb.hKey.wasPressedThisFrame) showHelp = !showHelp;

            var gm = EndlessGameManager.Instance;
            if (gm == null) return;
            if (!helpHiddenForDrive && gm.CurrentState == GameState.Playing)
            {
                helpHiddenForDrive = true;
                showHelp = false;
            }
            if (gm.CurrentState == GameState.Menu && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame))
                gm.StartDrive();
        }
#endif

        private void OnGUI()
        {
            if (!showHelp || XRSettings.isDeviceActive) return;
            float s = Mathf.Max(1f, Screen.height / 900f);
            if (helpStyle == null)
            {
                helpStyle = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft };
                helpStyle.normal.textColor = Color.white;
            }
            helpStyle.fontSize = Mathf.RoundToInt(13f * s);
            helpStyle.padding = new RectOffset(Mathf.RoundToInt(10f * s), Mathf.RoundToInt(10f * s), Mathf.RoundToInt(8f * s), Mathf.RoundToInt(8f * s));
            var content = new GUIContent(HelpText);
            Vector2 size = helpStyle.CalcSize(content);
            GUI.Box(new Rect(12f * s, 12f * s, size.x, size.y), content, helpStyle);
        }
#endif
    }
}
