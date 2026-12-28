using UnityEditor;
using UnityEngine;

// BaySpeed car base-colour maps (Resources/bayspeed_car_tex.jpg etc.): the
// original 4096x4096 Hunyuan textures. Unity's default maxTextureSize is 2048, which
// downscaled them and made the rear (seen closest, all race long) blurry on device, so
// keep the full 4K here. ASTC 4x4 via CompressedHQ on iOS, mipmaps + trilinear + 8x
// aniso for grazing angles.
public class CarTextureImport : AssetPostprocessor {
    public override uint GetVersion() => 11;

    void OnPreprocessTexture() {
        string p = assetPath.Replace('\\', '/');
        bool isMask = p.EndsWith("_paintmask.png");
        // HK taxi solid texture + decal atlas (lan 2026-12-29): 2K ASTC,
        // decal keeps alpha (door lettering) and clamps (plate variants
        // picked by u offset must not wrap/bleed)
        bool isHkTaxi = p.EndsWith("/Resources/hk_taxi_tex.jpg") || p.EndsWith("/Resources/hk_taxi_decal.png");
        bool isBrand = (p.Contains("/Resources/carrera_") || p.Contains("/Resources/huracan_") || p.Contains("/Resources/gt3_"))
            && (p.EndsWith("_tex.png") || p.EndsWith("_tex.jpg") || p.EndsWith("_emissive.png"));
        if (!isMask && !isBrand && !isHkTaxi && !p.EndsWith("/Resources/bayspeed_car_tex.jpg") && !p.EndsWith("/Resources/u8_car_tex.jpg") && !p.EndsWith("/Resources/gt100k_car_tex.jpg") && !p.EndsWith("/Resources/roadster_car_tex.jpg") && !p.EndsWith("/Resources/moto_car_tex.jpg") && !p.EndsWith("/Resources/henderson_tex.jpg") && !p.EndsWith("/Resources/ifc_tex.jpg")) return;
        var ti = (TextureImporter)assetImporter;
        ti.textureType = TextureImporterType.Default;
        ti.sRGBTexture = !isMask;   // paint masks are data, not colour
        ti.mipmapEnabled = true;
        ti.filterMode = FilterMode.Trilinear;
        ti.anisoLevel = 8;
        ti.maxTextureSize = (isMask || isHkTaxi) ? 2048 : isBrand ? 1024 : (p.EndsWith("/Resources/henderson_tex.jpg") || p.EndsWith("/Resources/ifc_tex.jpg")) ? 2048 : 4096;   // Henderson: 4K ASTC4x4+mips ~22 MB, 2K ~5.6 MB (lan 2026-12-25 memory)
        ti.textureCompression = TextureImporterCompression.CompressedHQ;
        if (isHkTaxi) {
            ti.alphaSource = p.EndsWith("_decal.png") ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            ti.wrapMode = TextureWrapMode.Clamp;
        }
    }
}
