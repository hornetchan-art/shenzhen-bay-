using UnityEditor;
using UnityEditor.Callbacks;
#if UNITY_IOS
using UnityEditor.iOS.Xcode;
#endif

// Let the player drop GLB/KN5 car files into the app from the iOS Files app
// (On My iPhone > 湾区极速); the garage scans that Documents folder.
public static class IosFileSharing {
    [PostProcessBuild(10)]
    public static void OnPostprocessBuild(BuildTarget target, string path) {
#if UNITY_IOS
        if (target != BuildTarget.iOS) return;
        string plistPath = path + "/Info.plist";
        var plist = new PlistDocument();
        plist.ReadFromFile(plistPath);
        plist.root.SetBoolean("UIFileSharingEnabled", true);
        plist.root.SetBoolean("LSSupportsOpeningDocumentsInPlace", true);
        plist.WriteToFile(plistPath);
#endif
    }
}
