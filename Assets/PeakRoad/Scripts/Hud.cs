using System.Collections.Generic;
using UnityEngine;

// Drawing kit for the HUD, the loading screen and the menu, in the look of Apple's iOS dark mode
// and its "Liquid Glass" controls: dark translucent glass panels with a soft shadow, a light sheen
// at the top and a specular rim that is brighter where the edge faces up; capsules and circles;
// iOS system colours; SF-like type (Inter Display with tabular digits for numbers and Latin, the
// bundled Noto Sans SC for Chinese).
// Layout is in points: S pixels per point, sized so an 844 x 390 pt landscape canvas (iPhone 13)
// always fits (S = 3 on the iPhone 13 itself); the safe area (notch, home indicator) is kept clear.
// IMGUI, as before: the HUD shows correctly with the 16-bit HDR output. Everything is drawn in the
// Repaint event only; textures and styles are made once per screen size. The game blends in linear
// colour space, where a translucent dark panel over a bright sky looks much lighter than its alpha
// suggests, hence the fairly opaque glass (0.74).
public static class Hud {
    // ------------------------------------------------------------ points and the safe area
    public static float S { get; private set; } = 1f;          // pixels per point
    public static float W { get; private set; } = 844f;        // canvas in points
    public static float H { get; private set; } = 390f;
    public static float SafeL { get; private set; }            // safe-area insets in points
    public static float SafeR { get; private set; }
    public static float SafeT { get; private set; }
    public static float SafeB { get; private set; }
    static int forW = -1, forH = -1; static Rect forSafe;
    // -safe-insets l,r,b,t (fractions of the screen): the iPhone's insets in screenshots made on
    // a desktop (CI), e.g. iPhone 13 landscape 0.0557,0.0557,0.0538,0 (47, 47, 21, 0 pt)
    static Vector4 insetOverride = new Vector4(-1, -1, -1, -1);
    static bool argsRead;

    public static void Begin() {
        if (!argsRead) { argsRead = true; ReadArgs(); }
        int sw = Screen.width, sh = Screen.height; var safe = Screen.safeArea;
        if (sw == forW && sh == forH && safe == forSafe) return;
        forW = sw; forH = sh; forSafe = safe;
        S = Mathf.Max(0.5f, Mathf.Min(sw / 844f, sh / 390f));
        W = sw / S; H = sh / S;
        if (insetOverride.x >= 0) {
            SafeL = insetOverride.x * W; SafeR = insetOverride.y * W; SafeB = insetOverride.z * H; SafeT = insetOverride.w * H;
        } else {                                                   // Screen.safeArea: pixels, origin bottom left
            SafeL = Mathf.Max(0, safe.xMin) / S; SafeR = Mathf.Max(0, sw - safe.xMax) / S;
            SafeB = Mathf.Max(0, safe.yMin) / S; SafeT = Mathf.Max(0, sh - safe.yMax) / S;
        }
        foreach (var st in glass.Values) Object.Destroy(st.normal.background);
        foreach (var st in flat.Values) Object.Destroy(st.normal.background);
        glass.Clear(); flat.Clear(); styles.Clear(); widths.Clear();
        if (barOff != null) { Object.Destroy(barOff); Object.Destroy(barOn); barOff = barOn = null; }
    }

