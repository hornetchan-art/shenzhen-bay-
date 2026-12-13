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
                                     "Unlit/Texture", "Unlit/Color", "Unlit/Transparent" }) {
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

    public static void BuildLinux() {
        EnsureShaders();
        // Build the committed scene, same as BuildIOS. (Creating and saving a new scene here
        // before BuildPlayer made writing unity_builtin_extra fail with m_LockCount != 0.)
        var opts = new BuildPlayerOptions {
            scenes = new[] { "Assets/Main.unity" },
            locationPathName = "Build/Linux/ShenzhenBay",
            target = BuildTarget.StandaloneLinux64,
            options = BuildOptions.None
        };
        var report = BuildPipeline.BuildPlayer(opts);
        Debug.Log("BUILD RESULT: " + report.summary.result + " size=" + report.summary.totalSize);
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            EditorApplication.Exit(1);
    }
    public static void BuildIOS() {
        EnsureShaders();
        PlayerSettings.applicationIdentifier = "com.hornetchan.shenzhenbay";
        PlayerSettings.iOS.targetOSVersionString = "15.0";
        var opts = new BuildPlayerOptions {
            scenes = new[] { "Assets/Main.unity" },
            locationPathName = "Build/iOS",
            target = BuildTarget.iOS,
            options = BuildOptions.None
        };
        var report = BuildPipeline.BuildPlayer(opts);
        Debug.Log("BUILD RESULT: " + report.summary.result + " size=" + report.summary.totalSize);
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            EditorApplication.Exit(1);
    }
}
