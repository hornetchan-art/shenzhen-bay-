using UnityEditor;
using UnityEngine;

// BaySpeed car base-colour maps (Resources/bayspeed_car_tex.jpg, gt_car_tex.jpg): the
// original 4096x4096 Hunyuan textures. Unity's default maxTextureSize is 2048, which
// downscaled them and made the rear (seen closest, all race long) blurry on device, so
// keep the full 4K here. ASTC 4x4 via CompressedHQ on iOS, mipmaps + trilinear + 8x
// aniso for grazing angles.
public class CarTextureImport : AssetPostprocessor {
    public override uint GetVersion() => 6;

    void OnPreprocessTexture() {
        string p = assetPath.Replace('\\', '/');
        bool isMask = p.EndsWith("_paintmask.png");
        if (!isMask && !p.EndsWith("/Resources/bayspeed_car_tex.jpg") && !p.EndsWith("/Resources/gt_car_tex.jpg") && !p.EndsWith("/Resources/u8_car_tex.jpg") && !p.EndsWith("/Resources/gt100k_car_tex.jpg") && !p.EndsWith("/Resources/roadster_car_tex.jpg") && !p.EndsWith("/Resources/moto_car_tex.jpg") && !p.EndsWith("/Resources/u9xrace_car_tex.jpg")) return;
        var ti = (TextureImporter)assetImporter;
        ti.textureType = TextureImporterType.Default;
        ti.sRGBTexture = !isMask;   // paint masks are data, not colour
        ti.mipmapEnabled = true;
        ti.filterMode = FilterMode.Trilinear;
        ti.anisoLevel = 8;
        ti.maxTextureSize = isMask ? 2048 : 4096;
        ti.textureCompression = TextureImporterCompression.CompressedHQ;
    }
}
