using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;

// The merged Shenzhen -> Hong Kong world, roads first (data from
// hk-race/tools/unity_bake/corridor_build.py). World frame: ENU metres from 22.40 N 114.04 E,
// Unity x = east, y = up, z = north (y includes the earth's curvature drop, ~29 m at the Peak).
//   Corridor/roads       every OSM road on the route corridor + the Shenzhen Bay network, as 3D
//                        polylines (points <= 10 m apart, bridges lifted, sub-sea tunnels lowered)
//                        + our Peak Road (drawn by the game with the Peak Road map's road)
//   Corridor/terrain_XX  60 m ground (HK 5 m DTM / Copernicus GLO-30), cut under every road
//   Corridor/heightgrid  the same grid for off-road driving, the camera and the sea test
//   Corridor/world       where the Peak Road map (HK frame) and lan's Shenzhen city sit
public class CorridorWorld : MonoBehaviour {
    [Serializable] public class Frame { public float[] pos, fwd, up; }
    [Serializable] class WorldJson { public Frame peak, shenzhen; public float geoid; }

    public const byte BridgeFlag = 1, TunnelFlag = 2, OneWayFlag = 4, LinkFlag = 8, PeakRoadFlag = 16;

    public Transform PeakRoot { get; private set; }      // HK frame (PhotoTiles, NearScenery, Peak Road)
    public Transform ShenzhenRoot { get; private set; }  // lan's city frame
    public float Geoid { get; private set; }
    public int PeakRoadIndex { get; private set; } = -1;
    public int SegmentCount => segs.Count;

    public struct RoadInfo { public byte cls, lanes, flags; public float width; public Vector3[] pts; }
    public readonly List<RoadInfo> Roads = new List<RoadInfo>();

    // A road surface under a point. h is the drawn surface height (polyline + ribbon lift).
    public struct RoadHit { public bool ok, structure; public float h, half; public int seg, road; }

    struct Seg { public Vector3 a, b; public float half, lift; public int road; public byte flags; }
    readonly List<Seg> segs = new List<Seg>();
    readonly Dictionary<long, List<int>> grid = new Dictionary<long, List<int>>();
    const float Cell = 32f;
    static long Key(int x, int y) => ((long)x << 32) ^ (uint)y;

    // height grid: regular in world metres, rows south -> north; mask 0 land, 1 sea, 2 photomesh zone
    int gRows, gCols; float gX0, gZ0, gStep; float[] hgt; byte[] mask;
    public bool HasHeights => hgt != null;

    public static byte[] Gunzip(byte[] gz) {
        using (var ms = new MemoryStream(gz))
        using (var z = new GZipStream(ms, CompressionMode.Decompress))
        using (var o = new MemoryStream()) { z.CopyTo(o); return o.ToArray(); }
    }

    static Transform MakeFrame(string name, Frame f) {
        var t = new GameObject(name).transform;
        t.position = new Vector3(f.pos[0], f.pos[1], f.pos[2]);
        t.rotation = Quaternion.LookRotation(new Vector3(f.fwd[0], f.fwd[1], f.fwd[2]), new Vector3(f.up[0], f.up[1], f.up[2]));
        return t;
    }

    public void LoadFrames() {
        var wj = JsonUtility.FromJson<WorldJson>(Resources.Load<TextAsset>("Corridor/world").text);
        Geoid = wj.geoid;
        PeakRoot = MakeFrame("PeakFrame", wj.peak);
        ShenzhenRoot = MakeFrame("ShenzhenFrame", wj.shenzhen);
    }

