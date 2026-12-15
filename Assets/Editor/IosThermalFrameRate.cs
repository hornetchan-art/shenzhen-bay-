using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEngine;

// Unity 6.3 (since 6000.3.15) caps iOS games at 30 fps when the phone reaches the "serious"
// thermal state and at 15 fps at "critical", whatever Application.targetFrameRate asks for
// (Classes/UnityAppController+Thermal.mm in the generated Xcode project). That was the drop to
// 30 fps after a while on Hong Kong Island with the CPU and GPU only ~7 ms busy per frame. The
// game handles heat itself (Urp.UpdateFrameGuard lowers the quality, and asks for 30 fps only at
// "critical"), so:
//   - before the build, the player setting "Adjust iOS FPS based on thermal state" (6000.3.21+)
//     is switched off where this editor version has it (found by name);
//   - after the build, the generated method returns the requested frame rate unchanged.
// Workaround from Unity Discussions ("iOS locked at 30 FPS after upgrading from Unity 2022.3 LTS
// to Unity 6.3 LTS"); check the generated source again after Unity upgrades.
public static class IosThermalFrameRate {
    const string Source = "Classes/UnityAppController+Thermal.mm";
    const string Signature = "- (int)adjustFrameRateForThermalState:(int)targetFPS";

    // the player setting, by name (public in 6000.5+, maybe internal or missing in 6000.3)
    public static void DisableThermalCap() {
        const BindingFlags F = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        bool done = false;
        foreach (var t in new[] { typeof(PlayerSettings), typeof(PlayerSettings.iOS) }) {
            foreach (var p in t.GetProperties(F)) {
                if (p.PropertyType != typeof(bool) || !p.Name.ToLowerInvariant().Contains("thermal") || !p.CanWrite) continue;
                try { Debug.Log($"iOS thermal FPS: {t.Name}.{p.Name} was {p.GetValue(null)}, now false"); p.SetValue(null, false); done = true; }
                catch (Exception e) { Debug.LogWarning($"iOS thermal FPS: {t.Name}.{p.Name}: {e.Message}"); }
            }
        }
        // the serialized player settings: list (and switch off) anything thermal, so the CI log
        // shows the setting's name in this Unity version
        try {
            var asset = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
            if (asset != null && asset.Length > 0) {
                var so = new SerializedObject(asset[0]);
                var it = so.GetIterator();
                while (it.Next(true)) {
                    if (!it.name.ToLowerInvariant().Contains("thermal")) continue;
                    Debug.Log($"iOS thermal FPS: player setting {it.propertyPath} ({it.propertyType}) = {(it.propertyType == SerializedPropertyType.Boolean ? it.boolValue.ToString() : it.propertyType == SerializedPropertyType.Integer ? it.intValue.ToString() : "?")}");
                    if (it.propertyType == SerializedPropertyType.Boolean && it.boolValue) { it.boolValue = false; done = true; }
                }
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        } catch (Exception e) { Debug.LogWarning("iOS thermal FPS: player settings: " + e.Message); }
        Debug.Log("iOS thermal FPS: player setting " + (done ? "switched off" : "not found in this Unity version (the Xcode patch below handles it)"));
    }

    [PostProcessBuild(3)]
    public static void OnPostprocessBuild(BuildTarget target, string path) {
        if (target != BuildTarget.iOS) return;
        string file = Path.Combine(path, Source);
        if (!File.Exists(file)) { Debug.Log("iOS thermal FPS patch: " + Source + " not generated, nothing to patch"); return; }
        string src = File.ReadAllText(file);
        int start = src.IndexOf(Signature, StringComparison.Ordinal);
        int open = start < 0 ? -1 : src.IndexOf('{', start);
        int close = -1;
        if (open >= 0) {
            int depth = 0;
            for (int i = open; i < src.Length; i++) {
                if (src[i] == '{') depth++;
                else if (src[i] == '}' && --depth == 0) { close = i; break; }
            }
        }
        if (close < 0) { Debug.LogWarning("iOS thermal FPS patch: method not found in " + Source + ", left as generated"); return; }
        const string body = Signature + "\n{\n    return targetFPS;   // patched by IosThermalFrameRate.cs: the game handles heat itself\n}";
        File.WriteAllText(file, src.Substring(0, start) + body + src.Substring(close + 1));
        Debug.Log("iOS thermal FPS patch applied: Unity's 30/15 fps thermal cap removed");
    }
}
