using System;
using UnityEngine;

// The built-in IMGUI font has no Chinese glyphs, so labels like "检查点" render as
// boxes on iPhone. Use a CJK font the device already has (nothing to ship or license):
// PingFang on iOS/macOS, Noto CJK on Android/Linux, YaHei on Windows.
// Call UiFont.Apply() at the top of every OnGUI, before any GUIStyle is created,
// because new GUIStyle(GUI.skin.x) copies the skin's font at construction time.
public static class UiFont {
    static readonly string[] Preferred = {
        "PingFang SC", "PingFang HK", "PingFang TC", "Heiti SC", "Hiragino Sans GB",
        "Noto Sans CJK SC", "Noto Sans SC", "Source Han Sans SC", "Microsoft YaHei", "Arial Unicode MS",
    };
    static readonly string[] Hints = { "PingFang", "Heiti", "Hiragino", "CJK", "Han Sans", "YaHei", "Noto Sans SC", "Droid Sans Fallback" };
    static Font font;
    static bool tried;

    // a CJK-capable font (also usable for TextMesh), or null if none is installed
    public static Font Get() {
        if (tried) return font;
        tried = true;
        string pick = null;
        try {
            var installed = Font.GetOSInstalledFontNames();
            foreach (var p in Preferred)
                if (Array.IndexOf(installed, p) >= 0) { pick = p; break; }
            if (pick == null)
                foreach (var name in installed) {
                    foreach (var h in Hints) if (name.IndexOf(h, StringComparison.OrdinalIgnoreCase) >= 0) { pick = name; break; }
                    if (pick != null) break;
                }
        } catch (Exception e) { Debug.LogWarning("UiFont: " + e.Message); }
        if (pick != null) font = Font.CreateDynamicFontFromOSFont(pick, 32);
        Debug.Log("UiFont: " + (pick ?? "no CJK system font found"));
        return font;
    }

    public static void Apply() {
        var f = Get();
        if (f != null && GUI.skin.font != f) GUI.skin.font = f;
    }
}
