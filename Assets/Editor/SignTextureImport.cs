using UnityEditor;
using UnityEngine;

// Import settings of the road-sign face atlases in Resources/PeakRoad/signs (road_signs.py,
// 4096 x 4096): colour (sRGB), mipmaps, trilinear and 8x anisotropic filtering (signs are read at
// an angle from the car), clamped (faces sit next to each other with 8 px gutters), full size,
// ASTC 6x6 compression on iOS (4x4 was ~45 MB for the two atlases), no alpha.
public class SignTextureImport : AssetPostprocessor {
    public override uint GetVersion() => 2;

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
        ti.textureCompression = TextureImporterCompression.Compressed;   // ASTC 6x6: 2x4096 HQ+mips ~45 MB -> ~20 MB, resolution kept for sign text
        ti.alphaSource = TextureImporterAlphaSource.None;
        ti.isReadable = false;
    }
}
