using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.Video;
using TMPro;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace EndlessCarDriving.Core
{
    /// <summary>
    /// Orchestrates the VR Dark-Mode Intro Loading Scene:
    /// prepares and streams the dark-feathered intro video onto a spatial projection & glossy VR platform reflection,
    /// asynchronously preloads EndlessCarDriving in the background, and fades seamlessly into the LC 500 cockpit.
    /// </summary>
    public class VRIntroLoadingController : MonoBehaviour
    {
        public static bool PendingTransitionFade { get; set; }

        [Header("Scene Transition")]
        [SerializeField] private string targetSceneName = "EndlessCarDriving";
        [SerializeField] private float minPlaybackBeforeSkip = 1.6f;
        [SerializeField] private float fadeInDuration = 0.45f;
        [SerializeField] private float fadeOutDuration = 0.55f;
        [SerializeField] private float videoFailTimeout = 15.0f;

        [Header("Dark-Mode Spatial Video Stage")]
        [SerializeField] private VideoPlayer videoPlayer;
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private Renderer screenRenderer;
        [SerializeField] private Renderer reflectionRenderer;
        [SerializeField] private Renderer platformRenderer;
        [SerializeField] private Renderer fadeSphereRenderer;

        [Header("Platform Loading Telemetry")]
        [SerializeField] private Image progressBarFill;
        [SerializeField] private TMP_Text statusText;
        [SerializeField] private TMP_Text percentText;
        [SerializeField] private TMP_Text skipHintText;

        private RenderTexture videoRt;
        private Material fadeMat;
        private Material platformMat;
        private Material screenMat;
        private Material reflectionMat;
        private AsyncOperation preloadOp;

        private bool videoReady;
        private bool videoEnded;
        private bool transitioningOut;
        private float elapsedTime;
        private float smoothLoadProgress;

        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int PulseId = Shader.PropertyToID("_Pulse");
        private static readonly int MasterAlphaId = Shader.PropertyToID("_MasterAlpha");

        public void Configure(
            VideoPlayer vp,
            AudioSource aud,
            Renderer screen,
            Renderer reflection,
            Renderer platform,
            Renderer fadeSphere,
            Image progFill,
            TMP_Text status,
            TMP_Text pct,
            TMP_Text hint,
            string nextScene = "EndlessCarDriving")
        {
            videoPlayer = vp;
            audioSource = aud;
            screenRenderer = screen;
            reflectionRenderer = reflection;
            platformRenderer = platform;
            fadeSphereRenderer = fadeSphere;
            progressBarFill = progFill;
            statusText = status;
            percentText = pct;
            skipHintText = hint;
            targetSceneName = nextScene;
        }

        private void Awake()
        {
            Application.runInBackground = true;
            PendingTransitionFade = false;
            CreateAndBindRenderTexture();

            if (fadeSphereRenderer != null)
            {
                fadeMat = fadeSphereRenderer.material;
                fadeSphereRenderer.gameObject.SetActive(true);
                SetFadeAlpha(1.0f);
            }

            if (platformRenderer != null)
                platformMat = platformRenderer.material;
        }

        private void Start()
        {
            StartCoroutine(RunIntroSequence());
        }

        private void CreateAndBindRenderTexture()
        {
            if (videoRt == null)
            {
                videoRt = new RenderTexture(1280, 720, 0, RenderTextureFormat.ARGB32)
                {
                    name = "RT_VRIntroVideo",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                videoRt.Create();
            }

            if (screenRenderer != null)
            {
                screenMat = screenRenderer.material;
                screenMat.SetTexture(MainTexId, videoRt);
                screenMat.SetFloat(MasterAlphaId, 0.0f);
            }

            if (reflectionRenderer != null)
            {
                reflectionMat = reflectionRenderer.material;
                reflectionMat.SetTexture(MainTexId, videoRt);
                reflectionMat.SetFloat(MasterAlphaId, 0.0f);
            }

            if (videoPlayer != null)
            {
                videoPlayer.renderMode = VideoRenderMode.RenderTexture;
                videoPlayer.targetTexture = videoRt;
                videoPlayer.isLooping = false;
                videoPlayer.waitForFirstFrame = true;
                videoPlayer.prepareCompleted += OnVideoPrepared;
                videoPlayer.loopPointReached += OnVideoCompleted;
                videoPlayer.errorReceived += OnVideoError;

                if (audioSource != null)
                {
                    videoPlayer.audioOutputMode = VideoAudioOutputMode.AudioSource;
                    videoPlayer.EnableAudioTrack(0, true);
                    videoPlayer.SetTargetAudioSource(0, audioSource);
                }
            }
        }

        private void OnVideoPrepared(VideoPlayer vp)
        {
            videoReady = true;
        }

        private void OnVideoCompleted(VideoPlayer vp)
        {
            videoEnded = true;
        }

        private void OnVideoError(VideoPlayer vp, string message)
        {
            Debug.LogWarning($"[VRIntroLoadingController] Video warning: {message}");
            videoEnded = true;
        }

        private IEnumerator RunIntroSequence()
        {
            Application.backgroundLoadingPriority = ThreadPriority.Low;

            if (videoPlayer != null)
                videoPlayer.Prepare();

            float prepWait = 0f;
            while (!videoReady && prepWait < 2.5f)
            {
                prepWait += Time.deltaTime;
                UpdateVisuals();
                yield return null;
            }

            if (videoPlayer != null && videoReady)
                videoPlayer.Play();

            // Smooth VR dark-mode stage fade-in FIRST so video & audio start silky smooth before heavy async scene preload begins
            float t = 0f;
            while (t < fadeInDuration)
            {
                t += Time.deltaTime;
                float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / fadeInDuration));
                SetFadeAlpha(1.0f - u);
                SetVideoStageAlpha(u);
                if (audioSource != null) audioSource.volume = u * 0.85f;
                UpdateVisuals();
                yield return null;
            }

            SetFadeAlpha(0f);
            SetVideoStageAlpha(1f);

            // Brief 0.25s settle so video stream & floor reflection establish smoothly, then stream EndlessCarDriving in background
            yield return new WaitForSeconds(0.25f);

            if (!string.IsNullOrEmpty(targetSceneName) && Application.CanStreamedLevelBeLoaded(targetSceneName))
            {
                preloadOp = SceneManager.LoadSceneAsync(targetSceneName);
                if (preloadOp != null)
                    preloadOp.allowSceneActivation = false;
            }

            // Wait while video plays cleanly onto dark platform and background load reaches 0.9f
            while (!transitioningOut)
            {
                elapsedTime += Time.deltaTime;
                UpdateVisuals();

                bool sceneReady = preloadOp == null || preloadOp.progress >= 0.895f;
                bool videoNearEnd = videoEnded || (videoPlayer != null && videoPlayer.length > 1.0 && videoPlayer.time >= videoPlayer.length - 0.35);
                bool timedOut = elapsedTime >= videoFailTimeout;
                bool userSkipped = sceneReady && elapsedTime >= minPlaybackBeforeSkip && IsSkipPressed();

                if ((sceneReady && (videoNearEnd || timedOut)) || userSkipped)
                {
                    transitioningOut = true;
                    break;
                }

                yield return null;
            }

            // Smooth fade into darkness before activating LC 500 cockpit scene
            PendingTransitionFade = true;
            float startVol = audioSource != null ? audioSource.volume : 0f;
            float ft = 0f;
            while (ft < fadeOutDuration)
            {
                ft += Time.deltaTime;
                float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(ft / fadeOutDuration));
                SetFadeAlpha(k);
                SetVideoStageAlpha(1.0f - k * 0.65f);
                if (audioSource != null) audioSource.volume = Mathf.Lerp(startVol, 0f, k);
                UpdateVisuals();
                yield return null;
            }

            SetFadeAlpha(1f);
            if (videoPlayer != null) videoPlayer.Stop();

            if (preloadOp != null)
            {
                Application.backgroundLoadingPriority = ThreadPriority.High;
                preloadOp.allowSceneActivation = true;
                while (!preloadOp.isDone)
                    yield return null;
            }
            else if (!string.IsNullOrEmpty(targetSceneName) && Application.CanStreamedLevelBeLoaded(targetSceneName))
            {
                SceneManager.LoadScene(targetSceneName);
            }
        }

        private void UpdateVisuals()
        {
            if (platformMat != null)
                platformMat.SetFloat(PulseId, Time.time);

            float rawLoad = preloadOp != null ? Mathf.Clamp01(preloadOp.progress / 0.9f) : 1.0f;
            float minVisualPace = Mathf.Clamp01((elapsedTime + 0.15f) / 3.2f);
            float targetProgress = rawLoad >= 0.99f ? Mathf.Max(0.92f, minVisualPace) : rawLoad * 0.92f;
            if (transitioningOut || (rawLoad >= 0.99f && elapsedTime >= 3.2f))
                targetProgress = 1.0f;

            smoothLoadProgress = Mathf.Lerp(smoothLoadProgress, targetProgress, Time.deltaTime * 5.0f);

            if (progressBarFill != null)
                progressBarFill.fillAmount = Mathf.Clamp01(smoothLoadProgress);

            if (percentText != null)
                percentText.text = $"{Mathf.RoundToInt(smoothLoadProgress * 100f)}%";

            bool ready = preloadOp == null || preloadOp.progress >= 0.895f;
            if (statusText != null)
            {
                statusText.text = ready
                    ? "HORIZON TELEMETRY READY"
                    : "STREAMING VR HIGHWAY & LC 500 COCKPIT";
            }

            if (skipHintText != null)
            {
                bool showHint = ready && elapsedTime >= minPlaybackBeforeSkip && !transitioningOut;
                skipHintText.gameObject.SetActive(showHint);
            }
        }

        private bool IsSkipPressed()
        {
            if (OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch) ||
                OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.LTouch) ||
                OVRInput.GetDown(OVRInput.Button.One, OVRInput.Controller.RTouch) ||
                OVRInput.GetDown(OVRInput.Button.One, OVRInput.Controller.LTouch))
                return true;

