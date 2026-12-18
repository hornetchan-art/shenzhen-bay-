using UnityEditor;
using UnityEngine;

// Import settings of the road-sign face atlases in Resources/PeakRoad/signs (road_signs.py,
// 4096 x 4096): colour (sRGB), mipmaps, trilinear and 8x anisotropic filtering (signs are read at
// an angle from the car), clamped (faces sit next to each other with 8 px gutters), full size,
// high-quality compression (ASTC 4x4 on iOS), no alpha.
public class SignTextureImport : AssetPostprocessor {
    public override uint GetVersion() => 1;

    void OnPreprocessTexture() {
        if (!assetPath.Replace('\\', '/').Contains("/Resources/PeakRoad/signs/")) return;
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
