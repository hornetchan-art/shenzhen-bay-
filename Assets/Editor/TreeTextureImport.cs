using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

// The HD trees (Resources/PeakRoad/trees, made by hk-race/tools/unity_bake/tree_pack.py):
// tree_impostors_{C}x{R}.png (8 views x 24 variants) and tree_parts_{C}x{R}.png (leaf sprites and
// bark tiles) are grids of C x R tiles of 512 px, imported as texture arrays (one slice per tile,
// left to right and top to bottom) for PeakRoad/TreeImpostorHD and PeakRoad/TreeModel. sRGB, alpha
// from the file with colour dilation, mipmaps that keep the alpha-tested coverage (far trees do not
// thin out). The legacy tree_atlas.png does not match and keeps its default import.
public class TreeTextureImport : AssetPostprocessor {
    public override uint GetVersion() => 1;

    void OnPreprocessTexture() {
        string path = assetPath.Replace('\\', '/');
        if (!path.Contains("/Resources/PeakRoad/trees/")) return;
        var m = Regex.Match(System.IO.Path.GetFileNameWithoutExtension(path), @"^tree_(impostors|parts)_(\d+)x(\d+)$");
        if (!m.Success) return;
        bool impostors = m.Groups[1].Value == "impostors";
        var ti = (TextureImporter)assetImporter;
        var s = new TextureImporterSettings();
        ti.ReadTextureSettings(s);
        s.textureType = TextureImporterType.Default;
        s.textureShape = TextureImporterShape.Texture2DArray;
        s.flipbookColumns = int.Parse(m.Groups[2].Value);
        s.flipbookRows = int.Parse(m.Groups[3].Value);
        s.sRGBTexture = true;
        s.alphaSource = TextureImporterAlphaSource.FromInput;
        s.alphaIsTransparency = true;
        s.mipmapEnabled = true;
        s.mipMapsPreserveCoverage = true;
        s.alphaTestReferenceValue = 0.45f;             // the shaders' _Cutoff
        s.npotScale = TextureImporterNPOTScale.None;   // 4096 x 12288 grid of 512 px tiles
        s.filterMode = FilterMode.Trilinear;
        s.wrapMode = impostors ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;   // bark repeats
        s.aniso = impostors ? 1 : 2;
        ti.SetTextureSettings(s);
        ti.maxTextureSize = 16384;                     // the whole grid (12288 px high)
        ti.textureCompression = impostors ? TextureImporterCompression.Compressed : TextureImporterCompression.CompressedHQ;
        ti.isReadable = false;
    }
}
