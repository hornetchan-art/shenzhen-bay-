using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

// The building facades (Resources/PeakRoad/facades, made by hk-race/tools/unity_bake/facades.py):
// facade_color_{C}x{R}.jpg and facade_mask_{C}x{R}.jpg are grids of C x R tiles, imported as
// texture arrays (one slice per tile, left to right and top to bottom) for PeakRoad/Facade.
// Colour in sRGB, the mask (smoothness) linear; mipmaps, trilinear and 4x anisotropic filtering
// (facades are often seen at grazing angles along a street).
public class FacadeArrayImport : AssetPostprocessor {
    public override uint GetVersion() => 1;

    void OnPreprocessTexture() {
        string path = assetPath.Replace('\\', '/');
        if (!path.Contains("/Resources/PeakRoad/facades/")) return;
        var m = Regex.Match(System.IO.Path.GetFileNameWithoutExtension(path), @"^facade_(color|mask)_(\d+)x(\d+)$");
        if (!m.Success) return;
        var ti = (TextureImporter)assetImporter;
        var s = new TextureImporterSettings();
        ti.ReadTextureSettings(s);
        s.textureType = TextureImporterType.Default;
        s.textureShape = TextureImporterShape.Texture2DArray;
        s.flipbookColumns = int.Parse(m.Groups[2].Value);
        s.flipbookRows = int.Parse(m.Groups[3].Value);
        s.sRGBTexture = m.Groups[1].Value == "color";
        s.mipmapEnabled = true;
        s.wrapMode = TextureWrapMode.Repeat;
        s.filterMode = FilterMode.Trilinear;
        s.aniso = 4;
        s.alphaSource = TextureImporterAlphaSource.None;
        ti.SetTextureSettings(s);
        ti.maxTextureSize = 8192;                      // the whole grid (6144 px wide)
        ti.textureCompression = TextureImporterCompression.Compressed;
        ti.isReadable = false;
    }
}
