using UnityEngine;

// The command line (-corridor, -autoshot ..., -smoketest, -safe-insets, -nophoto), also on iOS:
// in the iOS Simulator (autoshot.yml mode sim) IL2CPP's Environment.GetCommandLineArgs() did not
// include the arguments simctl passes, so on iOS they come from NSProcessInfo as well
// (Plugins/iOS/ThermalState.mm, PR_LaunchArgs).
public static class LaunchArgs {
#if UNITY_IOS && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("__Internal")] static extern int PR_LaunchArgs(byte[] buf, int len);
#endif
    static string[] args;

    public static string[] Get() {
        if (args != null) return args;
        args = System.Environment.GetCommandLineArgs();
#if UNITY_IOS && !UNITY_EDITOR
        try {   // NSProcessInfo.arguments: the executable, then everything the app was launched with
            var buf = new byte[16384];
            int n = PR_LaunchArgs(buf, buf.Length);
            if (n > 0) {
                var native = System.Text.Encoding.UTF8.GetString(buf, 0, System.Math.Min(n, buf.Length - 1)).Split('\n');
                if (native.Length > args.Length) args = native;
            }
        } catch (System.Exception e) { Debug.LogWarning("LaunchArgs: " + e.Message); }
#endif
        if (args.Length > 1) Debug.Log("LaunchArgs: " + string.Join(" ", args, 1, args.Length - 1));
        return args;
    }

    public static bool Has(string flag) => System.Array.IndexOf(Get(), flag) >= 0;

    public static string After(string flag) {
        var a = Get();
        for (int i = 0; i < a.Length - 1; i++) if (a[i] == flag) return a[i + 1];
        return null;
    }
}
