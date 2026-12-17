using System.Collections;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using Debug = UnityEngine.Debug;

// -autoshot-signs (autoshot.yml mode sign): the road signs at 14 real places (13 along the route).
// Per spot: the car parked D before the sign, the full view's draw calls / triangles / memory with
// the signs hidden and shown, the game's chase shot, then a face shot from 1.4 m above the road
// with the panel's screen rectangle (read/tools/signcompare.py crops it).
public partial class AutoShot {
    static readonly string[] SignKinds = { "direction", "street", "speed" };

    IEnumerator SignSpots(string dir, PeakRoadGame game, StringWriter log, Stopwatch clock) {
        game.hud = false;
        // name, metres along the route, kind (0 direction, 1 street name, 2 speed), search radius,
        // any direction: hk_wkh_taikoktsui's sign stands 407 m from its spot (motorway setback +
        // ramp curve) and serves the opposite carriageway (the OSM tags are on that side), as does
        // sz_dongbin_shahe's nearest Shenzhen direction sign now (the 沙河西路 sign stood in the
        // 2.8 km Dongbin tunnel and is dropped: no ground station within 300 m); sz_side_link_70's
        // limit is inside the Side Link tunnel (dropped, no ground station within 100 m).
        // sz_bay_bridge_100 and hk_wkh_deck_shatin: deck-mounted signs (posts and cantilever poles in
        // the bridge barrier). sz_beihuan_g107 is off the route (no Shenzhen expressway sign stands
        // within 1.5 km of it except a name-only gantry): `at` (world x, z) is the anchor of the
        // 北环大道 gantry (OSM destination 北环大道;宝安;创业立交, destination:ref G107, exit 2B);
        // `at` = zero: the spot is s metres along the route
        var spots = new (string name, float s, int kind, float radius, bool anyDir, Vector2 at)[] {
            ("sz_dongbin_shahe", 3170f, 0, 400f, true, Vector2.zero),
            ("sz_keyuan_dengliang", 2540f, 1, 400f, false, Vector2.zero),
            ("sz_side_link_70", 3280f, 2, 400f, true, Vector2.zero),
            ("sz_beihuan_g107", -1f, 0, 60f, true, new Vector2(-13711f, 16645f)),
            ("sz_bay_bridge_100", 5990f, 2, 400f, false, Vector2.zero),
            ("hk_kswh_80", 10910f, 2, 400f, false, Vector2.zero),
            ("hk_ha_tsuen", 11030f, 0, 400f, false, Vector2.zero),
            ("hk_ylh_route3", 19470f, 0, 400f, false, Vector2.zero),
            ("hk_tlh_route9", 29380f, 0, 400f, false, Vector2.zero),
            ("hk_wkh_deck_shatin", 38330f, 0, 400f, false, Vector2.zero),
            ("hk_wkh_taikoktsui", 43520f, 0, 450f, true, Vector2.zero),
            ("hk_whc_central", 46820f, 0, 400f, false, Vector2.zero),
            ("hk_eastern_st", 47230f, 1, 400f, false, Vector2.zero),
            ("hk_robinson_garden", 49400f, 1, 400f, false, Vector2.zero),
        };
        var signs = game.Signs;
        if (signs == null || game.World == null) {
            log.WriteLine("sign: no RoadSigns loaded");
            File.WriteAllText(Path.Combine(dir, "status.txt"), log.ToString());
            yield break;
        }
        long warm = Urp.DrawCalls + Urp.Triangles + Urp.MemoryMB;   // start the recorders before the first spot
        yield return Frames(3);
        foreach (var sp in spots) {
            phase = "sign " + sp.name;
            string kind = SignKinds[sp.kind];
            bool atPoint = sp.at != Vector2.zero;
            if (!atPoint) { game.TeleportForTest(sp.s); yield return Frames(2); }
            var fwd = sp.anyDir ? Vector2.zero : new Vector2(Mathf.Sin(game.Yaw), Mathf.Cos(game.Yaw));
            if (!signs.Find(atPoint ? sp.at : game.CarXZ, fwd, sp.kind, sp.radius, out var v)) {
                string none = $"sign {sp.name}: NO {kind} sign within {sp.radius:0} m";
                log.WriteLine(none); Debug.Log("AUTOSHOT " + none);
                File.WriteAllText(Path.Combine(dir, "status.txt"), log.ToString());
                continue;
            }
            float dist = Vector2.Distance(atPoint ? sp.at : game.CarXZ, new Vector2(v.anchor.x, v.anchor.z));
            var td = new Vector2(Mathf.Sin(v.travelYaw), Mathf.Cos(v.travelYaw));
            float D = v.kind == 0 ? 70f : 25f, D2 = v.kind == 0 ? 30f : 12f;
            game.PlaceOnRoadForTest(new Vector2(v.anchor.x, v.anchor.z) - td * D, v.travelYaw * Mathf.Rad2Deg, v.anchor.y);
            yield return Frames(3);

            // full view (the phone's whole view distance) with the signs hidden, then shown, with time
            // stopped (traffic, timers; the parked car stands). The totals still move by a few hundred
            // draw calls between frames on CI (run 49978975821: two pairs per spot differed by up to
            // 600), so the signs' own submitted draw calls and triangles are logged as the measure
            var cam = game.Cam;
            if (cam != null) {
                float keep = cam.farClipPlane, keepScale = Time.timeScale;
                cam.farClipPlane = game.map.FogEnd + 500f;
                Time.timeScale = 0f;                    // (fixedStep stays: with it 0 the frame guard would lower the detail)
                long dc0 = 0, tr0 = 0, mb0 = 0, dc1 = 0, tr1 = 0, mb1 = 0;
                string own = "", pairs = "";
                for (int rep = 0; rep < 1; rep++) {
                    signs.Visible = false;
                    yield return Frames(2);
                    long a0 = Urp.DrawCalls, b0 = Urp.Triangles; dc0 += a0; tr0 += b0; mb0 += Urp.MemoryMB;
                    signs.Visible = true;
                    yield return Frames(2);
                    long a1 = Urp.DrawCalls, b1 = Urp.Triangles; dc1 += a1; tr1 += b1; mb1 += Urp.MemoryMB;
                    own = signs.FrameStats;
                    pairs += (rep > 0 ? ", " : "") + $"{a1 - a0:+0;-0}/{(b1 - b0) / 1e3f:+0.0;-0.0}k";
                }
                Time.timeScale = keepScale;
                cam.farClipPlane = keep;
                string full = $"sign {sp.name} full view: off {dc0} draw calls, {tr0 / 1e6f:0.000}M triangles, {mb0} MB / " +
                              $"on {dc1} draw calls, {tr1 / 1e6f:0.000}M triangles, {mb1} MB / " +
                              $"delta {dc1 - dc0} draw calls, {(tr1 - tr0) / 1e3f:0.0}k triangles, {mb1 - mb0} MB / " +
                              $"pairs {pairs} / signs submitted {own}";
                log.WriteLine(full); Debug.Log("AUTOSHOT " + full);
            }
            yield return Shot(dir, $"{sp.name}_chase", game, log, clock);

            // face shot: the camera on the anchor line D2 before the sign, 1.4 m above the road, its
            // field of view narrowed (never widened) so the panel fills FaceShare of the image width
            // (street plates were 35-58 px wide at the game's view)
            string rect = "rect=none", fovNote = "";
            if (cam != null) {
                game.enabled = false;                   // the camera stays where it is put
                float keepFov = cam.fieldOfView;
                var wt = game.World.transform;          // data frame -> render frame (floating origin)
                var a = v.anchor - new Vector3(td.x, 0f, td.y) * D2 + Vector3.up * 1.4f;
                cam.transform.position = wt.TransformPoint(a);
                cam.transform.LookAt(wt.TransformPoint(v.panelCentre));
                const float FaceShare = 0.4f;
                float range = Vector3.Distance(a, v.panelCentre);
                float hfov = 2f * Mathf.Atan(v.panelSize.x / FaceShare * 0.5f / Mathf.Max(range, 1f));
                float vfov = 2f * Mathf.Atan(Mathf.Tan(hfov * 0.5f) / cam.aspect) * Mathf.Rad2Deg;
                cam.fieldOfView = Mathf.Clamp(vfov, 2f, keepFov);
                fovNote = $", face fov {cam.fieldOfView:0.0} deg";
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
                cam.fieldOfView = keepFov;
                game.enabled = true;
                yield return Frames(1);
            }
            string line = $"sign {sp.name}: #{v.id} {SignKinds[v.kind]} {(v.region == 0 ? "SZ" : "HK")} {rect} " +
                          $"panel {v.panelSize.x:0.00}x{v.panelSize.y:0.00} m, {dist:0} m from the spot{fovNote}";
            log.WriteLine(line); Debug.Log("AUTOSHOT " + line);
            File.WriteAllText(Path.Combine(dir, "status.txt"), log.ToString());
        }
    }
}
