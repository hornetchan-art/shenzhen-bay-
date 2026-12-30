using System.Collections.Generic;
using UnityEngine;

// Traffic lights only (ported from fix184 StreetProps onto the fix162
// base, which has no street props at all: no bus stops, railings, bins
// or shop signs here). Poles stand beside ordinary ground roads
// (cls 2-3, every 480-720 m along the road, fix184 spacing) with the
// arm over the carriageway; Shenzhen = black housing + countdown box,
// Hong Kong = grey pole + yellow pedestrian box. Lamps run the live
// 30 s cycle (green 15 s, flashing yellow 5 s, red 10 s, random phase
// per pole) in the PeakRoad/TrafficLamp shader, and every pole is
// registered in TrafficSignals so traffic cars stop on red (Traffic.cs).
// Placement validation is fix184's TryPlace for this one prop: the
// footprint must clear EVERY carriageway (junctions and medians
// included), buildings, water and photo ground, sit on near-level
// ground, and have clear space behind it away from the road (a median
// strip fails that); both sides and a few along-road shifts are tried.
// Everything is merged into vertex-coloured kits per 512 m cell (one
// lit draw + one lamp draw per cell), cast no shadows, NoReflect, and
// culled beyond 500 m (fix184 used 900 m for the whole street-prop
// set; poles alone do not need to draw that far, and fix162 is the
// last 60 fps base - keep the added load minimal).
public partial class PeakRoadGame {
    public int TrafficLightCount { get; private set; }

