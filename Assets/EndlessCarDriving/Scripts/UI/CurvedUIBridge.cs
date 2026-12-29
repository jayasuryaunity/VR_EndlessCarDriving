using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Oculus.Interaction;

namespace EndlessCarDriving.UI
{
    /// <summary>
    /// Bridges an offscreen UI Canvas -> RenderTexture -> CurvedSpatialPanel shader
    /// and unifies Mouse, Meta XR Controller/Hand Ray, and Hand/Controller Poke onto offscreen UGUI.
    /// </summary>
    [ExecuteAlways]
    public class CurvedUIBridge : MonoBehaviour, IPointableElement
    {
        [SerializeField] private Camera uiCamera;
        [SerializeField] private Canvas uiCanvas;
        [SerializeField] private GraphicRaycaster raycaster;
        [SerializeField] private CurvedSpatialPanel curvedPanel;
        [SerializeField] private CurvedSpatialSurface spatialSurface;
        [SerializeField] private RenderTexture targetRT;
        [SerializeField] private Transform rayOrigin;

        private readonly SpatialPointerDispatcher dispatcher = new SpatialPointerDispatcher();
        private LineRenderer laserLine;
        private bool editRendered;
        private bool hasMetaRayInteractors;
        private float lastMouseActiveTime = -10f;
        private float nextScheduledRenderTime;
        private float activeInteractionUntil;
        private Vector2 prevMousePos;

        private static readonly List<CurvedUIBridge> ActiveBridges = new List<CurvedUIBridge>();

        public RenderTexture TargetRT => targetRT;
        /// <summary>Panels with a higher order lie in front: they keep the pointer from the panels they cover.</summary>
        public int Order { get; set; }
        public event Action<PointerEvent> WhenPointerEventRaised = delegate { };

        public void Initialize(Camera cam, Canvas canvas, GraphicRaycaster gr, CurvedSpatialPanel panel, RenderTexture rt, Transform vrPointer = null)
        {
            uiCamera = cam;
            uiCanvas = canvas;
            raycaster = gr;
            curvedPanel = panel;
            spatialSurface = GetComponent<CurvedSpatialSurface>();
            targetRT = rt;
            rayOrigin = vrPointer;
            editRendered = false;
            HideFromInputModule();
            RenderNow();
        }

        // The EventSystem's own input module would click the offscreen canvas at the mouse's screen pixel, on buttons that are
        // not under the mouse at all. Disabled, the raycaster is out of its reach, and the dispatcher here can still use it.
        private void HideFromInputModule()
        {
            if (Application.isPlaying && raycaster != null) raycaster.enabled = false;
        }

        public void RenderNow()
        {
            if (uiCamera == null || targetRT == null) return;
            if (!targetRT.IsCreated())
            {
                targetRT.filterMode = FilterMode.Trilinear;
                targetRT.anisoLevel = 4;
                targetRT.Create();
            }
            else if (targetRT.anisoLevel < 4)
            {
                targetRT.anisoLevel = 4;
            }
            uiCamera.allowHDR = false;
            uiCamera.allowMSAA = false;
            uiCamera.targetTexture = targetRT;
            uiCamera.Render();
            editRendered = true;
            nextScheduledRenderTime = Time.unscaledTime + 1.25f;
        }

        public void ProcessPointerEvent(PointerEvent evt)
        {
            activeInteractionUntil = Time.unscaledTime + 0.65f;
            if (!Application.isPlaying || targetRT == null)
            {
                WhenPointerEventRaised(evt);
                return;
            }

            if (spatialSurface == null) spatialSurface = GetComponent<CurvedSpatialSurface>();
            dispatcher.ProcessPointableEvent(evt, raycaster, worldPt =>
            {
                if (spatialSurface != null && spatialSurface.TryWorldPointToUV(worldPt, out Vector2 uv))
                    return (true, new Vector2(uv.x * targetRT.width, uv.y * targetRT.height));
                return (false, default);
            });

            WhenPointerEventRaised(evt);
        }

        private void Awake()
        {
            if (spatialSurface == null) spatialSurface = GetComponent<CurvedSpatialSurface>();
            if (Application.isPlaying && EventSystem.current == null)
                new GameObject("EventSystem", typeof(EventSystem));
        }

        private void Start()
        {
            if (Application.isPlaying)
                hasMetaRayInteractors = FindAnyObjectByType<RayInteractor>() != null;
        }

        private void OnEnable()
        {
            ActiveBridges.Add(this);
            HideFromInputModule();
            editRendered = false;
            nextScheduledRenderTime = 0f;
            activeInteractionUntil = Time.unscaledTime + 0.65f;
        }

        private void OnDisable()
        {
            ActiveBridges.Remove(this);
            dispatcher.ClearAll();
            if (laserLine != null) laserLine.enabled = false;
        }

        private void LateUpdate()
        {
            if (uiCamera == null || targetRT == null) return;

            if (!targetRT.IsCreated())
            {
                targetRT.Create();
                editRendered = false;
            }

            if (Application.isPlaying)
            {
                HandleDesktopAndFallbackPointers();
                bool interactive = Time.unscaledTime <= activeInteractionUntil || (Time.unscaledTime - lastMouseActiveTime) <= 0.4f;
                if (!editRendered || interactive || Time.unscaledTime >= nextScheduledRenderTime)
                    RenderNow();
            }
            else if (!editRendered)
            {
                Canvas.ForceUpdateCanvases();
                RenderNow();
            }
        }

