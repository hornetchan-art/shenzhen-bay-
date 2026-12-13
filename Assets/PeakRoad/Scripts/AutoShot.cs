using System.Collections;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using Debug = UnityEngine.Debug;

// Automated visual check for CI (no device needed):
//   ShenzhenBay -autoshot <dir>
// Visits a few points on Peak Road, drives a short stretch, writes JPG screenshots and a
// status log into <dir>, then quits. CI renders in software (llvmpipe), where a frame can
// take seconds, so waits count frames and the simulation runs at a fixed step.
public class AutoShot : MonoBehaviour {
    // watchdog: a background thread reports progress even if the main thread stalls
    public static volatile int frames;
    public static volatile string phase = "init";
    System.Threading.Timer watchdog;
    void Update() { frames++; }
    void OnDestroy() { watchdog?.Dispose(); }

    IEnumerator Start() {
        watchdog = new System.Threading.Timer(_ => Debug.Log($"AUTOSHOT watchdog frames={frames} phase={phase}"), null, 15000, 30000);
        var args = System.Environment.GetCommandLineArgs();
        string dir = "autoshot";
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-autoshot") dir = args[i + 1];
        Directory.CreateDirectory(dir);
        QualitySettings.shadows = ShadowQuality.Disable;
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        var game = GetComponent<PeakRoadGame>();
        game.fixedStep = 1f / 30f; // deterministic: every frame advances 1/30 s
        game.hud = false;          // first shot without the HUD (diagnoses GUI stalls), then on
        var log = new StringWriter();
        var clock = Stopwatch.StartNew();
        Debug.Log("AUTOSHOT start");
        yield return Frames(3);

        float[] stops = { 8f, 620f, 1650f, 2700f, 3600f };
        for (int k = 0; k < stops.Length; k++) {
            phase = "teleport " + k;
            game.Teleport(stops[k]);
            yield return Frames(3);
            yield return Shot(dir, $"{k:00}_s{stops[k]:0000}_parked", game, log, clock);
            game.hud = true;
            game.autoGas = true; game.autoSteer = true;
            yield return Frames(90);      // 3 s of driving
            game.autoGas = false;
            yield return Frames(2);
            yield return Shot(dir, $"{k:00}_s{stops[k]:0000}_driving", game, log, clock);
            game.autoSteer = false;
        }
        File.WriteAllText(Path.Combine(dir, "status.txt"), log.ToString());
        Debug.Log("AUTOSHOT DONE\n" + log);
        Application.Quit(0);
    }

    static float lastFrameLog;
    static IEnumerator Frames(int n) {
        for (int i = 0; i < n; i++) {
            yield return null;
            if (Time.realtimeSinceStartup - lastFrameLog > 20f) {
                lastFrameLog = Time.realtimeSinceStartup;
                Debug.Log($"AUTOSHOT frame {Time.frameCount} t={Time.realtimeSinceStartup:0}s dt={Time.unscaledDeltaTime:0.00}s");
            }
        }
    }

    IEnumerator Shot(string dir, string name, PeakRoadGame game, StringWriter log, Stopwatch clock) {
        phase = "shot wait " + name;
        yield return new WaitForEndOfFrame();
        phase = "shot read " + name;
        // read the back buffer (the ScreenCapture module is not in this project's packages)
        var tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
        tex.Apply();
        File.WriteAllBytes(Path.Combine(dir, name + ".jpg"), tex.EncodeToJPG(82));
        Destroy(tex);
        string line = $"{name}: {game.Status()} frame={Time.frameCount} wall={clock.Elapsed.TotalSeconds:0}s";
        log.WriteLine(line);
        Debug.Log("AUTOSHOT " + line);
    }
}
