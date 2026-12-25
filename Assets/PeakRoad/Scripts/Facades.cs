using System;
using System.Collections.Generic;
using UnityEngine;

// Building facades for both cities from one texture array (PeakRoad/Facade; textures and
// facades.json from hk-race/tools/unity_bake/facades.py): which facade a building gets, and its
// walls, ground-floor shop fronts and roof as mesh data (MeshKit: uv0 facade tiles, uv1 building
// centre, uv2.x slice, colour = tint / 2 in linear).
public static class Facades {
    [Serializable] class Slice { public string name, kind; public float w, h, floor; public float[] mean; }
    [Serializable] class Index { public int columns, rows; public Slice[] slices; }
    static Index index;
    static Texture2DArray colors, colorsHalf, masks;
    static bool tried;
    static readonly Dictionary<string, List<int>> kinds = new Dictionary<string, List<int>>();
    public const float ShopHeight = 4.5f;   // the shop-front slice: 8 m x 4.5 m

    public static bool Available { get { Load(); return index != null && colors != null && masks != null; } }
    public static int Count => index != null ? index.slices.Length : 0;

    static void Load() {
        if (tried) return;
        tried = true;
        var j = Resources.Load<TextAsset>("PeakRoad/facades/facades");
        if (j == null) { Debug.LogWarning("Facades: no PeakRoad/facades/facades.json"); return; }
        index = JsonUtility.FromJson<Index>(j.text);
        string grid = $"{index.columns}x{index.rows}";
        colors = Resources.Load<Texture2DArray>("PeakRoad/facades/facade_color_" + grid);
        colorsHalf = Resources.Load<Texture2DArray>("PeakRoad/facades/half/facade_color_" + grid);   // 50% slices, non-roadside buildings (trial)
        masks = Resources.Load<Texture2DArray>("PeakRoad/facades/facade_mask_" + grid);
        for (int i = 0; i < index.slices.Length; i++) {
            var k = index.slices[i].kind;
            if (!kinds.TryGetValue(k, out var l)) kinds[k] = l = new List<int>();
            l.Add(i);
        }
        Debug.Log($"Facades: {index.slices.Length} slices, arrays {(colors != null ? colors.depth + " x " + colors.width : "MISSING")} / {(masks != null ? masks.depth + " x " + masks.width : "MISSING")}");
    }

    // fade: the buildings have a photomesh model and dither into it (PR_FADE);
    // half: the 50%-size colour array (512 px slices) for buildings away from a road
    public static Material Material(bool fade, bool half = false) {
        Load();
        var t = Resources.Load<Material>("PeakRoad/materials/Facade");
        var m = t != null ? new Material(t) : new Material(Shader.Find("PeakRoad/Facade"));
        m.name = (fade ? "facades (photomesh beyond)" : "facades") + (half ? " half" : "");
        m.SetTexture("_Colors", half && colorsHalf != null ? colorsHalf : colors); m.SetTexture("_Masks", masks);
        m.SetFloat("_Fade", fade ? 1f : 0f);
        if (fade) m.EnableKeyword("PR_FADE"); else m.DisableKeyword("PR_FADE");
        return m;
    }

    public static int Pick(string kind, uint hash) {
        Load();
        if (!kinds.TryGetValue(kind, out var l) || l.Count == 0) return 0;
        return l[(int)(hash % (uint)l.Count)];
    }
    public static int Find(string name) {
        Load();
        if (index != null) for (int i = 0; i < index.slices.Length; i++) if (index.slices[i].name == name) return i;
        return 0;
    }
    public static string Name(int slice) => index != null && slice >= 0 && slice < index.slices.Length ? index.slices[slice].name : "?";

    public static uint Hash(float x, float z) {
        unchecked {
            uint h = (uint)Mathf.RoundToInt(x * 7.3f) * 73856093u ^ (uint)Mathf.RoundToInt(z * 5.1f) * 19349663u;
            h ^= h >> 13; h *= 0x5bd1e995u; h ^= h >> 15;
            return h;
        }
    }