    // ------------------------------------------------------------ ground / sea
    public void LoadHeights() {
        var b = Gunzip(Resources.Load<TextAsset>("Corridor/heightgrid").bytes);
        // "HGT2" | rows | cols | x0 | z0 | step | float heights[rows * cols] | byte mask[rows * cols]
        gRows = BitConverter.ToInt32(b, 4); gCols = BitConverter.ToInt32(b, 8);
        gX0 = BitConverter.ToSingle(b, 12); gZ0 = BitConverter.ToSingle(b, 16); gStep = BitConverter.ToSingle(b, 20);
        int n = gRows * gCols;
        hgt = new float[n];
        Buffer.BlockCopy(b, 24, hgt, 0, n * 4);
        mask = new byte[n];
        Buffer.BlockCopy(b, 24 + n * 4, mask, 0, n);
        Debug.Log($"CorridorWorld: height grid {gRows} x {gCols} at {gStep} m");
    }

    // terrain height under p, interpolated on the same triangles as the terrain mesh
    // (cells split along the north-west -> south-east diagonal)
    public float Ground(Vector2 p) {
        float u = (p.x - gX0) / gStep, v = (p.y - gZ0) / gStep;
        if (u < 0 || v < 0 || u > gCols - 1 || v > gRows - 1) return SeaLevel(p) - 6f;
        int c = Mathf.Min((int)u, gCols - 2), r = Mathf.Min((int)v, gRows - 2);
        float fu = u - c, fv = v - r;
        int a = r * gCols + c, n = a + gCols, e = a + 1, ne = n + 1;
        if (fu + fv <= 1f) return hgt[a] * (1 - fu - fv) + hgt[e] * fu + hgt[n] * fv;
        return hgt[ne] * (fu + fv - 1) + hgt[n] * (1 - fu) + hgt[e] * (1 - fv);
    }

    byte MaskAt(Vector2 p) {
        int c = Mathf.RoundToInt((p.x - gX0) / gStep), r = Mathf.RoundToInt((p.y - gZ0) / gStep);
        if (c < 0 || r < 0 || c >= gCols || r >= gRows) return 1;
        return mask[r * gCols + c];
    }

    public bool InBounds(Vector2 p) =>
        p.x > gX0 + 200 && p.y > gZ0 + 200 && p.x < gX0 + (gCols - 1) * gStep - 200 && p.y < gZ0 + (gRows - 1) * gStep - 200;
    // in a water cell (see BuildSea) and below the drawn water line
    public bool IsWater(Vector2 p) {
        int c = Mathf.FloorToInt((p.x - gX0) / gStep), r = Mathf.FloorToInt((p.y - gZ0) / gStep);
        if (c < 0 || r < 0 || c >= gCols - 1 || r >= gRows - 1) return true;
        return WaterCell(r, c) && Ground(p) < SeaLevel(p) + 0.25f;
    }

    // a height grid cell with a sea corner, unless the terrain there was cut below the water line
    // for a road (tunnel approaches, low coastal roads): no water may flood those cuttings
    bool WaterCell(int r, int c) {
        int a = r * gCols + c;
        return CornerWater(a) && CornerWater(a + 1) && CornerWater(a + gCols) && CornerWater(a + gCols + 1)
            && (mask[a] == 1 || mask[a + 1] == 1 || mask[a + gCols] == 1 || mask[a + gCols + 1] == 1);
    }
    bool CornerWater(int k) {
        if (mask[k] == 1) return true;
        var p = new Vector2(gX0 + (k % gCols) * gStep, gZ0 + (k / gCols) * gStep);
        return hgt[k] >= SeaLevel(p) + 0.3f;   // land above the water line: the water runs under it
    }
    // around The Peak the photomesh shows the ground: no driving off the roads there
    public bool IsPhoto(Vector2 p) => MaskAt(p) == 2;
    // sea surface in this tangent-plane world: geoid height minus the curvature drop
    public float SeaLevel(Vector2 p) => Geoid - p.sqrMagnitude / (2f * 6371000f);

    // ground height in another frame's coordinates (lan's city places its buildings with this)
    public float LocalGround(Transform frame, float x, float z) {
        var w = frame.TransformPoint(new Vector3(x, 0, z));
        float g = Ground(new Vector2(w.x, w.z));
        return frame.InverseTransformPoint(new Vector3(w.x, g, w.z)).y;
    }

