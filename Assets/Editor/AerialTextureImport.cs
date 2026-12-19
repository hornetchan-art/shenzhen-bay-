using UnityEditor;
using UnityEngine;

// Aerial/satellite ground texture (Resources/satellite.jpg, 6059x4037 Esri
// z16 stitch, ~2 m/px): Unity's default maxTextureSize 2048 downscaled it
// 3x and the ground looked smeared from the car, so keep 4096 here (the
// full 6059 would cost ~14 MB VRAM with mips; 4096 ASTC HQ is ~6 MB).
// Mipmaps + trilinear + 8x aniso for the grazing view along the road.
public class AerialTextureImport : AssetPostprocessor {
    public override uint GetVersion() => 1;

    void OnPreprocessTexture() {
        string p = assetPath.Replace('\\', '/');
        if (!p.EndsWith("/Resources/satellite.jpg")) return;
        var ti = (TextureImporter)assetImporter;
        ti.textureType = TextureImporterType.Default;
        ti.sRGBTexture = true;
        ti.mipmapEnabled = true;
        ti.filterMode = FilterMode.Trilinear;
        ti.anisoLevel = 8;
        ti.wrapMode = TextureWrapMode.Clamp;
        ti.maxTextureSize = 4096;
        ti.textureCompression = TextureImporterCompression.CompressedHQ;
        ti.alphaSource = TextureImporterAlphaSource.None;
        ti.isReadable = false;
    }
}