#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null &&
                (Keyboard.current.spaceKey.wasPressedThisFrame ||
                 Keyboard.current.enterKey.wasPressedThisFrame ||
                 Keyboard.current.escapeKey.wasPressedThisFrame))
                return true;

            if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
                return true;
#endif
            return false;
        }

        private void SetFadeAlpha(float a)
        {
            if (fadeMat != null)
                fadeMat.SetColor(ColorId, new Color(0f, 0f, 0f, Mathf.Clamp01(a)));
        }

        private void SetVideoStageAlpha(float a)
        {
            float clamped = Mathf.Clamp01(a);
            if (screenMat != null) screenMat.SetFloat(MasterAlphaId, clamped);
            if (reflectionMat != null) reflectionMat.SetFloat(MasterAlphaId, clamped);
        }

        private void OnDestroy()
        {
            if (videoPlayer != null)
            {
                videoPlayer.prepareCompleted -= OnVideoPrepared;
                videoPlayer.loopPointReached -= OnVideoCompleted;
                videoPlayer.errorReceived -= OnVideoError;
            }
            if (videoRt != null)
            {
                videoRt.Release();
                Destroy(videoRt);
                videoRt = null;
            }
            if (fadeMat != null) Destroy(fadeMat);
            if (platformMat != null) Destroy(platformMat);
            if (screenMat != null) Destroy(screenMat);
            if (reflectionMat != null) Destroy(reflectionMat);
        }
    }
}
