using System.Collections.Generic;
using UnityEngine;

// Chinese landmarks (lan 2026-12-28): paifang gate (奶蛙 + 湾速 plaque),
// hexagonal pavilion and red lanterns scattered on empty land beside roads.
// Placement rule, lan's words: 牌坊和凉亭在一条直线上, 距离和他们到马路边的
// 距离相等, 随机分布在空地上. Each group: the line runs parallel to the road,
// both centres sit D metres from the road edge, and the paifang-pavilion
// spacing is also D. Fixed seed, so the scatter is reproducible. Assets are
// Sculta-rough -> Blender-refined, decimated and merged by material offline
// (paifang 37,036 -> 13,984 tris, pavilion 20,624 -> 9,497, lantern
// 13,428 -> 6,992; lantern instances share the one prefab mesh).
public partial class PeakRoadGame {
    // solid circles for the new landmarks: centre (world xz), radius, base/top y
    readonly List<(Vector2 c, float r, float y0, float y1)> landmarkObstacles =
        new List<(Vector2, float, float, float)>();

    void BuildChineseLandmarks() {
        if (world == null || worldRoot == null) return;
        var paifang = Resources.Load<GameObject>("paifang_gate");
        var pavilion = Resources.Load<GameObject>("pavilion");
        var lantern = Resources.Load<GameObject>("lantern");
        if (paifang == null || pavilion == null || lantern == null) {
            Debug.LogWarning("ChineseLandmarks: FBX missing (paifang_gate/pavilion/lantern)");
            return;
        }
        var rnd = new System.Random(20261228);
        // candidate anchors: a point every ~80 m along ordinary ground roads
        var cand = new List<(int road, int idx)>();
        for (int ri = 0; ri < world.Roads.Count; ri++) {
            var r = world.Roads[ri];
            if (r.cls < 2 || r.cls > 4 || r.width < 7f || r.pts == null || r.pts.Length < 4) continue;
            if ((r.flags & (CorridorWorld.BridgeFlag | CorridorWorld.TunnelFlag |
                            CorridorWorld.LinkFlag | CorridorWorld.PeakRoadFlag |
                            CorridorWorld.ExpresswayFlag)) != 0) continue;
            float run = 0f, next = 40f + (float)rnd.NextDouble() * 80f;
            for (int i = 1; i < r.pts.Length; i++) {
                run += Vector3.Distance(r.pts[i - 1], r.pts[i]);
                if (run >= next) { cand.Add((ri, i)); next = run + 80f; }
            }
        }
        for (int i = cand.Count - 1; i > 0; i--) {   // seeded shuffle
            int j = rnd.Next(i + 1); (cand[i], cand[j]) = (cand[j], cand[i]);
        }
        var placed = new List<Vector2>();
        const int WantGroups = 12;
        int groups = 0, lanterns = 0, tries = 0;
        foreach (var (ri, idx) in cand) {
            if (groups >= WantGroups || tries > 4000) break;
            tries++;
            var r = world.Roads[ri];
            int i0 = Mathf.Max(0, idx - 2), i1 = Mathf.Min(r.pts.Length - 1, idx + 2);
            var a2 = new Vector2(r.pts[i0].x, r.pts[i0].z);
            var b2 = new Vector2(r.pts[i1].x, r.pts[i1].z);
            if ((b2 - a2).sqrMagnitude < 100f) continue;
            var dir = (b2 - a2).normalized;                    // road direction
            var anchor = new Vector2(r.pts[idx].x, r.pts[idx].z);
            float half = r.halfs != null && idx < r.halfs.Length ? r.halfs[idx] : r.width / 2f;
            float side = rnd.NextDouble() < 0.5 ? -1f : 1f;
            var away = new Vector2(-dir.y, dir.x) * side;      // from road to the land
            float d = 38f + (float)rnd.NextDouble() * 27f;     // centre to road edge
            var mid = anchor + away * (half + d);
            bool flip = rnd.NextDouble() < 0.5;
            var paifangC = mid + dir * (flip ? d / 2f : -d / 2f);
            var pavilionC = mid + dir * (flip ? -d / 2f : d / 2f);
            bool far = true;
            foreach (var p in placed) if ((p - mid).sqrMagnitude < 350f * 350f) { far = false; break; }
            if (!far) continue;
            // footprint samples must all be empty land: no road, building,
            // water, photomesh zone, garage or sea circuit, and near-flat
            float gMin = float.MaxValue, gMax = float.MinValue;
            bool Empty(Vector2 c, float hw, float hd) {
                for (float lx = -hw; lx <= hw + 0.01f; lx += 4.5f)
                for (float lz = -hd; lz <= hd + 0.01f; lz += 3.5f) {
                    var p = c + dir * lx + away * lz;
                    if (!world.InBounds(p) || world.IsWater(p) || world.IsPhoto(p)) return false;
                    if (world.NearAnyRoad(p, 1.5f) || world.NearBuilding(p, 2f)) return false;
                    if (world.InGarageArea(p, 1f)) return false;
                    if (szCity != null) {
                        var l3 = world.WorldToShenzhen.MultiplyPoint3x4(new Vector3(p.x, 0, p.y));
                        var lp = new Vector2(l3.x, l3.z);
                        if (szCity.InBuilding(lp, 1.5f) || SeaCircuitArea.Dist(lp) < 35f) return false;
                    }
                    float g = world.Ground(p);
                    gMin = Mathf.Min(gMin, g); gMax = Mathf.Max(gMax, g);
                }
                return true;
            }
            if (!Empty(paifangC, 27f, 7f) || !Empty(pavilionC, 4.5f, 4.5f)) continue;
            if (gMax - gMin > 3.5f) continue;
            placed.Add(mid); groups++;
            // holder +Z points away from the road (FBX front, nailong side, is -Z),
            // so both faces look at the road; width axis runs along the line
            float yaw = Mathf.Atan2(away.x, away.y) * Mathf.Rad2Deg;
            var right = dir; var fwd = away;
            Vector2 Local(Vector2 c, float lx, float lz) => c + right * lx + fwd * lz;
            GameObject Place(GameObject asset, string name, Vector2 c, float sink) {
                var holder = new GameObject(name);
                holder.transform.SetParent(worldRoot, false);
                holder.transform.localPosition = new Vector3(c.x, world.Ground(c) - sink, c.y);
                holder.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
                var inst = Instantiate(asset);
                inst.transform.SetParent(holder.transform, false);
                foreach (var col in inst.GetComponentsInChildren<Collider>()) Destroy(col);
                foreach (var rend in inst.GetComponentsInChildren<Renderer>()) {
                    rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                    rend.receiveShadows = true;
                    if (rend is MeshRenderer mr) mr.allowOcclusionWhenDynamic = false;
                }
                return holder;
            }
            var group = new GameObject($"ChineseLandmark {groups}");
            group.transform.SetParent(worldRoot, false);
            var pf = Place(paifang, "Paifang", paifangC, 0.15f);
            var pv = Place(pavilion, "Pavilion", pavilionC, 0.15f);
            pf.transform.SetParent(group.transform, true);
            pv.transform.SetParent(group.transform, true);
            // lanterns: four under the paifang front beam, four at the pavilion
            // eaves; one shared prefab mesh, origin at the hanging point
            void Lantern(Vector2 c, float lx, float lz, float topY) {
                var p = Local(c, lx, lz);
                var holder = new GameObject("Lantern");
                holder.transform.SetParent(group.transform, false);
                holder.transform.localPosition =
                    new Vector3(p.x, world.Ground(c) + topY, p.y);
                holder.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
                var inst = Instantiate(lantern);
                inst.transform.SetParent(holder.transform, false);
                foreach (var col in inst.GetComponentsInChildren<Collider>()) Destroy(col);
                foreach (var rend in inst.GetComponentsInChildren<Renderer>())
                    rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lanterns++;
            }
            foreach (float lx in new[] { -20f, -8f, 8f, 20f }) Lantern(paifangC, lx, -5f, 15f);
            foreach (float lx in new[] { -3f, 3f })
            foreach (float lz in new[] { -3f, 3f }) Lantern(pavilionC, lx, lz, 5.4f);
            world.CullChunk(mid, 600f, group);
            // collision: paifang columns + nailong pair (clear span between the
            // inner columns stays open), pavilion base + columns
            float pfY = world.Ground(paifangC), pvY = world.Ground(pavilionC);
            foreach (float lx in new[] { -22f, -11.5f, 11.5f, 22f })
                landmarkObstacles.Add((Local(paifangC, lx, 0f), 1.0f, pfY - 1f, pfY + 19f));
            foreach (float lx in new[] { -9.6f, 9.6f })
                landmarkObstacles.Add((Local(paifangC, lx, -4.6f), 2.0f, pfY - 1f, pfY + 5.5f));
            landmarkObstacles.Add((pavilionC, 2.8f, pvY - 1f, pvY + 8.5f));
            Debug.Log($"ChineseLandmark {groups}: road {ri} mid {mid.x:0},{mid.y:0} " +
                      $"D {d:0.0} m (spacing = road-edge distance) paifang {paifangC.x:0},{paifangC.y:0} " +
                      $"pavilion {pavilionC.x:0},{pavilionC.y:0} ground {gMin:0.0}..{gMax:0.0}");
        }
        Debug.Log($"ChineseLandmarks: {groups} groups, {lanterns} lanterns, " +
                  $"{landmarkObstacles.Count} obstacle circles from {tries} tries");
    }

    // push the car circles out of the landmark obstacle circles
    Vector2 CollideLandmarks(ref Vector2 p, float ys, Vector2 fwd2) {
        if (landmarkObstacles.Count == 0) return Vector2.zero;
        Vector2 best = Vector2.zero; float bestPush = 0f;
        foreach (float off in ObstacleCircles) {
            var c0 = p + fwd2 * off; var c = c0;
            Vector2 n = Vector2.zero;
            foreach (var o in landmarkObstacles) {
                if (ys < o.y0 || ys > o.y1) continue;
                var delta = c - o.c; float rr = o.r + ObstacleR;
                if (delta.sqrMagnitude >= rr * rr) continue;
                n = delta.sqrMagnitude > 1e-8f ? delta.normalized : Vector2.up;
                c = o.c + n * (rr + 0.01f);
            }
            if (n == Vector2.zero) continue;
            var push = c - c0; p += push;
            if (push.sqrMagnitude >= bestPush) { bestPush = push.sqrMagnitude; best = n; }
        }
        return best;
    }
}
