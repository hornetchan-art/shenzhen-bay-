using UnityEditor;
using UnityEngine;

// Import settings of the PBR texture sets in Resources/PeakRoad/pbr (CC0, ambientCG):
//   *_color  albedo (sRGB)
//   *_normal normal map (OpenGL convention, as Unity expects)
//   *_mask   linear data: R ambient occlusion, G roughness
// All with mipmaps, trilinear and 8x anisotropic filtering (road surfaces are seen at grazing
// angles) and high-quality compression (ASTC 4x4 on iOS).
public class PbrTextureImport : AssetPostprocessor {
    public override uint GetVersion() => 3;   // fix176: asphalt colour 2048 -> 1024

    void OnPreprocessTexture() {
        if (!assetPath.Replace('\\', '/').Contains("/Resources/PeakRoad/pbr/")) return;
        var ti = (TextureImporter)assetImporter;
        string n = System.IO.Path.GetFileNameWithoutExtension(assetPath);
        ti.mipmapEnabled = true;
        ti.filterMode = FilterMode.Trilinear;
        ti.anisoLevel = 8;
        ti.wrapMode = TextureWrapMode.Repeat;
        ti.maxTextureSize = 1024;   // fix176 (lan: 高速贴图降档): 3 m tile, 1024 = 341 px/m, colour too; asphalt set resident ~1/4 of the 2048 colour version
        ti.textureCompression = TextureImporterCompression.CompressedHQ;
        if (n.EndsWith("_normal")) ti.textureType = TextureImporterType.NormalMap;
        else {
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = !n.EndsWith("_mask");
        }
    }
}
