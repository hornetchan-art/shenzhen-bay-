using System.Collections;
using UnityEngine;

// Headless start-up test for CI (no GPU needed):
//   ShenzhenBay -batchmode -nographics -smoketest -logFile -
// Checks that the menu comes up, then loads each map until it is ready, logging
// "SMOKE ..." lines and every error/exception, and quits with code 0 (ok) or 1.
public class SmokeTest : MonoBehaviour {
    static int errors;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Install() {
        if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-smoketest") < 0) return;
        Application.logMessageReceived += (msg, stack, type) => {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) errors++;
        };
        var go = new GameObject("SmokeTest");
        DontDestroyOnLoad(go);
        go.AddComponent<SmokeTest>();
    }

    IEnumerator Start() {
        var t0 = Time.realtimeSinceStartup;
        yield return Frames(5);
        var menu = FindAnyObjectByType<GameMenu>();
        Debug.Log($"SMOKE menu {(menu != null ? "ok" : "MISSING")} after {Time.realtimeSinceStartup - t0:0.0}s errors={errors}");
        bool ok = menu != null;
        foreach (var map in new[] { "peak", "binhai", "corridor" }) {
            menu = FindAnyObjectByType<GameMenu>();
            if (menu == null) { Debug.Log("SMOKE no menu to launch " + map); ok = false; break; }
            int before = errors; float t = Time.realtimeSinceStartup;
            menu.Launch(map);
            PeakRoadGame game = null;
            while (Time.realtimeSinceStartup - t < 300f) {
                yield return null;
                game = FindAnyObjectByType<PeakRoadGame>();
                if (game != null && game.Ready) break;
            }
            bool ready = game != null && game.Ready;
            Debug.Log($"SMOKE {map} ready={ready} in {Time.realtimeSinceStartup - t:0.0}s new errors={errors - before} status={(game != null ? game.Status() : "no game")}");
            if (ready) Debug.Log($"SMOKE {map} memory: {MemoryReport()}");
            ok &= ready && errors == before;
            if (ready) {   // drive a little
                game.autoGas = true; game.autoSteer = true;
                yield return Frames(120);
                game.autoGas = false;
                Debug.Log($"SMOKE {map} after driving: {game.Status()} errors={errors}");
                if (map == "binhai") Debug.Log("SMOKE binhai " + game.ProbeRoute(200));
                if (map == "corridor") {
                    Debug.Log("SMOKE corridor " + game.ProbeRoute(400));
                    // drive a little at each checkpoint: bridge, highway, Ting Kau, Tsing Kwai, harbour tunnel exit, Peak Road
                    foreach (var f in new[] { 0.12f, 0.201f, 0.386f, 0.561f, 0.731f, 0.86f, 0.948f, 0.99f }) {
                        game.TeleportForTest(f * game.RouteLength);
                        game.autoGas = true;
                        yield return Frames(90);
                        game.autoGas = false;
                        Debug.Log($"SMOKE corridor at {f:0.000}: {game.Status()} errors={errors}");
                    }
                    ok &= errors == before;
                }
            }
            GameMenu.BackToMenu();
            yield return Frames(10);
        }
        Debug.Log($"SMOKE done ok={ok} errors={errors} total {Time.realtimeSinceStartup - t0:0.0}s");
        Application.Quit(ok ? 0 : 1);
    }

    static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

    // mesh sizes in the scene (vertex/index buffers, estimated) and the engine's own counters
    static string MemoryReport() {
        long verts = 0, idx = 0; int meshes = 0;
        foreach (var mf in FindObjectsByType<MeshFilter>(FindObjectsSortMode.None)) {
            var m = mf.sharedMesh; if (m == null) continue;
            meshes++; verts += m.vertexCount;
            for (int i = 0; i < m.subMeshCount; i++) idx += m.GetIndexCount(i);
        }
        long est = verts * 40 + idx * 4;   // position, normal, uv, colour + 32-bit indices
        const float MB = 1024f * 1024f;
        return $"{meshes} meshes, {verts / 1e6f:0.00} M vertices, {idx / 3e6f:0.00} M triangles, mesh data ~{est / MB:0} MB; " +
               $"allocated {UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / MB:0} MB, reserved {UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong() / MB:0} MB, " +
               $"managed {UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() / MB:0} MB";
    }
}
