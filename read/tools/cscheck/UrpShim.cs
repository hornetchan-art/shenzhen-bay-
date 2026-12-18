// compile-check shims for the URP / SRP Core package types used by the game (not in UnityEngine.Modules)
namespace UnityEngine.Rendering {
    public class VolumeComponent : ScriptableObject { }
    public class VolumeProfile : ScriptableObject { public T Add<T>(bool overrides = false) where T : VolumeComponent => default; }
    public class Volume : MonoBehaviour { public bool isGlobal; public float priority; public VolumeProfile sharedProfile; }
    public class VolumeParameter<T> { public T value; public void Override(T x) { } }
    public class ClampedFloatParameter : VolumeParameter<float> { }
    public class MinFloatParameter : VolumeParameter<float> { }
    public class FloatParameter : VolumeParameter<float> { }
    public class BoolParameter : VolumeParameter<bool> { }
    public class ClampedIntParameter : VolumeParameter<int> { }
}
namespace UnityEngine.Rendering.Universal {
    public enum TonemappingMode { None, Neutral, ACES }
    public enum AntialiasingMode { None, FastApproximateAntialiasing, SubpixelMorphologicalAntiAliasing, TemporalAntiAliasing }
    public class TonemappingModeParameter : VolumeParameter<TonemappingMode> { }
    public class Tonemapping : VolumeComponent { public TonemappingModeParameter mode; public BoolParameter detectPaperWhite; }
    public enum BloomDownscaleMode { Half, Quarter }
    public class DownscaleParameter : VolumeParameter<BloomDownscaleMode> { }
    public class Bloom : VolumeComponent { public MinFloatParameter threshold, intensity; public ClampedFloatParameter scatter; public DownscaleParameter downscale; public ClampedIntParameter maxIterations; }
    public class ColorAdjustments : VolumeComponent { public FloatParameter postExposure; public ClampedFloatParameter contrast, saturation; }
    public class UniversalAdditionalCameraData : MonoBehaviour { public bool renderPostProcessing; public AntialiasingMode antialiasing; public bool renderShadows; }
    public class UniversalRenderPipelineAsset : RenderPipelineAsset { public float renderScale, shadowDistance; public int msaaSampleCount, additionalLightsPerObjectLimit; public override RenderPipeline CreatePipeline() => null; }
    public static class CameraExtensions { public static UniversalAdditionalCameraData GetUniversalAdditionalCameraData(this Camera c) => null; }
}
