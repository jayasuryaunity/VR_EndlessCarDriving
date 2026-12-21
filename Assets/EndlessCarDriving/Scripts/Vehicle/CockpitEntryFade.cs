using System.Collections;
using UnityEngine;
using EndlessCarDriving.Core;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Provides a comfortable 0.55s black stereo fade-in inside VR when transitioning from IntroLoading into the LC 500 cockpit.
    /// Does nothing if launched directly inside EndlessCarDriving in Editor.
    /// </summary>
    public class CockpitEntryFade : MonoBehaviour
    {
        [SerializeField] private float fadeInSeconds = 0.55f;
        [SerializeField] private Shader blackoutFadeShader;

        private void Start()
        {
            if (!VRIntroLoadingController.PendingTransitionFade)
                return;

            VRIntroLoadingController.PendingTransitionFade = false;
            StartCoroutine(FadeInRoutine());
        }

        private IEnumerator FadeInRoutine()
        {
            var rigCam = GetComponentInChildren<Camera>();
            var sh = blackoutFadeShader != null ? blackoutFadeShader : Shader.Find("EndlessCarDriving/URP_VRBlackoutFade");
            if (rigCam == null || sh == null)
                yield break;

            var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = "_TempCockpitFadeSphere";
            var col = sphere.GetComponent<Collider>();
            if (col != null) Destroy(col);

            sphere.transform.SetParent(rigCam.transform, false);
            sphere.transform.localPosition = Vector3.zero;
            sphere.transform.localScale = Vector3.one * 0.48f;

            var mr = sphere.GetComponent<MeshRenderer>();
            var mat = new Material(sh);
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;

            float t = 0f;
            while (t < fadeInSeconds)
            {
                t += Time.deltaTime;
                float a = 1.0f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / fadeInSeconds));
                mat.SetColor("_Color", new Color(0f, 0f, 0f, a));
                yield return null;
            }

            Destroy(mat);
            Destroy(sphere);
        }
    }
}
