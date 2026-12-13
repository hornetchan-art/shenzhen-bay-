using UnityEngine;

// The built-in IMGUI font has no Chinese glyphs, so labels like "检查点" render as
// boxes on iPhone. Ship a small subset of Noto Sans SC (SIL Open Font License, see
// Resources/PeakRoad/UIFont-OFL.txt) with just the characters the UI uses.
// (Loading a system CJK font at runtime stalled the first frame on Linux, and system
// font names differ between devices, so the font is bundled instead.)
// Call UiFont.Apply() at the top of every OnGUI, before any GUIStyle is created,
// because new GUIStyle(GUI.skin.x) copies the skin's font at construction time.
public static class UiFont {
    static Font font;
    static bool tried;

    public static Font Get() {
        if (tried) return font;
        tried = true;
        font = Resources.Load<Font>("PeakRoad/UIFont");
        Debug.Log("UiFont: " + (font != null ? font.name : "bundled font missing"));
        return font;
    }

    public static void Apply() {
        var f = Get();
        if (f != null && GUI.skin.font != f) GUI.skin.font = f;
    }
}
