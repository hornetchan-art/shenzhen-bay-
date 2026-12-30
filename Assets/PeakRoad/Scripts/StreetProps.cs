using System.Collections.Generic;
using UnityEngine;

// Street props (lan 2026-12-29: 车站 栏杆 红绿灯好像不怎么深港; 2026-12-30:
// 你位置都是乱摆的 店招垃圾桶没看到): bus stops, pedestrian railings,
// traffic lights, litter bins and shop signs in Shenzhen / Hong Kong styles
// along ordinary ground roads of the merged world. Style follows
// CorridorWorld.InShenzhen: Shenzhen = green/white bus shelter with glass
// back and blue sign pole, black traffic-light housing with countdown box,
// white-grey vertical-bar railing, paired recycling bins, horizontal shop lightboxes;
// Hong Kong = yellow bus-stop pole with red band, grey signal pole with
// pedestrian box and push button, white-grey vertical-bar railing, cylindrical bin,
// vertical neon blade signs. Everything is merged into vertex-coloured kits
// per 512 m cell (one lit draw + a few glow draws per cell).
//
// Placement (fix164): a prop is only built when its whole ground footprint
// (sampled corners/edges) is clear of EVERY carriageway (NearAnyRoad, not
// just its own road — fix163 put signal poles and railings in medians and on
// crossing roads at junctions), clear of buildings/water/photo ground, on
// near-level ground, and with clear space behind it away from the road (a
// median strip fails this: the other carriageway is right behind). Kerb
// offsets put poles/railings/bins at the sidewalk edge, shelters back on the
// sidewalk. Both sides and a few along-road shifts are tried before giving
// up, and an occupancy grid stops parallel roads doubling props in one spot.
// fix167: sign cap split HK/SZ, one traffic lamp lit, transparent shelter
// glass kit, bin labels face the sidewalk, meshes drop their CPU copy.
// fix170 (lan: 都跳闪了): props cast no shadows, shelter glass is one
// quad not a Cull-Off box, thin plates stand >= 2.5 cm off faces behind.
// fix175 (lan: 还是跳闪 你降了画质？ / 之前1.7G上次能玩1.9G): the real
// root cause was volume. ~6,900 railing runs x 26 boxes + 4,500 signs +
// ~3,700 bins etc. merged to ~5.8M vertices / ~2.9M tris resident
// (~240 MB with indices) — memory 1.7G -> 1.9G+, heat, frame-guard rung
// drops (scale/MSAA/detail/shadows moving together = whole-scene
// flicker). Quality is now locked at rung 0 in Urp.cs, and the props
// themselves are cut to roughly a quarter: railing bars/rails are
// double-sided quads (8 verts, not 24-vert boxes) and thicker (0.07 m,
// less alias shimmer), railing runs sparser, bins sparser, sign cap
// 4,500 -> 3,000, and street meshes carry no uv channel (white texture /
// unlit glow / glass shaders read none).
// fix176 (lan: 店招没有随机字 栏杆去掉乱摆的 有随机红灯吗): shop-sign
// faces carry random names from shop_sign_atlas.png (own artwork, 16 SZ
// simplified + 16 HK traditional, unlit so they read at dusk); railing
// placement samples its whole 15 m run every ~1.5 m and checks clear
// space behind both ends, so runs crossing side roads / junction mouths
// between the old 5 sample points are rejected instead of misplaced.
// Traffic lamps were random per pole (fix167) until fix184: live
// 30 s cycle green 15 / flashing yellow 5 / red 10, random phase per
// pole (TrafficLamp shader + TrafficSignals registry; traffic stops).
// Shop signs sit on real building facades (Hong Kong footprints + lan's
// Shenzhen buildings) whose edge faces a road within ~14 m.
public partial class PeakRoadGame {
    public int StreetPropCount { get; private set; }

