using EndlessCarDriving.Core;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Live mirrors of PlayerLexusCar: center rearview mirror (Object_295), left (Object_244) and right (Object_338) wing mirror.
    /// One wide camera looks back from the windshield and every mirror shows its own part of that picture, so the scene
    /// behind the car is drawn once for all three.
    /// </summary>
    public class VehicleRearMirrorSystem : MonoBehaviour
    {
        [Header("Mirror Glass Mesh Renderers")]
        [SerializeField] private MeshRenderer centerMirrorRenderer;
        [SerializeField] private MeshRenderer leftMirrorRenderer;
        [SerializeField] private MeshRenderer rightMirrorRenderer;

        [Header("Mirror Render Settings")]
        [SerializeField] private int viewWidth = 576;
        [SerializeField] private int viewHeight = 256;
        [SerializeField] private float mirrorFarClip = 72f;
        [SerializeField] private Shader mirrorShaderAsset;

        private static readonly int MirrorTexId = Shader.PropertyToID("_MirrorTex");
        private static readonly int AxisUOSId = Shader.PropertyToID("_AxisUOS");
        private static readonly int OffsetUId = Shader.PropertyToID("_OffsetU");
        private static readonly int AxisVOSId = Shader.PropertyToID("_AxisVOS");
        private static readonly int OffsetVId = Shader.PropertyToID("_OffsetV");
        private static readonly int FlipXId = Shader.PropertyToID("_FlipX");
        private static readonly int FlipYId = Shader.PropertyToID("_FlipY");
        private static readonly int BrightnessId = Shader.PropertyToID("_Brightness");
        private static readonly int MirrorTintId = Shader.PropertyToID("_MirrorTint");
        private static readonly int MirrorCrackAmountId = Shader.PropertyToID("_CrackAmount");
        private static readonly int MirrorDataTexId = Shader.PropertyToID("_MirrorDataTex");
        private static readonly int MirrorNormTexId = Shader.PropertyToID("_MirrorNormTex");
        private static readonly int ViewRectId = Shader.PropertyToID("_ViewRect");
        private static readonly int VRMipBoostId = Shader.PropertyToID("_VRRenderMipBoost");
        private static readonly int VRMirrorPassId = Shader.PropertyToID("_VRIsMirrorPass");

        // Where the shared camera sits in the car. This far forward, a car in the next lane enters the wing mirrors at the
        // same place as it would with a camera on each mirror.
        private static readonly Vector3 ViewPosition = new Vector3(0f, 1.36f, 0.9f);
        private const float ViewPitch = 2f;
        private const float ViewNearClip = 1.5f;     // skips the driver's hands and the steering wheel, but never cuts into a car alongside
        private const float ViewHalfHeight = 0.42f;  // all view sizes are tangents, as seen from the shared camera

        // What a mirror shows: from its edge on the car's left side to the one on its right, and up and down from the middle
        private static readonly Vector3 CenterView = new Vector3(0.708f, -0.708f, 0.232f);
        private static readonly Vector3 LeftView = new Vector3(0.93f, -0.18f, 0.416f);
        private static readonly Vector3 RightView = new Vector3(0.18f, -0.93f, 0.416f);

        // 18 views a second at 72 FPS, or 9 in ECO and in the menus
        private const int FramesPerView = 4;
        private const int FramesPerViewEco = 8;

        private bool mirrorPassGlobalsActive;

        private Camera viewCam;
        private RenderTexture viewRt;
        private Material centerMat;
        private Material leftMat;
        private Material rightMat;
        private EndlessGameManager gm;
        private bool initialized;
        private int lastViewFrame = -1000;

        /// <summary>The camera of all mirrors. It is only enabled on the frames it draws.</summary>
        public Camera MirrorCamera => viewCam;

        private void Awake()
        {
            AutoLocateMirrors();
            SetupAllMirrors();
        }

        private void Start()
        {
            gm = EndlessGameManager.Instance;
            if (gm != null)
            {
                gm.OnTimeOfDayChanged += HandleTimeOfDayChanged;
                HandleTimeOfDayChanged(gm.TimeOfDay);
            }
        }

        private void OnEnable()
        {
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += HandleBeginCameraRendering;
            UnityEngine.Rendering.RenderPipelineManager.endCameraRendering += HandleEndCameraRendering;
        }

        private void OnDisable()
        {
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= HandleBeginCameraRendering;
            UnityEngine.Rendering.RenderPipelineManager.endCameraRendering -= HandleEndCameraRendering;
            RestoreMirrorPassGlobals();
        }

        private void HandleBeginCameraRendering(UnityEngine.Rendering.ScriptableRenderContext ctx, Camera cam)
        {
            if (cam == null) return;
            if (cam == viewCam)
            {
                Shader.SetGlobalFloat(VRMipBoostId, 0.95f);
                Shader.SetGlobalFloat(VRMirrorPassId, 1.0f);
                mirrorPassGlobalsActive = true;
            }
            else if (mirrorPassGlobalsActive)
            {
                RestoreMirrorPassGlobals();
            }
        }

        private void HandleEndCameraRendering(UnityEngine.Rendering.ScriptableRenderContext ctx, Camera cam)
        {
            if (mirrorPassGlobalsActive) RestoreMirrorPassGlobals();
        }

        private void RestoreMirrorPassGlobals()
        {
            mirrorPassGlobalsActive = false;
            Shader.SetGlobalFloat(VRMipBoostId, 0.0f);
            Shader.SetGlobalFloat(VRMirrorPassId, 0.0f);
        }

        private void OnDestroy()
        {
            RestoreMirrorPassGlobals();
            if (gm != null)
                gm.OnTimeOfDayChanged -= HandleTimeOfDayChanged;

            ReleaseMirrorResources();
        }

        private void AutoLocateMirrors()
        {
            if (centerMirrorRenderer != null && leftMirrorRenderer != null && rightMirrorRenderer != null) return;
            var mrs = GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < mrs.Length; i++)
            {
                var r = mrs[i];
                if (r.name == "Object_295" && centerMirrorRenderer == null) centerMirrorRenderer = r;
                else if (r.name == "Object_244" && leftMirrorRenderer == null) leftMirrorRenderer = r;
                else if (r.name == "Object_338" && rightMirrorRenderer == null) rightMirrorRenderer = r;
            }
        }

        /// <summary>The car model was mirrored, so the left and right mirror glass changed places.</summary>
        public void SwapSides()
        {
            if (!initialized) return;
            ReleaseMirrorResources();
            (leftMirrorRenderer, rightMirrorRenderer) = (rightMirrorRenderer, leftMirrorRenderer);
            SetupAllMirrors();
            lastViewFrame = -1000;
            if (gm != null) HandleTimeOfDayChanged(gm.TimeOfDay);
        }

        private void SetupAllMirrors()
        {
            if (initialized) return;
            Shader mirrorShader = mirrorShaderAsset != null ? mirrorShaderAsset : Shader.Find("EndlessCarDriving/URP_VehicleMirror");
            if (mirrorShader == null)
            {
                Debug.LogWarning("[VehicleRearMirrorSystem] Missing EndlessCarDriving/URP_VehicleMirror shader.");
                return;
            }

            CreateViewCamera();
            centerMat = SetupMirror("Center", centerMirrorRenderer, mirrorShader, CenterView, new Color(0.92f, 0.97f, 1.0f, 1.0f), 1.12f);
            leftMat = SetupMirror("Left", leftMirrorRenderer, mirrorShader, LeftView, new Color(0.88f, 0.95f, 1.0f, 1.0f), 1.08f);
            rightMat = SetupMirror("Right", rightMirrorRenderer, mirrorShader, RightView, new Color(0.88f, 0.95f, 1.0f, 1.0f), 1.08f);
            initialized = true;
        }

        private void CreateViewCamera()
        {
            var camGo = new GameObject("MirrorCam_Shared");
            camGo.transform.SetParent(transform, false);
            camGo.transform.localPosition = ViewPosition;
            camGo.transform.localRotation = Quaternion.Euler(ViewPitch, 180f, 0f);

            viewCam = camGo.AddComponent<Camera>();
            viewCam.cameraType = CameraType.Game;
            viewCam.stereoTargetEye = StereoTargetEyeMask.None;
            viewCam.fieldOfView = 2f * Mathf.Atan(ViewHalfHeight) * Mathf.Rad2Deg;
            viewCam.nearClipPlane = ViewNearClip;
            viewCam.farClipPlane = mirrorFarClip + ViewPosition.z;
            // Not in mirrors: layer 5 (UI), 2 (Ignore Raycast), 6 (player car) and 9 (things only the driver sees)
            viewCam.cullingMask = ~((1 << 5) | (1 << 2) | (1 << 6) | (1 << 9));
            viewCam.allowHDR = false;
            viewCam.allowMSAA = true;
            viewCam.depth = -5f;
            viewCam.enabled = false;

            var uac = viewCam.GetComponent<UniversalAdditionalCameraData>();
            if (uac == null) uac = camGo.AddComponent<UniversalAdditionalCameraData>();
            uac.renderShadows = false;
            uac.renderPostProcessing = false;
            uac.stopNaN = false;
            uac.antialiasing = AntialiasingMode.None;

            // 16-bit depth is ~30 cm coarse at the far end of the mirror view, which made road markings and trims flicker
            viewRt = new RenderTexture(viewWidth, viewHeight, 24, RenderTextureFormat.Default)
            {
                name = "RT_MirrorCam_Shared",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                anisoLevel = 4,
                antiAliasing = Application.platform == RuntimePlatform.Android ? 2 : 4
            };
            viewRt.Create();
            viewCam.targetTexture = viewRt;
        }

        private Material SetupMirror(string side, MeshRenderer mr, Shader mirrorShader, Vector3 view, Color tint, float brightness)
        {
            if (mr == null) return null;
            var mat = new Material(mirrorShader) { name = "RuntimeMat_MirrorCam_" + side };
            mat.SetTexture(MirrorTexId, viewRt);
            mat.SetColor(MirrorTintId, tint);
            mat.SetFloat(BrightnessId, brightness);
            // The camera looks back, so the car's left side is on the right of its picture
            mat.SetFloat(FlipXId, 1f);
            mat.SetFloat(FlipYId, 0f);
            float halfWidth = ViewHalfHeight * viewWidth / viewHeight;
            mat.SetVector(ViewRectId, new Vector4(
                0.5f + 0.5f * view.y / halfWidth, 0.5f - 0.5f * view.z / ViewHalfHeight,
                0.5f * (view.x - view.y) / halfWidth, view.z / ViewHalfHeight));

            BindNormalizedMirrorAxes(mr, mat);
            mr.sharedMaterial = mat;
            return mat;
        }

        private void Update()
        {
            if (!initialized) return;

            bool full = gm != null && gm.CurrentState == GameState.Playing && GameSettings.Mirrors.Value == 1;
            int wait = Time.frameCount - lastViewFrame;
            // Nobody looks at a mirror (head turned away): nothing to draw. The first look back brings a new view at once.
            bool seen = IsSeen(centerMirrorRenderer) || IsSeen(leftMirrorRenderer) || IsSeen(rightMirrorRenderer) || wait >= 1000;
            bool draw = seen && wait >= (full ? FramesPerView : FramesPerViewEco);
            if (draw) lastViewFrame = Time.frameCount;
            if (viewCam.enabled != draw) viewCam.enabled = draw;
        }

        private static bool IsSeen(Renderer r) => r != null && r.isVisible;

        private void BindNormalizedMirrorAxes(MeshRenderer mr, Material mat)
        {
            var mf = mr.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return;
            Mesh mesh = mf.sharedMesh;
            if (!mesh.isReadable)
            {
                // The Editor can still read such meshes, so this only breaks in builds: every pixel samples one texel.
                Debug.LogError($"[VehicleRearMirrorSystem] '{mesh.name}' needs Read/Write enabled in its model import settings; the mirror will show a flat colour.");
                return;
            }
            Vector3[] verts = mesh.vertices;
            Vector3[] norms = mesh.normals;
            if (verts == null || verts.Length == 0) return;

            Vector3 avgNormCar = Vector3.zero;
            for (int i = 0; i < norms.Length; i++)
                avgNormCar += transform.InverseTransformDirection(mr.transform.TransformDirection(norms[i]));
            if (avgNormCar.sqrMagnitude < 1e-6f) avgNormCar = Vector3.back;
            avgNormCar.Normalize();

            Vector3 mRightCar = Vector3.Cross(Vector3.up, avgNormCar).normalized;
            if (Vector3.Dot(mRightCar, Vector3.right) < 0f) mRightCar = -mRightCar;
            Vector3 mUpCar = Vector3.Cross(avgNormCar, mRightCar).normalized;
            if (Vector3.Dot(mUpCar, Vector3.up) < 0f) mUpCar = -mUpCar;

            float minU = float.MaxValue, maxU = float.MinValue;
            float minV = float.MaxValue, maxV = float.MinValue;
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 carPt = transform.InverseTransformPoint(mr.transform.TransformPoint(verts[i]));
                float u = Vector3.Dot(carPt, mRightCar);
                float v = Vector3.Dot(carPt, mUpCar);
                if (u < minU) minU = u; if (u > maxU) maxU = u;
                if (v < minV) minV = v; if (v > maxV) maxV = v;
            }

            float spanU = Mathf.Max(0.01f, maxU - minU);
            float spanV = Mathf.Max(0.01f, maxV - minV);

            // Compute exact affine object-space -> [0..1] car-mirror plane projection invariant to arbitrary FBX scale/rotation
            Vector3 c0 = transform.InverseTransformPoint(mr.transform.TransformPoint(Vector3.zero));
            Vector3 dX = transform.InverseTransformPoint(mr.transform.TransformPoint(Vector3.right)) - c0;
            Vector3 dY = transform.InverseTransformPoint(mr.transform.TransformPoint(Vector3.up)) - c0;
            Vector3 dZ = transform.InverseTransformPoint(mr.transform.TransformPoint(Vector3.forward)) - c0;

            Vector4 axisUOS = new Vector4(
                Vector3.Dot(dX, mRightCar) / spanU,
                Vector3.Dot(dY, mRightCar) / spanU,
                Vector3.Dot(dZ, mRightCar) / spanU,
                0f);
            float offsetU = (Vector3.Dot(c0, mRightCar) - minU) / spanU;

            Vector4 axisVOS = new Vector4(
                Vector3.Dot(dX, mUpCar) / spanV,
                Vector3.Dot(dY, mUpCar) / spanV,
                Vector3.Dot(dZ, mUpCar) / spanV,
                0f);
            float offsetV = (Vector3.Dot(c0, mUpCar) - minV) / spanV;

            mat.SetVector(AxisUOSId, axisUOS);
            mat.SetFloat(OffsetUId, offsetU);
            mat.SetVector(AxisVOSId, axisVOS);
            mat.SetFloat(OffsetVId, offsetV);
        }

        private void HandleTimeOfDayChanged(TimeOfDayMode tod)
        {
            float exp = tod == TimeOfDayMode.Night ? 1.28f : (tod == TimeOfDayMode.Sunset ? 1.15f : 1.08f);
            Color tint = tod == TimeOfDayMode.Night
                ? new Color(0.84f, 0.92f, 1.0f, 1f)
                : new Color(0.92f, 0.97f, 1.0f, 1f);

            Material[] mats = { centerMat, leftMat, rightMat };
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null) continue;
                mats[i].SetFloat(BrightnessId, exp);
                mats[i].SetColor(MirrorTintId, tint);
            }
        }

        public void SetMirrorCrackTextures(Texture dataTex, Texture normTex)
        {
            Material[] mats = {
                centerMat, leftMat, rightMat,
                centerMirrorRenderer != null ? centerMirrorRenderer.sharedMaterial : null,
                leftMirrorRenderer != null ? leftMirrorRenderer.sharedMaterial : null,
                rightMirrorRenderer != null ? rightMirrorRenderer.sharedMaterial : null
            };
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null) continue;
                if (dataTex != null && mats[i].HasProperty(MirrorDataTexId)) mats[i].SetTexture(MirrorDataTexId, dataTex);
                if (normTex != null && mats[i].HasProperty(MirrorNormTexId)) mats[i].SetTexture(MirrorNormTexId, normTex);
            }
        }

        public void SetMirrorCrackAmount(float crack01)
        {
            float c = Mathf.Clamp01(crack01);
            ApplyCrackFloat(centerMat, centerMirrorRenderer, c);
            ApplyCrackFloat(leftMat, leftMirrorRenderer, c * 0.85f);
            ApplyCrackFloat(rightMat, rightMirrorRenderer, c * 0.85f);
        }

        private static void ApplyCrackFloat(Material mat, MeshRenderer mr, float val)
        {
            if (mat != null) mat.SetFloat(MirrorCrackAmountId, val);
            if (mr != null && mr.sharedMaterial != null && mr.sharedMaterial != mat && mr.sharedMaterial.HasProperty(MirrorCrackAmountId))
                mr.sharedMaterial.SetFloat(MirrorCrackAmountId, val);
        }

        private void ReleaseMirrorResources()
        {
            if (viewCam != null) { viewCam.targetTexture = null; Destroy(viewCam.gameObject); viewCam = null; }
            if (viewRt != null) { viewRt.Release(); Destroy(viewRt); viewRt = null; }
            foreach (Material m in new[] { centerMat, leftMat, rightMat })
                if (m != null) Destroy(m);
            centerMat = leftMat = rightMat = null;
            initialized = false;
        }
    }
}
