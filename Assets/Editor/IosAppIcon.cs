using System.IO;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEngine;

// The iOS app icon from lan's 1024 px BaySpeed icon, scaled here on the CPU into every PNG of the
// generated Xcode project's app icon set. BuildScript fills every iOS icon slot with that texture,
// so Unity writes each size and lists it in Contents.json, but the pixels Unity scaled came out as
// one solid black colour on the CI editor (Linux, llvmpipe): the IPAs of b6e1e9a and 843c36f had a
// black AppIcon60x60@2x.png and AppIcon76x76@2x~ipad.png. After the build this replaces every PNG
// in the set with an area-average downscale of the source at that file's own size (read from its
// PNG header), RGB without alpha as the App Store icon needs.
public static class IosAppIcon {
    const string Source = "Assets/AppIcon/BaySpeed-icon-1024.png";
    const string IconSet = "Unity-iPhone/Images.xcassets/AppIcon.appiconset";

    [PostProcessBuild(4)]
    public static void OnPostprocessBuild(BuildTarget target, string path) {
        if (target != BuildTarget.iOS) return;
        string dir = Path.Combine(path, IconSet);
        if (!File.Exists(Source) || !Directory.Exists(dir)) {
            Debug.LogWarning($"BaySpeed icon: {Source} or {IconSet} missing, the icons stay as Unity wrote them");
            return;
        }
        var src = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!src.LoadImage(File.ReadAllBytes(Source))) {   // CPU decode, stays readable
            Debug.LogWarning("BaySpeed icon: could not decode " + Source);
            Object.DestroyImmediate(src);
            return;
        }
        int sw = src.width, sh = src.height;
        var px = src.GetPixels32();
        Object.DestroyImmediate(src);
        int n = 0;
        foreach (var file in Directory.GetFiles(dir, "*.png")) {
            if (!PngSize(file, out int w, out int h)) continue;
            var dst = new Texture2D(w, h, TextureFormat.RGB24, false);
            dst.SetPixels32(Downscale(px, sw, sh, w, h));
            File.WriteAllBytes(file, dst.EncodeToPNG());   // from the CPU copy
            Object.DestroyImmediate(dst);
            n++;
        }
        Debug.Log($"BaySpeed icon: {n} app icon PNGs written from {Source} ({sw} x {sh})");
    }

    // width and height from the IHDR chunk of a PNG file
    static bool PngSize(string file, out int w, out int h) {
        w = h = 0;
        var b = new byte[24];
        using (var f = File.OpenRead(file))
            if (f.Read(b, 0, 24) < 24) return false;
        if (b[0] != 0x89 || b[1] != (byte)'P' || b[12] != (byte)'I' || b[13] != (byte)'H') return false;
        w = b[16] << 24 | b[17] << 16 | b[18] << 8 | b[19];
        h = b[20] << 24 | b[21] << 16 | b[22] << 8 | b[23];
        return w > 0 && h > 0 && w <= 4096 && h <= 4096;
    }

    // src (sw x sh) at w x h: each output pixel is the average of the source area it covers,
    // fractional pixels at the edges weighted by their share (one pass across, one down)
    static Color32[] Downscale(Color32[] src, int sw, int sh, int w, int h) {
        var across = new float[sh * w * 3];
        for (int x = 0; x < w; x++) {
            double x0 = (double)x * sw / w, x1 = (double)(x + 1) * sw / w;
            for (int y = 0; y < sh; y++) {
                double r = 0, g = 0, b = 0;
                for (int i = (int)x0; i < x1 && i < sw; i++) {
                    double wt = System.Math.Min(i + 1, x1) - System.Math.Max(i, x0);
                    var c = src[y * sw + i];
                    r += c.r * wt; g += c.g * wt; b += c.b * wt;
                }
                int o = (y * w + x) * 3; double inv = 1.0 / (x1 - x0);
                across[o] = (float)(r * inv); across[o + 1] = (float)(g * inv); across[o + 2] = (float)(b * inv);
            }
        }
        var dst = new Color32[w * h];
        for (int y = 0; y < h; y++) {
            double y0 = (double)y * sh / h, y1 = (double)(y + 1) * sh / h, inv = 1.0 / (y1 - y0);
            for (int x = 0; x < w; x++) {
                double r = 0, g = 0, b = 0;
                for (int j = (int)y0; j < y1 && j < sh; j++) {
                    double wt = System.Math.Min(j + 1, y1) - System.Math.Max(j, y0);
                    int o = (j * w + x) * 3;
                    r += across[o] * wt; g += across[o + 1] * wt; b += across[o + 2] * wt;
                }
                dst[y * w + x] = new Color32(Byte(r * inv), Byte(g * inv), Byte(b * inv), 255);
            }
        }
        return dst;
    }

    static byte Byte(double v) => (byte)System.Math.Min(255, System.Math.Max(0, (int)System.Math.Round(v)));
}
