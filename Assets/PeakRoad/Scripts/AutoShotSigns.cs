using System.Collections;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using Debug = UnityEngine.Debug;

// -autoshot-signs (autoshot.yml mode sign): the road signs at 11 real places along the route.
// Per spot: the car parked D before the sign, the full view's draw calls / triangles / memory with
// the signs hidden and shown, the game's chase shot, then a face shot from 1.4 m above the road
// with the panel's screen rectangle (read/tools/signcompare.py crops it).
public partial class AutoShot {
    static readonly string[] SignKinds = { "direction", "street", "speed" };

    IEnumerator SignSpots(string dir, PeakRoadGame game, StringWriter log, Stopwatch clock) {
        game.hud = false;
        // name, metres along the route, kind (0 direction, 1 street name, 2 speed), search radius:
        // hk_wkh_taikoktsui's sign stands 407 m from its spot (motorway setback + ramp curve)
        var spots = new (string name, float s, int kind, float radius)[] {
            ("sz_dongbin_shahe", 3170f, 0, 400f),
            ("sz_keyuan_dengliang", 2540f, 1, 400f),
            ("sz_side_link_70", 3280f, 2, 400f),
            ("hk_kswh_80", 10910f, 2, 400f),
            ("hk_ha_tsuen", 11030f, 0, 400f),
            ("hk_ylh_route3", 19470f, 0, 400f),
            ("hk_tlh_route9", 29380f, 0, 400f),
            ("hk_wkh_taikoktsui", 43520f, 0, 450f),
            ("hk_whc_central", 46820f, 0, 400f),
            ("hk_eastern_st", 47230f, 1, 400f),
            ("hk_robinson_garden", 49400f, 1, 400f),
        };
        var signs = game.Signs;
        if (signs == null || game.World == null) {
            log.WriteLine("sign: no RoadSigns loaded");
            File.WriteAllText(Path.Combine(dir, "status.txt"), log.ToString());
            yield break;
        }
        foreach (var sp in spots) {
            phase = "sign " + sp.name;
            string kind = SignKinds[sp.kind];
            game.TeleportForTest(sp.s);
            yield return Frames(2);
            var fwd = new Vector2(Mathf.Sin(game.Yaw), Mathf.Cos(game.Yaw));
            if (!signs.Find(game.CarXZ, fwd, sp.kind, sp.radius, out var v)) {
                string none = $"sign {sp.name}: NO {kind} sign within {sp.radius:0} m";
                log.WriteLine(none); Debug.Log("AUTOSHOT " + none);
                File.WriteAllText(Path.Combine(dir, "status.txt"), log.ToString());
                continue;
            }
            float dist = Vector2.Distance(game.CarXZ, new Vector2(v.anchor.x, v.anchor.z));
            var td = new Vector2(Mathf.Sin(v.travelYaw), Mathf.Cos(v.travelYaw));
            float D = v.kind == 0 ? 70f : 25f, D2 = v.kind == 0 ? 30f : 12f;
            game.PlaceOnRoadForTest(new Vector2(v.anchor.x, v.anchor.z) - td * D, v.travelYaw * Mathf.Rad2Deg, v.anchor.y);
            yield return Frames(3);

            // full view (the phone's whole view distance) with the signs hidden, then shown
            var cam = game.Cam;
            if (cam != null) {
                float keep = cam.farClipPlane;
                cam.farClipPlane = game.map.FogEnd + 500f;
                signs.Visible = false;
                yield return Frames(2);
                long dc0 = Urp.DrawCalls, tr0 = Urp.Triangles, mb0 = Urp.MemoryMB;
                signs.Visible = true;
                yield return Frames(2);
                long dc1 = Urp.DrawCalls, tr1 = Urp.Triangles, mb1 = Urp.MemoryMB;
                cam.farClipPlane = keep;
                string full = $"sign {sp.name} full view: off {dc0} draw calls, {tr0 / 1e6f:0.000}M triangles, {mb0} MB / " +
                              $"on {dc1} draw calls, {tr1 / 1e6f:0.000}M triangles, {mb1} MB / " +
                              $"delta {dc1 - dc0} draw calls, {(tr1 - tr0) / 1e3f:0.0}k triangles, {mb1 - mb0} MB";
                log.WriteLine(full); Debug.Log("AUTOSHOT " + full);
            }
            yield return Shot(dir, $"{sp.name}_chase", game, log, clock);

            // face shot: the camera on the anchor line D2 before the sign, 1.4 m above the road
            string rect = "rect=none";
            if (cam != null) {
                game.enabled = false;                   // the camera stays where it is put
                var wt = game.World.transform;          // data frame -> render frame (floating origin)
                var a = v.anchor - new Vector3(td.x, 0f, td.y) * D2 + Vector3.up * 1.4f;
                cam.transform.position = wt.TransformPoint(a);
                cam.transform.LookAt(wt.TransformPoint(v.panelCentre));
                yield return Frames(3);
                var n = new Vector3(Mathf.Sin(v.panelYaw), 0f, Mathf.Cos(v.panelYaw));
                var r = Vector3.Cross(Vector3.up, n);
                float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                bool front = true;
                for (int c = 0; c < 4; c++) {
                    var q = v.panelCentre + r * (v.panelSize.x * ((c & 1) == 0 ? -0.5f : 0.5f)) + Vector3.up * (v.panelSize.y * (c < 2 ? -0.5f : 0.5f));
                    var sp3 = cam.WorldToScreenPoint(wt.TransformPoint(q));
                    if (sp3.z <= 0f) front = false;
                    float iy = Screen.height - sp3.y;  // image rows from the top, as in the JPG
                    x0 = Mathf.Min(x0, sp3.x); x1 = Mathf.Max(x1, sp3.x); y0 = Mathf.Min(y0, iy); y1 = Mathf.Max(y1, iy);
                }
                if (front) rect = $"rect={x0:0},{y0:0},{x1:0},{y1:0}";
                yield return Shot(dir, $"{sp.name}_face", game, log, clock);
                game.enabled = true;
                yield return Frames(1);
            }
            string line = $"sign {sp.name}: #{v.id} {SignKinds[v.kind]} {(v.region == 0 ? "SZ" : "HK")} {rect} " +
                          $"panel {v.panelSize.x:0.00}x{v.panelSize.y:0.00} m, {dist:0} m from the spot";
            log.WriteLine(line); Debug.Log("AUTOSHOT " + line);
            File.WriteAllText(Path.Combine(dir, "status.txt"), log.ToString());
        }
    }
}