    static void ReadArgs() {
        var args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++) {
            if (args[i] != "-safe-insets") continue;
            var p = args[i + 1].Split(',');
            if (p.Length != 4) continue;
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            float.TryParse(p[0], System.Globalization.NumberStyles.Float, ci, out insetOverride.x);
            float.TryParse(p[1], System.Globalization.NumberStyles.Float, ci, out insetOverride.y);
            float.TryParse(p[2], System.Globalization.NumberStyles.Float, ci, out insetOverride.z);
            float.TryParse(p[3], System.Globalization.NumberStyles.Float, ci, out insetOverride.w);
        }
    }

    // ------------------------------------------------------------ one frame: iOS views or IMGUI
    // A HUD owner (the menu, the game) wraps one Repaint in BeginFrame / EndFrame. On the phone the
    // elements become iOS views (NativeHud: Liquid Glass, SF Pro, SF Symbols), elsewhere IMGUI draws
    // them; the layout code is the same.
    public static bool Native => NativeHud.Active;
    public static void BeginFrame() { Begin(); NativeHud.Begin(); }
    public static void EndFrame() => NativeHud.End();
    static bool IsNum(Font f) => f != null && f == num;

    public static Rect Px(float x, float y, float w, float h) =>
        new Rect(Mathf.Round(x * S), Mathf.Round(y * S), Mathf.Round((x + w) * S) - Mathf.Round(x * S), Mathf.Round((y + h) * S) - Mathf.Round(y * S));
    public static Rect Px(Rect pt) => Px(pt.x, pt.y, pt.width, pt.height);

    // ------------------------------------------------------------ iOS (dark mode) system colours
    static Color C(int r, int g, int b, float a = 1f) => new Color(r / 255f, g / 255f, b / 255f, a);
    public static readonly Color Label = Color.white;
    public static readonly Color Secondary = C(235, 235, 245, 0.62f);
    public static readonly Color Tertiary = C(235, 235, 245, 0.34f);
    public static readonly Color Separator = C(255, 255, 255, 0.14f);
    public static readonly Color Cyan = C(100, 210, 255), Blue = C(10, 132, 255), Yellow = C(255, 214, 10);
    public static readonly Color Orange = C(255, 159, 10), Red = C(255, 69, 58), Green = C(48, 209, 88);
    public static readonly Color GlassFill = C(16, 18, 24);
    public static Color Alpha(Color c, float a) { c.a *= a; return c; }

    // ------------------------------------------------------------ type
    static Font num; static bool numTried;
    // Inter Display SemiBold (SIL OFL), digits made tabular so numbers keep their width
    public static Font Num {
        get {
            if (!numTried) {
                numTried = true;
                num = Resources.Load<Font>("PeakRoad/HudFont");
                if (num == null) Debug.LogWarning("Hud: PeakRoad/HudFont missing, numbers in the Chinese font");
            }
            return num != null ? num : Cjk;
        }
    }
    public static Font Cjk => UiFont.Get();                    // Noto Sans SC 500 (subset)
    // vertical metrics (hhea, in em): IMGUI lays a line out from the ascender
    static float Asc(Font f) => f != null && f == num ? 0.969f : 1.16f;
    static float Desc(Font f) => f != null && f == num ? 0.241f : 0.288f;

    static readonly Dictionary<long, GUIStyle> styles = new Dictionary<long, GUIStyle>();
    static GUIStyle Style(Font f, int px, TextAnchor a) {
        long key = ((long)(f != null ? f.GetInstanceID() : 0) << 20) ^ ((long)px << 4) ^ (long)a;
        if (!styles.TryGetValue(key, out var st)) {
            st = new GUIStyle { font = f, fontSize = px, alignment = a, clipping = TextClipping.Overflow, wordWrap = false, richText = false };
            st.normal.textColor = Color.white;
            st.padding = new RectOffset(); st.margin = new RectOffset();
            styles[key] = st;
        }
        return st;
    }
    static int PxSize(float pt) => Mathf.Max(4, Mathf.RoundToInt(pt * S));

    // One line of text with its baseline at y (points); align -1 left of x, 0 centred on x, 1 right of x.
    public static void Text(float x, float y, string s, Font f, float pt, Color c, int align = -1) {
        if (string.IsNullOrEmpty(s)) return;
        if (NativeHud.Active) {
            if (Event.current.type == EventType.Repaint)
                NativeHud.Label(s, IsNum(f) ? NativeHud.FontNum : NativeHud.FontCjk, pt * S, align, x * S, y * S, c);
            return;
        }
        int px = PxSize(pt);
        float top = y * S - Asc(f) * px, lh = (Asc(f) + Desc(f)) * px + 2f;
        const float Wide = 4000f;
        Rect r; TextAnchor a;
        if (align < 0) { r = new Rect(x * S, top, Wide, lh); a = TextAnchor.UpperLeft; }
        else if (align > 0) { r = new Rect(x * S - Wide, top, Wide, lh); a = TextAnchor.UpperRight; }
        else { r = new Rect(x * S - Wide / 2, top, Wide, lh); a = TextAnchor.UpperCenter; }
        var keep = GUI.color; GUI.color = c;
        GUI.Label(r, s, Style(f, px, a));
        GUI.color = keep;
    }

    static readonly GUIContent tmp = new GUIContent();
    static readonly Dictionary<(string, int, int), float> widths = new Dictionary<(string, int, int), float>();
    // width in points, in the font that will draw it (iOS: SF Pro / PingFang SC); fixed strings are
    // cached: pass cache = false for numbers that change
    public static float Width(string s, Font f, float pt, bool cache = true) {
        if (string.IsNullOrEmpty(s)) return 0f;
        int px = PxSize(pt);
        bool native = NativeHud.Active;
        var key = (s, px, (IsNum(f) ? 1 : 0) + (native ? 2 : 0));
        if (cache && widths.TryGetValue(key, out var w0)) return w0;
        float w;
        if (native) w = NativeHud.Measure(s, IsNum(f) ? NativeHud.FontNum : NativeHud.FontCjk, pt * S) / S;
        else { tmp.text = s; w = Style(f, px, TextAnchor.UpperLeft).CalcSize(tmp).x / S; }
        if (cache) widths[key] = w;
        return w;
    }

    // ------------------------------------------------------------ glass
    // Panel: cards and bars; Chip: small glass inside panels (no shadow); Rim: only the edge (over
    // the minimap); Sheet: the pause sheet; Button / Green / Red and their pressed (...On) looks
    public enum Kind { Panel, Chip, Button, Sheet, Green, GreenOn, Red, RedOn, ButtonOn, Rim }
    struct Spec { public Color fill, tint; public float alpha, tintA, sheen, rim, shadow; }
    static Spec SpecOf(Kind k) {
        var s = new Spec { fill = GlassFill, alpha = 0.74f, sheen = 0.07f, rim = 1f, shadow = 0.28f, tint = Color.white, tintA = 0f };
        switch (k) {
            case Kind.Chip: s.alpha = 0.55f; s.rim = 0.55f; s.shadow = 0f; s.sheen = 0.04f; break;
            case Kind.Button: s.alpha = 0.64f; break;
            case Kind.ButtonOn: s.alpha = 0.64f; s.tint = Color.white; s.tintA = 0.24f; s.rim = 1.5f; break;
            case Kind.Sheet: s.fill = C(30, 31, 36); s.alpha = 0.97f; s.shadow = 0.45f; break;   // the HUD under it must not show through
            case Kind.Green: s.tint = Green; s.tintA = 0.40f; s.alpha = 0.64f; break;
            case Kind.GreenOn: s.tint = Green; s.tintA = 0.72f; s.alpha = 0.64f; s.rim = 1.5f; break;
            case Kind.Red: s.tint = Red; s.tintA = 0.32f; s.alpha = 0.64f; break;
            case Kind.RedOn: s.tint = Red; s.tintA = 0.66f; s.alpha = 0.64f; s.rim = 1.5f; break;
            case Kind.Rim: s.alpha = 0f; s.sheen = 0f; s.shadow = 0f; break;
        }
        return s;
    }
    const float ShadowPt = 14f;                                  // room for the shadow around a panel
    static readonly Dictionary<long, GUIStyle> glass = new Dictionary<long, GUIStyle>();
    static readonly Dictionary<long, GUIStyle> flat = new Dictionary<long, GUIStyle>();

    // a glass panel: rect in points, corner radius in points (clamped to a capsule)
    public static void Glass(float x, float y, float w, float h, float radius, Kind kind = Kind.Panel) {
        if (Event.current.type != EventType.Repaint || w <= 0 || h <= 0) return;
        var rp = Px(x, y, w, h);
        if (NativeHud.Active) {
            float rr = Mathf.Min(radius * S, Mathf.Min(rp.width, rp.height) / 2f);
            if (kind == Kind.Rim) NativeHud.Box(NativeHud.Border, 0, rp, rr, new Color(1f, 1f, 1f, 0.3f));
            else NativeHud.Box(NativeHud.Glass, (int)kind, rp, rr, Color.white);
            return;
        }
        var st = GlassStyle(rp, radius, kind, out int pad);
        st.Draw(new Rect(rp.x - pad, rp.y - pad, rp.width + 2 * pad, rp.height + 2 * pad), false, false, false, false);
    }

    // make the texture for a panel of this size and look now (a pressed button's look, before the
    // first press: a big glass texture takes ~10 ms to make)
    public static void Prepare(float w, float h, float radius, Kind kind) {
        if (w > 0 && h > 0 && !NativeHud.Active) GlassStyle(Px(0, 0, w, h), radius, kind, out _);
    }

    static GUIStyle GlassStyle(Rect rp, float radius, Kind kind, out int pad) {
        int r = Mathf.Max(1, Mathf.Min(Mathf.RoundToInt(radius * S), Mathf.FloorToInt((Mathf.Min(rp.width, rp.height) - 1f) / 2f)));
        var spec = SpecOf(kind);
        pad = spec.shadow > 0 ? Mathf.CeilToInt(ShadowPt * S) : 1;
        long key = ((long)r << 24) ^ ((long)pad << 8) ^ (long)kind;
        if (!glass.TryGetValue(key, out var st)) {
            st = new GUIStyle(); st.normal.background = MakeGlass(r, pad, spec);
            st.border = new RectOffset(r + pad, r + pad, r + pad, r + pad);
            glass[key] = st;
        }
        return st;
    }

    // a flat, anti-aliased rounded rectangle (bars, switches, dots), any colour
    public static void Round(float x, float y, float w, float h, float radius, Color c) {
        if (Event.current.type != EventType.Repaint || w <= 0 || h <= 0 || c.a <= 0) return;
        var rp = Px(x, y, w, h);
        if (rp.width < 1 || rp.height < 1) return;
        if (NativeHud.Active) { NativeHud.Box(NativeHud.Shape, 0, rp, Mathf.Min(radius * S, Mathf.Min(rp.width, rp.height) / 2f), c); return; }
        int r = Mathf.Max(0, Mathf.Min(Mathf.RoundToInt(radius * S), Mathf.FloorToInt((Mathf.Min(rp.width, rp.height) - 1f) / 2f)));
        long key = r;
        if (!flat.TryGetValue(key, out var st)) {
            st = new GUIStyle(); st.normal.background = MakeFlat(r);
            st.border = new RectOffset(r + 1, r + 1, r + 1, r + 1);
            flat[key] = st;
        }
        var keep = GUI.color; GUI.color = c;
        st.Draw(new Rect(rp.x - 1, rp.y - 1, rp.width + 2, rp.height + 2), false, false, false, false);
        GUI.color = keep;
    }
    public static void Capsule(float x, float y, float w, float h, Color c) => Round(x, y, w, h, Mathf.Min(w, h) / 2f, c);
    public static void Disc(float cx, float cy, float d, Color c) => Round(cx - d / 2, cy - d / 2, d, d, d / 2, c);

    // whole screen
    public static void Dim(Color c) {
        if (Event.current.type != EventType.Repaint) return;
        if (NativeHud.Active) { NativeHud.Box(NativeHud.Shape, 0, new Rect(0, 0, Screen.width, Screen.height), 0f, c); return; }
        var keep = GUI.color; GUI.color = c;
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
        GUI.color = keep;
    }

    static float Lin(float g) => Mathf.GammaToLinearSpace(g);
    // signed distance (px) to a rounded square of half size (r + 0.5) and corner radius r, and its outward normal
    static float Sdf(float px, float py, float r, out float nx, out float ny) {
        float qx = Mathf.Abs(px) - 0.5f, qy = Mathf.Abs(py) - 0.5f;
        float mx = Mathf.Max(qx, 0f), my = Mathf.Max(qy, 0f);
        float len = Mathf.Sqrt(mx * mx + my * my);
        if (len > 1e-4f) { nx = mx / len * Mathf.Sign(px); ny = my / len * Mathf.Sign(py); }
        else if (qx > qy) { nx = Mathf.Sign(px); ny = 0f; } else { nx = 0f; ny = Mathf.Sign(py); }
        return len + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
    }

    // a 9-sliced glass texture (2 (r + pad) + 1 square): shadow below, fill, sheen, rim; composited
    // in linear light and stored as straight-alpha sRGB, like the GPU will blend it
    static Texture2D MakeGlass(int r, int pad, Spec g) {
        int n = 2 * (r + pad) + 1;
        float c = n * 0.5f;
        var px = new Color32[n * n];
        Color fill = Color.Lerp(g.fill, g.tint, g.tintA);
        float alpha = Mathf.Lerp(g.alpha, 0.95f, g.tintA);
        float fr = Lin(fill.r), fg = Lin(fill.g), fb = Lin(fill.b);
        float rimW = Mathf.Max(1f, 0.5f * S), off = 2f * S, blur = 10f * S;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++) {
                float sx = x + 0.5f - c, sy = y + 0.5f - c;              // texture rows run bottom -> top
                float d = Sdf(sx, sy, r, out float nx, out float ny);
                // premultiplied linear colour and alpha, layered bottom up
                float pr = 0, pg = 0, pb = 0, pa = 0;
                if (g.shadow > 0 && d > -1f) {
                    float ds = Sdf(sx, sy + off, r, out _, out _);
                    float t = Mathf.Clamp01(1f - (ds + off) / blur);
                    float sa = g.shadow * t * t * Mathf.Clamp01(d + 1f);
                    pa = sa;                                               // black
                }
                float cov = Mathf.Clamp01(0.5f - d);
                if (cov > 0) {
                    float fromTop = (n - 1 - y) - pad;                     // px below the shape's top edge
                    float sheen = g.sheen * Mathf.Clamp01(1f - fromTop / Mathf.Max(2f, r));   // ends at the stretched middle row
                    float cr = Mathf.Lerp(fr, 1f, sheen), cg = Mathf.Lerp(fg, 1f, sheen), cb = Mathf.Lerp(fb, 1f, sheen);
                    float a = alpha * cov;
                    pr = cr * a + pr * (1 - a); pg = cg * a + pg * (1 - a); pb = cb * a + pb * (1 - a); pa = a + pa * (1 - a);
                    if (g.rim > 0) {
                        float band = cov * Mathf.Clamp01(d + rimW + 0.5f);
                        float up = Mathf.Clamp01(ny * 0.8f - nx * 0.25f);
                        float ra = Mathf.Clamp01(g.rim * (0.10f + 0.36f * up) * band);
                        pr = ra + pr * (1 - ra); pg = ra + pg * (1 - ra); pb = ra + pb * (1 - ra); pa = ra + pa * (1 - ra);
                    }
                }
                if (pa <= 1e-4f) { px[y * n + x] = new Color32(0, 0, 0, 0); continue; }
                px[y * n + x] = new Color32(
                    (byte)Mathf.RoundToInt(Mathf.LinearToGammaSpace(Mathf.Clamp01(pr / pa)) * 255f),
                    (byte)Mathf.RoundToInt(Mathf.LinearToGammaSpace(Mathf.Clamp01(pg / pa)) * 255f),
                    (byte)Mathf.RoundToInt(Mathf.LinearToGammaSpace(Mathf.Clamp01(pb / pa)) * 255f),
                    (byte)Mathf.RoundToInt(Mathf.Clamp01(pa) * 255f));
            }
        return Upload(n, n, px, "hud glass");
    }

    // white, anti-aliased rounded square with corner radius r and a 1 px transparent margin
    static Texture2D MakeFlat(int r) {
        int n = 2 * (r + 1) + 1;
        float c = n * 0.5f;
        var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++) {
                float d = Sdf(x + 0.5f - c, y + 0.5f - c, r, out _, out _);
                px[y * n + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(0.5f - d) * 255f));
            }
        return Upload(n, n, px, "hud shape");
    }

    static Texture2D Upload(int w, int h, Color32[] px, string name) {
        var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave };
        t.SetPixels32(px); t.Apply(false, true);
        return t;
    }

    // ------------------------------------------------------------ the segmented bar under the speed
    static Texture2D barOff, barOn; static int barSegs; static float barW, barH;
    // n capsule segments across w x h points; the lit ones (fraction on) run cyan -> orange -> red
    public static void Segments(float x, float y, float w, float h, int n, float on) {
        if (Event.current.type != EventType.Repaint) return;
        if (NativeHud.Active) {                    // one view per segment
            float g = 2.5f, sw = (w - g * (n - 1)) / n;
            int litN = Mathf.Clamp(Mathf.RoundToInt(on * n), 0, n);
            for (int k = 0; k < n; k++) {
                float f = (k + 0.5f) / n;
                var col = k < litN ? (f < 0.6f ? Cyan : f < 0.88f ? Orange : Red) : new Color(1, 1, 1, 0.16f);
                Round(x + k * (sw + g), y, sw, h, Mathf.Min(sw, h) / 2f, col);
            }
            return;
        }
        if (barOff == null || barSegs != n || barW != w || barH != h) {
            if (barOff != null) { Object.Destroy(barOff); Object.Destroy(barOn); }
            barSegs = n; barW = w; barH = h;
            int pw = Mathf.RoundToInt(w * S), ph = Mathf.RoundToInt(h * S);
            float gap = 2.5f * S, sw = (pw - gap * (n - 1)) / n, r = Mathf.Min(sw, ph) / 2f;
            var off = new Color32[pw * ph]; var lit = new Color32[pw * ph];
            for (int yy = 0; yy < ph; yy++)
                for (int xx = 0; xx < pw; xx++) {
                    float fx = xx + 0.5f, fy = yy + 0.5f;
                    int k = Mathf.Clamp(Mathf.FloorToInt(fx / (sw + gap)), 0, n - 1);
                    float cx = k * (sw + gap) + sw / 2f, cy = ph / 2f;
                    // capsule distance: segment along y if taller than wide
                    float hx = Mathf.Max(0f, sw / 2f - r), hy = Mathf.Max(0f, ph / 2f - r);
                    float qx = Mathf.Max(Mathf.Abs(fx - cx) - hx, 0f), qy = Mathf.Max(Mathf.Abs(fy - cy) - hy, 0f);
                    float d = Mathf.Sqrt(qx * qx + qy * qy) - r;
                    byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(0.5f - d) * 255f);
                    off[yy * pw + xx] = new Color32(255, 255, 255, a);
                    float f = (k + 0.5f) / n;
                    Color col = f < 0.6f ? Cyan : f < 0.88f ? Orange : Red;
                    lit[yy * pw + xx] = new Color32((byte)(col.r * 255), (byte)(col.g * 255), (byte)(col.b * 255), a);
                }
            barOff = Upload(pw, ph, off, "hud bar"); barOn = Upload(pw, ph, lit, "hud bar lit");
        }
        var rp = Px(x, y, w, h);
        var keep = GUI.color;
        GUI.color = new Color(1, 1, 1, 0.16f);
        GUI.DrawTexture(new Rect(rp.x, rp.y, barOff.width, barOff.height), barOff);
        GUI.color = keep;
        int lit2 = Mathf.Clamp(Mathf.RoundToInt(on * n), 0, n);
        if (lit2 > 0) {
            float frac = lit2 == n ? 1f : (lit2 * (barOff.width + 2.5f * S) / n) / barOff.width;
            frac = Mathf.Clamp01(frac);
            GUI.DrawTextureWithTexCoords(new Rect(rp.x, rp.y, barOn.width * frac, barOn.height), barOn, new Rect(0, 0, frac, 1));
        }
    }

    // ------------------------------------------------------------ small helpers
    // what is drawn between BeginRotate and EndRotate turns by deg (clockwise) about (cx, cy) in points
    public static Matrix4x4 BeginRotate(float cx, float cy, float deg) {
        var keep = GUI.matrix;
        GUIUtility.RotateAroundPivot(deg, new Vector2(cx * S, cy * S));
        NativeHud.Rot = deg; NativeHud.PivotX = cx * S; NativeHud.PivotY = cy * S;
        return keep;
    }
    public static void EndRotate(Matrix4x4 keep) { GUI.matrix = keep; NativeHud.Rot = 0f; NativeHud.PivotX = NativeHud.PivotY = 0f; }

    // what is drawn between BeginScale and EndScale is scaled about (cx, cy) in points
    public static Matrix4x4 BeginScale(float cx, float cy, float scale) {
        var keep = GUI.matrix;
        GUIUtility.ScaleAroundPivot(Vector2.one * scale, new Vector2(cx * S, cy * S));
        NativeHud.Scale = scale; NativeHud.PivotX = cx * S; NativeHud.PivotY = cy * S;
        return keep;
    }
    public static void EndScale(Matrix4x4 keep) { GUI.matrix = keep; NativeHud.Scale = 1f; NativeHud.PivotX = NativeHud.PivotY = 0f; }

    // an iOS switch (51 x 31 pt) at (x, y); on the phone a real UISwitch
    public static void Switch(float x, float y, bool on) {
        if (Event.current.type != EventType.Repaint) return;
        if (NativeHud.Active) { NativeHud.Box(NativeHud.Switch, on ? 1 : 0, Px(x, y, 51f, 31f), 0f, Color.white); return; }
        Capsule(x, y, 51f, 31f, on ? Green : Alpha(Color.white, 0.16f));
        float kx = on ? x + 51f - 2f - 27f : x + 2f;
        Disc(kx + 13.5f, y + 15.5f + 1f, 28f, Alpha(Color.black, 0.18f));
        Disc(kx + 13.5f, y + 15.5f, 27f, Color.white);
    }

    // an invisible button over a rect in points (menu)
    public static bool Clicked(float x, float y, float w, float h) => GUI.Button(Px(x, y, w, h), GUIContent.none, GUIStyle.none);

    public static bool Contains(Rect px, Vector2 p) => px.width > 0 && px.Contains(p);
}
