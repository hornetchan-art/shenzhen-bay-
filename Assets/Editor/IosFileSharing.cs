using UnityEditor;
using UnityEditor.Callbacks;
#if UNITY_IOS
using UnityEditor.iOS.Xcode;
#endif

// Let the player drop GLB/FBX/KN5/ZIP/7Z car files into the app from the iOS
// Files app (On My iPhone > 湾区极速), and share them into the app from other
// apps ("Open in 湾区极速" in the share sheet, handled by CarImport.mm).
// The garage scans that Documents folder.
public static class IosFileSharing {
    [PostProcessBuild(10)]
    public static void OnPostprocessBuild(BuildTarget target, string path) {
#if UNITY_IOS
        if (target != BuildTarget.iOS) return;
        try {
        string plistPath = path + "/Info.plist";
        var plist = new PlistDocument();
        plist.ReadFromFile(plistPath);
        plist.root.SetBoolean("UIFileSharingEnabled", true);
        // pause sheet system-music next track (SystemMusic.mm)
        plist.root.SetString("NSAppleMusicUsageDescription", "在暂停菜单里控制系统音乐播放下一首");
        // Spotify App Remote (SpotifyMusic.mm): query the Spotify app and
        // receive its authorization redirect on our own URL scheme
        var querySchemes = plist.root.CreateArray("LSApplicationQueriesSchemes");
        querySchemes.AddString("spotify");
        var urlTypes = plist.root.CreateArray("CFBundleURLTypes");
        var spotifyUrl = urlTypes.AddDict();
        spotifyUrl.SetString("CFBundleURLName", "com.hornetchan.shenzhenbay");
        spotifyUrl.CreateArray("CFBundleURLSchemes").AddString("bayspeed-spotify");
        plist.root.SetBoolean("LSSupportsOpeningDocumentsInPlace", true);

        // document types we can open: our model/archive extensions
        string[] exts = { "glb", "fbx", "kn5", "zip", "7z", "rar" };
        var docTypes = plist.root.CreateArray("CFBundleDocumentTypes");
        var utis = plist.root.CreateArray("UTImportedTypeDeclarations");
        foreach (string ext in exts) {
            string uti = "com.bayspeed.car." + ext;
            var doc = docTypes.AddDict();
            doc.SetString("CFBundleTypeName", ext.ToUpperInvariant() + " car file");
            doc.SetString("CFBundleTypeRole", "Viewer");
            doc.SetString("LSHandlerRank", "Alternate");
            doc.CreateArray("LSItemContentTypes").AddString(uti);
            var decl = utis.AddDict();
            decl.SetString("UTTypeIdentifier", uti);
            decl.SetString("UTTypeDescription", ext.ToUpperInvariant() + " car file");
            decl.CreateArray("UTTypeConformsTo").AddString("public.data");
            decl.CreateDict("UTTypeTagSpecification")
                .CreateArray("public.filename-extension").AddString(ext);
        }
        plist.WriteToFile(plistPath);

        // MediaPlayer framework for the system-music plugin
        string projPath = path + "/Unity-iPhone.xcodeproj/project.pbxproj";
        var proj = new PBXProject();
        proj.ReadFromFile(projPath);
        string fwTarget = proj.GetUnityFrameworkTargetGuid();
        if (!proj.ContainsFramework(fwTarget, "MediaPlayer.framework"))
            proj.AddFrameworkToProject(fwTarget, "MediaPlayer.framework", false);
        // AVFoundation for the mix-with-other-music audio session
        if (!proj.ContainsFramework(fwTarget, "AVFoundation.framework"))
            proj.AddFrameworkToProject(fwTarget, "AVFoundation.framework", false);
        // Spotify iOS SDK asks for -ObjC (categories in SpotifyiOS)
        proj.AddBuildProperty(fwTarget, "OTHER_LDFLAGS", "-ObjC");
        proj.AddBuildProperty(proj.GetUnityMainTargetGuid(), "OTHER_LDFLAGS", "-ObjC");
        proj.WriteToFile(projPath);
        } catch (System.Exception ex) {
            UnityEngine.Debug.LogWarning("IosFileSharing: " + ex);
        }
#endif
    }
}
