using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_RENDER_PIPELINE_UNIVERSAL
using UnityEngine.Rendering.Universal;
#endif

// Soft distance blur: the farther the camera is zoomed out, the more the far parts of the
// world are softened (like a distant-horizon haze). Nothing is hidden, and when you are zoomed
// in the effect switches itself off, so it costs nothing there.
//   URP:      drives URP's own Depth of Field (Gaussian mode) through a global Volume it creates.
//   Built-in: uses the CityscapeDistanceBlur shader.
// CityCamera adds this automatically and sets `focus` every frame.
[RequireComponent(typeof(Camera))]
public class DistanceBlur : MonoBehaviour
{
    public float focus = 1000f;          // distance from the camera that stays sharp (set by CityCamera)
    public float zoomStart = 300f;       // blur starts fading in at this camera distance...
    public float zoomFull = 1400f;       // ...and is at full strength here

    [Header("URP")]
    [Range(0.1f, 1.5f)] public float urpMaxRadius = 1.5f; // 1.5 is the most URP's Gaussian blur allows
    public float startFactor = 0.9f;     // blur begins at focus * this
    public float endFactor = 2.5f;       // full blur at focus * this

    [Header("Built-in pipeline")]
    public float maxBlurPixels = 5f;
    [Range(0f, 1f)] public float baseSoftness = 0.3f;

    float Zoom() { return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(zoomStart, zoomFull, focus)); }

#if UNITY_RENDER_PIPELINE_UNIVERSAL
    Volume volume;
    VolumeProfile profile;
    DepthOfField dof;

    void OnEnable()
    {
        GetComponent<Camera>().GetUniversalAdditionalCameraData().renderPostProcessing = true;

        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.hideFlags = HideFlags.HideAndDontSave;
        dof = profile.Add<DepthOfField>(true);
        dof.mode.Override(DepthOfFieldMode.Gaussian);
        dof.gaussianMaxRadius.Override(urpMaxRadius);
        dof.highQualitySampling.Override(false);

        var go = new GameObject("Distance Blur Volume");
        go.hideFlags = HideFlags.HideAndDontSave;
        volume = go.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 100f;
        volume.sharedProfile = profile;
        volume.weight = 0f;
    }

    void OnDisable()
    {
        if (volume != null) DestroyImmediate(volume.gameObject);
        if (profile != null) DestroyImmediate(profile);
    }

    void LateUpdate()
    {
        if (volume == null || dof == null)
            return;
        float zoom = Zoom();
        volume.enabled = zoom > 0.01f;
        volume.weight = zoom;
        dof.gaussianStart.Override(focus * startFactor);
        dof.gaussianEnd.Override(focus * endFactor);
        dof.gaussianMaxRadius.Override(urpMaxRadius);
    }
#else
    Material material;
    static readonly int Params = Shader.PropertyToID("_BlurParams");

    void OnEnable()
    {
        GetComponent<Camera>().depthTextureMode |= DepthTextureMode.Depth;
        var shader = Resources.Load<Shader>("CityscapeDistanceBlur");
        if (shader != null && shader.isSupported)
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
    }

    void OnDisable()
    {
        if (material != null)
            DestroyImmediate(material);
    }

    void OnRenderImage(RenderTexture src, RenderTexture dst)
    {
        float zoom = Zoom();
        if (material == null || zoom <= 0.01f || GraphicsSettings.currentRenderPipeline != null)
        {
            Graphics.Blit(src, dst);
            return;
        }
        float screenScale = Screen.height / 1080f;
        material.SetVector(Params, new Vector4(focus * 1.3f, focus * 3f, maxBlurPixels * zoom * screenScale, baseSoftness));
        Graphics.Blit(src, dst, material);
    }
#endif
}