    static float Lin(float s) => Mathf.Pow(Mathf.Clamp01(s), 2.2f);
    // the vertex tint that brings the slice's mean colour to `want` (sRGB 0..1), by `amount`
    public static Color32 TintTo(int slice, Color want, float amount) {
        var m = index.slices[slice].mean;
        Color32 c = default;
        for (int i = 0; i < 3; i++) {
            float r = Mathf.Lerp(1f, Lin(want[i]) / Mathf.Max(0.02f, Lin(m[i])), amount);
            byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp(r, 0.3f, 1.9f) * 0.5f * 255f), 0, 255);
            if (i == 0) c.r = b; else if (i == 1) c.g = b; else c.b = b;
        }
        c.a = 255;
        return c;
    }
    // a small per-building variation of brightness and warmth around the slice's own colours
    public static Color32 Vary(uint hash) {
        float k = 0.9f + 0.16f * ((hash >> 3) % 101) / 100f, w = 0.03f * (((hash >> 11) % 101) / 50f - 1f);
        return new Color32((byte)Mathf.RoundToInt(Mathf.Clamp01(k * (1 + w) * 0.5f) * 255), (byte)Mathf.RoundToInt(Mathf.Clamp01(k * 0.5f) * 255),
                           (byte)Mathf.RoundToInt(Mathf.Clamp01(k * (1 - w) * 0.5f) * 255), 255);
    }

    // One building: walls along the counter-clockwise footprint pts (x, z) from baseY (below the
    // ground) to top in the facade `slice`, with its top at a floor line; with shop, shop fronts
    // from the ground to 4.5 m above it; a flat roof in the roof slice tinted by roofTint.
    public static void Building(MeshKit k, IList<Vector2> pts, float baseY, float ground, float top, int slice, bool shop,
                                Color32 tint, Color32 roofTint, Vector2 centre, uint hash) {
        var sl = index.slices[slice];
        float tw = sl.w, th = sl.h, fh = Mathf.Max(0.5f, sl.floor);
        float vTop = ((hash >> 5) % 64) * fh / th;                      // whole floors: the roof sits on a floor line
        float uOff = ((hash >> 17) % 1000) / 1000f;                      // neighbours do not line up
        int shopSlice = Find("shopfront"), roofSlice = Find("roof");
        float shopTop = shop ? Mathf.Min(top - 3f, ground + ShopHeight) : baseY;
        shop &= shopTop > ground + 3f;
        var s2 = new Vector2(slice, 0); var shop2 = new Vector2(shopSlice, 0);
        var shopTint = new Color32(128, 128, 128, 255);
        float run = 0;
        int n = pts.Count;
        for (int i = 0; i < n; i++) {
            var a = pts[i]; var c = pts[(i + 1) % n];
            float len = Vector2.Distance(a, c);
            if (len < 0.05f) continue;
            if (shop) {
                float su0 = run / 8f, su1 = (run + len) / 8f, sv0 = (baseY - ground) / ShopHeight, sv1 = (shopTop - ground) / ShopHeight;
                int s0 = k.Vertex(new Vector3(a.x, baseY, a.y), new Vector2(su0, sv0), shopTint, centre, shop2);
                int s1 = k.Vertex(new Vector3(c.x, baseY, c.y), new Vector2(su1, sv0), shopTint, centre, shop2);
                int s3 = k.Vertex(new Vector3(a.x, shopTop, a.y), new Vector2(su0, sv1), shopTint, centre, shop2);
                int s4 = k.Vertex(new Vector3(c.x, shopTop, c.y), new Vector2(su1, sv1), shopTint, centre, shop2);
                k.Quad(s1, s0, s4, s3);
            }
            float y0 = shop ? shopTop : baseY;
            float u0 = uOff + run / tw, u1 = uOff + (run + len) / tw;
            float v0 = vTop + (y0 - top) / th, v1 = vTop;
            int i0 = k.Vertex(new Vector3(a.x, y0, a.y), new Vector2(u0, v0), tint, centre, s2);
            int i1 = k.Vertex(new Vector3(c.x, y0, c.y), new Vector2(u1, v0), tint, centre, s2);
            int i2 = k.Vertex(new Vector3(a.x, top, a.y), new Vector2(u0, v1), tint, centre, s2);
            int i3 = k.Vertex(new Vector3(c.x, top, c.y), new Vector2(u1, v1), tint, centre, s2);
            k.Quad(i1, i0, i3, i2);                                       // outward for a counter-clockwise footprint
            run += len;
        }
        int r0 = k.VertexCount;
        k.Roof(pts, top);
        k.SetUvFromXZ(r0, 16f);
        k.SetColorFrom(r0, roofTint);
        k.SetUv1From(r0, centre);
        k.SetUv2From(r0, new Vector2(roofSlice, 0));
    }
}
