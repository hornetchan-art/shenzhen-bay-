using UnityEngine;

// The built-in IMGUI font has no Chinese glyphs, so labels like "检查点" render as
// boxes on iPhone. Use the device's own CJK system font instead (no font asset to
// ship or license): PingFang on iOS/macOS, Noto CJK on Android/Linux, YaHei on Windows.
// Call UiFont.Apply() at the top of every OnGUI, before any GUIStyle is created,
// because new GUIStyle(GUI.skin.x) copies the skin's font at construction time.
public static class UiFont {
    static Font font;
    static bool tried;

    // the CJK-capable font (also usable for TextMesh), or null if none was found
    public static Font Get() {
        if (!tried) {
            tried = true;
            font = Font.CreateDynamicFontFromOSFont(new[] {
                "PingFang SC", "Heiti SC", "Noto Sans CJK SC", "Noto Sans SC",
                "Source Han Sans SC", "Microsoft YaHei", "Arial Unicode MS",
            }, 32);
        }
        return font;
    }

    public static void Apply() {
        var f = Get();
        if (f != null && GUI.skin.font != f) GUI.skin.font = f;
    }
}