    // ------------------------------------------------------------ roads
    public void LoadRoads() {
        var b = Gunzip(Resources.Load<TextAsset>("Corridor/roads").bytes);
        int n = BitConverter.ToInt32(b, 4), o = 8;
        var asphalt = MeshKit.Lit(new Color(0.55f, 0.55f, 0.56f), 0f, 0.12f);
        asphalt.mainTexture = RoadTex();
        var concrete = MeshKit.Lit(new Color(0.7f, 0.69f, 0.66f), 0f, 0.1f);
        var tunnelMat = MeshKit.Lit(new Color(0.46f, 0.46f, 0.44f), 0f, 0.25f);
        var kits = new Dictionary<Vector2Int, MeshKit>(); var walls = new Dictionary<Vector2Int, MeshKit>();
        var tubes = new Dictionary<Vector2Int, MeshKit>(); var lamps = new Dictionary<Vector2Int, MeshKit>();
        MeshKit Kit(Dictionary<Vector2Int, MeshKit> d, Vector3 p) {
            var k = new Vector2Int(Mathf.FloorToInt(p.x / 1024f), Mathf.FloorToInt(p.z / 1024f));
            if (!d.TryGetValue(k, out var m)) d[k] = m = new MeshKit();
            return m;
        }
        for (int w = 0; w < n; w++) {
            byte cls = b[o], lanes = b[o + 1]; byte flags = b[o + 3];
            float width = BitConverter.ToSingle(b, o + 4); int np = BitConverter.ToInt32(b, o + 8); o += 12;
            var pts = new Vector3[np];
            for (int i = 0; i < np; i++, o += 12) pts[i] = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
            Roads.Add(new RoadInfo { cls = cls, lanes = lanes, flags = flags, width = width, pts = pts });
            bool peak = (flags & PeakRoadFlag) != 0;
            if (peak) PeakRoadIndex = w;
            float half = width / 2f;
            // slight lift by class so overlapping junction ribbons do not flicker; in the photomesh
            // zone a little more, so the new road shows above the photomesh road surface
            var lift = new float[np];
            for (int i = 0; i < np; i++)
                lift[i] = peak ? 0.15f : 0.05f + (5 - Mathf.Min(5, (int)cls)) * 0.012f + ((flags & LinkFlag) != 0 ? 0.006f : 0)
                                         + (IsPhoto(new Vector2(pts[i].x, pts[i].z)) ? 0.3f : 0f);
            for (int i = 0; i + 1 < np; i++) {
                var s = new Seg { a = pts[i], b = pts[i + 1], half = half, lift = lift[i], road = w, flags = (byte)(flags & 3) };
                int id = segs.Count; segs.Add(s);
                Vector2 mn = new Vector2(Mathf.Min(s.a.x, s.b.x), Mathf.Min(s.a.z, s.b.z)) - Vector2.one * half;
                Vector2 mx = new Vector2(Mathf.Max(s.a.x, s.b.x), Mathf.Max(s.a.z, s.b.z)) + Vector2.one * half;
                for (int gx = Mathf.FloorToInt(mn.x / Cell); gx <= Mathf.FloorToInt(mx.x / Cell); gx++)
                    for (int gy = Mathf.FloorToInt(mn.y / Cell); gy <= Mathf.FloorToInt(mx.y / Cell); gy++) {
                        long k = Key(gx, gy);
                        if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<int>();
                        l.Add(id);
                    }
            }
            if (peak || np < 2) continue;          // the game draws our Peak Road itself

            // ribbon (one lane = 0.25 of the texture across)
            var kit = Kit(kits, pts[0]);
            var rights = new Vector3[np];
            float run = 0; int prevL = -1, prevR = -1;
            for (int i = 0; i < np; i++) {
                var t = pts[Mathf.Min(np - 1, i + 1)] - pts[Mathf.Max(0, i - 1)]; t.y = 0;
                t = t.sqrMagnitude > 1e-6f ? t.normalized : Vector3.forward;
                var right = new Vector3(t.z, 0, -t.x); rights[i] = right;
                if (i > 0) run += Vector3.Distance(pts[i], pts[i - 1]);
                float v = run / 12f;
                int l = kit.Vertex(pts[i] - right * half + Vector3.up * lift[i], new Vector2(0, v));
                int r = kit.Vertex(pts[i] + right * half + Vector3.up * lift[i], new Vector2(Mathf.Max(1, (int)lanes) * 0.25f, v));
                if (prevL >= 0) kit.Quad(prevL, l, prevR, r);   // Cross(forward, right) = up
                prevL = l; prevR = r;
            }
            if ((flags & 3) == 0) continue;
            // bridges: parapets, deck edge and underside, piers. Tunnels: walls, roof and lights,
            // drawn from the inside only, so from outside a tube near the surface does not show
            // and the road simply runs into the ground at the portal.
            bool tunnel = (flags & TunnelFlag) != 0;
            var wk = Kit(tunnel ? tubes : walls, pts[0]);
            float wallH = tunnel ? 6.2f : 1.1f, edge = half + 0.25f;
            float lampRun = 6f;
            for (int i = 0; i + 1 < np; i++) {
                Vector3 p0 = pts[i] + Vector3.up * lift[i], p1 = pts[i + 1] + Vector3.up * lift[i + 1];
                Vector3 r0 = rights[i], r1 = rights[i + 1];
                foreach (var side in new[] { -1f, 1f }) {
                    var a0 = p0 + r0 * side * edge; var a1 = p1 + r1 * side * edge;
                    int q0 = wk.Vertex(a0), q1 = wk.Vertex(a1), u0 = wk.Vertex(a0 + Vector3.up * wallH), u1 = wk.Vertex(a1 + Vector3.up * wallH);
                    if (!tunnel) {
                        wk.Quad(q0, q1, u0, u1); wk.Quad(q1, q0, u1, u0);   // parapet, both faces
                        int d0 = wk.Vertex(a0 - Vector3.up * 1.1f), d1 = wk.Vertex(a1 - Vector3.up * 1.1f);
                        wk.Quad(d0, d1, q0, q1); wk.Quad(d1, d0, q1, q0);   // deck edge, 1.1 m deep
                    }
                    // Quad(q0, q1, u0, u1) faces Cross(forward, up) = left: the inside of the right wall
                    else if (side > 0) wk.Quad(q0, q1, u0, u1);
                    else wk.Quad(q1, q0, u1, u0);
                }
                if (tunnel) {        // roof facing down, and a light strip every 12 m
                    var c0 = p0 + Vector3.up * wallH; var c1 = p1 + Vector3.up * wallH;
                    int a = wk.Vertex(c0 - r0 * edge), bb = wk.Vertex(c0 + r0 * edge), c = wk.Vertex(c1 - r1 * edge), d = wk.Vertex(c1 + r1 * edge);
                    wk.Quad(bb, d, a, c);
                    float len = Vector3.Distance(p0, p1);
                    var lk = Kit(lamps, pts[0]);
                    for (; lampRun < len; lampRun += 12f) {
                        var m = Vector3.Lerp(c0, c1, lampRun / len) - Vector3.up * 0.05f;
                        var f = (p1 - p0).normalized * 0.9f; var rr = r0 * 0.25f;
                        int la = lk.Vertex(m - f - rr), lb = lk.Vertex(m - f + rr), lc = lk.Vertex(m + f - rr), ld = lk.Vertex(m + f + rr);
                        lk.Quad(lb, ld, la, lc);   // facing down
                    }
                    lampRun -= len;
                } else {             // underside, facing down: Cross(forward, left)
                    var e0 = p0 - Vector3.up * 1.1f; var e1 = p1 - Vector3.up * 1.1f;
                    int a = wk.Vertex(e0 - r0 * edge), bb = wk.Vertex(e0 + r0 * edge), c = wk.Vertex(e1 - r1 * edge), d = wk.Vertex(e1 + r1 * edge);
                    wk.Quad(bb, d, a, c);
                }
            }
            if (!tunnel) {   // piers every ~40 m where the deck is well above the ground
                float acc = 20f;
                for (int i = 0; i + 1 < np; i++) {
                    float len = Vector3.Distance(pts[i], pts[i + 1]);
                    for (; acc < len; acc += 40f) {
                        var p = Vector3.Lerp(pts[i], pts[i + 1], acc / len);
                        float g = Ground(new Vector2(p.x, p.z));
                        float top = p.y - 1.1f, h = top - g + 1f;
                        if (h < 3f) continue;
                        var rot = Quaternion.LookRotation(new Vector3(rights[i].z, 0, -rights[i].x));
                        if (half > 6f) foreach (var sd in new[] { -1f, 1f }) wk.Box(p + rights[i] * sd * half * 0.5f + Vector3.up * (top - p.y - h / 2), new Vector3(1.6f, h, 1.6f), rot);
                        else wk.Box(p + Vector3.up * (top - p.y - h / 2), new Vector3(1.8f, h, 1.8f), rot);
                    }
                    acc -= len;
                }
            }
        }
        foreach (var kv in kits) MeshKit.Object($"Roads {kv.Key.x},{kv.Key.y}", kv.Value.Build("roads"), asphalt, transform);
        foreach (var kv in walls) MeshKit.Object($"Structures {kv.Key.x},{kv.Key.y}", kv.Value.Build("walls"), concrete, transform);
        foreach (var kv in tubes) MeshKit.Object($"Tunnels {kv.Key.x},{kv.Key.y}", kv.Value.Build("tunnels"), tunnelMat, transform);
        var lampMat = MeshKit.Glow(new Color(1f, 0.9f, 0.7f));
        foreach (var kv in lamps) MeshKit.Object($"TunnelLights {kv.Key.x},{kv.Key.y}", kv.Value.Build("tunnel lights", false), lampMat, transform);
        Debug.Log($"CorridorWorld: {Roads.Count} roads, {segs.Count} segments, {kits.Count} road chunks");
    }

