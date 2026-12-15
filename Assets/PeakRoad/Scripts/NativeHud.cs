using System.Runtime.InteropServices;
using UnityEngine;

// The HUD drawn with iOS's own UI (UIKit: Liquid Glass on iOS 26, otherwise the system blur
// materials; SF Pro and PingFang SC; SF Symbols for the icons; a real UISwitch) instead of IMGUI.
// The layout stays in C# (Hud.cs, PeakRoadHud.cs, GameMenu.cs): every element Hud draws in a
// Repaint is sent here in drawing order, and Plugins/iOS/NativeHud.mm keeps one view per element
// over Unity's view, in the same order. Only elements that changed since the last frame cross to
// native code. The views take no touches, so the game still reads them over its own layout
// (PeakRoadGame.ReadInput, Tap; the menu's IMGUI buttons). The minimap stays a Unity drawing under
// the views (Graphics.DrawTexture), framed by a native border.
// Off (IMGUI) on other platforms, in the editor, or when switched off in the pause sheet.
public static class NativeHud {
    public const int Glass = 1, Shape = 2, Border = 3, Switch = 4;     // box types (labels separate)
    public const int FontNum = 0, FontCjk = 1;

#if UNITY_IOS && !UNITY_EDITOR
    [DllImport("__Internal")] static extern int PR_HudInit();
    [DllImport("__Internal")] static extern int PR_HudGlass();
    [DllImport("__Internal")] static extern void PR_HudBegin(float pixelsWide);
    [DllImport("__Internal")] static extern void PR_HudBox(int slot, int type, int style, float x, float y, float w, float h, float radius,
                                                         float r, float g, float b, float a, float rot, float pvx, float pvy, float scale);
    [DllImport("__Internal")] static extern void PR_HudLabel(int slot, byte[] utf8, int font, float sizePx, int align, float x, float baseline,
                                                           float r, float g, float b, float a, float rot, float pvx, float pvy, float scale);
    [DllImport("__Internal")] static extern void PR_HudEnd(int used);
    [DllImport("__Internal")] static extern float PR_HudMeasure(byte[] utf8, int font, float sizePx);
    const bool Platform = true;
#else
    static int PR_HudInit() => 0;
    static int PR_HudGlass() => 0;
    static void PR_HudBegin(float pixelsWide) { }
    static void PR_HudBox(int slot, int type, int style, float x, float y, float w, float h, float radius, float r, float g, float b, float a, float rot, float pvx, float pvy, float scale) { }
    static void PR_HudLabel(int slot, byte[] utf8, int font, float sizePx, int align, float x, float baseline, float r, float g, float b, float a, float rot, float pvx, float pvy, float scale) { }
    static void PR_HudEnd(int used) { }
    static float PR_HudMeasure(byte[] utf8, int font, float sizePx) => 0f;
    const bool Platform = false;
#endif

    static int state = -1;                         // -1 not tried, 0 unavailable, 1 ready
    public static bool Available {
        get {
            if (state < 0) {
                state = 0;
                if (Platform && !AutoShot.NoGui) {
                    try { state = PR_HudInit() == 1 ? 1 : 0; } catch (System.Exception e) { Debug.LogWarning("NativeHud: " + e.Message); }
                    Debug.Log($"NativeHud: {(state == 1 ? "iOS views" + (PR_HudGlass() == 1 ? ", Liquid Glass" : ", blur materials") : "unavailable, IMGUI")}");
                }
            }
            return state == 1;
        }
    }
    // the player's choice (pause sheet), saved
    public static bool Wanted {
        get => PlayerPrefs.GetInt("hud.native", 1) == 1;
        set { PlayerPrefs.SetInt("hud.native", value ? 1 : 0); PlayerPrefs.Save(); }
    }
    static int activeFrame = -1; static bool active;
    public static bool Active {                    // decided once per frame, so a frame is all one or the other
        get {
            if (activeFrame != Time.frameCount) { activeFrame = Time.frameCount; active = Available && Wanted; }
            return active;
        }
    }
    public static bool LiquidGlass => Available && PR_HudGlass() == 1;