    void BuildTrafficLights() {
        if (world == null || worldRoot == null) return;
        var lit = new Dictionary<Vector2Int, MeshKit>();
        var lamp = new Dictionary<Vector2Int, MeshKit>();   // uv1 = phase/kind
        TrafficSignals.Clear();
        MeshKit Lit(Vector3 p) {
            var cell = new Vector2Int(Mathf.FloorToInt(p.x / 512f), Mathf.FloorToInt(p.z / 512f));
            if (!lit.TryGetValue(cell, out var k)) lit[cell] = k = new MeshKit();
            return k;
        }
        MeshKit Lamp(Vector3 p) {
            var cell = new Vector2Int(Mathf.FloorToInt(p.x / 512f), Mathf.FloorToInt(p.z / 512f));
            if (!lamp.TryGetValue(cell, out var k)) lamp[cell] = k = new MeshKit();
            return k;
        }

        var rnd = new System.Random(20261229);
        int sig = 0, rejected = 0;
        var occupied = new HashSet<Vector2Int>();   // 8 m cells: no doubled poles from parallel roads
        // footprint in the pole's local frame (x along road, z toward road):
        // halfAlong/front/back extents, kerb offset from the carriageway
        // edge, and clear space required behind it (median strips fail)
        bool TryPlace(Vector3 c, Vector3 dir3, Vector3 right3, float half,
                      float halfAlong, float front, float back, float kerb, float behind,
                      System.Action<Vector3, Vector3, Vector3, bool> build) {
            float firstSide = rnd.NextDouble() < 0.5 ? -1f : 1f;
            foreach (float shift in new[] { 0f, 7f, -7f, 14f, -14f })
            foreach (float side in new[] { firstSide, -firstSide }) {
                var centre = c + dir3 * shift;
                var toRoad = -right3 * side;
                var basePos = centre + right3 * side * (half + kerb);
                var cell = new Vector2Int(Mathf.FloorToInt(basePos.x / 8f), Mathf.FloorToInt(basePos.z / 8f));
                if (occupied.Contains(cell)) continue;
                bool ok = true;
                float g0 = 0f; bool gSet = false;
                int nx = Mathf.Clamp(Mathf.CeilToInt(2f * halfAlong / 1.5f) + 1, 3, 21);
                for (int ix = 0; ix < nx && ok; ix++) {
                    float x = -halfAlong + 2f * halfAlong * ix / (nx - 1);
                    foreach (float z in new[] { front, 0f, -back }) {
                        var q = LP(basePos, dir3, toRoad, x, 0f, z);
                        var q2 = new Vector2(q.x, q.z);
                        if (!world.InBounds(q2) || world.IsWater(q2) || world.IsPhoto(q2)) { ok = false; break; }
                        if (world.NearAnyRoad(q2, 0.22f)) { ok = false; break; }   // any carriageway, junctions included
                        if (world.NearBuilding(q2, 0.25f) || world.InGarageArea(q2, 1f)) { ok = false; break; }
                        float g = world.Ground(q2);
                        if (Mathf.Abs(g - centre.y) > 1.6f) { ok = false; break; } // not on a bank / cutting wall
                        if (!gSet) { g0 = g; gSet = true; }
                        else if (Mathf.Abs(g - g0) > 1.2f) { ok = false; break; }  // near-level footprint
                    }
                }
                if (!ok) continue;
                // clear space behind, away from the road: on a median the
                // other carriageway is there; at a junction corner the
                // crossing road is
                bool behindOk = true;
                foreach (float bx in new[] { -halfAlong, 0f, halfAlong }) {
                    var bp = LP(basePos, dir3, toRoad, bx, 0f, -(back + behind));
                    var b2 = new Vector2(bp.x, bp.z);
                    if (!world.InBounds(b2) || world.IsWater(b2) || world.NearAnyRoad(b2, 0.3f)) { behindOk = false; break; }
                }
                if (!behindOk) continue;
                basePos.y = world.Ground(new Vector2(basePos.x, basePos.z));
                occupied.Add(cell);
                build(basePos, dir3, toRoad, CorridorWorld.InShenzhen(basePos));
                TrafficLightCount++;
                return true;
            }
            rejected++;
            return false;
        }
        for (int ri = 0; ri < world.Roads.Count; ri++) {
            var r = world.Roads[ri];
            if (r.cls < 2 || r.cls > 3 || r.pts == null || r.pts.Length < 2) continue;
            if ((r.flags & (CorridorWorld.BridgeFlag | CorridorWorld.TunnelFlag |
                            CorridorWorld.LinkFlag | CorridorWorld.PeakRoadFlag |
                            CorridorWorld.ExpresswayFlag)) != 0) continue;
            float sigNext = 80f + (float)rnd.NextDouble() * 420f;
            float run = 0f;
            for (int i = 0; i + 1 < r.pts.Length; i++) {
                var a = r.pts[i]; var b = r.pts[i + 1];
                float len = Vector3.Distance(a, b);
                if (len < 0.5f) continue;
                var dir3 = (b - a) / len; dir3.y = 0f;
                if (dir3.sqrMagnitude < 0.5f) { run += len; continue; }
                dir3.Normalize();
                var right3 = new Vector3(dir3.z, 0f, -dir3.x);   // road right (x east, z north)
                (Vector3 c, float half) At(float at) {
                    float t = Mathf.Clamp01(at / len);
                    float half = r.halfs != null && i + 1 < r.halfs.Length
                        ? Mathf.Lerp(r.halfs[i], r.halfs[i + 1], t) : r.width / 2f;
                    return (Vector3.Lerp(a, b, t), half);
                }
                while (sigNext < run + len) {
                    var (c, half) = At(sigNext - run);
                    if (TryPlace(c, dir3, right3, half, 0.35f, 0.1f, 0.35f, 0.6f, 3.2f,
                                 (p, d, tr, sz) => TrafficLight(Lit, Lamp, p, d, tr, sz))) sig++;
                    sigNext += 480f + (float)rnd.NextDouble() * 240f;
                }
                run += len;
            }
        }

        long verts = 0, tris = 0;
        var holder = new GameObject("TrafficLights");
        holder.transform.SetParent(worldRoot, false);
        var litMat = new Material(Shader.Find("ShenzhenBay/FacadeVertexColor")) { mainTexture = Texture2D.whiteTexture };
        foreach (var kv in lit) {
            var mesh = kv.Value.Build("traffic light poles", true); verts += mesh.vertexCount; tris += mesh.triangles.Length / 3;
            mesh.UploadMeshData(true);   // static: drop the CPU copy
            var go = MeshKit.Object("TrafficLightPoles " + kv.Key, mesh, litMat, holder.transform);
            var lr = go.GetComponent<MeshRenderer>();
            lr.receiveShadows = true;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Urp.NoReflect(go);
            world.CullChunk(new Vector2(kv.Key.x * 512f + 256f, kv.Key.y * 512f + 256f), 500f, go);
        }
        var lampMat = Urp.TrafficLamp();
        foreach (var kv in lamp) {
            var mesh = kv.Value.Build("traffic lamps", false); verts += mesh.vertexCount; tris += mesh.triangles.Length / 3;
            mesh.UploadMeshData(true);
            var go = MeshKit.Object("TrafficLamps " + kv.Key, mesh, lampMat, holder.transform);
            go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Urp.NoReflect(go);
            world.CullChunk(new Vector2(kv.Key.x * 512f + 256f, kv.Key.y * 512f + 256f), 500f, go);
        }
        Debug.Log($"TrafficLights: {sig} traffic lights, {rejected} rejected placements, {lit.Count} cells, {verts} verts, {tris} tris");
    }

    // local frame: x along the road, y up, z toward the road
    static Vector3 LP(Vector3 o, Vector3 along, Vector3 toRoad, float x, float y, float z) =>
        o + along * x + Vector3.up * y + toRoad * z;