    static Texture2D RoadTex() {
        // asphalt with a dashed lane line every 0.25 of the texture (one lane)
        const int W = 256, H = 256;
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, anisoLevel = 8 };
        var px = new Color32[W * H]; var rnd = new System.Random(3);
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) {
            int n = (int)((rnd.NextDouble() - 0.5) * 30);
            byte g = (byte)Mathf.Clamp(96 + n, 0, 255);
            bool line = (x % 64 < 3) && (y % 128 < 64);
            px[y * W + x] = line ? new Color32(225, 225, 220, 255) : new Color32(g, g, (byte)(g + 2), 255);
        }
        tex.SetPixels32(px); tex.Apply(true);
        return tex;
    }

    // The road surface under p at the car's level y. Stacked roads at interchanges: the one
    // closest to y. From a structure (bridge/tunnel) or onto one, only within `tolerance`;
    // ground roads may also be up to 3.5 m higher (climbing back onto an embankment).
    public RoadHit Query(Vector2 p, float y, bool fromStructure, float tolerance = 2.5f) {
        var best = new RoadHit();
        if (!grid.TryGetValue(Key(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell)), out var l)) return best;
        float bestScore = float.MaxValue;
        foreach (var i in l) {
            var s = segs[i];
            var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            if ((a + ab * t - p).sqrMagnitude > s.half * s.half) continue;
            float hy = Mathf.Lerp(s.a.y, s.b.y, t) + s.lift, dy = hy - y;
            bool st = s.flags != 0;
            bool ok = fromStructure || st ? Mathf.Abs(dy) < tolerance : dy > -tolerance && dy < tolerance + 3.5f;
            if (!ok || Mathf.Abs(dy) >= bestScore) continue;
            bestScore = Mathf.Abs(dy);
            best = new RoadHit { ok = true, structure = st, h = hy, half = s.half, seg = i, road = s.road };
        }
        return best;
    }

    // keep p inside a segment's carriageway (minus margin); inward = unit vector from the edge into the road
    public Vector2 ClampToSegment(int seg, Vector2 p, float margin, out Vector2 inward) {
        var s = segs[seg];
        var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
        var c = a + ab * t; var off = p - c; float d = off.magnitude;
        float lim = Mathf.Max(0.05f, s.half - margin);
        inward = d > 1e-4f ? -off / d : Vector2.zero;
        return d > lim ? c + off / d * lim : p;
    }

    public Vector2 SegmentDir(int seg) {
        var s = segs[seg]; var d = new Vector2(s.b.x - s.a.x, s.b.z - s.a.z);
        return d.sqrMagnitude > 1e-8f ? d.normalized : Vector2.up;
    }

    // p lies past either end of the segment (not beside it)
    public bool BeyondSegmentEnd(int seg, Vector2 p) {
        var s = segs[seg];
        var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
        float t = Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude);
        return t <= 0f || t >= 1f;
    }

    // another road (not `exclude`, not a tunnel) covers p at about height y
    public bool OnOtherRoad(Vector2 p, float y, int exclude, float margin) {
        if (!grid.TryGetValue(Key(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell)), out var l)) return false;
        foreach (var i in l) {
            var s = segs[i];
            if (s.road == exclude || (s.flags & TunnelFlag) != 0) continue;
            var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            float r = s.half + margin;
            if ((a + ab * t - p).sqrMagnitude > r * r) continue;
            if (Mathf.Abs(Mathf.Lerp(s.a.y, s.b.y, t) - y) < 3f) return true;
        }
        return false;
    }

    // any road surface (bridges included, tunnels not) within margin of p
    public bool NearAnyRoad(Vector2 p, float margin) {
        if (!grid.TryGetValue(Key(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell)), out var l)) return false;
        foreach (var i in l) {
            var s = segs[i];
            if ((s.flags & TunnelFlag) != 0) continue;
            var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            float r = s.half + margin;
            if ((a + ab * t - p).sqrMagnitude <= r * r) return true;
        }
        return false;
    }

    // ------------------------------------------------------------ terrain and sea
    // satTex (lan's satellite image over satRect in satFrame coordinates) is draped over the
    // terrain inside that rectangle; elsewhere grass/forest ground blending into rock on slopes
    public void BuildTerrain(Transform satFrame, Rect satRect, Texture2D satTex) {
        var mat = new Material(Resources.Load<Material>("PeakRoad/materials/TerrainBlend"));
        mat.SetTexture("_Ground", Resources.Load<Texture2D>("PeakRoad/textures/ground_forest"));
        mat.SetTexture("_Ground2", Resources.Load<Texture2D>("PeakRoad/textures/ground_grass"));
        mat.SetTexture("_Rock", Resources.Load<Texture2D>("PeakRoad/textures/rock"));
        mat.SetFloat("_Scale", 14f);
        Material sat = null;
        if (satTex != null && satFrame != null && satRect.width > 0) sat = new Material(Shader.Find("Unlit/Texture")) { mainTexture = satTex };
        int chunks = 0, satTris = 0;
        for (int k = 0; ; k++) {
            var asset = Resources.Load<TextAsset>($"Corridor/terrain_{k:00}");
            if (asset == null) break;
            var b = Gunzip(asset.bytes); Resources.UnloadAsset(asset);
            // "TER1" | nv | ni | float3 pos * nv | rgba8 * nv | uint32 idx * ni
            int nv = BitConverter.ToInt32(b, 4), ni = BitConverter.ToInt32(b, 8), o = 12;
            var v = new Vector3[nv]; var c = new Color32[nv]; var t = new int[ni];
            for (int i = 0; i < nv; i++, o += 12) v[i] = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
            for (int i = 0; i < nv; i++, o += 4) c[i] = new Color32(b[o], b[o + 1], b[o + 2], b[o + 3]);
            for (int i = 0; i < ni; i++, o += 4) t[i] = BitConverter.ToInt32(b, o);
            var m = new Mesh { name = "terrain" + k, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.vertices = v; m.colors32 = c;
            var mats = new[] { mat };
            List<int> inside = null;
            if (sat != null) {
                var uv = new Vector2[nv]; var inRect = new bool[nv]; bool any = false;
                for (int i = 0; i < nv; i++) {
                    var lp = satFrame.InverseTransformPoint(v[i]);
                    uv[i] = new Vector2((lp.x - satRect.xMin) / satRect.width, (lp.z - satRect.yMin) / satRect.height);
                    inRect[i] = uv[i].x >= 0 && uv[i].x <= 1 && uv[i].y >= 0 && uv[i].y <= 1;
                    any |= inRect[i];
                }
                if (any) {
                    inside = new List<int>(); var outside = new List<int>();
                    for (int i = 0; i + 2 < ni; i += 3) {
                        var l = inRect[t[i]] && inRect[t[i + 1]] && inRect[t[i + 2]] ? inside : outside;
                        l.Add(t[i]); l.Add(t[i + 1]); l.Add(t[i + 2]);
                    }
                    m.uv = uv;
                    m.subMeshCount = 2;
                    m.SetTriangles(outside, 0); m.SetTriangles(inside, 1);
                    mats = new[] { mat, sat };
                    satTris += inside.Count / 3;
                }
            }
            if (inside == null) m.triangles = t;
            m.RecalculateNormals(); m.RecalculateBounds();
            var go = new GameObject("Terrain " + k);
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = m;
            go.AddComponent<MeshRenderer>().sharedMaterials = mats;
            chunks++;
        }
        Debug.Log($"CorridorWorld: {chunks} terrain chunks, {satTris} triangles with the Shenzhen satellite image");
    }

    // Water over the sea cells of the height grid (the curved sea surface), in strips of up to
    // 16 cells (~1 km, so the strips follow the earth's curvature), plus open sea beyond the grid.
    public void BuildSea() {
        var mk = new MeshKit(); int strips = 0;
        Vector3 V(float x, float z) => new Vector3(x, SeaLevel(new Vector2(x, z)) + 0.3f, z);
        void Strip(float x0, float x1, float z0, float z1) {
            int a = mk.Vertex(V(x0, z0)), nn = mk.Vertex(V(x0, z1)), e = mk.Vertex(V(x1, z0)), ne = mk.Vertex(V(x1, z1));
            mk.Quad(a, nn, e, ne);   // Cross(north, east) = up
            strips++;
        }
        for (int r = 0; r + 1 < gRows; r++) {
            int c = 0;
            while (c + 1 < gCols) {
                if (!WaterCell(r, c)) { c++; continue; }
                int c0 = c;
                while (c + 1 < gCols && c - c0 < 16 && WaterCell(r, c)) c++;
                Strip(gX0 + c0 * gStep, gX0 + c * gStep, gZ0 + r * gStep, gZ0 + (r + 1) * gStep);
            }
        }
        // beyond the grid to the west (Pearl River estuary) and south (south of Hong Kong Island):
        // open sea in 1 km tiles out to 8 km; north and east of the grid is land, left empty
        float gx1 = gX0 + (gCols - 1) * gStep, gz1 = gZ0 + (gRows - 1) * gStep;
        for (float z = gZ0 - 8000f; z + 1000f <= gz1 + 0.5f; z += 1000f)
            for (float x = gX0 - 8000f; x + 1000f <= gx1 + 0.5f; x += 1000f)
                if (x + 1000f <= gX0 + 0.5f || z + 1000f <= gZ0 + 0.5f) Strip(x, x + 1000f, z, z + 1000f);
        MeshKit.Object("Sea", mk.Build("sea", false), MeshKit.Glow(new Color(0.17f, 0.34f, 0.4f)), transform);
        Debug.Log($"CorridorWorld: sea in {strips} strips");
    }
}