        // Meta interactors already pick the nearest panel; the mouse and the fallback ray test every panel on their own
        private bool IsCovered(Ray ray)
        {
            foreach (var other in ActiveBridges)
                if (other.Order > Order && other.spatialSurface != null && other.spatialSurface.Raycast(ray, out _, 10f)) return true;
            return false;
        }

        private void HandleDesktopAndFallbackPointers()
        {
            if (curvedPanel == null || raycaster == null || EventSystem.current == null || targetRT == null)
                return;

            // Mouse interaction works cleanly alongside Meta Ray/Poke interactors
            ReadMouseState(out Vector2 mpos, out bool mMoved, out bool mDown, out bool mHeld, out bool mUp);
            if (mMoved || mDown || mHeld || mUp)
                lastMouseActiveTime = Time.unscaledTime;

            bool vrActive = dispatcher.HasAnyActivePointerExcept(SpatialPointerDispatcher.MousePointerId);
            bool mouseRecentlyUsed = (Time.unscaledTime - lastMouseActiveTime) <= 0.25f || mDown || mHeld || mUp;

            if (spatialSurface == null) spatialSurface = GetComponent<CurvedSpatialSurface>();

            if ((!vrActive || mouseRecentlyUsed) && Camera.main != null && spatialSurface != null)
            {
                Ray mouseRay = Camera.main.ScreenPointToRay(mpos);
                Vector2 uv = default;
                bool hitPanel = spatialSurface.Raycast(mouseRay, out Oculus.Interaction.Surfaces.SurfaceHit hit, 10f)
                    && !IsCovered(mouseRay) && spatialSurface.TryWorldPointToUV(hit.Point, out uv);
                Vector2 canvasPos = hitPanel
                    ? new Vector2(uv.x * targetRT.width, uv.y * targetRT.height)
                    : default;
                dispatcher.UpdatePointer(SpatialPointerDispatcher.MousePointerId, hitPanel, canvasPos, raycaster, mDown, mHeld, mUp);
            }
            else if (vrActive && !mouseRecentlyUsed)
            {
                dispatcher.CancelPointer(SpatialPointerDispatcher.MousePointerId);
            }

            // Legacy fallback ray ONLY when Meta ISDK RayInteractors are absent from scene
            if (!hasMetaRayInteractors && rayOrigin != null && spatialSurface != null && OVRInput.IsControllerConnected(OVRInput.Controller.RTouch))
            {
                Ray vrRay = new Ray(rayOrigin.position, rayOrigin.forward);
                Vector2 vrUv = default;
                bool hitVr = spatialSurface.Raycast(vrRay, out Oculus.Interaction.Surfaces.SurfaceHit vrHit, 10f)
                    && !IsCovered(vrRay) && spatialSurface.TryWorldPointToUV(vrHit.Point, out vrUv);
                UpdateVRLaser(hitVr, vrRay.origin, vrHit.Point);

                bool down = OVRInput.GetDown(OVRInput.Button.SecondaryIndexTrigger) || OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger);
                bool held = OVRInput.Get(OVRInput.Button.SecondaryIndexTrigger) || OVRInput.Get(OVRInput.Button.PrimaryIndexTrigger);
                bool up = OVRInput.GetUp(OVRInput.Button.SecondaryIndexTrigger) || OVRInput.GetUp(OVRInput.Button.PrimaryIndexTrigger);

                Vector2 canvasPos = hitVr
                    ? new Vector2(vrUv.x * targetRT.width, vrUv.y * targetRT.height)
                    : default;
                dispatcher.UpdatePointer(-998, hitVr, canvasPos, raycaster, down, held, up);
            }
            else if (laserLine != null)
            {
                laserLine.enabled = false;
            }
        }

        private void ReadMouseState(out Vector2 pos, out bool moved, out bool down, out bool held, out bool up)
        {
            pos = prevMousePos;
            down = false;
            held = false;
            up = false;

#if ENABLE_INPUT_SYSTEM
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse != null)
            {
                pos = mouse.position.ReadValue();
                down = mouse.leftButton.wasPressedThisFrame;
                held = mouse.leftButton.isPressed;
                up = mouse.leftButton.wasReleasedThisFrame;
            }
#else
            pos = Input.mousePosition;
            down = Input.GetMouseButtonDown(0);
            held = Input.GetMouseButton(0);
            up = Input.GetMouseButtonUp(0);
#endif
            moved = (pos - prevMousePos).sqrMagnitude > 0.25f;
            prevMousePos = pos;
        }

        private void UpdateVRLaser(bool show, Vector3 start, Vector3 end)
        {
            if (!show)
            {
                if (laserLine != null) laserLine.enabled = false;
                return;
            }

            if (laserLine == null)
            {
                var lineGo = new GameObject(name + "_VRLaser");
                lineGo.layer = gameObject.layer;
                lineGo.transform.SetParent(transform, false);
                laserLine = lineGo.AddComponent<LineRenderer>();
                laserLine.positionCount = 2;
                laserLine.startWidth = 0.003f;
                laserLine.endWidth = 0.0015f;
                laserLine.useWorldSpace = true;
                var laserMat = new Material(Shader.Find("Sprites/Default"));
                laserMat.renderQueue = 3055;
                laserLine.material = laserMat;
                laserLine.startColor = new Color(0.45f, 0.92f, 1f, 0.75f);
                laserLine.endColor = new Color(0.75f, 0.98f, 1f, 0.95f);
            }

            laserLine.enabled = true;
            laserLine.SetPosition(0, start);
            laserLine.SetPosition(1, end);
        }
    }
}
