using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
public static class BuildScript {
    // All materials are created in code via Shader.Find, so nothing in the
    // scene references these shaders and the player build strips them:
    // Shader.Find("Standard") returns null at runtime and the game crashes
    // in CityBuilder.Awake. Force-include them before every build.
    public static void EnsureShaders() {
        var gs = AssetDatabase.LoadAssetAtPath<Object>("ProjectSettings/GraphicsSettings.asset");
        var so = new SerializedObject(gs);
        var list = so.FindProperty("m_AlwaysIncludedShaders");
        foreach (var name in new[] { "Standard", "ShenzhenBay/FacadeVertexColor",
                                     // Peak Road: photomesh, lights, blob shadow. (Not "GUI/Text Shader":
                                     // it lives in the default resources and listing it breaks writing
                                     // unity_builtin_extra; dynamic fonts bring their own material.)
                                     // "Standard" stays for lan's code, which creates Standard materials
                                     // (converted to URP Lit at run time, see Urp.ConvertStandard).
                                     "Unlit/Texture", "Unlit/Color", "Unlit/Transparent", "Skybox/Procedural" }) {
            // PeakRoad/TerrainBlend and PeakRoad/Foliage are included through the material
            // assets in Resources/PeakRoad/materials instead. Force-including them (all variants,
            // loaded at app start) coincided with the iOS build going black before the menu.
            var shader = Shader.Find(name);
            if (shader == null) { Debug.LogError("Shader not found in editor: " + name); continue; }
            bool present = false;
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).objectReferenceValue == shader) present = true;
            if (!present) {
                list.InsertArrayElementAtIndex(list.arraySize);
                list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = shader;
                Debug.Log("AlwaysIncludedShaders += " + name);
            }
        }
        so.ApplyModifiedProperties();
        AssetDatabase.SaveAssets();
    }

    // The project renders with URP (Assets/Settings/URP.asset, set in Graphics settings) in linear
    // colour space. Make sure URP's global settings asset exists (URP creates it when the pipeline
    // is first used in the editor; a fresh CI checkout may not have done that yet) and log the setup.
    public static void EnsureURP() {
        var rp = UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline;
        if (rp == null) {
            rp = AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.RenderPipelineAsset>("Assets/Settings/URP.asset");
            if (rp != null) UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline = rp;
        }
        // (internal class: by name)
        var gsType = typeof(UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset).Assembly
            .GetType("UnityEngine.Rendering.Universal.UniversalRenderPipelineGlobalSettings");
        var ensure = gsType?.GetMethod("Ensure", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        Object gs = null;
        try { gs = ensure?.Invoke(null, new object[] { true }) as Object; }
        catch (System.Exception e) { Debug.LogWarning("URP global settings: " + e.Message); }
        AssetDatabase.SaveAssets();
        Debug.Log($"URP setup: pipeline {(rp != null ? AssetDatabase.GetAssetPath(rp) : "NONE")}, global settings {(gs != null ? AssetDatabase.GetAssetPath(gs) : "?")}, colour space {PlayerSettings.colorSpace}");
        if (rp == null) { Debug.LogError("URP pipeline asset missing"); EditorApplication.Exit(1); }
    }

    // Surface build errors where CI can read them (annotations): the
    // game-ci log itself is not visible without a GitHub login.
    static void LogBuildReport(UnityEditor.Build.Reporting.BuildReport report) {
        Debug.Log("BUILD RESULT: " + report.summary.result + " size=" + report.summary.totalSize);
        var lines = new System.Collections.Generic.List<string>();
        foreach (var step in report.steps)
            foreach (var msg in step.messages)
                if (msg.type == LogType.Error || msg.type == LogType.Exception || msg.type == LogType.Assert)
                    lines.Add(step.name + ": " + msg.content);
        try {
            System.IO.Directory.CreateDirectory("Build");
            System.IO.File.WriteAllLines("Build/build-errors.txt", lines);
        } catch (System.Exception e) { Debug.LogWarning("build-errors.txt: " + e.Message); }
        foreach (var l in lines) Debug.LogError("BUILDSTEP " + l);
    }

    public static void BuildLinux() {
        EnsureShaders();
        EnsureURP();
        // Build the committed scene, same as BuildIOS. (Creating and saving a new scene here
        // before BuildPlayer made writing unity_builtin_extra fail with m_LockCount != 0.)
        var opts = new BuildPlayerOptions {
            scenes = new[] { "Assets/Main.unity" },
            locationPathName = "Build/Linux/ShenzhenBay",
            target = BuildTarget.StandaloneLinux64,
            options = BuildOptions.None
        };
        var report = BuildPipeline.BuildPlayer(opts);
        LogBuildReport(report);
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            EditorApplication.Exit(1);
    }
    public static void BuildIOS() => BuildIOSTo("Build/iOS", false);

    // the same game for the iOS Simulator on Apple silicon (CI screenshots of the HUD as iOS draws
    // it: .github/workflows/autoshot.yml mode sim)
    public static void BuildIOSSimulator() => BuildIOSTo("Build/iOSSim", true);

    static void BuildIOSTo(string path, bool simulator) {
        EnsureShaders();
        EnsureURP();
        PlayerSettings.applicationIdentifier = "com.hornetchan.shenzhenbay";
        PlayerSettings.iOS.targetOSVersionString = "15.0";
        PlayerSettings.iOS.sdkVersion = simulator ? iOSSdkVersion.SimulatorSDK : iOSSdkVersion.DeviceSDK;
        if (simulator) {   // (by name, so this file still compiles if the setting is named differently)
            var arch = typeof(PlayerSettings.iOS).GetProperty("simulatorSdkArchitecture", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
            if (arch != null && arch.PropertyType.IsEnum && System.Enum.IsDefined(arch.PropertyType, "ARM64")) arch.SetValue(null, System.Enum.Parse(arch.PropertyType, "ARM64"));
            Debug.Log("iOS Simulator SDK, architecture " + (arch != null ? arch.GetValue(null) : "default"));
        }
        // BaySpeed 湾区极速: product name + acid-green flat icon (U9X side, Ferris wheel)
        PlayerSettings.productName = "湾区极速";
        var icon = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/AppIcon/BaySpeed-icon-1024.png");
        if (icon != null) {
            // every iOS icon slot (iPhone, iPad, Spotlight, Settings, notifications, App Store) from
            // the 1024 px icon, so Unity writes every size into the Xcode project. SetIcons with one
            // texture was ignored (it assigns a list only as long as GetIconSizes). The pixels Unity
            // scales come out solid black on the CI editor, so IosAppIcon.cs rewrites them after the build
            var ios = UnityEditor.Build.NamedBuildTarget.iOS; int slots = 0;
            foreach (var kind in PlayerSettings.GetSupportedIconKinds(ios)) {
                var icons = PlayerSettings.GetPlatformIcons(ios, kind);
                foreach (var ic in icons) ic.SetTexture(icon, 0);
                PlayerSettings.SetPlatformIcons(ios, kind, icons);
                slots += icons.Length;
            }
            Debug.Log($"BaySpeed icon: {slots} iOS icon slots");
        }
        else Debug.LogWarning("BaySpeed icon missing");
        IosThermalFrameRate.DisableThermalCap();   // no 30 fps cap when the phone gets warm (see that file)
        var opts = new BuildPlayerOptions {
            scenes = new[] { "Assets/Main.unity" },
            locationPathName = path,
            target = BuildTarget.iOS,
            options = BuildOptions.None
        };
        var report = BuildPipeline.BuildPlayer(opts);
        LogBuildReport(report);
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            EditorApplication.Exit(1);
    }
}
