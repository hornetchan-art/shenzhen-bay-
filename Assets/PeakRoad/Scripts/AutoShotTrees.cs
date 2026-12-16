using System.Collections;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using Debug = UnityEngine.Debug;

// -autoshot-trees (autoshot.yml mode trees): five tree spots along the route, measured and
// photographed the same way before and after the HD trees. Per spot: frame stats at Detail 0, 1, 2
// with the phone's view distance, then three shots at Detail 0: the chase camera, close (9 m from
// the tree nearest the car) and wide (above and behind the car).
public partial class AutoShot {
    IEnumerator TreeSpots(string dir, PeakRoadGame game, StringWriter log, Stopwatch clock) {
        game.hud = false;
        bool traffic = Traffic.On;
        Traffic.On = false;
        _ = Urp.DrawCalls;   // start the render counters now (the first reading of a new counter is 0)
        var spots = new (string name, float s)[] {
            ("trees_01_dongbin", 3100f),
            ("trees_02_ping_ha", 14400f),
            ("trees_03_tsing_long", 25200f),
            ("trees_04_tsing_kwai", 36400f),
            ("trees_05_magazine_gap", 50500f),
        };
        foreach (var sp in spots) {
            phase = "trees " + sp.name;
            game.TeleportForTest(sp.s);
            yield return Frames(3);
            var cam = game.Cam;
            if (cam != null) {
                float keep = cam.farClipPlane;
                cam.farClipPlane = game.map.FogEnd + 500f;
                // the car's reflection probe renders one cube face per frame (time-sliced) and adds a
                // different number of draws each frame (trees are not in it): off while measuring
                var probes = FindObjectsByType<ReflectionProbe>(FindObjectsSortMode.None);
                foreach (var rp in probes) rp.enabled = false;
                for (int d = 0; d <= 2; d++) {
                    Urp.SetDetailForTest(d);
                    foreach (var t in TreeImpostors.All) t.RefreshForTest();
                    yield return MeasureFrames();
                    int n = 0;
                    foreach (var t in TreeImpostors.All) n += t.CountWithinForTest(cam.transform.position, 60f);
                    string line = $"{sp.name} detail {d}: {meanDraws} draw calls, {meanTris / 1e6f:0.00}M triangles, {Urp.MemoryMB} MB; trees within 60 m {n}; {TreeDraws(cam)}; {TreeImpostors.StatsLine()}";
                    log.WriteLine(line); Debug.Log("AUTOSHOT " + line);
                }
                // speed rule: above the band where the near models give way to impostors (the detail
                // lines above are the car standing, below the band: every speed under SpeedFrom
                // selects the same near models)
                foreach (float kmh in new[] { TreeModels.SpeedTo + 30f })
                    for (int d = 0; d <= 1; d++) {
                        TreeModels.SpeedForTest = kmh;
                        Urp.SetDetailForTest(d);
                        foreach (var t in TreeImpostors.All) t.RefreshForTest();
                        yield return MeasureFrames();
                        string line = $"{sp.name} speed {kmh:0} km/h detail {d}: {meanDraws} draw calls, {meanTris / 1e6f:0.00}M triangles; {TreeDraws(cam)}; {TreeModels.Stats}";
                        log.WriteLine(line); Debug.Log("AUTOSHOT " + line);
                    }
                TreeModels.SpeedForTest = -1f;
                Urp.SetDetailForTest(0);
                foreach (var t in TreeImpostors.All) t.RefreshForTest();
                cam.farClipPlane = keep;
                foreach (var rp in probes) rp.enabled = true;
                yield return Frames(2);
            }
            yield return Shot(dir, $"{sp.name}_chase", game, log, clock);
            var car = game.CarTransform;
            if (car == null || cam == null) continue;

            // close: 9 m from the tree nearest the car, towards the car, at eye height
            bool found = false; Vector3 tb = default; float th = 0, best = float.MaxValue;
            foreach (var t in TreeImpostors.All) {
                if (!t.NearestForTest(car.position, 40f, out var b, out var h)) continue;
                var dd = b - car.position; dd.y = 0;
                if (dd.sqrMagnitude < best) { best = dd.sqrMagnitude; tb = b; th = h; found = true; }
            }
            if (found) {
                game.enabled = false;                   // the camera stays where it is put
                var toCar = car.position - tb; toCar.y = 0;
                toCar = toCar.sqrMagnitude > 1e-6f ? toCar.normalized : -car.forward;
                cam.transform.position = tb + toCar * 9f + Vector3.up * 1.7f;
                cam.transform.LookAt(tb + Vector3.up * (0.45f * th));
                yield return Frames(3);
                yield return Shot(dir, $"{sp.name}_close", game, log, clock);
                game.enabled = true;
                yield return Frames(1);
            } else {
                string line = $"{sp.name} close: no tree within 40 m";
                log.WriteLine(line); Debug.Log("AUTOSHOT " + line);
            }

            // wide: 7 m up and 14 m behind the car, aimed 70 m ahead
            game.enabled = false;
            var p = car.position;
            var f = car.forward; f.y = 0; f.Normalize();
            cam.transform.position = p + Vector3.up * 7f - f * 14f;
            cam.transform.LookAt(p + f * 70f + Vector3.up * 2f);
            yield return Frames(3);
            yield return Shot(dir, $"{sp.name}_wide", game, log, clock);
            game.enabled = true;
            yield return Frames(1);
        }
        Traffic.On = traffic;
    }

    // draw calls and triangles of a setting: the mean of MeanFrames frames after 2 settling frames.
    // In CI (lavapipe, ~20 s a frame) a frame's counters are taken while the render thread may still
    // be drawing it, so one frame's draws are split with the next (seen: 1292 then 37 at the same
    // settings); the mean over consecutive frames of a still scene does not depend on the split.
    // the trees' own draws and triangles, counted on the CPU (the same in every frame, unlike the
    // frame counters above): shown chunk meshes in the view frustum plus the near-model batches
    readonly Plane[] treePlanes = new Plane[6];
    string TreeDraws(Camera cam) {
        GeometryUtility.CalculateFrustumPlanes(cam, treePlanes);
        int draws = 0; long tris = 0;
        foreach (var t in TreeImpostors.All) { t.FrustumForTest(treePlanes, out int d, out long n); draws += d; tris += n; }
        draws += TreeModels.LastDraws; tris += TreeModels.LastTris;
        return $"tree draws {draws}, {tris / 1e3f:0.0}k tree triangles";
    }

    const int MeanFrames = 3;
    static Unity.Profiling.ProfilerRecorder meanDrawRec, meanTriRec;
    long meanDraws, meanTris;
    IEnumerator MeasureFrames() {
        if (!meanDrawRec.Valid) {
            meanDrawRec = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Draw Calls Count", MeanFrames);
            meanTriRec = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Triangles Count", MeanFrames);
        }
        yield return Frames(2 + MeanFrames);
        meanDraws = Mean(meanDrawRec); meanTris = Mean(meanTriRec);
    }
    static long Mean(Unity.Profiling.ProfilerRecorder r) {
        if (!r.Valid || r.Count == 0) return -1;
        long sum = 0;
        for (int i = 0; i < r.Count; i++) sum += r.GetSample(i).Value;
        return sum / r.Count;
    }
}
