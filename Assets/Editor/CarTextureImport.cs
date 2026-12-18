using UnityEditor;
using UnityEngine;

// BaySpeed car base-colour map (Resources/bayspeed_car_tex.jpg): the original 4096x4096
// Hunyuan texture. Unity's default maxTextureSize is 2048, which downscaled it and made
// the rear (seen closest, all race long) blurry on device, so keep the full 4K here.
// ASTC 4x4 via CompressedHQ on iOS, mipmaps + trilinear + 8x aniso for grazing angles.
public class CarTextureImport : AssetPostprocessor {
    public override uint GetVersion() => 1;

    void OnPreprocessTexture() {
        if (!assetPath.Replace('\\', '/').EndsWith("/Resources/bayspeed_car_tex.jpg")) return;
        var ti = (TextureImporter)assetImporter;
        ti.textureType = TextureImporterType.Default;
        ti.sRGBTexture = true;
        ti.mipmapEnabled = true;
        ti.filterMode = FilterMode.Trilinear;
        ti.anisoLevel = 8;
        ti.maxTextureSize = 4096;
        ti.textureCompression = TextureImporterCompression.CompressedHQ;
    }
}