    void BuildStreetProps() {
        if (world == null || worldRoot == null) return;
        var lit = new Dictionary<Vector2Int, MeshKit>();
        var glow = new Dictionary<(Vector2Int, int), MeshKit>();
        var glass = new Dictionary<Vector2Int, MeshKit>();   // transparent shelter glass (fix167)
        var signFace = new Dictionary<Vector2Int, MeshKit>();   // shop-sign name faces with uv (fix176)
        var lamp = new Dictionary<Vector2Int, MeshKit>();   // traffic lamps, uv1 = phase/kind (fix184)
        TrafficSignals.Clear();
        var glowColors = new[] {
            new Color(1.6f, 0.15f, 0.08f),   // red lamp
            new Color(1.6f, 0.85f, 0.1f),    // amber lamp
            new Color(0.15f, 1.5f, 0.35f),   // green lamp
            new Color(1.5f, 1.15f, 0.65f),   // warm sign / shelter light
            new Color(1.7f, 0.35f, 0.9f),    // neon pink (HK blade signs)
            new Color(0.2f, 1.3f, 1.6f),     // neon cyan
        };
        MeshKit Lit(Vector3 p) {
            var cell = new Vector2Int(Mathf.FloorToInt(p.x / 512f), Mathf.FloorToInt(p.z / 512f));
            if (!lit.TryGetValue(cell, out var k)) lit[cell] = k = new MeshKit();
            return k;
        }
        MeshKit Glass(Vector3 p) {
            var cell = new Vector2Int(Mathf.FloorToInt(p.x / 512f), Mathf.FloorToInt(p.z / 512f));
            if (!glass.TryGetValue(cell, out var k)) glass[cell] = k = new MeshKit();
            return k;
        }
        MeshKit SignFace(Vector3 p) {
            var cell = new Vector2Int(Mathf.FloorToInt(p.x / 512f), Mathf.FloorToInt(p.z / 512f));
            if (!signFace.TryGetValue(cell, out var k)) signFace[cell] = k = new MeshKit();
            return k;
        }
        MeshKit Lamp(Vector3 p) {
            var cell = new Vector2Int(Mathf.FloorToInt(p.x / 512f), Mathf.FloorToInt(p.z / 512f));
            if (!lamp.TryGetValue(cell, out var k)) lamp[cell] = k = new MeshKit();
            return k;
        }
        MeshKit Glow(Vector3 p, int c) {
            var cell = new Vector2Int(Mathf.FloorToInt(p.x / 512f), Mathf.FloorToInt(p.z / 512f));
            if (!glow.TryGetValue((cell, c), out var k)) glow[(cell, c)] = k = new MeshKit();
            return k;
        }

        var rnd = new System.Random(20261229);
        int bus = 0, sig = 0, rail = 0, bins = 0, rejected = 0;
        var occupied = new HashSet<Vector2Int>();   // 8 m cells: no doubled props from parallel roads
        // footprint of a prop in its local frame (x along road, z toward road):
        // halfAlong/front/back extents, kerb offset from the carriageway edge,
        // and clear space required behind it (median strips fail this)
        bool TryPlace(Vector3 c, Vector3 dir3, Vector3 right3, float half, float sidewalk,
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
                int nx = Mathf.Clamp(Mathf.CeilToInt(2f * halfAlong / 1.5f) + 1, 3, 21);   // fix176: sample long runs (railings) every ~1.5 m, not 5 points over 15 m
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
                // clear space behind, away from the road: on a median the other
                // carriageway is there; at a junction corner the crossing road is
                bool behindOk = true;
                foreach (float bx in new[] { -halfAlong, 0f, halfAlong }) {   // fix176: ends too, not just centre
                    var bp = LP(basePos, dir3, toRoad, bx, 0f, -(back + behind));
                    var b2 = new Vector2(bp.x, bp.z);
                    if (!world.InBounds(b2) || world.IsWater(b2) || world.NearAnyRoad(b2, 0.3f)) { behindOk = false; break; }
                }
                if (!behindOk) continue;
                basePos.y = world.Ground(new Vector2(basePos.x, basePos.z));
                occupied.Add(cell);
                build(basePos, dir3, toRoad, CorridorWorld.InShenzhen(basePos));
                StreetPropCount++;
                return true;
            }
            rejected++;
            return false;
        }
        for (int ri = 0; ri < world.Roads.Count; ri++) {
            var r = world.Roads[ri];
            if (r.cls < 2 || r.cls > 4 || r.pts == null || r.pts.Length < 2) continue;
            if ((r.flags & (CorridorWorld.BridgeFlag | CorridorWorld.TunnelFlag |
                            CorridorWorld.LinkFlag | CorridorWorld.PeakRoadFlag |
                            CorridorWorld.ExpresswayFlag)) != 0) continue;
            float busNext = 120f + (float)rnd.NextDouble() * 500f;
            float sigNext = 80f + (float)rnd.NextDouble() * 420f;
            float railNext = 30f + (float)rnd.NextDouble() * 90f;
            float binNext = 45f + (float)rnd.NextDouble() * 120f;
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
                float busKerb = r.sidewalk > 1.8f
                    ? Mathf.Clamp(r.sidewalk * 0.65f, 1.25f, r.sidewalk - 0.5f) : 1.25f;
                while (busNext < run + len) {
                    var (c, half) = At(busNext - run);
                    if (TryPlace(c, dir3, right3, half, r.sidewalk, 3.4f, 0.85f, 0.9f, busKerb, 1.4f,
                                 (p, d, tr, sz) => BusStop(Lit, Glow, Glass, p, d, tr, sz))) bus++;
                    busNext += 620f + (float)rnd.NextDouble() * 260f;
                }
                if (r.cls <= 3) while (sigNext < run + len) {
                    var (c, half) = At(sigNext - run);
                    if (TryPlace(c, dir3, right3, half, r.sidewalk, 0.35f, 0.1f, 0.35f, 0.6f, 3.2f,
                                 (p, d, tr, sz) => TrafficLight(Lit, Lamp, p, d, tr, sz))) sig++;
                    sigNext += 480f + (float)rnd.NextDouble() * 240f;
                }
                while (railNext < run + len) {
                    var (c, half) = At(railNext - run);
                    if (TryPlace(c, dir3, right3, half, r.sidewalk, 7.5f, 0.1f, 0.1f, 0.5f, 2.6f,
                                 (p, d, tr, sz) => Railing(Lit, p, d, tr, sz))) rail++;
                    railNext += 260f + (float)rnd.NextDouble() * 120f;   // fix175: was 110-180 m, ~6,900 runs dominated memory
                }
                while (binNext < run + len) {
                    var (c, half) = At(binNext - run);
                    if (TryPlace(c, dir3, right3, half, r.sidewalk, 0.55f, 0.3f, 0.3f, 0.65f, 2.2f,
                                 (p, d, tr, sz) => LitterBin(Lit, p, d, tr, sz))) bins++;
                    binNext += 300f + (float)rnd.NextDouble() * 150f;   // fix175: was 160-260 m
                }
                run += len;
            }
        }
        int signs = BuildShopSigns(Lit, Glow, SignFace, rnd);

        long streetVerts = 0, streetTris = 0;
        var holder = new GameObject("StreetProps");
        holder.transform.SetParent(worldRoot, false);
        var litMat = new Material(Shader.Find("ShenzhenBay/FacadeVertexColor")) { mainTexture = Texture2D.whiteTexture };
        foreach (var kv in lit) {
            var mesh = kv.Value.Build("street props", true, false); streetVerts += mesh.vertexCount; streetTris += mesh.triangles.Length / 3;
            mesh.UploadMeshData(true);   // static: drop the CPU copy (fix167, iPhone 13 memory)
            var go = MeshKit.Object("StreetProps " + kv.Key, mesh, litMat, holder.transform);
            var lr = go.GetComponent<MeshRenderer>();
            lr.receiveShadows = true;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;   // fix170: thin bars/plates acne-shimmer; RoadSigns precedent
            Urp.NoReflect(go);
            world.CullChunk(new Vector2(kv.Key.x * 512f + 256f, kv.Key.y * 512f + 256f), 500f, go);
        }
        foreach (var kv in glow) {
            var mesh = kv.Value.Build("street glow", true, false); streetVerts += mesh.vertexCount; streetTris += mesh.triangles.Length / 3;
            mesh.UploadMeshData(true);
            var go = MeshKit.Object("StreetGlow " + kv.Key.Item1, mesh,
                MeshKit.Glow(glowColors[kv.Key.Item2]), holder.transform);
            go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Urp.NoReflect(go);
            world.CullChunk(new Vector2(kv.Key.Item1.x * 512f + 256f, kv.Key.Item1.y * 512f + 256f), 500f, go);
        }
        var lampMat = Urp.TrafficLamp();
        foreach (var kv in lamp) {
            var mesh = kv.Value.Build("traffic lamps", false, false); streetVerts += mesh.vertexCount; streetTris += mesh.triangles.Length / 3;
            mesh.UploadMeshData(true);
            var go = MeshKit.Object("TrafficLamps " + kv.Key, mesh, lampMat, holder.transform);
            go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Urp.NoReflect(go);
            world.CullChunk(new Vector2(kv.Key.x * 512f + 256f, kv.Key.y * 512f + 256f), 500f, go);
        }
        var glassMat = Urp.E6Glass();
        glassMat.name = "shelter glass";
        glassMat.SetColor("_BaseColor", new Color(0.55f, 0.75f, 0.85f, 0.35f));   // pale transparent shelter glass
        foreach (var kv in glass) {
            var mesh = kv.Value.Build("shelter glass", true, false); streetVerts += mesh.vertexCount; streetTris += mesh.triangles.Length / 3;
            mesh.UploadMeshData(true);
            var go = MeshKit.Object("StreetGlass " + kv.Key, mesh, glassMat, holder.transform);
            var gr = go.GetComponent<MeshRenderer>();
            gr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;   // transparent glass cast a solid shadow
            gr.receiveShadows = false;
            Urp.NoReflect(go);
            world.CullChunk(new Vector2(kv.Key.x * 512f + 256f, kv.Key.y * 512f + 256f), 500f, go);
        }
        var signTex = Resources.Load<Texture2D>("PeakRoad/signs/shop_sign_atlas");
        if (signTex != null) {
            var signMat = Urp.Unlit(new Color(1.12f, 1.12f, 1.12f), signTex);   // lit lightbox face, reads at dusk
            foreach (var kv in signFace) {
                var mesh = kv.Value.Build("shop sign faces", true, true); streetVerts += mesh.vertexCount; streetTris += mesh.triangles.Length / 3;
                mesh.UploadMeshData(true);
                var go = MeshKit.Object("ShopSigns " + kv.Key, mesh, signMat, holder.transform);
                go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                Urp.NoReflect(go);
                world.CullChunk(new Vector2(kv.Key.x * 512f + 256f, kv.Key.y * 512f + 256f), 500f, go);
            }
        }
        Debug.Log($"StreetProps: {bus} bus stops, {sig} traffic lights, {rail} railing runs, {bins} litter bins, {signs} shop signs, {rejected} rejected placements, {lit.Count} cells, {streetVerts} verts, {streetTris} tris, ~{streetVerts * 28 / 1048576} MB vertex data");
    }

    // local frame for every prop: x along the road, y up, z toward the road
    static Vector3 LP(Vector3 o, Vector3 along, Vector3 toRoad, float x, float y, float z) =>
        o + along * x + Vector3.up * y + toRoad * z;

    static void PBox(MeshKit k, Vector3 o, Vector3 along, Vector3 toRoad,
                     float x, float y, float z, float sx, float sy, float sz, Color32 c) {
        int from = k.VertexCount;
        var rot = Quaternion.LookRotation(toRoad, Vector3.up);
        k.Box(LP(o, along, toRoad, x, y, z), new Vector3(sx, sy, sz), rot);
        k.SetColorFrom(from, c);
    }

    static void GBox(MeshKit k, Vector3 o, Vector3 along, Vector3 toRoad,
                     float x, float y, float z, float sx, float sy, float sz) {
        var rot = Quaternion.LookRotation(toRoad, Vector3.up);
        k.Box(LP(o, along, toRoad, x, y, z), new Vector3(sx, sy, sz), rot);
    }

    // single quad facing the road (shelter glass): the E6Glass shader is
    // Cull Off, so one face reads from both sides without double blending
    static void GQuad(MeshKit k, Vector3 o, Vector3 along, Vector3 toRoad,
                      float x, float y, float z, float sx, float sy) {
        k.Face(LP(o, along, toRoad, x - sx / 2, y - sy / 2, z), LP(o, along, toRoad, x + sx / 2, y - sy / 2, z),
               LP(o, along, toRoad, x - sx / 2, y + sy / 2, z), LP(o, along, toRoad, x + sx / 2, y + sy / 2, z));
    }

    static readonly Color32 CWhite = new Color32(238, 240, 242, 255);
    static readonly Color32 CGrey = new Color32(120, 126, 130, 255);
    static readonly Color32 CDark = new Color32(38, 40, 44, 255);
    static readonly Color32 CSzGreen = new Color32(20, 140, 90, 255);
    static readonly Color32 CHkGreen = new Color32(24, 84, 62, 255);
    static readonly Color32 CBlue = new Color32(20, 90, 180, 255);
    static readonly Color32 CYellow = new Color32(245, 190, 20, 255);
    static readonly Color32 CRed = new Color32(200, 30, 30, 255);
    static readonly Color32 CGlass = new Color32(150, 190, 205, 255);

    void BusStop(System.Func<Vector3, MeshKit> lit, System.Func<Vector3, int, MeshKit> glow,
                 System.Func<Vector3, MeshKit> glass, Vector3 o, Vector3 along, Vector3 toRoad, bool sz) {
        var k = lit(o);
        if (sz) {
            // Shenzhen: green/white shelter, glass back, bench, blue sign pole
            PBox(k, o, along, toRoad, 0f, 2.55f, 0f, 6.4f, 0.14f, 1.7f, CSzGreen);          // roof
            PBox(k, o, along, toRoad, 0f, 2.42f, 0.8f, 6.4f, 0.22f, 0.08f, CWhite);        // fascia
            GBox(glow(o, 3), o, along, toRoad, 0f, 2.42f, 0.90f, 5.6f, 0.1f, 0.04f);       // lit name strip
            foreach (float px in new[] { -3f, 3f })
                PBox(k, o, along, toRoad, px, 1.25f, -0.7f, 0.14f, 2.5f, 0.14f, CGrey);    // posts
            GQuad(glass(o), o, along, toRoad, 0f, 1.25f, -0.72f, 6.0f, 1.7f);              // glass back, one quad (fix170)
            PBox(k, o, along, toRoad, 0f, 0.5f, -0.35f, 5.4f, 0.08f, 0.45f, CGrey);        // bench
            PBox(k, o, along, toRoad, 3.9f, 1.6f, 0.3f, 0.1f, 3.2f, 0.1f, CBlue);          // sign pole
            PBox(k, o, along, toRoad, 3.9f, 2.9f, 0.3f, 0.9f, 0.7f, 0.06f, CBlue);         // sign board
            PBox(k, o, along, toRoad, 3.9f, 2.9f, 0.38f, 0.74f, 0.5f, 0.03f, CWhite);
        } else {
            // Hong Kong: yellow pole, round sign with red band, queue rail, small shelter
            PBox(k, o, along, toRoad, 0f, 1.7f, 0.2f, 0.09f, 3.4f, 0.09f, CYellow);        // pole
            PBox(k, o, along, toRoad, 0f, 3.25f, 0.2f, 0.78f, 0.78f, 0.05f, CYellow);      // sign disc (box)
            PBox(k, o, along, toRoad, 0f, 3.25f, 0.27f, 0.78f, 0.24f, 0.03f, CRed);        // red band
            PBox(k, o, along, toRoad, 0f, 2.55f, 0.24f, 0.6f, 0.5f, 0.04f, CWhite);         // route plate
            PBox(k, o, along, toRoad, 2.6f, 2.5f, -0.3f, 4.6f, 0.12f, 1.4f, CHkGreen);     // shelter roof
            foreach (float px in new[] { 0.5f, 4.7f })
                PBox(k, o, along, toRoad, px, 1.25f, -0.85f, 0.12f, 2.5f, 0.12f, CGrey);
            PBox(k, o, along, toRoad, 2.6f, 0.5f, -0.5f, 4.2f, 0.08f, 0.4f, CGrey);        // bench
            for (int i = 0; i < 5; i++)                                                     // queue rail
                PBox(k, o, along, toRoad, -2.4f + i * 1.1f, 0.45f, 0.75f, 0.06f, 0.9f, 0.06f, CHkGreen);
            PBox(k, o, along, toRoad, -0.2f, 0.88f, 0.75f, 4.6f, 0.06f, 0.06f, CHkGreen);
        }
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

    void TrafficLight(System.Func<Vector3, MeshKit> lit, System.Func<Vector3, MeshKit> lamp,
                      Vector3 o, Vector3 along, Vector3 toRoad, bool sz) {
        var k = lit(o);
        var lk = lamp(o);
        var housing = sz ? CDark : new Color32(70, 76, 80, 255);
        PBox(k, o, along, toRoad, 0f, 2.9f, 0f, 0.16f, 5.8f, 0.16f, housing);              // pole
        PBox(k, o, along, toRoad, 0f, 5.55f, 1.5f, 0.12f, 0.12f, 3.0f, housing);           // arm over road
        PBox(k, o, along, toRoad, 0f, 4.85f, 2.9f, 0.42f, 1.25f, 0.3f, housing);           // head
        // fix184 (lan: 随机黄灯闪烁5秒 红灯10秒 车会停): live cycle,
        // green 15 s -> flashing yellow 5 s -> red 10 s, random phase
        // per pole. All three lamps live in the lamp kit; the shader
        // lights one at a time and dims the rest to dark lenses.
        // Traffic cars stop at the registered stop line (Traffic.cs).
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

    void Railing(System.Func<Vector3, MeshKit> lit, Vector3 o, Vector3 along, Vector3 toRoad, bool sz) {
        // white-grey vertical-bar pedestrian railing (lan 2026-12-30: 栏杆是白灰色的竖排)
        // fix175: bars/rails are double-sided quads (8 verts) not boxes
        // (24) — 6,900 runs of boxes were ~180k boxes / ~4.3M verts alone.
        // Bars 0.07 m wide (was 0.045) so they alias-shimmer less at 80%.
        var k = lit(o);
        var rail = new Color32(205, 210, 214, 255);    // light grey rails
        var bar = new Color32(226, 230, 234, 255);     // near-white vertical bars
        const float len = 15f;
        void Plate(float x, float y, float w, float h, Color32 c, float z = 0f) {
            int from = k.VertexCount;
            // front quad facing the road, back quad facing the sidewalk
            k.Face(LP(o, along, toRoad, x - w / 2, y - h / 2, z + 0.012f), LP(o, along, toRoad, x + w / 2, y - h / 2, z + 0.012f),
                   LP(o, along, toRoad, x - w / 2, y + h / 2, z + 0.012f), LP(o, along, toRoad, x + w / 2, y + h / 2, z + 0.012f));
            k.Face(LP(o, along, toRoad, x + w / 2, y - h / 2, z - 0.012f), LP(o, along, toRoad, x - w / 2, y - h / 2, z - 0.012f),
                   LP(o, along, toRoad, x + w / 2, y + h / 2, z - 0.012f), LP(o, along, toRoad, x - w / 2, y + h / 2, z - 0.012f));
            k.SetColorFrom(from, c);
        }
        Plate(0f, 1.05f, len, 0.09f, rail);                // top rail
        Plate(0f, 0.18f, len, 0.07f, rail);                // bottom rail
        for (int i = 0; i <= 20; i++) {                    // vertical bars every 0.75 m
            float x = -len / 2f + i * (len / 20f);
            bool post = i % 5 == 0;
            Plate(x, 0.55f, post ? 0.11f : 0.07f, 1.1f, post ? rail : bar);
            if (sz && post) Plate(x, 1.05f, 0.18f, 0.11f, CRed, 0.03f);   // SZ reflector (front plate, z-fight offset in Plate)
        }
    }

    void LitterBin(System.Func<Vector3, MeshKit> lit, Vector3 o, Vector3 along, Vector3 toRoad, bool sz) {
        var k = lit(o);
        if (sz) {
            // Shenzhen paired bins: blue recyclable + grey other-waste, shared frame
            PBox(k, o, along, toRoad, -0.28f, 0.42f, 0f, 0.5f, 0.84f, 0.45f, CBlue);
            PBox(k, o, along, toRoad, 0.28f, 0.42f, 0f, 0.5f, 0.84f, 0.45f, CGrey);
            PBox(k, o, along, toRoad, -0.28f, 0.88f, 0f, 0.56f, 0.08f, 0.5f, CDark);
            PBox(k, o, along, toRoad, 0.28f, 0.88f, 0f, 0.56f, 0.08f, 0.5f, CDark);
            PBox(k, o, along, toRoad, -0.28f, 0.62f, -0.28f, 0.34f, 0.2f, 0.03f, CWhite);  // label faces sidewalk (fix167)
            PBox(k, o, along, toRoad, 0.28f, 0.62f, -0.28f, 0.34f, 0.2f, 0.03f, CWhite);
        } else {
            // Hong Kong cylindrical street bin (octagonal approximation), dark green
            var rot = Quaternion.LookRotation(toRoad, Vector3.up);
            int from = k.VertexCount;
            k.Box(LP(o, along, toRoad, 0f, 0.4f, 0f), new Vector3(0.55f, 0.8f, 0.55f), rot);
            k.Box(LP(o, along, toRoad, 0f, 0.4f, 0f), new Vector3(0.55f, 0.8f, 0.55f),
                  rot * Quaternion.Euler(0f, 45f, 0f));
            k.SetColorFrom(from, CHkGreen);
            PBox(k, o, along, toRoad, 0f, 0.84f, 0f, 0.62f, 0.08f, 0.62f, CDark);          // rim
            PBox(k, o, along, toRoad, 0f, 0.55f, -0.33f, 0.3f, 0.18f, 0.03f, CYellow);     // label faces sidewalk (fix167)
        }
    }

    // Shop signs on real facades: Hong Kong building footprints (CorridorWorld)
    // and lan's Shenzhen buildings (city.data, transformed to world). An edge
    // qualifies when it is long enough, the building is tall enough for a
    // ground-floor shop, a carriageway lies within ~14 m in the outward
    // direction, and the sign face itself is clear of the road. Shenzhen gets
    // horizontal lightboxes; Hong Kong mostly those plus vertical neon blades.
    int BuildShopSigns(System.Func<Vector3, MeshKit> lit, System.Func<Vector3, int, MeshKit> glow,
                       System.Func<Vector3, MeshKit> signFace, System.Random rnd) {
        var palette = new[] {
            new Color32(205, 35, 40, 255), new Color32(0, 140, 150, 255),
            new Color32(25, 85, 190, 255), new Color32(240, 130, 25, 255),
            new Color32(20, 150, 80, 255), new Color32(150, 45, 160, 255),
        };
        var cells = new HashSet<Vector2Int>();   // 16 m: one sign per facade stretch
        int signs = 0, signsHk = 0;
        // fix167: Hong Kong edges enumerate first and ate the whole cap,
        // leaving Shenzhen streets sign-less. HK is capped at half;
        // Shenzhen (enumerated second) may fill the rest of the total.
        const int HkSignCap = 1500;   // fix175: total cap 4,500 -> 3,000 (memory)
        void Edge(Vector2 a, Vector2 b, float topY, System.Func<Vector2, bool> inside) {
            if (signs >= 3000) return;
            var ab = b - a;
            float len = ab.magnitude;
            if (len < 7f || len > 70f) return;
            var mid = (a + b) * 0.5f;
            if (signsHk >= HkSignCap && !CorridorWorld.InShenzhen(new Vector3(mid.x, 0f, mid.y))) return;
            if (!world.InBounds(mid) || world.IsWater(mid) || world.IsPhoto(mid)) return;
            float ground = world.Ground(mid);
            if (topY - ground < 6.5f) return;                    // no ground-floor shop height
            var dir = ab / len;
            var outward = new Vector2(dir.y, -dir.x);            // right of a CCW edge
            if (inside(mid + outward * 1.5f) && !inside(mid - outward * 1.5f)) outward = -outward;
            if (inside(mid + outward * 1.5f)) return;            // walled in by another building
            bool roadNear = false;
            foreach (float d in new[] { 2.5f, 5f, 8f, 11f, 14f }) {
                var q = mid + outward * d;
                if (world.NearAnyRoad(q, 0.4f)) { roadNear = true; break; }
                if (inside(q)) return;                           // another building before the road
            }
            if (!roadNear) return;
            var cell = new Vector2Int(Mathf.FloorToInt(mid.x / 16f), Mathf.FloorToInt(mid.y / 16f));
            if (!cells.Add(cell)) return;
            if (rnd.NextDouble() > 0.55) return;                 // not every facade is a shop
            var along = new Vector3(dir.x, 0f, dir.y);
            var toRoad = new Vector3(outward.x, 0f, outward.y);
            var o = new Vector3(mid.x, ground, mid.y);
            bool sz = CorridorWorld.InShenzhen(o);
            var k = lit(o);
            var face = palette[rnd.Next(palette.Length)];
            if (!sz && rnd.NextDouble() < 0.35f) {
                // Hong Kong vertical neon blade, perpendicular to the facade
                float x = (float)(rnd.NextDouble() - 0.5) * Mathf.Min(len - 4f, 10f);
                PBox(k, o, along, toRoad, x, 4.6f, 0.75f, 0.16f, 3.4f, 1.1f, CDark);
                int neon = rnd.NextDouble() < 0.5 ? 4 : 5;
                GBox(glow(o, neon), o, along, toRoad, x - 0.13f, 4.6f, 0.75f, 0.04f, 3.1f, 0.85f);
                GBox(glow(o, neon), o, along, toRoad, x + 0.13f, 4.6f, 0.75f, 0.04f, 3.1f, 0.85f);
                PBox(k, o, along, toRoad, x, 6.15f, 0.3f, 0.08f, 0.08f, 0.7f, CGrey);   // bracket
            } else {
                // horizontal lightbox tight on the facade, lit face toward the road
                float w = Mathf.Min(len * 0.72f, 9f);
                PBox(k, o, along, toRoad, 0f, 3.35f, 0.22f, w, 0.95f, 0.34f, face);
                // random shop name from the atlas (fix176): rows 0-3 SZ, 4-7 HK,
                // 4 cols; cell inset 2 px against mip bleed. Face quad stands
                // 4 cm proud of the box front (z-fight rule, fix170).
                int cellIdx = (sz ? 0 : 16) + rnd.Next(16);
                float u0 = (cellIdx % 4) / 4f + 0.001f, u1 = (cellIdx % 4 + 1) / 4f - 0.001f;
                float v1 = 1f - (cellIdx / 4) / 8f - 0.002f, v0 = 1f - (cellIdx / 4 + 1) / 8f + 0.002f;
                var fk = signFace(o);
                float fw = w - 0.3f, fh = 0.78f;
                // text unmirrored from the road: u grows toward the viewer's
                // right (-Cross(up, toRoad)); winding must face toRoad (URP
                // Unlit culls back faces), so flip triangles when needed
                float sx = Vector3.Dot(along, -Vector3.Cross(Vector3.up, toRoad)) >= 0 ? 1f : -1f;
                int aq = fk.Vertex(LP(o, along, toRoad, -sx * fw / 2, 3.35f - fh / 2, 0.43f), new Vector2(u0, v0));
                int bq = fk.Vertex(LP(o, along, toRoad, sx * fw / 2, 3.35f - fh / 2, 0.43f), new Vector2(u1, v0));
                int cq = fk.Vertex(LP(o, along, toRoad, -sx * fw / 2, 3.35f + fh / 2, 0.43f), new Vector2(u0, v1));
                int dq = fk.Vertex(LP(o, along, toRoad, sx * fw / 2, 3.35f + fh / 2, 0.43f), new Vector2(u1, v1));
                if (Vector3.Dot(Vector3.Cross(along * sx, Vector3.up), toRoad) >= 0) fk.Quad(aq, bq, cq, dq);
                else { fk.Tri(aq, cq, bq); fk.Tri(bq, cq, dq); }
                PBox(k, o, along, toRoad, 0f, 2.55f, 0.1f, w, 0.14f, 0.5f, CDark);     // awning shadow line
            }
            signs++;
            if (!sz) signsHk++;
            StreetPropCount++;
        }
        world.BuildingEdges((a, b, baseY, topY) => Edge(a, b, topY, q => world.NearBuilding(q, 0.05f)));
        if (city != null && city.data != null && city.data.buildings != null && szCity != null) {
            foreach (var bd in city.data.buildings) {
                if (bd.p == null || bd.p.Count < 6 || bd.h < 9f) continue;
                if (SeaCircuitArea.BuildingSuppressed(bd.p)) continue;
                var pts = new List<Vector2>();
                for (int i = 0; i + 1 < bd.p.Count; i += 2) {
                    var q = new Vector2(bd.p[i], bd.p[i + 1]);
                    if (pts.Count == 0 || (q - pts[pts.Count - 1]).sqrMagnitude > 1e-4f) pts.Add(q);
                }
                if (pts.Count > 1 && (pts[0] - pts[pts.Count - 1]).sqrMagnitude < 1e-4f) pts.RemoveAt(pts.Count - 1);
                if (pts.Count < 3) continue;
                float area = 0; for (int i = 0; i < pts.Count; i++) { var a0 = pts[i]; var c0 = pts[(i + 1) % pts.Count]; area += a0.x * c0.y - c0.x * a0.y; }
                if (area < 0) pts.Reverse();
                var wpts = new Vector2[pts.Count];
                for (int i = 0; i < pts.Count; i++) {
                    var w3 = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(pts[i].x, 0f, pts[i].y));
                    wpts[i] = new Vector2(w3.x, w3.z);
                }
                float topY = 0f;
                for (int i = 0; i < wpts.Length; i++) topY = Mathf.Max(topY, world.Ground(wpts[i]));
                topY += bd.h;
                for (int i = 0; i < wpts.Length; i++)
                    Edge(wpts[i], wpts[(i + 1) % wpts.Length], topY, q => {
                        var l3 = world.WorldToShenzhen.MultiplyPoint3x4(new Vector3(q.x, 0f, q.y));
                        return szCity.InBuilding(new Vector2(l3.x, l3.z), 0.05f);
                    });
            }
        }
        Debug.Log($"StreetProps signs: {signs - signsHk} Shenzhen, {signsHk} Hong Kong");
        return signs;
    }
}