    // ------------------------------------------------------------ one frame of elements
    struct Slot {
        public int type, style, font, align; public float x, y, w, h, radius, rot, pvx, pvy, scale;
        public Color c; public string text;
    }
    static Slot[] slots = new Slot[64];
    static int used, shown;
    static bool inFrame;
    // the current transform for the elements that follow (Hud.BeginRotate / BeginScale), pixels
    public static float Rot, PivotX, PivotY, Scale = 1f;

    public static void Begin() {
        if (!Active) return;
        PR_HudBegin(Screen.width);
        used = 0; inFrame = true;
        Rot = 0f; Scale = 1f; PivotX = PivotY = 0f;
    }

    public static void End() {
        if (!inFrame) {                            // switched off: hide whatever is still shown
            if (shown > 0 && Available) { PR_HudEnd(0); Forget(0); shown = 0; }
            return;
        }
        inFrame = false;
        if (used < shown) { PR_HudEnd(used); Forget(used); }
        shown = used;
    }

    static void Forget(int from) { for (int i = from; i < slots.Length; i++) slots[i].type = 0; }

    static ref Slot Next() {
        if (used >= slots.Length) System.Array.Resize(ref slots, slots.Length * 2);
        return ref slots[used++];
    }

    // glass, shape, border or switch at a pixel rect; style = Hud.Kind for glass
    public static void Box(int type, int style, Rect px, float radiusPx, Color c) {
        if (!inFrame) return;
        int i = used;
        ref var s = ref Next();
        if (s.type == type && s.style == style && s.x == px.x && s.y == px.y && s.w == px.width && s.h == px.height && s.radius == radiusPx
            && s.c == c && s.rot == Rot && s.pvx == PivotX && s.pvy == PivotY && s.scale == Scale) return;
        s.type = type; s.style = style; s.x = px.x; s.y = px.y; s.w = px.width; s.h = px.height; s.radius = radiusPx; s.c = c;
        s.rot = Rot; s.pvx = PivotX; s.pvy = PivotY; s.scale = Scale; s.text = null;
        PR_HudBox(i, type, style, px.x, px.y, px.width, px.height, radiusPx, c.r, c.g, c.b, c.a, Rot, PivotX, PivotY, Scale);
    }

    // a line of text: x and the baseline in pixels; align -1 left, 0 centre, 1 right
    public static void Label(string text, int font, float sizePx, int align, float x, float baseline, Color c) {
        if (!inFrame) return;
        int i = used;
        ref var s = ref Next();
        if (s.type == 10 && s.font == font && s.w == sizePx && s.align == align && s.x == x && s.y == baseline && s.c == c
            && s.rot == Rot && s.pvx == PivotX && s.pvy == PivotY && s.scale == Scale && s.text == text) return;
        bool sameText = s.type == 10 && s.text == text;   // only moved or recoloured: no text to send
        s.type = 10; s.font = font; s.w = sizePx; s.align = align; s.x = x; s.y = baseline; s.c = c;
        s.rot = Rot; s.pvx = PivotX; s.pvy = PivotY; s.scale = Scale; s.text = text;
        PR_HudLabel(i, sameText ? null : Utf8(text), font, sizePx, align, x, baseline, c.r, c.g, c.b, c.a, Rot, PivotX, PivotY, Scale);
    }

    // text width in pixels in the native font
    public static float Measure(string text, int font, float sizePx) => Available ? PR_HudMeasure(Utf8(text), font, sizePx) : 0f;

    static byte[] Utf8(string s) {
        int n = System.Text.Encoding.UTF8.GetByteCount(s ?? "");
        var b = new byte[n + 1];
        if (n > 0) System.Text.Encoding.UTF8.GetBytes(s, 0, s.Length, b, 0);
        return b;
    }
}
