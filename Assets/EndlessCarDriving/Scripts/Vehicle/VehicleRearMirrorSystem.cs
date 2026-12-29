using EndlessCarDriving.Core;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Creates and manages live VR-safe planar RenderTexture cameras for PlayerLexusCar's
    /// Center Rearview Mirror (Object_295), Left Side Wing Mirror (Object_244),
    /// and Right Side Wing Mirror (Object_338) so behind traffic is clearly visible in mirrors.
    /// </summary>
    public class VehicleRearMirrorSystem : MonoBehaviour
    {
        [Header("Mirror Glass Mesh Renderers")]
        [SerializeField] private MeshRenderer centerMirrorRenderer;
        [SerializeField] private MeshRenderer leftMirrorRenderer;
        [SerializeField] private MeshRenderer rightMirrorRenderer;

        [Header("Mirror Render Settings")]
        [SerializeField] private int centerWidth = 640;
        [SerializeField] private int centerHeight = 208;
        [SerializeField] private int sideWidth = 320;
        [SerializeField] private int sideHeight = 240;
        [SerializeField] private float mirrorFarClip = 72f;
        [SerializeField] private bool staggerSideMirrors = true;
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
        private static readonly int VRMipBoostId = Shader.PropertyToID("_VRRenderMipBoost");
        private static readonly int VRMirrorPassId = Shader.PropertyToID("_VRIsMirrorPass");

        private bool mirrorPassGlobalsActive;

        private Camera centerCam;
        private Camera leftCam;
        private Camera rightCam;
        private RenderTexture centerRt;
        private RenderTexture leftRt;
        private RenderTexture rightRt;
        private Material centerMat;
        private Material leftMat;
        private Material rightMat;
        private EndlessGameManager gm;
        private bool initialized;
        private bool initialSnapRendered;

        public Camera CenterMirrorCamera => centerCam;
        public Camera LeftMirrorCamera => leftCam;
        public Camera RightMirrorCamera => rightCam;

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
            if (cam == centerCam || cam == leftCam || cam == rightCam)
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
            initialSnapRendered = false;
            initialSnapFramesRemaining = 2;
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

            // Cull Layer 5 (UI), Layer 2 (Ignore Raycast), Layer 6 (PlayerCar), and Layer 9 (EnvMainOnly ahead/clutter)
            int cullingMask = ~((1 << 5) | (1 << 2) | (1 << 6) | (1 << 9));

            if (centerMirrorRenderer != null)
            {
                SetupSingleMirror(
                    "MirrorCam_Center",
                    centerMirrorRenderer,
                    mirrorShader,
                    new Vector3(0.0f, 1.44f, -2.92f),
                    Quaternion.Euler(2.4f, 180f, 0f),
                    34f,
                    centerWidth,
                    centerHeight,
                    cullingMask,
                    new Color(0.92f, 0.97f, 1.0f, 1.0f),
                    1.12f,
                    out centerCam,
                    out centerRt,
                    out centerMat);
            }

            if (leftMirrorRenderer != null)
            {
                SetupSingleMirror(
                    "MirrorCam_Left",
                    leftMirrorRenderer,
                    mirrorShader,
                    new Vector3(-1.32f, 1.18f, 0.16f),
                    Quaternion.Euler(1.8f, 188.5f, 0f),
                    44f,
                    sideWidth,
                    sideHeight,
                    cullingMask,
                    new Color(0.88f, 0.95f, 1.0f, 1.0f),
                    1.08f,
                    out leftCam,
                    out leftRt,
                    out leftMat);
            }

            if (rightMirrorRenderer != null)
            {
                SetupSingleMirror(
                    "MirrorCam_Right",
                    rightMirrorRenderer,
                    mirrorShader,
                    new Vector3(1.32f, 1.18f, 0.16f),
                    Quaternion.Euler(1.8f, 171.5f, 0f),
                    44f,
                    sideWidth,
                    sideHeight,
                    cullingMask,
                    new Color(0.88f, 0.95f, 1.0f, 1.0f),
                    1.08f,
                    out rightCam,
                    out rightRt,
                    out rightMat);
            }

            initialized = true;
        }

        private void SetupSingleMirror(
            string camName,
            MeshRenderer mr,
            Shader mirrorShader,
            Vector3 localPosCarSpace,
            Quaternion localRotCarSpace,
            float fov,
            int width,
            int height,
            int cullingMask,
            Color tint,
            float brightness,
            out Camera cam,
            out RenderTexture rt,
            out Material mat)
        {
            var camGo = new GameObject(camName);
            camGo.transform.SetParent(transform, false);
            camGo.transform.localPosition = localPosCarSpace;
            camGo.transform.localRotation = localRotCarSpace;

            cam = camGo.AddComponent<Camera>();
            cam.cameraType = CameraType.Game;
            cam.stereoTargetEye = StereoTargetEyeMask.None;
            cam.fieldOfView = fov;
            cam.nearClipPlane = 0.25f;
            cam.farClipPlane = mirrorFarClip;
            cam.cullingMask = cullingMask;
            cam.allowHDR = false;
            cam.allowMSAA = true;
            cam.depth = -5f;
            cam.enabled = true;

            var uac = cam.GetComponent<UniversalAdditionalCameraData>();
            if (uac == null) uac = camGo.AddComponent<UniversalAdditionalCameraData>();
            uac.renderShadows = false;
            uac.renderPostProcessing = false;
            uac.stopNaN = false;
            uac.antialiasing = AntialiasingMode.None;

            // 16-bit depth is ~30 cm coarse at the far end of the mirror view, which made road markings and trims flicker
            rt = new RenderTexture(width, height, 24, RenderTextureFormat.Default);
            rt.name = $"RT_{camName}";
            rt.filterMode = FilterMode.Bilinear;
            rt.wrapMode = TextureWrapMode.Clamp;
            rt.anisoLevel = 4;
            rt.antiAliasing = Application.platform == RuntimePlatform.Android ? 2 : 4; // 2x tile-memory MSAA on Quest at 1.5x keeps 72 FPS locked while clearing edge shimmer
            rt.Create();
            cam.targetTexture = rt;

            mat = new Material(mirrorShader);
            mat.name = $"RuntimeMat_{camName}";
            mat.SetTexture(MirrorTexId, rt);
            mat.SetColor(MirrorTintId, tint);
            mat.SetFloat(BrightnessId, brightness);
            mat.SetFloat(FlipXId, 1f);
            mat.SetFloat(FlipYId, 0f);

            BindNormalizedMirrorAxes(mr, mat);
            mr.sharedMaterial = mat;
        }

        private int initialSnapFramesRemaining = 2;

        private void Update()
        {
            if (!initialized) return;

            // Stagger initial snap 1 mirror per frame across first 3 frames to avoid startup GPU spike.
            bool isPlaying = gm != null && gm.CurrentState == GameState.Playing;
            if (!initialSnapRendered)
            {
                SetMirrorCamerasEnabled(initialSnapFramesRemaining == 2, initialSnapFramesRemaining == 1, initialSnapFramesRemaining == 0);
                if (initialSnapFramesRemaining > 0)
                    initialSnapFramesRemaining--;
                else
                    initialSnapRendered = true;
                return;
            }

            if (!isPlaying)
            {
                // Refresh Menu / GameOver mirrors gently every few frames so rear traffic stays live without idle GPU cost
                int mod = Time.frameCount & 7;
                SetMirrorCamerasEnabled(mod == 0, mod == 2, mod == 4);
                return;
            }

            if (!staggerSideMirrors)
            {
                SetMirrorCamerasEnabled(true, true, true);
                return;
            }

            // Render at most 1 mirror on even frames only (50% of frames spend 0 ms on mirrors; 18 Hz Center / 9 Hz Sides at 72 FPS in FULL, half in ECO)
            if ((Time.frameCount & 1) != 0)
            {
                SetMirrorCamerasEnabled(false, false, false);
                return;
            }
            bool full = GameSettings.Mirrors.Value == 1;
            int slot = (Time.frameCount >> 1) % (full ? 4 : 8);
            SetMirrorCamerasEnabled(slot == 0 || (full && slot == 2), slot == 1, slot == 3);
        }

        private void SetMirrorCamerasEnabled(bool centerOn, bool leftOn, bool rightOn)
        {
            if (centerCam != null && centerCam.enabled != centerOn) centerCam.enabled = centerOn;
            if (leftCam != null && leftCam.enabled != leftOn) leftCam.enabled = leftOn;
            if (rightCam != null && rightCam.enabled != rightOn) rightCam.enabled = rightOn;
        }

        public void RenderAllMirrorsOnce()
        {
            if (centerCam != null) centerCam.Render();
            if (leftCam != null) leftCam.Render();
            if (rightCam != null) rightCam.Render();
        }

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
            void Clean(ref Camera c, ref RenderTexture r, ref Material m)
            {
                if (c != null) { c.targetTexture = null; Destroy(c.gameObject); c = null; }
                if (r != null) { r.Release(); Destroy(r); r = null; }
                if (m != null) { Destroy(m); m = null; }
            }
            Clean(ref centerCam, ref centerRt, ref centerMat);
            Clean(ref leftCam, ref leftRt, ref leftMat);
            Clean(ref rightCam, ref rightRt, ref rightMat);
            initialized = false;
        }
    }
}