    static void PBox(MeshKit k, Vector3 o, Vector3 along, Vector3 toRoad,
                     float x, float y, float z, float sx, float sy, float sz, Color32 c) {
        int from = k.VertexCount;
        var rot = Quaternion.LookRotation(toRoad, Vector3.up);
        k.Box(LP(o, along, toRoad, x, y, z), new Vector3(sx, sy, sz), rot);
        k.SetColorFrom(from, c);
    }

    // lamp box into the TrafficLamp kit: uv1 = (phase, kind)
    // kind: 0 red, 1 amber, 2 green, 3 ped-red, 4 ped-green, 5 countdown
    static void LBox(MeshKit k, Vector3 o, Vector3 along, Vector3 toRoad,
                     float x, float y, float z, float sx, float sy, float sz2,
                     float phase, int kind) {
        int from = k.VertexCount;
        var rot = Quaternion.LookRotation(toRoad, Vector3.up);
        k.Box(LP(o, along, toRoad, x, y, z), new Vector3(sx, sy, sz2), rot);
        k.SetUv1From(from, new Vector2(phase, kind));
    }

    static readonly Color32 CDark = new Color32(38, 40, 44, 255);
    static readonly Color32 CGrey = new Color32(120, 126, 130, 255);
    static readonly Color32 CYellow = new Color32(245, 190, 20, 255);

    void TrafficLight(System.Func<Vector3, MeshKit> lit, System.Func<Vector3, MeshKit> lamp,
                      Vector3 o, Vector3 along, Vector3 toRoad, bool sz) {
        var k = lit(o);
        var lk = lamp(o);
        var housing = sz ? CDark : new Color32(70, 76, 80, 255);
        PBox(k, o, along, toRoad, 0f, 2.9f, 0f, 0.16f, 5.8f, 0.16f, housing);              // pole
        PBox(k, o, along, toRoad, 0f, 5.55f, 1.5f, 0.12f, 0.12f, 3.0f, housing);           // arm over road
        PBox(k, o, along, toRoad, 0f, 4.85f, 2.9f, 0.42f, 1.25f, 0.3f, housing);           // head
        // live cycle, green 15 s -> flashing yellow 5 s -> red 10 s,
        // random phase per pole. All three lamps live in the lamp kit;
        // the shader lights one at a time and dims the rest to dark
        // lenses. Traffic cars stop at the registered stop line.
        float phase = TrafficSignals.PhaseFor(o);
        TrafficSignals.Register(o, along, phase);
        for (int i = 0; i < 3; i++) {                                                       // lamps face traffic: -x
            float y = 5.28f - i * 0.42f;
            LBox(lk, o, along, toRoad, -0.25f, y, 2.9f, 0.04f, 0.3f, 0.3f, phase, i);
            PBox(k, o, along, toRoad, -0.26f, y + 0.18f, 2.9f, 0.22f, 0.04f, 0.36f, housing); // visor
        }
        if (sz) {
            PBox(k, o, along, toRoad, 0f, 4.0f, 2.9f, 0.5f, 0.42f, 0.28f, CDark);          // countdown box
            LBox(lk, o, along, toRoad, -0.29f, 4.0f, 2.9f, 0.04f, 0.3f, 0.34f, phase, 5);   // countdown: green/red
            PBox(k, o, along, toRoad, 0f, 2.6f, 0.25f, 0.34f, 0.8f, 0.14f, CDark);         // ped signal
            LBox(lk, o, along, toRoad, 0f, 2.72f, 0.36f, 0.24f, 0.24f, 0.04f, phase, 3);    // ped red (vehicle green)
            LBox(lk, o, along, toRoad, 0f, 2.45f, 0.36f, 0.24f, 0.24f, 0.04f, phase, 4);    // ped green (vehicle stopped)
        } else {
            PBox(k, o, along, toRoad, 0f, 2.7f, 0.22f, 0.36f, 0.62f, 0.16f, CYellow);      // ped box
            LBox(lk, o, along, toRoad, 0f, 2.86f, 0.35f, 0.24f, 0.2f, 0.04f, phase, 3);     // ped red
            LBox(lk, o, along, toRoad, 0f, 2.58f, 0.35f, 0.24f, 0.2f, 0.04f, phase, 4);     // ped green
            PBox(k, o, along, toRoad, 0f, 1.35f, 0.18f, 0.22f, 0.34f, 0.12f, CYellow);     // push button
            PBox(k, o, along, toRoad, 0f, 0.5f, 0f, 0.5f, 1.0f, 0.4f, CGrey);              // controller cabinet
        }
    }
}
