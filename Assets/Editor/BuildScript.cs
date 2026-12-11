using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
public static class BuildScript {
    public static void BuildLinux() {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        EditorSceneManager.SaveScene(scene, "Assets/Main.unity");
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
