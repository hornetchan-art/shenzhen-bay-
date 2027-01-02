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
public partial class CorridorWorld : MonoBehaviour {
    [Serializable] public class Frame { public float[] pos, fwd, up, scale; }
    [Serializable] class WorldJson { public Frame peak, shenzhen; public float geoid; }

    public const byte BridgeFlag = 1, TunnelFlag = 2, OneWayFlag = 4, LinkFlag = 8, PeakRoadFlag = 16, ExpresswayFlag = 32;
    // RDS1 fallback only: ground roads lie this far above their polyline on the baked road surface,
    // more in the photomesh zone. RDS2 data (corridor_build.py) has the lifts in its heights,
    // continuous along each road (the per-point zone switch was a 0.30 m step)
    public const float SurfaceLift = 0.04f, PhotoLift = 0.3f;

    public Transform PeakRoot { get; private set; }      // HK frame (PhotoTiles, NearScenery, Peak Road)
    public Transform ShenzhenRoot { get; private set; }  // lan's city frame
    // lan's frame <-> world coordinates (fixed; the frame objects move with the floating origin)
    public Matrix4x4 ShenzhenToWorld { get; private set; }
    public Matrix4x4 WorldToShenzhen { get; private set; }
    public float Geoid { get; private set; }
    public int PeakRoadIndex { get; private set; } = -1;
    public int SegmentCount => segs.Count;
    public int ApproachAprons { get; private set; }   // bridge-to-ground approach ramps drawn (LoadRoads)
    public int BridgeEndCaps { get; private set; }    // bridge ends with no continuation: sloped end caps
    public int BridgeEnds { get; private set; }       // scan rule: Aprons + EndCaps must cover every bridge end
    public int ForkWidthFlares { get; private set; }  // fork ends whose half width flares toward the continuation
    public int MouthBlendSegs { get; private set; }   // bridge/ground mouth segments in the Query height blend

    // halfs: the half width per point (roads.bytes HWD1 trailer: tapered where ways join end to end;
    // width / 2 without it). width stays the way's OSM width (traffic lanes). sidewalk: the drawn
    // sidewalk width beside the carriageway (roads.bytes byte 2, decimetres; 0 without one)
    public struct RoadInfo { public byte cls, lanes, flags; public float width, sidewalk; public Vector3[] pts; public float[] halfs; }
    public readonly List<RoadInfo> Roads = new List<RoadInfo>();

    // A road surface under a point. h is the drawn surface height (polyline + ribbon lift).
    // lead: the road whose carriageway weighs most in the at-grade blend (Query), else road
    public struct RoadHit { public bool ok, structure; public float h, half; public int seg, road, lead; }

    // half / halfB: the half width at a / b (the carriageway at t is Lerp(half, halfB, t), HalfAt)
    struct Seg { public Vector3 a, b; public float half, halfB, lift; public int road, idx; public byte flags; }
    static float HalfAt(in Seg s, float t) => s.half + (s.halfB - s.half) * t;
    readonly List<Seg> segs = new List<Seg>();
    bool[] segMouth; Vector2[] segMouthPt;   // segment at a bridge<->ground mouth, and the mouth point (Query blend)
    readonly Dictionary<long, List<int>> grid = new Dictionary<long, List<int>>();
    const float Cell = 32f;
    static long Key(int x, int y) => ((long)x << 32) ^ (uint)y;

    // height grid: regular in world metres, rows south -> north; mask 0 land, 1 sea, 2 photomesh zone
    int gRows, gCols; float gX0, gZ0, gStep; float[] hgt; byte[] mask;
    public bool HasHeights => hgt != null;
    // baked ground + road surface (Corridor/surface_*, details_*, ground20): replaces the terrain
    // chunks, the ground-road ribbons and the verges
    public bool HasSurface { get; private set; }
    int rRows, rCols; float rX0, rZ0, rStep; float[] g20;

    public static byte[] Gunzip(byte[] gz) {
        using (var ms = new MemoryStream(gz))
        using (var z = new GZipStream(ms, CompressionMode.Decompress))
        using (var o = new MemoryStream()) { z.CopyTo(o); return o.ToArray(); }
    }

    static Transform MakeFrame(string name, Frame f) {
        var t = new GameObject(name).transform;
        t.position = new Vector3(f.pos[0], f.pos[1], f.pos[2]);
        t.rotation = Quaternion.LookRotation(new Vector3(f.fwd[0], f.fwd[1], f.fwd[2]), new Vector3(f.up[0], f.up[1], f.up[2]));
        // lan's city coordinates are slightly compressed against ENU metres (see corridor_build.py)
        if (f.scale != null && f.scale.Length == 3) t.localScale = new Vector3(f.scale[0], f.scale[1], f.scale[2]);
        return t;
    }

    public void LoadFrames() {
        var wj = JsonUtility.FromJson<WorldJson>(Resources.Load<TextAsset>("Corridor/world").text);
        Geoid = wj.geoid;
        PeakRoot = MakeFrame("PeakFrame", wj.peak);
        ShenzhenRoot = MakeFrame("ShenzhenFrame", wj.shenzhen);
        ShenzhenToWorld = ShenzhenRoot.localToWorldMatrix; WorldToShenzhen = ShenzhenToWorld.inverse;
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
        // "GRD1" | rows | cols | x0 | z0 | step | int16 (h + 120) / 0.04: the ground of the baked surface
        var ga = Resources.Load<TextAsset>("Corridor/ground20");
        HasSurface = ga != null && Resources.Load<TextAsset>("Corridor/surface_index") != null;
        if (ga != null) {
            var gb = Gunzip(ga.bytes); Resources.UnloadAsset(ga);
            rRows = BitConverter.ToInt32(gb, 4); rCols = BitConverter.ToInt32(gb, 8);
            rX0 = BitConverter.ToSingle(gb, 12); rZ0 = BitConverter.ToSingle(gb, 16); rStep = BitConverter.ToSingle(gb, 20);
            g20 = new float[rRows * rCols];
            for (int i = 0; i < g20.Length; i++) g20[i] = BitConverter.ToInt16(gb, 24 + 2 * i) * 0.04f - 120f;
            Debug.Log($"CorridorWorld: ground raster {rRows} x {rCols} at {rStep} m, surface {HasSurface}");
        }
    }

    // terrain height under p, interpolated on the same triangles as the terrain mesh
    // (cells split along the north-west -> south-east diagonal)
    public float Ground(Vector2 p) {
        if (g20 != null) {   // baked surface: bilinear on the 20 m raster
            float ru = (p.x - rX0) / rStep, rv = (p.y - rZ0) / rStep;
            if (ru >= 0 && rv >= 0 && ru <= rCols - 1 && rv <= rRows - 1) {
                int rc = Mathf.Min((int)ru, rCols - 2), rr = Mathf.Min((int)rv, rRows - 2);
                float fu0 = ru - rc, fv0 = rv - rr; int i0 = rr * rCols + rc;
                return Mathf.Lerp(Mathf.Lerp(g20[i0], g20[i0 + 1], fu0), Mathf.Lerp(g20[i0 + rCols], g20[i0 + rCols + 1], fu0), fv0);
            }
        }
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
    public Transform follow;                     // the car: street lamps are drawn around it
    float[][] roadLift;                          // per road, per point: ribbon lift above the polyline
    Vector3[][] roadRight;                       // per road, per point: horizontal right vector

    // Lane markings come from one atlas of road templates side by side (u), repeating every 12 m
    // along the road (v, a 4 m dash and an 8 m gap): one-way 1-4 lanes (dashed dividers, solid
    // edge lines), two-way 2 and 4 lanes with a yellow (Shenzhen) or white (Hong Kong) double
    // centre line.
    const int Templates = 8;
    static int Template(int lanes, bool oneway, bool shenzhen) =>
        oneway ? Mathf.Clamp(lanes, 1, 4) - 1 : (shenzhen ? 4 : 6) + (lanes >= 4 ? 1 : 0);
    // the Shenzhen side of the border, roughly: north of the Shenzhen River and Deep Bay, and the
    // Shenzhen Bay Bridge north of mid-span
    public static bool InShenzhen(Vector3 p) => p.z > 12500f || (p.x < -6000f && p.z > 5200f);   // incl. Shekou/Sea World (2027-01-01)
    public float LiftAt(int road, int i) => roadLift[road][i];
    public Vector3 RightAt(int road, int i) => roadRight[road][i];


    static Texture2D RoadAtlas() {
        const int TW = 256, W = TW * Templates, H = 256;
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, true) { anisoLevel = 8, wrapModeU = TextureWrapMode.Clamp, wrapModeV = TextureWrapMode.Repeat };
        var px = new Color32[W * H]; var rnd = new System.Random(3);
        var white = new Color32(232, 232, 228, 255); var yellow = new Color32(222, 178, 52, 255);
        for (int k = 0; k < Templates; k++) {
            bool oneway = k < 4; int lanes = oneway ? k + 1 : (k % 2 == 0 ? 2 : 4);
            bool yel = k == 4 || k == 5;
            float roadW = lanes * 3.4f + 0.8f, mpp = roadW / TW;          // metres per pixel across
            int col0 = k * TW;
            for (int y = 0; y < H; y++) for (int x = 0; x < TW; x++) {
                int nz = (int)((rnd.NextDouble() - 0.5) * 30) + (rnd.NextDouble() < 0.02 ? 22 : 0);
                byte g = (byte)Mathf.Clamp(80 + nz, 0, 255);
                px[y * W + col0 + x] = new Color32(g, g, (byte)Mathf.Min(255, g + 2), 255);
            }
            void Line(float m0, float m1, Color32 c, bool dashed) {
                int x0 = col0 + Mathf.Clamp(Mathf.RoundToInt(m0 / mpp), 0, TW - 1);
                int x1 = Mathf.Max(x0 + 1, col0 + Mathf.Clamp(Mathf.RoundToInt(m1 / mpp), 0, TW));
                for (int y = 0; y < (dashed ? H / 3 : H); y++) for (int x = x0; x < x1; x++) px[y * W + x] = c;
            }
            const float lw = 0.15f, inset = 0.35f;
            Line(inset, inset + lw, white, false); Line(roadW - inset - lw, roadW - inset, white, false);   // edge lines
            float laneW = (roadW - 2 * inset) / lanes;
            for (int l = 1; l < lanes; l++) {
                float m = inset + laneW * l;
                var c = yel ? yellow : white;
                if (!oneway && l == lanes / 2) { Line(m - 0.27f, m - 0.12f, c, false); Line(m + 0.12f, m + 0.27f, c, false); }
                else Line(m - lw / 2, m + lw / 2, white, true);
            }
        }
        tex.SetPixels32(px); tex.Apply(true);
        return tex;
    }

    // a vertical strip between a0 and a1 from y0 to y1 above them, both faces (each with its own
    // vertices, so the normals stay right)
    static void TwoSided(MeshKit k, Vector3 a0, Vector3 a1, float y0, float y1) {
        Vector3 b0 = a0 + Vector3.up * y0, b1 = a1 + Vector3.up * y0, t0 = a0 + Vector3.up * y1, t1 = a1 + Vector3.up * y1;
        k.Quad(k.Vertex(b0), k.Vertex(b1), k.Vertex(t0), k.Vertex(t1));   // faces Cross(forward, up) = left
        k.Quad(k.Vertex(b1), k.Vertex(b0), k.Vertex(t1), k.Vertex(t0));   // faces right
    }
    // the same, one face only, towards the road centre for a strip on `side` (+1 right, -1 left)
    static void Inward(MeshKit k, Vector3 a0, Vector3 a1, float y0, float y1, float side) {
        Vector3 b0 = a0 + Vector3.up * y0, b1 = a1 + Vector3.up * y0, t0 = a0 + Vector3.up * y1, t1 = a1 + Vector3.up * y1;
        if (side > 0) k.Quad(k.Vertex(b0), k.Vertex(b1), k.Vertex(t0), k.Vertex(t1));
        else k.Quad(k.Vertex(b1), k.Vertex(b0), k.Vertex(t1), k.Vertex(t0));
    }

    static MeshKit Kit(Dictionary<Vector2Int, MeshKit> d, Vector3 p) {
        var k = new Vector2Int(Mathf.FloorToInt(p.x / 1024f), Mathf.FloorToInt(p.z / 1024f));
        if (!d.TryGetValue(k, out var m)) d[k] = m = new MeshKit();
        return m;
    }

    // build each kit into an object; the meshes are static, so their CPU copies are released
    // cullRadius > 0: the 1 km chunk is only shown within that many metres of the car
    // (CullDetails, radius follows Urp.DetailScale). Without it every chunk inside the
    // 12.5 km far plane was submitted - the whole of Hong Kong at ~3M tris on device
    // (lan 2026-12-25), most of it beyond the fog. 6 km keeps the skyline that reads.
    void Emit(Dictionary<Vector2Int, MeshKit> d, string name, Material mat, bool normals = true, System.Action<MeshRenderer> setup = null, float cullRadius = 0f, float chunkSize = 1024f) {
        foreach (var kv in d) {
            if (kv.Value.VertexCount == 0) continue;
            var mesh = kv.Value.Build(name, normals);
            var go = MeshKit.Object($"{name} {kv.Key.x},{kv.Key.y}", mesh, mat, transform);
            setup?.Invoke(go.GetComponent<MeshRenderer>());
            if (cullRadius > 0f) CullChunk(new Vector2(kv.Key.x * chunkSize + chunkSize / 2, kv.Key.y * chunkSize + chunkSize / 2), cullRadius, go, chunkSize * 0.71f);
            mesh.UploadMeshData(true);
        }
    }

    // register a chunk object (world-metre centre) for distance culling around the car
    public void CullChunk(Vector2 centre, float radius, GameObject go, float half = 682f) => culled.Add((centre, radius, go, true, half));

    // a quad from the bottom edge (b0, b1) to the top edge (t0, t1), facing towards `towards`,
    // with its own vertices (flat shading), a colour and optional UVs (u along, v up)
    static void Face4(MeshKit k, Vector3 b0, Vector3 b1, Vector3 t0, Vector3 t1, Vector3 towards, Color32 col = default, Vector2 uv0 = default, Vector2 uv1 = default) {
        if (col.a == 0 && col.r == 0 && col.g == 0 && col.b == 0) col = new Color32(255, 255, 255, 255);
        int a = k.Vertex(b0, new Vector2(uv0.x, uv0.y), col), b = k.Vertex(b1, new Vector2(uv1.x, uv0.y), col);
        int c = k.Vertex(t0, new Vector2(uv0.x, uv1.y), col), d = k.Vertex(t1, new Vector2(uv1.x, uv1.y), col);
        if (Vector3.Dot(Vector3.Cross(b1 - b0, t0 - b0), towards) >= 0) k.Quad(a, b, c, d);
        else k.Quad(b, a, d, c);
    }

    public Rails Rails { get; private set; }

    // ---- barriers at interchanges (road-fix-2, .agents/tasks/road-fix-2/bugs.md J1-J4)
    // A barrier (a bridge's parapet with its railing, a tunnel's side) is not drawn where another road's
    // carriageway at its level holds it (OtherCarriageway: the two decks of a merge or diverge are one
    // surface there, and the car crosses it); every drawn barrier is solid (BarrierBlocks). Per segment and
    // side up to 16 samples on the barrier's centre line (BarrierSamples), one bit each in segBarrier (left
    // side bits 0-15, right 16-31): set where it is drawn. Read/tools/interchange.py (Rules) is the replica.
    public const float BarrierLevel = 0.5f;
    const float BridgeBarrierOff = 0.345f, TunnelBarrierOff = 0.45f;   // the centre lines beyond the half width
    const float DeckDrop = 0.05f;              // a deck drawn under a higher-priority one (J3), an apron under its end
    const int ApronArc = 8;                    // apron arc pieces (a half disc)
    static readonly float[] CapR = { 0.2f, 0.45f, 0.7f, 0.95f };   // cap samples: radii (of the end's half), 9 angles
    uint[] segBarrier;
    int[] segStart;                            // per road: the id of its first segment
    int[] contStart, contEnd;                  // per road: the way joined end to end at its first / last point (-1: none)
    Dictionary<long, int> pointUse;            // ways' points per PointKey (JoinContinuations)
    // a cap apron (key: segment id * 2, + 1 at the road's last point): the end point, the radial direction at
    // arc angle 0 (where the parapet of side +1 at a last point, -1 at a first point, ends), the outward
    // direction, and the drawn parapet pieces of the arc
    struct Apron { public Vector2 c, a0, o; public byte mask; }
    readonly Dictionary<long, Apron> aprons = new Dictionary<long, Apron>();

    // ---- apron shape: the half disc minus the other roads' carriageway quads (convex polygons in xz)
    // the part of convex polygon p on the left of the line a -> b (inside = true) or on its right
    static List<Vector2> ClipHalf(List<Vector2> p, Vector2 a, Vector2 b, bool inside) {
        var r = new List<Vector2>(p.Count + 2); var d = b - a;
        float S(Vector2 q) { float c = d.x * (q.y - a.y) - d.y * (q.x - a.x); return inside ? c : -c; }
        for (int i = 0; i < p.Count; i++) {
            Vector2 u = p[i], v = p[(i + 1) % p.Count]; float su = S(u), sv = S(v);
            if (su >= 0f) r.Add(u);
            if ((su >= 0f) != (sv >= 0f)) r.Add(u + (v - u) * (su / (su - sv)));
        }
        return r;
    }
    static float Area2(List<Vector2> p) {
        float s = 0f;
        for (int i = 0; i < p.Count; i++) { Vector2 u = p[i], v = p[(i + 1) % p.Count]; s += u.x * v.y - v.x * u.y; }
        return s;
    }
    // pieces minus convex quad q (counter-clockwise): per piece the parts outside each edge in turn
    static void Subtract(List<List<Vector2>> pieces, Vector2[] q) {
        Vector2 qmn = Vector2.Min(Vector2.Min(q[0], q[1]), Vector2.Min(q[2], q[3])), qmx = Vector2.Max(Vector2.Max(q[0], q[1]), Vector2.Max(q[2], q[3]));
        var outp = new List<List<Vector2>>();
        foreach (var p in pieces) {
            Vector2 mn = p[0], mx = p[0];
            foreach (var v in p) { mn = Vector2.Min(mn, v); mx = Vector2.Max(mx, v); }
            if (mx.x <= qmn.x || mn.x >= qmx.x || mx.y <= qmn.y || mn.y >= qmx.y) { outp.Add(p); continue; }
            var rest = p;
            for (int e = 0; e < 4 && rest.Count >= 3; e++) {
                var o = ClipHalf(rest, q[e], q[(e + 1) % 4], false);
                if (o.Count >= 3 && Area2(o) > 1e-4f) outp.Add(o);
                rest = ClipHalf(rest, q[e], q[(e + 1) % 4], true);
            }
        }
        pieces.Clear(); pieces.AddRange(outp);
    }

    readonly List<List<Vector2>> apronPieces = new List<List<Vector2>>();
    readonly Vector2[] cutQuad = new Vector2[4];
    // apronPieces minus the carriageway quad (as its ribbon: the per-point half times the mitre scale) of
    // every segment of another road (not `road`, not the Peak Road) within r of c whose surface range comes
    // within BarrierLevel of y
    void CutOthers(Vector2 c, float r, float y, int road, float[][] edgeScale) {
        stamp++;
        for (int gx = Mathf.FloorToInt((c.x - r) / Cell); gx <= Mathf.FloorToInt((c.x + r) / Cell); gx++)
            for (int gy = Mathf.FloorToInt((c.y - r) / Cell); gy <= Mathf.FloorToInt((c.y + r) / Cell); gy++) {
                if (!grid.TryGetValue(Key(gx, gy), out var l)) continue;
                foreach (var i in l) {
                    if (candStamp[i] == stamp) continue;
                    candStamp[i] = stamp;
                    var s = segs[i];
                    if (s.road == road || s.road == PeakRoadIndex) continue;
                    if (Mathf.Min(s.a.y, s.b.y) + s.lift - BarrierLevel > y || Mathf.Max(s.a.y, s.b.y) + s.lift + BarrierLevel < y) continue;
                    var rr = roadRight[s.road]; var hs = Roads[s.road].halfs; var es = edgeScale[s.road]; int k = s.idx;
                    Vector2 a = new Vector2(s.a.x, s.a.z), b = new Vector2(s.b.x, s.b.z);
                    Vector2 r0 = new Vector2(rr[k].x, rr[k].z) * (hs[k] * es[k]), r1 = new Vector2(rr[k + 1].x, rr[k + 1].z) * (hs[k + 1] * es[k + 1]);
                    cutQuad[0] = a - r0; cutQuad[1] = b - r1; cutQuad[2] = b + r1; cutQuad[3] = a + r0;
                    float ar = 0f;
                    for (int e = 0; e < 4; e++) { Vector2 u = cutQuad[e], v = cutQuad[(e + 1) % 4]; ar += u.x * v.y - v.x * u.y; }
                    if (Mathf.Abs(ar) < 1e-4f) continue;
                    if (ar < 0f) { var t = cutQuad[1]; cutQuad[1] = cutQuad[3]; cutQuad[3] = t; }
                    Subtract(apronPieces, cutQuad);
                    if (apronPieces.Count == 0) return;
                }
            }
    }

    static int BarrierSamples(Vector3 a, Vector3 b) => Mathf.Clamp(Mathf.CeilToInt(new Vector2(b.x - a.x, b.z - a.z).magnitude), 1, 16);
    // the point at u between a and b, exactly a at 0 and b at 1 (a run over the whole segment is its quad)
    static Vector3 Between(Vector3 a, Vector3 b, float u) => u <= 0f ? a : u >= 1f ? b : a + (b - a) * u;

    // another road (not `road`, not its end-to-end partners, not the Peak Road) whose carriageway holds q
    // (Query's test, round caps included) with its surface within BarrierLevel of y
    bool OtherCarriageway(Vector2 q, float y, int road) {
        if (!grid.TryGetValue(Key(Mathf.FloorToInt(q.x / Cell), Mathf.FloorToInt(q.y / Cell)), out var l)) return false;
        int pa = contStart[road], pb = contEnd[road];
        foreach (var i in l) {
            var s = segs[i];
            if (s.road == road || s.road == pa || s.road == pb || s.road == PeakRoadIndex) continue;
            if (OtherHolds(s, q, y)) return true;
        }
        return false;
    }

    static bool OtherHolds(in Seg s, Vector2 q, float y) {
        var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
        float t = Mathf.Clamp01(Vector2.Dot(q - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude)), ht = HalfAt(s, t);
        float d2 = (a + ab * t - q).sqrMagnitude;
        if (d2 > ht * ht) return false;
        float dy = y - (Mathf.Lerp(s.a.y, s.b.y, t) + s.lift);
        if (Mathf.Abs(dy) < BarrierLevel) return true;
        // merging decks not yet level: a barrier more than 1 m inside a carriageway just below it would
        // stand across that road (a real overpass is well over 2 m above)
        float inner = Mathf.Max(0f, ht - 1f);
        return dy > 0f && dy < 2f && d2 < inner * inner;
    }

    // OtherCarriageway's candidates for all barrier samples of one segment (both sides): the other roads'
    // segments in the grid cells under the samples' box whose box (grown by their half) meets it and whose
    // surface range comes within BarrierLevel of the samples' heights. Every segment that holds a sample is
    // one of them, so testing the samples against this short list (usually empty) gives OtherCarriageway's
    // result at a fraction of the cost (load time: one grid pass per segment instead of one per sample)
    readonly List<int> barrierCands = new List<int>();
    int[] candStamp; int stamp;
    void BarrierCandidates(Vector2 mn, Vector2 mx, float y0, float y1, int road) {
        barrierCands.Clear(); stamp++;
        int pa = contStart[road], pb = contEnd[road];
        for (int gx = Mathf.FloorToInt(mn.x / Cell); gx <= Mathf.FloorToInt(mx.x / Cell); gx++)
            for (int gy = Mathf.FloorToInt(mn.y / Cell); gy <= Mathf.FloorToInt(mx.y / Cell); gy++) {
                if (!grid.TryGetValue(Key(gx, gy), out var l)) continue;
                foreach (var i in l) {
                    if (candStamp[i] == stamp) continue;
                    candStamp[i] = stamp;
                    var s = segs[i];
                    if (s.road == road || s.road == pa || s.road == pb || s.road == PeakRoadIndex) continue;
                    float h = Mathf.Max(s.half, s.halfB);
                    if (Mathf.Max(s.a.x, s.b.x) + h < mn.x || Mathf.Min(s.a.x, s.b.x) - h > mx.x ||
                        Mathf.Max(s.a.z, s.b.z) + h < mn.y || Mathf.Min(s.a.z, s.b.z) - h > mx.y) continue;
                    if (Mathf.Min(s.a.y, s.b.y) + s.lift - BarrierLevel > y1 || Mathf.Max(s.a.y, s.b.y) + s.lift + 2f < y0) continue;
                    barrierCands.Add(i);
                }
            }
    }

    // deck draw order (J3): a lower class, then not a link, then more lanes, then the lower road index
    bool Higher(int a, int b) {
        var ra = Roads[a]; var rb = Roads[b];
        if (ra.cls != rb.cls) return ra.cls < rb.cls;
        bool la = (ra.flags & LinkFlag) != 0, lb = (rb.flags & LinkFlag) != 0;
        if (la != lb) return lb;
        if (ra.lanes != rb.lanes) return ra.lanes > rb.lanes;
        return a < b;
    }

    // a structure segment of a higher-priority road (not `road`, not its partners) holds v inside the segment
    // (0 <= t <= 1) with its surface within BarrierLevel of v
    bool UnderHigherDeck(Vector3 v, int road) {
        var p = new Vector2(v.x, v.z);
        if (!grid.TryGetValue(Key(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell)), out var l)) return false;
        int pa = contStart[road], pb = contEnd[road];
        foreach (var i in l) {
            var s = segs[i];
            if (s.flags == 0 || s.road == road || s.road == pa || s.road == pb) continue;
            if (Mathf.Min(s.a.y, s.b.y) + s.lift - BarrierLevel > v.y || Mathf.Max(s.a.y, s.b.y) + s.lift + BarrierLevel < v.y) continue;
            var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
            float t = Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude);
            if (t < 0f || t > 1f) continue;
            float ht = HalfAt(s, t);
            if ((a + ab * t - p).sqrMagnitude > ht * ht) continue;
            if (Mathf.Abs(Mathf.Lerp(s.a.y, s.b.y, t) + s.lift - v.y) < BarrierLevel && Higher(s.road, road)) return true;
        }
        return false;
    }

    // apron test (J2): another road's carriageway holds q within 0.5 m of y inside one of its segments (a ribbon
    // is drawn there) or, for a ground road, anywhere (the baked surface, round caps included)
    bool CapCovered(Vector2 q, float y, int road) {
        if (!grid.TryGetValue(Key(Mathf.FloorToInt(q.x / Cell), Mathf.FloorToInt(q.y / Cell)), out var l)) return false;
        foreach (var i in l) {
            var s = segs[i];
            if (s.road == road || s.road == PeakRoadIndex) continue;
            var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
            float tRaw = Vector2.Dot(q - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude), t = Mathf.Clamp01(tRaw), ht = HalfAt(s, t);
            if ((a + ab * t - q).sqrMagnitude > ht * ht) continue;
            if (Mathf.Abs(Mathf.Lerp(s.a.y, s.b.y, t) + s.lift - y) >= 0.5f) continue;
            if ((tRaw >= -0.001f && tRaw <= 1.001f) || s.flags == 0) return true;
        }
        return false;
    }

    // another way (not `road`, not the Peak Road) has a point at pe's PointKey within 0.5 m in height
    bool OtherPointAt(Vector3 pe, int road) {
        if (!grid.TryGetValue(Key(Mathf.FloorToInt(pe.x / Cell), Mathf.FloorToInt(pe.z / Cell)), out var l)) return false;
        long key = PointKey(pe);
        foreach (var i in l) {
            var s = segs[i];
            if (s.road == road || s.road == PeakRoadIndex) continue;
            if ((PointKey(s.a) == key && Mathf.Abs(s.a.y - pe.y) < 0.5f) || (PointKey(s.b) == key && Mathf.Abs(s.b.y - pe.y) < 0.5f)) return true;
        }
        return false;
    }

    // a segment of the road holds q (Query's carriageway test, round caps included)
    bool RoadHolds(int road, Vector2 q) {
        if (!grid.TryGetValue(Key(Mathf.FloorToInt(q.x / Cell), Mathf.FloorToInt(q.y / Cell)), out var l)) return false;
        foreach (var i in l) {
            var s = segs[i];
            if (s.road != road) continue;
            var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
            float t = Mathf.Clamp01(Vector2.Dot(q - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude)), ht = HalfAt(s, t);
            if ((a + ab * t - q).sqrMagnitude <= ht * ht) return true;
        }
        return false;
    }

    // the drawn bit of segment seg's barrier sample floor(t * n) (t clamped to [0, 1]) on q's side
    bool BarrierBit(int seg, Vector2 q, float t) {
        var s = segs[seg];
        var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
        bool right = ab.x * (q.y - a.y) - ab.y * (q.x - a.x) < 0f;
        int n = BarrierSamples(s.a, s.b), k = Mathf.Min(n - 1, (int)(Mathf.Clamp01(t) * n));
        return (segBarrier[seg] >> ((right ? 16 : 0) + k) & 1u) != 0;
    }

    // q past the joint of segments sa (before) and sb (after): the sample at q's station beside sb or sa, else
    // (q in the wedge outside the bend) either sample at the joint
    bool JointBit(int sa, int sb, Vector2 q) {
        if (SegT(sb, q, out float tb)) return BarrierBit(sb, q, tb);
        if (SegT(sa, q, out float ta)) return BarrierBit(sa, q, ta);
        return BarrierBit(sa, q, 1f) || BarrierBit(sb, q, 0f);
    }

    // t of q on segment sg's xz chord; true when q is beside it (0 <= t <= 1)
    bool SegT(int sg, Vector2 q, out float t) {
        var s = segs[sg];
        var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
        t = Vector2.Dot(q - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude);
        return t >= 0f && t <= 1f;
    }

    // a drawn barrier of segment seg's road stands between that road and q: false where the road holds q;
    // beside the segment its sample at q's station on q's side; past an inner point the samples of the
    // joint; past the road's first or last point the apron's arc piece at q's angle (no apron: false)
    bool BarrierAt(int seg, Vector2 q) {
        var s = segs[seg];
        if (RoadHolds(s.road, q)) return false;
        var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
        float t = Vector2.Dot(q - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude);
        if (t >= 0f && t <= 1f) return BarrierBit(seg, q, t);
        if (t < 0f && s.idx > 0) return JointBit(seg - 1, seg, q);
        if (t > 1f && s.idx < Roads[s.road].pts.Length - 2) return JointBit(seg, seg + 1, q);
        if (!aprons.TryGetValue(((long)seg << 1) | (t > 1f ? 1L : 0L), out var ap)) return false;
        var d = q - ap.c;
        float ph = Mathf.Clamp(Mathf.Atan2(Vector2.Dot(d, ap.o), Vector2.Dot(d, ap.a0)), 0f, Mathf.PI);
        return (ap.mask >> Mathf.Min(ApronArc - 1, (int)(ph / (Mathf.PI / ApronArc))) & 1) != 0;
    }

    // Drawn parapets and tunnel walls are solid: the car going from `here` (at p) onto another road (`hit`, at
    // np) crosses a barrier drawn between them (PeakRoadGame.StepCorridor walls it). Where another carriageway
    // at the same level holds a barrier it is not drawn, so merges, diverges and overlapping decks stay open.
    public bool BarrierBlocks(in RoadHit here, in RoadHit hit, Vector2 p, Vector2 np) =>
        segBarrier != null && here.ok && hit.ok && hit.road != here.road &&
        ((here.structure && BarrierAt(here.seg, np)) || (hit.structure && BarrierAt(hit.seg, p)));

    // the drawn bits of road w's barrier samples (both sides; segments under 1 cm have none) at half + off
    void BarrierBits(int w, float off, ref double drawn, ref double dropped) {
        var pts = Roads[w].pts; var halfs = Roads[w].halfs; var rights = roadRight[w]; var lift = roadLift[w];
        for (int i = 0; i + 1 < pts.Length; i++) {
            Vector3 p0 = pts[i] + Vector3.up * lift[i], p1 = pts[i + 1] + Vector3.up * lift[i + 1];
            if ((p1 - p0).sqrMagnitude < 1e-4f) continue;
            int ns = BarrierSamples(pts[i], pts[i + 1]);
            float sl = new Vector2(pts[i + 1].x - pts[i].x, pts[i + 1].z - pts[i].z).magnitude / ns;
            uint bits = 0;
            // the samples' box (both sides) and height range: OtherCarriageway's candidates once per segment
            Vector3 l0 = pts[i] - rights[i] * (halfs[i] + off), l1 = pts[i + 1] - rights[i + 1] * (halfs[i + 1] + off);
            Vector3 q0 = pts[i] + rights[i] * (halfs[i] + off), q1 = pts[i + 1] + rights[i + 1] * (halfs[i + 1] + off);
            var bmn = new Vector2(Mathf.Min(Mathf.Min(l0.x, l1.x), Mathf.Min(q0.x, q1.x)), Mathf.Min(Mathf.Min(l0.z, l1.z), Mathf.Min(q0.z, q1.z)));
            var bmx = new Vector2(Mathf.Max(Mathf.Max(l0.x, l1.x), Mathf.Max(q0.x, q1.x)), Mathf.Max(Mathf.Max(l0.z, l1.z), Mathf.Max(q0.z, q1.z)));
            BarrierCandidates(bmn, bmx, Mathf.Min(p0.y, p1.y), Mathf.Max(p0.y, p1.y), w);
            for (int side = 0; side < 2; side++) {
                float sd = side == 0 ? -1f : 1f;
                Vector3 e0 = pts[i] + rights[i] * (sd * (halfs[i] + off)), e1 = pts[i + 1] + rights[i + 1] * (sd * (halfs[i + 1] + off));
                for (int k = 0; k < ns; k++) {
                    float t = (k + 0.5f) / ns;
                    var q = new Vector2(e0.x + (e1.x - e0.x) * t, e0.z + (e1.z - e0.z) * t);
                    float y = p0.y + (p1.y - p0.y) * t; bool held = false;   // = OtherCarriageway(q, y, w)
                    foreach (var c in barrierCands) if (OtherHolds(segs[c], q, y)) { held = true; break; }
                    if (held) dropped += sl;
                    else { bits |= 1u << (side * 16 + k); drawn += sl; }
                }
            }
            segBarrier[segStart[w] + i] = bits;
        }
    }

    // the segment of road w before (dir -1) or after (dir +1) segment i that is drawn (1 cm or longer), or -1
    int DrawnNeighbour(int w, int i, int dir) {
        var pts = Roads[w].pts; var lift = roadLift[w];
        for (int j = i + dir; j >= 0 && j + 1 < pts.Length; j += dir)
            if ((pts[j + 1] + Vector3.up * lift[j + 1] - (pts[j] + Vector3.up * lift[j])).sqrMagnitude >= 1e-4f) return j;
        return -1;
    }

    // road w's barrier sample at its first (last = false) or last point on a side (-1 / +1) is drawn
    bool EndSampleDrawn(int w, bool last, float side) {
        var pts = Roads[w].pts; int np = pts.Length;
        int j = DrawnNeighbour(w, last ? np - 1 : -1, last ? -1 : 1);
        if (j < 0) return false;
        int k = last ? BarrierSamples(pts[j], pts[j + 1]) - 1 : 0;
        return (segBarrier[segStart[w] + j] >> ((side > 0 ? 16 : 0) + k) & 1u) != 0;
    }

    public void LoadRoads() {
        var b = Gunzip(Resources.Load<TextAsset>("Corridor/roads").bytes);
        // "RDS2": the heights are the road surface (lift included, baked by corridor_build.py);
        // "RDS1": polyline heights, the lift is added below by class and photomesh zone
        bool baked = b[3] == (byte)'2';
        int n = BitConverter.ToInt32(b, 4), o = 8;
        var asphalt = MeshKit.Lit(Color.white, 0f, 0.1f);
        asphalt.mainTexture = RoadAtlas();
        // bridge decks, parapets and piers: CC0 concrete (PBR), textured upright on vertical faces
        var concrete = Urp.PbrSurface("concrete", new Color(1.25f, 1.25f, 1.2f), 2.5f, 0.05f, 0.35f, 1f, false);
        if (concrete.HasProperty("_Walls")) concrete.SetFloat("_Walls", 1f);
        // tunnels: lit by their own lamps only (PeakRoad/Tunnel): tiled walls, a dark dado and
        // ceiling, walkways, the road with its markings, rows of luminaires, jet fans, exit signs
        var tunnelTiles = Urp.Tunnel(Resources.Load<Texture2D>("PeakRoad/textures/tunnel_tiles"), 0.6f);
        var tunnelPlain = Urp.Tunnel(null, 0.25f);
        var tunnelRoad = Urp.Tunnel(asphalt.mainTexture, 0.45f);
        var kits = new Dictionary<Vector2Int, MeshKit>(); var walls = new Dictionary<Vector2Int, MeshKit>();
        var tubes = new Dictionary<Vector2Int, MeshKit>(); var tubeTiles = new Dictionary<Vector2Int, MeshKit>();
        var tubeRoads = new Dictionary<Vector2Int, MeshKit>();
        var lights = new Dictionary<Vector2Int, MeshKit>(); var signs = new Dictionary<Vector2Int, MeshKit>();
        Rails = new GameObject("Rails").AddComponent<Rails>();
        Rails.transform.SetParent(transform, false);
        var railLine = new List<Vector3>();
        roadLift = new float[n][]; roadRight = new Vector3[n][];
        var edgeScale = new float[n][];
        for (int w = 0; w < n; w++) {
            byte cls0 = b[o], lanes0 = b[o + 1]; byte flags0 = b[o + 3]; float sw0 = b[o + 2] / 10f;
            float width0 = BitConverter.ToSingle(b, o + 4); int np0 = BitConverter.ToInt32(b, o + 8); o += 12;
            var pts0 = new Vector3[np0];
            for (int i = 0; i < np0; i++, o += 12) pts0[i] = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
            Roads.Add(new RoadInfo { cls = cls0, lanes = lanes0, flags = flags0, width = width0, sidewalk = sw0, pts = pts0 });
            if ((flags0 & PeakRoadFlag) != 0) PeakRoadIndex = w;
            // RDS1: slight lift by class so overlapping junction ribbons do not flicker; in the
            // photomesh zone a little more, so the new road shows above the photomesh road surface
            var lift0 = new float[np0]; var rights0 = new Vector3[np0]; var sc0 = new float[np0];
            for (int i = 0; i < np0; i++) {
                bool photo = !baked && IsPhoto(new Vector2(pts0[i].x, pts0[i].z));
                if (baked) lift0[i] = 0f;
                else if ((flags0 & PeakRoadFlag) != 0) lift0[i] = 0.15f;
                else if (HasSurface && (flags0 & 3) == 0) lift0[i] = SurfaceLift + (photo ? PhotoLift : 0f);   // on the baked surface
                else lift0[i] = 0.05f + (5 - Mathf.Min(5, (int)cls0)) * 0.012f + ((flags0 & LinkFlag) != 0 ? 0.006f : 0) + (photo ? PhotoLift : 0f);
                var t = pts0[Mathf.Min(np0 - 1, i + 1)] - pts0[Mathf.Max(0, i - 1)]; t.y = 0;
                t = t.sqrMagnitude > 1e-6f ? t.normalized : Vector3.forward;
                rights0[i] = new Vector3(t.z, 0, -t.x); sc0[i] = 1f;
            }
            roadLift[w] = lift0; roadRight[w] = rights0; edgeScale[w] = sc0;
        }
        // "HWD1" | u32 points | f32 half width per point of every road in file order, after the
        // roads (corridor_build.py: tapered along ways joined end to end, so the carriageway, the
        // ribbons and the walls do not step where OSM splits a road at a lane change); without it,
        // or if its count does not match, width / 2 everywhere
        int total = 0;
        for (int w = 0; w < n; w++) total += Roads[w].pts.Length;
        bool hwd = o + 8 <= b.Length && b[o] == (byte)'H' && b[o + 1] == (byte)'W' && b[o + 2] == (byte)'D' && b[o + 3] == (byte)'1'
                   && BitConverter.ToInt32(b, o + 4) == total && o + 8 + 4L * total <= b.Length;
        if (hwd) o += 8;
        for (int w = 0; w < n; w++) {
            var info = Roads[w]; int np0 = info.pts.Length;
            info.halfs = new float[np0];
            for (int i = 0; i < np0; i++) info.halfs[i] = hwd ? BitConverter.ToSingle(b, o + 4 * i) : info.width / 2f;
            if (hwd) o += 4 * np0;
            Roads[w] = info;
        }
        // Fork width flare (lan device photos 2026-12-25, Hong Kong bridge connections: width
        // step at the joint). HWD1 tapers ways joined end to end, but at a fork (3+ way ends,
        // a ramp merging into a wider deck, a bridge landing on a wider ground road) the half
        // width stepped by metres in one point - offline scan of roads.bytes: 54 bridge->ground
        // fork ends and 436 bridge->bridge fork ends differ by > 0.5 m, none of them end-to-end.
        // Flare the bridge half toward the best-aligned continuation over the last 30 m (capped
        // at +2.0 / -1.5 m of half width, so a ramp does not swallow the mainline), and the
        // ground continuation toward the bridge over its first 30 m. Done before the segments
        // are built, so Query, the ribbons, the parapets and the barrier tests all see the
        // flared width; the baked ground surface keeps its own outline under the approach apron.
        {
            var endsAt = new Dictionary<long, List<(int road, bool start)>>();
            for (int w = 0; w < n; w++) {
                var rp = Roads[w].pts;
                if ((Roads[w].flags & PeakRoadFlag) != 0 || rp.Length < 2) continue;
                foreach (var start in new[] { true, false }) {
                    long k = PointKey(rp[start ? 0 : rp.Length - 1]);
                    if (!endsAt.TryGetValue(k, out var l)) endsAt[k] = l = new List<(int, bool)>();
                    l.Add((w, start));
                }
            }
            var origHalfs = new float[n][];
            for (int w = 0; w < n; w++) origHalfs[w] = (float[])Roads[w].halfs.Clone();
            void Flare(int w, bool last, float target) {
                var info = Roads[w]; var pts = info.pts; int np = pts.Length;
                float run = 0f;
                for (int k = 0; k < np; k++) {
                    int i = last ? np - 1 - k : k;
                    if (k > 0) {
                        int pv = last ? i + 1 : i - 1;
                        run += new Vector2(pts[i].x - pts[pv].x, pts[i].z - pts[pv].z).magnitude;
                    }
                    if (run >= 30f) break;
                    float f = Smooth01(1f - run / 30f);
                    // from the baked half, so several flares at one fork do not chase each other
                    info.halfs[i] = Mathf.Lerp(origHalfs[w][i], target, f);
                }
                Roads[w] = info;
            }
            int flares = 0;
            for (int w = 0; w < n; w++) {
                var info = Roads[w]; var pts = info.pts; int np = pts.Length;
                if ((info.flags & (BridgeFlag | TunnelFlag | PeakRoadFlag)) != BridgeFlag || np < 2) continue;
                for (int e = 0; e < 2; e++) {
                    bool last = e == 1; int ie = last ? np - 1 : 0, ia = last ? np - 2 : 1;
                    var pe = pts[ie];
                    if (!endsAt.TryGetValue(PointKey(pe), out var cand) || cand.Count < 3) continue;
                    var bdir = new Vector2(pe.x - pts[ia].x, pe.z - pts[ia].z);
                    if (bdir.sqrMagnitude < 1e-6f) continue;
                    bdir.Normalize();
                    int cw = -1; bool cstart = true; float bestDot = -0.2f;
                    foreach (var (ow, ostart) in cand) {
                        if (ow == w) continue;
                        var op = Roads[ow].pts; if (op.Length < 2) continue;
                        var od = new Vector2(op[ostart ? 1 : op.Length - 2].x - pe.x,
                                             op[ostart ? 1 : op.Length - 2].z - pe.z);
                        if (od.sqrMagnitude < 1e-6f) continue;
                        float dot = Vector2.Dot(bdir, od.normalized);
                        if (dot > bestDot) { bestDot = dot; cw = ow; cstart = ostart; }
                    }
                    if (cw < 0) continue;
                    float bHalf = origHalfs[w][ie];
                    float cHalf = origHalfs[cw][cstart ? 0 : Roads[cw].pts.Length - 1];
                    if (Mathf.Abs(cHalf - bHalf) < 0.25f) continue;
                    // a wider deck splitting into a narrower ramp keeps its width (the ramp
                    // flares up when its own end is processed); only a ground landing, where
                    // the two carriageways must meet, adjusts from both sides
                    if (cHalf < bHalf && (Roads[cw].flags & 3) != 0) continue;
                    float target = Mathf.Clamp(cHalf, bHalf - 1.5f, bHalf + 2.0f);
                    Flare(w, last, target);
                    if ((Roads[cw].flags & 3) == 0)
                        Flare(cw, !cstart, Mathf.Clamp(bHalf, cHalf - 1.5f, cHalf + 2.0f));
                    flares++;
                }
            }
            ForkWidthFlares = flares;
            Debug.Log($"CorridorWorld: {flares} bridge fork ends width-flared over 30 m");
        }
        // with a baked surface only bridge/tunnel ribbons are drawn, so only their joins are mitred
        // (square ends left wedge gaps of up to 2.8 m in curved decks); RDS2 lifts are already blended
        JoinContinuations(edgeScale, HasSurface, !baked);
        // first pass: every road's segments and the grid (segment ids in file order, as before), so the
        // geometry below can test the other roads' carriageways (barriers, deck draw order, aprons)
        segStart = new int[n];
        for (int w = 0; w < n; w++) {
            var info = Roads[w]; var pts = info.pts; var halfs = info.halfs; var lift = roadLift[w]; byte flags = info.flags;
            segStart[w] = segs.Count;
            for (int i = 0; i + 1 < pts.Length; i++) {
                var s = new Seg { a = pts[i], b = pts[i + 1], half = halfs[i], halfB = halfs[i + 1], lift = lift[i], road = w, idx = i, flags = (byte)(flags & 3) };
                int id = segs.Count; segs.Add(s);
                // cells cover the verge too (VergeHeight), at the larger half
                float hc = Mathf.Max(s.half, s.halfB) + VergeW + 0.5f;
                Vector2 mn = new Vector2(Mathf.Min(s.a.x, s.b.x), Mathf.Min(s.a.z, s.b.z)) - Vector2.one * hc;
                Vector2 mx = new Vector2(Mathf.Max(s.a.x, s.b.x), Mathf.Max(s.a.z, s.b.z)) + Vector2.one * hc;
                for (int gx = Mathf.FloorToInt(mn.x / Cell); gx <= Mathf.FloorToInt(mx.x / Cell); gx++)
                    for (int gy = Mathf.FloorToInt(mn.y / Cell); gy <= Mathf.FloorToInt(mx.y / Cell); gy++) {
                        long k = Key(gx, gy);
                        if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<int>();
                        l.Add(id);
                    }
            }
        }
        segBarrier = new uint[segs.Count]; candStamp = new int[segs.Count];
        // bridge<->ground mouth segments for the Query height blend: where a bridge way ends on
        // a ground way (same end point), mark both end segments. The at-grade blend only mixed
        // ground carriageways, so driving from a ground fork onto a bridge stepped in one frame
        // (STATUS B09: Robinson Road link +44.5 mm; lan photos 2026-12-25 bridge connections).
        {
            segMouth = new bool[segs.Count]; segMouthPt = new Vector2[segs.Count];
            var endsAt = new Dictionary<long, List<(int road, bool start)>>();
            for (int w = 0; w < n; w++) {
                var rp = Roads[w].pts;
                if ((Roads[w].flags & PeakRoadFlag) != 0 || rp.Length < 2) continue;
                foreach (var start in new[] { true, false }) {
                    long k = PointKey(rp[start ? 0 : rp.Length - 1]);
                    if (!endsAt.TryGetValue(k, out var l)) endsAt[k] = l = new List<(int, bool)>();
                    l.Add((w, start));
                }
            }
            int mouths = 0;
            foreach (var kv in endsAt) {
                bool hasBridge = false, hasGround = false;
                foreach (var (w, _) in kv.Value) {
                    if ((Roads[w].flags & 3) == 1) hasBridge = true;
                    if ((Roads[w].flags & 3) == 0) hasGround = true;
                }
                if (!hasBridge || !hasGround) continue;
                foreach (var (w, start) in kv.Value) {
                    if ((Roads[w].flags & 3) == 2) continue;   // tunnels keep their own portal rule
                    int seg = segStart[w] + (start ? 0 : Roads[w].pts.Length - 2);
                    if (seg < 0 || seg >= segs.Count || segMouth[seg]) continue;
                    var pe = Roads[w].pts[start ? 0 : Roads[w].pts.Length - 1];
                    segMouth[seg] = true; segMouthPt[seg] = new Vector2(pe.x, pe.z); mouths++;
                }
            }
            MouthBlendSegs = mouths;
            Debug.Log($"CorridorWorld: {mouths} bridge/ground mouth segments in the height blend");
        }
        var swLoad = System.Diagnostics.Stopwatch.StartNew(); long tBarrier = 0, tDeck = 0, tApron = 0, t0;
        double bridgeDrawn = 0, bridgeDropped = 0, tubeDrawn = 0, tubeDropped = 0; int lowered = 0;
        // the bridge parapet's profile (offset beyond the half, height above the deck)
        const float Foot = 0.02f, Slope = 0.17f, Face = 0.22f, Out = 0.47f, Top = 0.85f, Deck = 1.1f;
        var cutCol = new Color32(255, 255, 255, 255);
        // its cross-section where a drawn run stops: the profile points (x = offset, y = height) and five
        // triangles, the slab edge under the parapet and the parapet as a fan from its outer foot
        var cutProf = new[] { new Vector2(0f, 0f), new Vector2(Foot, 0f), new Vector2(Slope, 0.25f), new Vector2(Face, Top),
                              new Vector2(Out, Top), new Vector2(Out, -Deck), new Vector2(0f, -Deck), new Vector2(Out, 0f) };
        var cutTris = new[] { 0, 7, 5, 0, 5, 6, 7, 1, 2, 7, 2, 3, 7, 3, 4 };
        var cutPts = new Vector3[cutProf.Length];
        // a parapet profile point at u between the ends (p0, r0, h0) and (p1, r1, h1) of a segment's quad
        Vector3 Prof(Vector3 p0, Vector3 r0, float h0, Vector3 p1, Vector3 r1, float h1, float off, float y, float u) =>
            Between(p0 + r0 * (h0 + off) + Vector3.up * y, p1 + r1 * (h1 + off) + Vector3.up * y, u);
        // the parapet between the cuts u0 and u1 (0 and 1: the whole quad, as before road-fix-2);
        // hs0/hs1 scale its height (the rounded chamfer taper inside a bridge end, lan 2026-12-24:
        // the railing tapers down within the bridge, no edge finishing on the road beyond it)
        void Parapet(MeshKit k, Vector3 p0, Vector3 r0, float h0, Vector3 p1, Vector3 r1, float h1, float u0, float u1,
                     float hs0 = 1f, float hs1 = 1f) {
            Vector3 P(float off, float y, float u) =>
                Prof(p0, r0, h0, p1, r1, h1, off, y > 0f ? y * Mathf.Lerp(hs0, hs1, (u - u0) / Mathf.Max(1e-6f, u1 - u0)) : y, u);
            var inward0 = -r0;
            Face4(k, P(0, 0.01f, u0), P(0, 0.01f, u1), P(Foot, 0.01f, u0), P(Foot, 0.01f, u1), Vector3.up);
            Face4(k, P(Foot, 0, u0), P(Foot, 0, u1), P(Slope, 0.25f, u0), P(Slope, 0.25f, u1), inward0 + Vector3.up * 0.6f);
            Face4(k, P(Slope, 0.25f, u0), P(Slope, 0.25f, u1), P(Face, Top, u0), P(Face, Top, u1), inward0);
            Face4(k, P(Face, Top, u0), P(Face, Top, u1), P(Out, Top, u0), P(Out, Top, u1), Vector3.up);
            Face4(k, P(Out, -Deck, u0), P(Out, -Deck, u1), P(Out, Top, u0), P(Out, Top, u1), r0);
        }
        // the parapet's cross-section at the cut u, facing `towards` (the side where it is not drawn)
        void ParapetEnd(MeshKit k, Vector3 p0, Vector3 r0, float h0, Vector3 p1, Vector3 r1, float h1, float u, Vector3 towards, float hs = 1f) {
            int v0 = k.VertexCount;
            for (int j = 0; j < cutProf.Length; j++) { float cy = cutProf[j].y; cutPts[j] = Prof(p0, r0, h0, p1, r1, h1, cutProf[j].x, cy > 0f ? cy * hs : cy, u); k.Vertex(cutPts[j], Vector2.zero, cutCol); }
            bool flip = Vector3.Dot(Vector3.Cross(cutPts[7] - cutPts[0], cutPts[5] - cutPts[0]), towards) < 0f;
            for (int j = 0; j < cutTris.Length; j += 3)
                if (flip) k.Tri(v0 + cutTris[j], v0 + cutTris[j + 2], v0 + cutTris[j + 1]);
                else k.Tri(v0 + cutTris[j], v0 + cutTris[j + 1], v0 + cutTris[j + 2]);
        }
        void FlushRail(float side) {   // a railing run, as a line with the road on its right
            if (side > 0) railLine.Reverse();
            Rails.AddLine(railLine, global::Rails.Railing, 0f);
            railLine.Clear();
        }
        // bridge ends that finish on the ground (or nowhere): their parapet and railing taper down
        // INSIDE the bridge over the last 12 m with a rounded chamfer (lan 2026-12-24), instead of
        // a square end face plus a taper standing on the road beyond the bridge. An end another
        // structure continues (bridge into bridge/tunnel) keeps full height: no dip at the joint.
        var structEnds = new Dictionary<long, List<(int road, float y)>>();
        for (int w = 0; w < n; w++) {
            var rp = Roads[w].pts;
            if ((Roads[w].flags & 3) == 0 || rp.Length < 2) continue;
            foreach (var pe in new[] { rp[0], rp[rp.Length - 1] }) {
                long k = PointKey(pe);
                if (!structEnds.TryGetValue(k, out var l)) structEnds[k] = l = new List<(int, float)>();
                l.Add((w, pe.y));
            }
        }
        bool TaperEnd(int w, Vector3 pe) {
            if (!structEnds.TryGetValue(PointKey(pe), out var l)) return true;
            foreach (var (ow, oy) in l) if (ow != w && Mathf.Abs(oy - pe.y) < 0.5f) return false;
            return true;
        }
        const float TaperLen = 12f, TaperMin = 0.12f, RailSink = 0.6f;   // full height -> kerb height at the joint
        // second pass: ribbons, bridges, tunnels. Pier candidates (road, walls kit, arc station, segment,
        // size, lateral offset, half width at the station) are placed after it
        var pierCands = new List<(int road, MeshKit kit, float station, int seg, float size, float lat, float half)>();
        for (int w = 0; w < n; w++) {
            var info = Roads[w];
            byte cls = info.cls, lanes = info.lanes, flags = info.flags;
            var pts = info.pts; int np = pts.Length;
            bool peak = (flags & PeakRoadFlag) != 0;
            var halfs = info.halfs;   // per point (HWD1), not width / 2
            var lift = roadLift[w]; var rights = roadRight[w]; var esc = edgeScale[w];
            if (peak || np < 2) continue;          // the game draws our Peak Road itself
            if (HasSurface && (flags & 3) == 0) continue;   // ground roads: part of the baked surface

            // ribbon, with the lane-marking template for its lanes and direction (inside tunnels
            // with the tunnel's lamp light instead of the sun)
            bool tunnel = (flags & TunnelFlag) != 0, structure = (flags & 3) != 0;
            var kit = Kit(tunnel ? tubeRoads : kits, pts[0]);
            int tpl = Template(lanes, (flags & OneWayFlag) != 0, InShenzhen(pts[0]));
            float uL = (tpl + 0.02f) / Templates, uR = (tpl + 0.98f) / Templates;
            float run = 0; int prevL = -1, prevR = -1;
            for (int i = 0; i < np; i++) {
                if (i > 0) run += Vector3.Distance(pts[i], pts[i - 1]);
                float v = run / 12f;
                var white = new Color32(255, 255, 255, 255);
                Vector3 vl = pts[i] - rights[i] * (halfs[i] * esc[i]) + Vector3.up * lift[i], vr = pts[i] + rights[i] * (halfs[i] * esc[i]) + Vector3.up * lift[i];
                // decks overlapping at the same level (J3): drawn a little lower inside a higher-priority
                // road's deck, so its surface and markings show (draw only: the car keeps the segment heights)
                if (structure) {
                    t0 = swLoad.ElapsedTicks;
                    if (UnderHigherDeck(vl, w)) { vl.y -= DeckDrop; lowered++; }
                    if (UnderHigherDeck(vr, w)) { vr.y -= DeckDrop; lowered++; }
                    tDeck += swLoad.ElapsedTicks - t0;
                }
                int l = kit.Vertex(vl, new Vector2(uL, v), white);
                int r = kit.Vertex(vr, new Vector2(uR, v), white);
                if (prevL >= 0) kit.Quad(prevL, l, prevR, r);   // Cross(forward, right) = up
                prevL = l; prevR = r;
            }
            if ((flags & 3) == 0) continue;
            // Bridges and viaducts: a concrete barrier (sloped foot, upright face, a top, the outer face
            // down to the deck edge) with a steel railing on top (Rails, instanced), the deck
            // underside, piers. Tunnels: a kerb and walkway, walls with a dark dado and tiles up to
            // the lamp rows, chamfers with luminaires every 3 m, a dark ceiling, jet fans every
            // 150 m, green exit signs every 100 m - drawn from the inside only, so from outside a
            // tube near the surface does not show and the road simply runs into the ground.
            float lampRun = 1.5f, fanRun = 75f, signRun = 50f;
            if (!tunnel) {
                var wk = Kit(walls, pts[0]);
                // the parapet over its drawn runs only (a run over a whole segment is the quad as before),
                // closed with its cross-section where it stops, the railing per run (joined across segments)
                t0 = swLoad.ElapsedTicks; BarrierBits(w, BridgeBarrierOff, ref bridgeDrawn, ref bridgeDropped); tBarrier += swLoad.ElapsedTicks - t0;
                // parapet height scale along the way: the rounded chamfer taper inside each end
                // that finishes on the ground (full height where another structure continues)
                var cumD = new float[np];
                for (int i = 1; i < np; i++) cumD[i] = cumD[i - 1] + Vector3.Distance(pts[i], pts[i - 1]);
                bool taperA = TaperEnd(w, pts[0]), taperB = TaperEnd(w, pts[np - 1]);
                float HScale(float d) {
                    float s = 1f;
                    if (taperA) s = Mathf.Min(s, Mathf.Lerp(TaperMin, 1f, Smooth01(d / TaperLen)));
                    if (taperB) s = Mathf.Min(s, Mathf.Lerp(TaperMin, 1f, Smooth01((cumD[np - 1] - d) / TaperLen)));
                    return s;
                }
                foreach (var side in new[] { -1f, 1f }) {
                    int sh = side > 0 ? 16 : 0;
                    // rail base height for a parapet height factor: Top at full, RailSink lower at the joint
                    float RailY(float k) => Top * k - RailSink * (1f - k) / (1f - TaperMin);
                    Vector3 Rail(int j) => pts[j] + rights[j] * side * (halfs[j] + (Face + Out) * 0.5f) + Vector3.up * (lift[j] + RailY(HScale(cumD[j])));
                    Vector3 RailAt(int i, float u) => Between(Rail(i), Rail(i + 1), u)
                        + Vector3.up * (RailY(HScale(cumD[i] + (cumD[i + 1] - cumD[i]) * u))
                                        - Mathf.Lerp(RailY(HScale(cumD[i])), RailY(HScale(cumD[i + 1])), u));
                    railLine.Clear(); bool open = false, seen = false;   // a railing run is open; a drawn segment before
                    for (int i = 0; i + 1 < np; i++) {
                        Vector3 p0 = pts[i] + Vector3.up * lift[i], p1 = pts[i + 1] + Vector3.up * lift[i + 1];
                        Vector3 r0 = rights[i] * side, r1 = rights[i + 1] * side;
                        if ((p1 - p0).sqrMagnitude < 1e-4f) { if (open) railLine.Add(Rail(i + 1)); continue; }
                        float h0 = halfs[i], h1 = halfs[i + 1];   // the half width at each end (tapers)
                        Vector3 L(Vector3 p, Vector3 r, float hh, float off, float y) => p + r * (hh + off) + Vector3.up * y;
                        int ns = BarrierSamples(pts[i], pts[i + 1]); uint bits = segBarrier[segStart[w] + i] >> sh;
                        if (open && (bits & 1u) == 0) { FlushRail(side); open = false; }
                        int nx = DrawnNeighbour(w, i, 1);
                        bool nextOff = nx >= 0 && (segBarrier[segStart[w] + nx] >> sh & 1u) == 0;
                        for (int k0 = 0; k0 < ns;) {
                            if ((bits >> k0 & 1u) == 0) { k0++; continue; }
                            int k1 = k0 + 1;
                            while (k1 < ns && (bits >> k1 & 1u) != 0) k1++;
                            float u0 = k0 / (float)ns, u1 = k1 / (float)ns;
                            float segLen = cumD[i + 1] - cumD[i];
                            // a drawn run that stops at a merge/fork opening (the barrier is
                            // dropped inside the other carriageway) tapers down inside the
                            // bridge over 6 m with the same rounded chamfer as a bridge end,
                            // instead of a square concrete face across the gore (lan photos
                            // 2026-12-25); a run that starts after an opening ramps back up
                            bool taperStart = k0 > 0 || (seen && !open);
                            bool taperStop = k1 < ns || nextOff;
                            float RunF(float u) {
                                float f = 1f;
                                if (taperStart) f = Mathf.Min(f, Mathf.Lerp(TaperMin, 1f, Smooth01(segLen * (u - u0) / 6f)));
                                if (taperStop) f = Mathf.Min(f, Mathf.Lerp(TaperMin, 1f, Smooth01(segLen * (u1 - u) / 6f)));
                                return f;
                            }
                            float Hs(float u) => HScale(cumD[i] + segLen * u) * RunF(u);
                            // subdivide inside the taper so the chamfer reads rounded, not one long ramp
                            int sub = (Hs(u0) < 1f || Hs(u1) < 1f) ? Mathf.Max(1, Mathf.CeilToInt(segLen * (u1 - u0) / 2f)) : 1;
                            for (int q = 0; q < sub; q++) {
                                float ua = Mathf.Lerp(u0, u1, q / (float)sub), ub = Mathf.Lerp(u0, u1, (q + 1) / (float)sub);
                                Parapet(wk, p0, r0, h0, p1, r1, h1, ua, ub, Hs(ua), Hs(ub));
                            }
                            if (k0 > 0 || (seen && !open)) ParapetEnd(wk, p0, r0, h0, p1, r1, h1, u0, p0 - p1, Hs(u0));
                            if (k1 < ns || nextOff) ParapetEnd(wk, p0, r0, h0, p1, r1, h1, u1, p1 - p0, Hs(u1));
                            Vector3 RailRun(float u) => RailAt(i, u)
                                + Vector3.up * (RailY(Hs(u)) - RailY(HScale(cumD[i] + segLen * u)));
                            if (!open) {
                                if (k0 > 0) railLine.Add(RailRun(u0));
                                else for (int j = seen ? i : 0; j <= i; j++) railLine.Add(Rail(j));
                                open = true;
                            }
                            for (int q = 1; q <= sub; q++) railLine.Add(RailRun(Mathf.Lerp(u0, u1, q / (float)sub)));
                            if (k1 < ns) { FlushRail(side); open = false; }
                            k0 = k1;
                        }
                        if (side > 0) Face4(wk, L(p0, -r0, h0, Out, -Deck), L(p1, -r1, h1, Out, -Deck), L(p0, r0, h0, Out, -Deck), L(p1, r1, h1, Out, -Deck), Vector3.down);
                        seen = true;
                    }
                    if (open) FlushRail(side);
                }
            } else {
                var wk = Kit(tubes, pts[0]); var tk = Kit(tubeTiles, pts[0]); var lk = Kit(lights, pts[0]); var sk = Kit(signs, pts[0]);
                const float Walk = 0.9f, KerbH = 0.25f, Dado = 1.4f, TileTop = 4.6f, WallTop = 4.8f, Chamfer = 0.55f, Ceil = 5.6f;
                var dado = new Color32(62, 64, 66, 255); var dark = new Color32(46, 47, 49, 255); var walk = new Color32(128, 126, 120, 40);
                // a side over its drawn runs only (as the parapets): kerb, walkway, dado, tiles, wall and
                // chamfer, the walkway closed where it stops; its luminaires and exit signs where it is drawn
                t0 = swLoad.ElapsedTicks; BarrierBits(w, TunnelBarrierOff, ref tubeDrawn, ref tubeDropped); tBarrier += swLoad.ElapsedTicks - t0;
                float trun = 0;
                for (int i = 0; i + 1 < np; i++) {
                    Vector3 p0 = pts[i] + Vector3.up * lift[i], p1 = pts[i + 1] + Vector3.up * lift[i + 1];
                    float len = Vector3.Distance(p0, p1);
                    if (len < 0.01f) continue;
                    float h0 = halfs[i], h1 = halfs[i + 1];   // the half width at each end (tapers)
                    int ns = BarrierSamples(pts[i], pts[i + 1]); uint bits = segBarrier[segStart[w] + i];
                    int pv = DrawnNeighbour(w, i, -1), nx = DrawnNeighbour(w, i, 1);
                    bool On(float sd, float t) => (bits >> ((sd > 0 ? 16 : 0) + Mathf.Min(ns - 1, (int)(t * ns))) & 1u) != 0;
                    foreach (var side in new[] { -1f, 1f }) {
                        Vector3 r0 = rights[i] * side, r1 = rights[i + 1] * side;
                        Vector3 L(Vector3 p, Vector3 r, float hh, float off, float y) => p + r * (hh + off) + Vector3.up * y;
                        Vector3 C(float off, float y, float u) => Between(L(p0, r0, h0, off, y), L(p1, r1, h1, off, y), u);
                        var inward = -r0;
                        int sh = side > 0 ? 16 : 0; uint sb = bits >> sh;
                        bool prevOff = pv >= 0 && (segBarrier[segStart[w] + pv] >> (sh + BarrierSamples(pts[pv], pts[pv + 1]) - 1) & 1u) == 0;
                        bool nextOff = nx >= 0 && (segBarrier[segStart[w] + nx] >> sh & 1u) == 0;
                        for (int k0 = 0; k0 < ns;) {
                            if ((sb >> k0 & 1u) == 0) { k0++; continue; }
                            int k1 = k0 + 1;
                            while (k1 < ns && (sb >> k1 & 1u) != 0) k1++;
                            float u0 = k0 / (float)ns, u1 = k1 / (float)ns, ta = trun + len * u0, tb = trun + len * u1;
                            Face4(wk, C(0, 0, u0), C(0, 0, u1), C(0, KerbH, u0), C(0, KerbH, u1), inward, dado);                       // kerb
                            Face4(wk, C(0, KerbH, u0), C(0, KerbH, u1), C(Walk, KerbH, u0), C(Walk, KerbH, u1), Vector3.up, walk);     // walkway
                            Face4(wk, C(Walk, KerbH, u0), C(Walk, KerbH, u1), C(Walk, Dado, u0), C(Walk, Dado, u1), inward, dado);    // dado
                            Face4(tk, C(Walk, Dado, u0), C(Walk, Dado, u1), C(Walk, TileTop, u0), C(Walk, TileTop, u1), inward,      // tiles
                                  new Color32(255, 255, 255, 255), new Vector2(ta / 2f, Dado / 2f), new Vector2(tb / 2f, TileTop / 2f));
                            Face4(wk, C(Walk, TileTop, u0), C(Walk, TileTop, u1), C(Walk, WallTop, u0), C(Walk, WallTop, u1), inward, dado);
                            Face4(wk, C(Walk, WallTop, u0), C(Walk, WallTop, u1), C(Walk - Chamfer, Ceil, u0), C(Walk - Chamfer, Ceil, u1), inward - Vector3.up, dark);   // chamfer
                            // the walkway's end where the side stops
                            if (k0 > 0 || prevOff) Face4(wk, C(0, 0, u0), C(Walk, 0, u0), C(0, KerbH, u0), C(Walk, KerbH, u0), p0 - p1, dado);
                            if (k1 < ns || nextOff) Face4(wk, C(0, 0, u1), C(Walk, 0, u1), C(0, KerbH, u1), C(Walk, KerbH, u1), p1 - p0, dado);
                            k0 = k1;
                        }
                    }
                    Vector3 c0 = p0 + Vector3.up * Ceil, c1 = p1 + Vector3.up * Ceil; float e0 = h0 + Walk - Chamfer, e1 = h1 + Walk - Chamfer;
                    Face4(wk, c0 - rights[i] * e0, c1 - rights[i + 1] * e1, c0 + rights[i] * e0, c1 + rights[i + 1] * e1, Vector3.down, dark);       // ceiling
                    var fwd = (p1 - p0) / len;
                    for (; lampRun < len; lampRun += 3f) {                                 // luminaires on both chamfers
                        float t = lampRun / len;
                        var c = Vector3.Lerp(p0, p1, t); var rr = Vector3.Lerp(rights[i], rights[i + 1], t); float ht = Mathf.Lerp(h0, h1, t);
                        foreach (var side in new[] { -1f, 1f }) {
                            if (!On(side, t)) continue;
                            var q = c + rr * side * (ht + Walk - Chamfer * 0.55f) + Vector3.up * (WallTop + (Ceil - WallTop) * 0.55f);
                            var nrm = (-rr * side - Vector3.up).normalized * 0.04f;
                            var acr = Vector3.Cross(fwd, nrm).normalized * 0.09f;
                            Face4(lk, q + nrm - fwd * 0.7f - acr, q + nrm + fwd * 0.7f - acr, q + nrm - fwd * 0.7f + acr, q + nrm + fwd * 0.7f + acr, nrm);
                        }
                    }
                    lampRun -= len;
                    for (; fanRun < len; fanRun += 150f) {                                // a pair of jet fans under the ceiling
                        var c = Vector3.Lerp(p0, p1, fanRun / len); float ht = Mathf.Lerp(h0, h1, fanRun / len);
                        var rot = Quaternion.LookRotation(new Vector3(rights[i].z, 0, -rights[i].x)) * Quaternion.Euler(0, 90, 0);
                        foreach (var side in new[] { -0.45f, 0.45f }) {
                            int v0 = wk.VertexCount;
                            wk.Cylinder(c + rights[i] * side * ht + Vector3.up * (Ceil - 0.75f), 0.6f, 4f, rot, 12);
                            wk.SetColorFrom(v0, new Color32(92, 94, 96, 120));
                        }
                    }
                    fanRun -= len;
                    for (; signRun < len; signRun += 100f) {                              // illuminated exit signs
                        var c = Vector3.Lerp(p0, p1, signRun / len); float ht = Mathf.Lerp(h0, h1, signRun / len);
                        foreach (var side in new[] { -1f, 1f }) {
                            if (!On(side, signRun / len)) continue;
                            var rr = rights[i] * side;
                            var q = c + rr * (ht + Walk - 0.03f) + Vector3.up * 2.6f;
                            Face4(sk, q - fwd * 0.45f, q + fwd * 0.45f, q - fwd * 0.45f + Vector3.up * 0.35f, q + fwd * 0.45f + Vector3.up * 0.35f, -rr);
                        }
                    }
                    signRun -= len;
                    trun += len;
                }
            }
            if (!tunnel) {   // piers every ~40 m where the deck is well above the ground
                var wk = Kit(walls, pts[0]);
                float acc = 20f, run0 = 0f;
                for (int i = 0; i + 1 < np; i++) {
                    float len = Vector3.Distance(pts[i], pts[i + 1]);
                    for (; acc < len; acc += 40f) {
                        var p = Vector3.Lerp(pts[i], pts[i + 1], acc / len);
                        float g = Ground(new Vector2(p.x, p.z));
                        float top = p.y - 1.1f, h = top - g + 1f;
                        if (h < 3f) continue;
                        float hp = Mathf.Lerp(halfs[i], halfs[i + 1], acc / len);   // the half at the station
                        if (hp > 6f) foreach (var sd in new[] { -1f, 1f }) pierCands.Add((w, wk, run0 + acc, i, 1.6f, sd * hp * 0.5f, hp));
                        else pierCands.Add((w, wk, run0 + acc, i, 1.8f, 0f, hp));
                    }
                    acc -= len; run0 += len;
                }
            }
        }
        // cap aprons (J2/J4): a bridge way end at a merge or diverge (a point of 3+ ways' points, another
        // way's point there within 0.5 m in height) whose round cap - drivable for Query - has a sample (4
        // radii x 9 angles) no other ribbon or ground carriageway covers at its level: a half disc of deck
        // 5 cm under the end (ribbons over it win), its slab underside, and the parapet along the arc
        // where its centre line is not in another carriageway (as along the way), with the railing
        int nApron = 0; float apronArea = 0f, apronDisc = 0f; t0 = swLoad.ElapsedTicks;
        for (int w = 0; w < n; w++) {
            var info = Roads[w]; var pts = info.pts; int np = pts.Length;
            if ((info.flags & (BridgeFlag | TunnelFlag | PeakRoadFlag)) != BridgeFlag || np < 2) continue;
            for (int e = 0; e < 2; e++) {
                bool last = e == 1; int ie = last ? np - 1 : 0, ia = last ? np - 2 : 1;
                var pe = pts[ie];
                if (!pointUse.TryGetValue(PointKey(pe), out int use) || use < 3 || !OtherPointAt(pe, w)) continue;
                var od = new Vector2(pe.x - pts[ia].x, pe.z - pts[ia].z);
                if (od.magnitude < 1e-3f) continue;
                od.Normalize();
                var c = new Vector2(pe.x, pe.z); var lat = new Vector2(od.y, -od.x);
                float hh = info.halfs[ie], y = pe.y + roadLift[w][ie];
                bool bare = false;
                for (int ri = 0; ri < CapR.Length && !bare; ri++)
                    for (int ai = 0; ai < 9 && !bare; ai++) {
                        float ang = (-80f + 20f * ai) * Mathf.Deg2Rad;
                        bare = !CapCovered(c + (od * Mathf.Cos(ang) + lat * Mathf.Sin(ang)) * (CapR[ri] * hh), y, w);
                    }
                if (!bare) continue;
                var r3 = roadRight[w][ie] * (last ? 1f : -1f);   // arc angle 0: that side's parapet ends there
                var a0 = new Vector2(r3.x, r3.z);
                Vector3 Dir(int j) { float ph = j * Mathf.PI / ApronArc; return new Vector3(a0.x * Mathf.Cos(ph) + od.x * Mathf.Sin(ph), 0f, a0.y * Mathf.Cos(ph) + od.y * Mathf.Sin(ph)); }
                Vector3 Tangent(int j) { float ph = j * Mathf.PI / ApronArc; return new Vector3(od.x * Mathf.Cos(ph) - a0.x * Mathf.Sin(ph), 0f, od.y * Mathf.Cos(ph) - a0.y * Mathf.Sin(ph)); }
                byte mask = 0;
                for (int j = 0; j < ApronArc; j++) {
                    float ph = (j + 0.5f) * Mathf.PI / ApronArc;
                    var qc = c + (a0 * Mathf.Cos(ph) + od * Mathf.Sin(ph)) * (hh + BridgeBarrierOff);
                    if (!OtherCarriageway(qc, y, w)) mask |= (byte)(1 << j);
                }
                aprons[((long)(segStart[w] + (last ? np - 2 : 0)) << 1) | (last ? 1L : 0L)] = new Apron { c = c, a0 = a0, o = od, mask = mask };
                nApron++;
                var top = pe + Vector3.up * roadLift[w][ie];   // the end's deck surface
                var ak = Kit(kits, pe); var wk = Kit(walls, pe);
                // the deck and its underside only where no other road's carriageway is drawn at its level (the
                // half disc minus the quads of every other road's segment within BarrierLevel of the end:
                // a ribbon over or under it by a few cm would fight it or be hidden by it)
                apronPieces.Clear();
                var disc = new List<Vector2>(ApronArc + 1);
                for (int j = 0; j <= ApronArc; j++) { var dj = Dir(j); disc.Add(c + new Vector2(dj.x, dj.z) * hh); }
                if (Area2(disc) < 0f) disc.Reverse();
                apronPieces.Add(disc);
                CutOthers(c, hh + 0.01f, y, w, edgeScale);
                // planar UVs in template 0's plain band (0.5-3.7 m of its 4.2 m; the grain as on the decks)
                Vector2 AUv(Vector2 q) { var d = q - c; return new Vector2((0.5f + 3.2f * Mathf.Clamp01((Vector2.Dot(d, a0) / hh + 1f) * 0.5f)) / 4.2f / Templates, Vector2.Dot(d, od) / 12f); }
                foreach (var pc in apronPieces) {
                    int v0 = ak.VertexCount, u0 = wk.VertexCount;
                    foreach (var q in pc) {
                        ak.Vertex(new Vector3(q.x, top.y - DeckDrop, q.y), AUv(q), cutCol);
                        wk.Vertex(new Vector3(q.x, top.y - Deck, q.y), Vector2.zero, cutCol);
                    }
                    for (int j = 1; j + 1 < pc.Count; j++) {   // counter-clockwise in xz (x, z): clockwise seen from above
                        ak.Tri(v0, v0 + j + 1, v0 + j);   // the deck, up
                        wk.Tri(u0, u0 + j, u0 + j + 1);   // its underside, down
                    }
                    apronArea += Area2(pc) * 0.5f;
                }
                apronDisc += Area2(disc) * 0.5f;
                for (int j = 0; j < ApronArc; j++)
                    if ((mask >> j & 1) != 0) Parapet(wk, top, Dir(j), hh, top, Dir(j + 1), hh, 0f, 1f);
                // the parapet's cross-section where it stops on the arc, or where the arc meets the way's
                // parapets (angle 0: side +1 at a last point, -1 at a first; angle pi: the other side)
                for (int j = 0; j <= ApronArc; j++) {
                    bool before = j == 0 ? EndSampleDrawn(w, last, last ? 1f : -1f) : (mask >> (j - 1) & 1) != 0;
                    bool after = j == ApronArc ? EndSampleDrawn(w, last, last ? -1f : 1f) : (mask >> j & 1) != 0;
                    if (before == after) continue;
                    var dj = Dir(j); var tj = Tangent(j);
                    ParapetEnd(wk, top, dj, hh, top, dj, hh, 0f, before ? tj : -tj);
                }
                for (int j0 = 0; j0 < ApronArc;) {   // the railing per drawn run of arc pieces
                    if ((mask >> j0 & 1) == 0) { j0++; continue; }
                    int j1 = j0 + 1;
                    while (j1 < ApronArc && (mask >> j1 & 1) != 0) j1++;
                    railLine.Clear();
                    for (int j = j0; j <= j1; j++) railLine.Add(top + Dir(j) * (hh + (Face + Out) * 0.5f) + Vector3.up * Top);
                    Vector3 d01 = railLine[1] - railLine[0], dc = top - railLine[0];
                    if (d01.x * dc.z - d01.z * dc.x > 0f) railLine.Reverse();   // the apron on the line's right
                    Rails.AddLine(railLine, global::Rails.Railing, 0f);
                    railLine.Clear();
                    j0 = j1;
                }
            }
        }

        // approach aprons (lan device screenshots 2026-12-20, Keyuan South Rd and
        // another Shenzhen small bridge): where a bridge way ends on a ground road
        // the deck ribbon stopped square - narrower than the approach, parapets
        // ending in a concrete face, and the baked ground surface (sidewalk
        // paving) humped across the joint, so the connection read as a step/gap
        // even though the baked centreline heights differ by only 0.02 m. Draw a
        // smooth asphalt ramp over the first 22 m of the ground continuation:
        // width tapers bridge half -> ground half, the profile keeps the bridge
        // slope then blends into the ground profile (deviation capped), skirts
        // close the sides; the parapet tapers down inside the bridge instead
        // of stopping square or standing on the road beyond it (lan 2026-12-24). Visual only: Query heights are unchanged
        // (they were already continuous), the apron sits 6 cm -> 2 cm over the
        // baked surface so the paving hump no longer crosses the carriageway.
        {
            var endsAt = new Dictionary<long, List<(int road, bool start)>>();
            for (int w = 0; w < n; w++) {
                var rp = Roads[w].pts;
                if ((Roads[w].flags & PeakRoadFlag) != 0 || rp.Length < 2) continue;
                foreach (var start in new[] { true, false }) {
                    long k = PointKey(rp[start ? 0 : rp.Length - 1]);
                    if (!endsAt.TryGetValue(k, out var l)) endsAt[k] = l = new List<(int, bool)>();
                    l.Add((w, start));
                }
            }
            float[] stationD = { -12f, -8f, -4f, 0f, 3f, 6f, 10f, 15f, 22f, 30f, 38f };
            int nApproach = 0, nEndCap = 0, nBridgeEnds = 0;
            for (int w = 0; w < n; w++) {
                var info = Roads[w]; var pts = info.pts; int np = pts.Length;
                if ((info.flags & (BridgeFlag | TunnelFlag | PeakRoadFlag)) != BridgeFlag || np < 2) continue;
                for (int e = 0; e < 2; e++) {
                    bool last = e == 1; int ie = last ? np - 1 : 0, ia = last ? np - 2 : 1;
                    var pe = pts[ie];
                    // bridge direction of travel out of the joint, and its slope
                    var bdir = new Vector2(pe.x - pts[ia].x, pe.z - pts[ia].z);
                    float blen = bdir.magnitude; if (blen < 1e-3f) continue;
                    bdir /= blen;
                    float bslope = (pe.y - pts[ia].y) / blen;
                    // best-aligned ground continuation sharing the end point
                    int cw = -1; bool cstart = true; float bestDot = -0.2f;   // turning joints still need an apron (lan screenshot 2026-12-20)
                    nBridgeEnds++;
                    endsAt.TryGetValue(PointKey(pe), out var cand); cand ??= new List<(int, bool)>();
                    foreach (var (ow, ostart) in cand) {
                        if (ow == w || (Roads[ow].flags & 3) != 0) continue;
                        var op = Roads[ow].pts; if (op.Length < 2) continue;
                        var od = new Vector2(op[ostart ? 1 : op.Length - 2].x - pe.x,
                                             op[ostart ? 1 : op.Length - 2].z - pe.z);
                        if (od.magnitude < 1e-3f) continue;
                        float dot = Vector2.Dot(bdir, od.normalized);
                        if (dot > bestDot) { bestDot = dot; cw = ow; cstart = ostart; }
                    }
                    if (cw < 0) {
                        // scan rule (lan 2026-12-20): a road end at a bridge must finish with a
                        // taper/ramp/end cap, never a square step. No ground continuation:
                        // sloped asphalt end cap 6 m long, width tapering to 60%, dropping
                        // 0.5 m; the parapet tapered down inside the bridge (lan 2026-12-24).
                        var ak2 = Kit(kits, pe);
                        var right2 = new Vector3(bdir.y, 0f, -bdir.x);
                        float deckY2 = pe.y + roadLift[w][ie], half2 = info.halfs[ie];
                        int tpl2 = Template(info.lanes, (info.flags & OneWayFlag) != 0, InShenzhen(pe));
                        var white2 = new Color32(255, 255, 255, 255);
                        int pL = -1, pR = -1;
                        foreach (float d in new[] { -4f, 0f, 3f, 6f }) {
                            float y = deckY2 + bslope * d - (d > 0f ? 0.5f * Smooth01(d / 6f) : 0f) + 0.03f;
                            float half = half2 * (d > 0f ? Mathf.Lerp(1f, 0.6f, d / 6f) : 1f);
                            var c = new Vector3(pe.x + bdir.x * d, y, pe.z + bdir.y * d);
                            int l = ak2.Vertex(c - right2 * half, new Vector2((tpl2 + 0.02f) / Templates, d / 12f), white2);
                            int r = ak2.Vertex(c + right2 * half, new Vector2((tpl2 + 0.98f) / Templates, d / 12f), white2);
                            if (pL >= 0) ak2.Quad(pL, l, pR, r);
                            pL = l; pR = r;
                            // no parapet beyond the bridge: it already tapered down inside it
                        }
                        nEndCap++; continue;
                    }
                    var cinfo = Roads[cw]; var cpts = cinfo.pts; int cnp = cpts.Length;
                    // sample the continuation at stationD (position, right, half, y)
                    var stPos = new Vector3[stationD.Length];
                    var stRight = new Vector3[stationD.Length];
                    var stHalf = new float[stationD.Length];
                    var stY = new float[stationD.Length];
                    float walked = 0f; int seg = 0;
                    for (int si = 0; si < stationD.Length; si++) {
                        float want = Mathf.Max(0f, stationD[si]);
                        while (seg + 1 < cnp - 1) {
                            int i0 = cstart ? seg : cnp - 1 - seg, i1 = cstart ? seg + 1 : cnp - 2 - seg;
                            float sl = new Vector2(cpts[i1].x - cpts[i0].x, cpts[i1].z - cpts[i0].z).magnitude;
                            if (walked + sl >= want) break;
                            walked += sl; seg++;
                        }
                        int a0 = cstart ? seg : cnp - 1 - seg, a1 = cstart ? seg + 1 : cnp - 2 - seg;
                        float segLen = Mathf.Max(1e-3f, new Vector2(cpts[a1].x - cpts[a0].x, cpts[a1].z - cpts[a0].z).magnitude);
                        float t = Mathf.Clamp01((want - walked) / segLen);
                        stPos[si] = Vector3.Lerp(cpts[a0], cpts[a1], t);
                        stRight[si] = Vector3.Lerp(roadRight[cw][a0], roadRight[cw][a1], t).normalized;
                        stHalf[si] = Mathf.Lerp(cinfo.halfs[a0], cinfo.halfs[a1], t);
                        stY[si] = stPos[si].y + Mathf.Lerp(roadLift[cw][a0], roadLift[cw][a1], t);
                    }
                    for (int si = 0; si < stationD.Length; si++) if (stationD[si] < 0f) {
                        // bridge side of the joint: the apron must start on the deck, not at
                        // the square end, or the transverse sidewalk slab stays exposed
                        float back = -stationD[si];
                        stPos[si] = new Vector3(pe.x - bdir.x * back, pe.y - bslope * back, pe.z - bdir.y * back);
                        stRight[si] = stRight[3]; stHalf[si] = info.halfs[ie];
                        stY[si] = pe.y - bslope * back + roadLift[w][ie];
                    }
                    // continuation too short still gets the apron (scan rule:
                    // every bridge end finished, 30 ends were skipped here)
                    float bHalf = info.halfs[ie], deckY = pe.y + roadLift[w][ie];
                    int tpl = Template(info.lanes, (info.flags & OneWayFlag) != 0, InShenzhen(pe));
                    float uL = (tpl + 0.02f) / Templates, uR = (tpl + 0.98f) / Templates;
                    var ak = Kit(kits, pe); var wk = Kit(walls, pe);
                    var white = new Color32(255, 255, 255, 255);
                    int prevL = -1, prevR = -1;
                    var edgeL = new Vector3[stationD.Length]; var edgeR = new Vector3[stationD.Length];
                    var topY = new float[stationD.Length]; var halfAt = new float[stationD.Length];
                    for (int si = 0; si < stationD.Length; si++) {
                        float d = stationD[si];
                        float blend = Smooth01(Mathf.Max(0f, d) / 18f);
                        float y = Mathf.Lerp(deckY + bslope * d, stY[si], blend);
                        y = Mathf.Clamp(y, stY[si] - 0.05f, stY[si] + 0.35f);
                        // cover the transverse baked sidewalk slab at the joint, fading both
                        // ways; the mouth is open in the bake since fix76, so a low smooth
                        // crown is enough (the old 16 cm hump read as a step, lan 2026-12-25)
                        y += 0.05f * Smooth01(1f - Mathf.Abs(d) / 16f) + 0.02f;
                        // width tapers bridge half -> ground half over the whole apron and
                        // meets both ribbons exactly at its ends (the old max-of-both width
                        // plus a bulge stepped sideways where the apron stopped)
                        float half = Mathf.Lerp(bHalf, stHalf[si], Smooth01((d + 12f) / 42f))
                                     + (cinfo.sidewalk * 0.5f + 0.3f) * Smooth01(1f - Mathf.Abs(d) / 14f);
                        topY[si] = y; halfAt[si] = half;
                        var c = new Vector3(stPos[si].x, y, stPos[si].z);
                        edgeL[si] = c - stRight[si] * half; edgeR[si] = c + stRight[si] * half;
                        int l = ak.Vertex(edgeL[si], new Vector2(uL, d / 12f), white);
                        int r = ak.Vertex(edgeR[si], new Vector2(uR, d / 12f), white);
                        if (prevL >= 0) ak.Quad(prevL, l, prevR, r);
                        prevL = l; prevR = r;
                    }
                    // side skirts only: no parapet edge finishing on the road beyond the bridge -
                    // the parapet and railing tapered down inside the bridge (lan 2026-12-24)
                    foreach (var side in new[] { -1f, 1f }) {
                        if (!EndSampleDrawn(w, last, side)) continue;
                        for (int si = 0; si + 1 < stationD.Length; si++) {
                            var e0 = side < 0 ? edgeL[si] : edgeR[si];
                            var e1 = side < 0 ? edgeL[si + 1] : edgeR[si + 1];
                            var out0 = stRight[si] * side;
                            // skirt: apron edge down, closing the wedge gap, fading out at
                            // both ends so the skirt itself does not step
                            float sk0 = 0.6f * Smooth01(1f - Mathf.Abs(stationD[si]) / 30f);
                            float sk1 = 0.6f * Smooth01(1f - Mathf.Abs(stationD[si + 1]) / 30f);
                            Face4(wk, e0 + Vector3.down * sk0, e1 + Vector3.down * sk1, e0, e1, out0);
                        }
                    }
                    nApproach++;
                }
            }
            ApproachAprons = nApproach; BridgeEndCaps = nEndCap; BridgeEnds = nBridgeEnds;
            Debug.Log($"CorridorWorld: {nApproach} bridge approach aprons + {nEndCap} end caps = {nApproach + nEndCap}/{nBridgeEnds} bridge ends finished (scan rule: no square step)");
        }
        tApron = swLoad.ElapsedTicks - t0;
        pointUse = null; candStamp = null;   // only the apron test and the barrier candidates read them
        // piers off other roads (V11 "柱子不能建在路面上"): a pier whose footprint stands in another
        // road's carriageway moves along its deck (0, +-4 ... +-16 m) and, at each station, sideways
        // under the deck in 0.5 m steps (a twin pier stays on its own side); with no clear position
        // it is dropped
        int pPlaced = 0, pMoved = 0, pSide = 0, pDropped = 0, cumRoad = -1;
        float[] cum = null; var lats = new List<float>();
        foreach (var c in pierCands) {
            var pts = Roads[c.road].pts; var rights = roadRight[c.road]; var halfs = Roads[c.road].halfs; int np = pts.Length;
            float half = c.half, hs = c.size / 2f;   // the half at the candidate's station (tapers)
            if (cumRoad != c.road) {   // arc length of the 3D polyline, as the station walk above
                cumRoad = c.road; cum = new float[np];
                for (int i = 1; i < np; i++) cum[i] = cum[i - 1] + Vector3.Distance(pts[i - 1], pts[i]);
            }
            float lo = c.lat > 0f ? hs + 0.5f : -(half - hs), hi = c.lat < 0f ? -hs - 0.5f : half - hs;
            lats.Clear(); lats.Add(c.lat);
            if (hi > lo)
                for (int k = Mathf.CeilToInt(lo * 2f - 1e-4f); k * 0.5f <= hi + 1e-4f; k++)
                    if (Mathf.Abs(k * 0.5f - c.lat) > 1e-4f) lats.Add(k * 0.5f);
            for (int a = 2; a < lats.Count; a++) {   // stable insertion sort by distance from the original
                float v = lats[a], dv = Mathf.Abs(v - c.lat); int j = a - 1;
                for (; j >= 1 && Mathf.Abs(lats[j] - c.lat) > dv; j--) lats[j + 1] = lats[j];
                lats[j + 1] = v;
            }
            bool done = false;
            for (int si = 0; si < PierShifts.Length && !done; si++) {
                float sv = c.station + PierShifts[si];
                if (sv < 0f || sv > cum[np - 1]) continue;
                int i = Mathf.Clamp(c.seg, 0, np - 2);
                while (i > 0 && cum[i] > sv) i--;
                while (i < np - 2 && cum[i + 1] <= sv) i++;
                float f = (sv - cum[i]) / Mathf.Max(1e-6f, cum[i + 1] - cum[i]);
                var p = Vector3.Lerp(pts[i], pts[i + 1], f);
                float g = Ground(new Vector2(p.x, p.z));
                float top = p.y - 1.1f, h = top - g + 1f;
                if (h < 3f) continue;
                float hSt = Mathf.Lerp(halfs[i], halfs[i + 1], f);   // a tapering deck: stay under it here
                var right = rights[i]; var along = new Vector2(-right.z, right.x);
                foreach (var lt in lats) {
                    if (Mathf.Abs(lt) > hSt - hs + 1e-4f) continue;
                    var cxz = new Vector2(p.x + right.x * lt, p.z + right.z * lt);
                    if (!PierClear(cxz, along, c.size, top - h, top, c.road)) continue;
                    var rot = Quaternion.LookRotation(new Vector3(right.z, 0, -right.x));
                    // sides only: the top is under the deck's underside, the bottom 1 m in the ground
                    c.kit.Box(p + right * lt + Vector3.up * (top - p.y - h / 2), new Vector3(c.size, h, c.size), rot, false);
                    AddPier(cxz, hs, along, top - h, top);
                    pPlaced++; bool side = lt != c.lat;
                    if (si > 0 || side) pMoved++;
                    if (side) pSide++;
                    done = true; break;
                }
            }
            if (!done) pDropped++;
        }
        Emit(kits, "Roads", asphalt, cullRadius: 4500f);
        Emit(walls, "Structures", concrete, cullRadius: 4500f);
        // the tube casts shadows from both sides: no sunshine on the car inside near the camera
        System.Action<MeshRenderer> twoSided = r => r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.TwoSided;
        Emit(tubes, "Tunnels", tunnelPlain, true, twoSided, 4500f);
        Emit(tubeTiles, "Tunnel tiles", tunnelTiles, true, twoSided, 4500f);
        Emit(tubeRoads, "Tunnel roads", tunnelRoad, true, r => r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off, 4500f);
        System.Action<MeshRenderer> noShadow = r => { r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.gameObject.layer = Urp.NoReflectLayer; };
        Emit(lights, "TunnelLights", MeshKit.Glow(new Color(3.4f, 3.1f, 2.6f)), false, noShadow, 4500f);   // was unculled: whole map submitted
        Emit(signs, "TunnelSigns", MeshKit.Glow(new Color(0.15f, 1.6f, 0.45f)), false, noShadow, 4500f);
        Debug.Log($"CorridorWorld: {Roads.Count} roads, {segs.Count} segments, {kits.Count} road chunks, " +
                  $"piers {pPlaced} placed ({pMoved} moved, {pSide} sideways), {pDropped} dropped; barriers (both sides) " +
                  $"bridges {bridgeDrawn / 1000:F2} km drawn, {bridgeDropped / 1000:F2} km not (another carriageway at their level), " +
                  $"tunnels {tubeDrawn / 1000:F2} / {tubeDropped / 1000:F2} km; {nApron} cap aprons ({apronArea:F0} of {apronDisc:F0} m2 drawn, the rest under other carriageways); " +
                  $"{lowered} deck ribbon vertices drawn lower; geometry {swLoad.ElapsedMilliseconds} ms (barrier tests {tBarrier * 1000 / System.Diagnostics.Stopwatch.Frequency} ms, " +
                  $"deck order {tDeck * 1000 / System.Diagnostics.Stopwatch.Frequency} ms, aprons {tApron * 1000 / System.Diagnostics.Stopwatch.Frequency} ms)");
    }

    static long PointKey(Vector3 p) => ((long)Mathf.RoundToInt(p.x * 20f) << 32) ^ (uint)Mathf.RoundToInt(p.z * 20f);

    // Where exactly two ways meet end to end (OSM splits a road at bridges, name or lane changes),
    // their ribbons get one mitred edge (shared right vector, widened by 1 / cos(half the bend)) and
    // (blendLift, RDS1 data) the same lift, blended in over 20 m: before, the square-cut ends left
    // wedge-shaped gaps at bends and a few-cm step between road classes (the seams on ramps and
    // small roads). structuresOnly: only pairs of two bridges/tunnels (the baked surface draws the
    // ground roads; their right vectors stay as they are). Every pair, of any kind, is recorded as
    // partners (contStart / contEnd: a barrier does not stop at its own continuation), and the point use
    // counts are kept (pointUse: cap aprons at points of 3+ ways' points).
    void JoinContinuations(float[][] edgeScale, bool structuresOnly, bool blendLift) {
        var ends = new Dictionary<long, List<(int road, bool start)>>();
        var count = pointUse = new Dictionary<long, int>();
        contStart = new int[Roads.Count]; contEnd = new int[Roads.Count];
        for (int w = 0; w < Roads.Count; w++) contStart[w] = contEnd[w] = -1;
        for (int w = 0; w < Roads.Count; w++) {
            var pts = Roads[w].pts;
            if ((Roads[w].flags & PeakRoadFlag) != 0 || pts.Length < 2) continue;
            for (int i = 0; i < pts.Length; i++) { long k = PointKey(pts[i]); count[k] = count.TryGetValue(k, out int c) ? c + 1 : 1; }
            foreach (var start in new[] { true, false }) {
                long k = PointKey(pts[start ? 0 : pts.Length - 1]);
                if (!ends.TryGetValue(k, out var l)) ends[k] = l = new List<(int, bool)>();
                l.Add((w, start));
            }
        }
        int joined = 0;
        foreach (var kv in ends) {
            if (kv.Value.Count != 2 || count[kv.Key] != 2) continue;
            var (ra, sa) = kv.Value[0]; var (rb, sb) = kv.Value[1];
            if (ra == rb) continue;
            var A = Roads[ra].pts; var B = Roads[rb].pts;
            int ia = sa ? 0 : A.Length - 1, ib = sb ? 0 : B.Length - 1;
            // directions away from the shared point into each road
            var oa = A[sa ? 1 : A.Length - 2] - A[ia]; oa.y = 0;
            var ob = B[sb ? 1 : B.Length - 2] - B[ib]; ob.y = 0;
            if (oa.sqrMagnitude < 1e-6f || ob.sqrMagnitude < 1e-6f) continue;
            oa.Normalize(); ob.Normalize();
            var through = ob - oa;                       // travel direction from road A into road B
            if (through.sqrMagnitude < 1e-4f) continue;
            through.Normalize();
            float cosHalf = Vector3.Dot(-oa, through);   // cos of half the bend
            if (cosHalf < 0.5f) continue;                // sharper than 120 degrees: leave square ends
            if (sa) contStart[ra] = rb; else contEnd[ra] = rb;
            if (sb) contStart[rb] = ra; else contEnd[rb] = ra;
            if (structuresOnly && ((Roads[ra].flags & 3) == 0 || (Roads[rb].flags & 3) == 0)) continue;
            var rt = new Vector3(through.z, 0, -through.x);
            // each road's own direction at the point decides the sign of its right vector
            var dirA = sa ? oa : -oa; var dirB = sb ? ob : -ob;
            roadRight[ra][ia] = Vector3.Dot(dirA, through) >= 0 ? rt : -rt;
            roadRight[rb][ib] = Vector3.Dot(dirB, through) >= 0 ? rt : -rt;
            edgeScale[ra][ia] = edgeScale[rb][ib] = Mathf.Min(1.6f, 1f / cosHalf);
            joined++;
            if (!blendLift) continue;
            float lj = Mathf.Max(roadLift[ra][ia], roadLift[rb][ib]);
            foreach (var (r, s0) in new[] { (ra, sa), (rb, sb) }) {
                var pts = Roads[r].pts; var lift = roadLift[r]; float run = 0;
                for (int k = 0; k < pts.Length; k++) {
                    int i = s0 ? k : pts.Length - 1 - k;
                    if (k > 0) { var pv = pts[s0 ? i - 1 : i + 1]; run += new Vector2(pts[i].x - pv.x, pts[i].z - pv.z).magnitude; }
                    if (run >= 20f) break;
                    lift[i] = Mathf.Lerp(lj, lift[i], run / 20f);
                }
            }
        }
        Debug.Log($"CorridorWorld: {joined} road continuations mitred");
    }

    // ------------------------------------------------------------ verges
    // A 4.5 m strip of ground on both sides of every road on the ground, from the road edge down
    // (or up) to the terrain, so the roads sit on the ground instead of floating over the 60 m
    // terrain cut under them. Inside lan's city the strips carry the satellite image.
    public const float VergeW = 4.5f;
    public void BuildVerges(Transform satFrame, Rect satRect, Texture2D satTex) {
        const float W = VergeW;
        Material sat = satTex != null && satFrame != null && satRect.width > 0 ? Urp.Unlit(Color.white, satTex) : null;
        var kits = new Dictionary<Vector2Int, MeshKit>(); var satKits = new Dictionary<Vector2Int, MeshKit>();
        Vector2 SatUV(Vector3 p) {
            var lp = satFrame.InverseTransformPoint(p);
            return new Vector2((lp.x - satRect.xMin) / satRect.width, (lp.z - satRect.yMin) / satRect.height);
        }
        int strips = 0;
        for (int w = 0; w < Roads.Count; w++) {
            var r = Roads[w];
            if ((r.flags & (BridgeFlag | TunnelFlag | PeakRoadFlag)) != 0 || r.pts.Length < 2) continue;
            var pts = r.pts; var lift = roadLift[w]; var rights = roadRight[w];
            bool useSat = false;
            if (sat != null) { var uv0 = SatUV(pts[0]); useSat = uv0.x >= 0 && uv0.x <= 1 && uv0.y >= 0 && uv0.y <= 1; }
            var kit = Kit(useSat ? satKits : kits, pts[0]);
            int pinL = -1, poutL = -1, pinR = -1, poutR = -1;
            for (int i = 0; i < pts.Length; i++) {
                var c = new Vector2(pts[i].x, pts[i].z);
                if (IsPhoto(c)) { pinL = poutL = pinR = poutR = -1; continue; }
                float half = r.halfs[i];   // the edge at this point (VergeHeight's half at t)
                foreach (var side in new[] { -1f, 1f }) {
                    var inner = pts[i] + rights[i] * side * half; inner.y += lift[i] - 0.03f;
                    var o2 = c + new Vector2(rights[i].x, rights[i].z) * side * (half + W);
                    // next to another road (junctions, ramps, a median): no verge there, it would
                    // poke through that road's surface
                    if (OnOtherRoad(o2, pts[i].y, w, 0.5f) || OnOtherRoad(new Vector2(inner.x, inner.z), pts[i].y, w, 0.2f)) {
                        if (side > 0) pinR = poutR = -1; else pinL = poutL = -1;
                        continue;
                    }
                    float g = Ground(o2) - 0.05f;
                    g = Mathf.Clamp(g, inner.y - W * 1.5f, inner.y + W * 1.5f);
                    var outer = new Vector3(o2.x, g, o2.y);
                    float slope = Mathf.Atan(Mathf.Abs(g - inner.y) / W) * Mathf.Rad2Deg;
                    var col = new Color32(255, 255, 255, (byte)(255 * Mathf.Clamp01((slope - 26f) / 14f)));
                    int vi = kit.Vertex(inner, useSat ? SatUV(inner) : Vector2.zero, col);
                    int vo = kit.Vertex(outer, useSat ? SatUV(outer) : Vector2.zero, col);
                    if (side > 0) {   // up-facing: Cross(forward, right) with right = outward
                        if (pinR >= 0) { kit.Quad(pinR, vi, poutR, vo); strips++; }
                        pinR = vi; poutR = vo;
                    } else {          // left: the outer edge is to the left of the inner one
                        if (pinL >= 0) { kit.Quad(poutL, vo, pinL, vi); strips++; }
                        pinL = vi; poutL = vo;
                    }
                }
            }
        }
        Emit(kits, "Verges", TerrainMaterial(), cullRadius: 3500f);
        if (sat != null) Emit(satKits, "Verges sat", sat, cullRadius: 3500f);
        Debug.Log($"CorridorWorld: {strips} verge quads");
    }

    Material terrainMat;
    Material TerrainMaterial() {
        if (terrainMat != null) return terrainMat;
        terrainMat = new Material(Resources.Load<Material>("PeakRoad/materials/TerrainBlend"));
        terrainMat.SetTexture("_Ground", Resources.Load<Texture2D>("PeakRoad/textures/ground_forest"));
        terrainMat.SetTexture("_Ground2", Resources.Load<Texture2D>("PeakRoad/textures/ground_grass"));
        terrainMat.SetTexture("_Rock", Resources.Load<Texture2D>("PeakRoad/textures/rock"));
        terrainMat.SetFloat("_Scale", 14f);
        GroundZones.Apply(terrainMat);
        return terrainMat;
    }

    // ------------------------------------------------------------ street lamps
    // Along motorways to tertiary roads (cls 0-4; bridges included, tunnels have their own
    // lights -- secondary/tertiary added 2027-01-02, lan: 很多地方没路灯), every 36 m
    // (42 m on cls 3-4) on alternating sides, arm over the road. Drawn instanced within
    // 1.5 km of the car instead of being kept as meshes.
    readonly Dictionary<Vector2Int, List<Matrix4x4>> lampCells = new Dictionary<Vector2Int, List<Matrix4x4>>();
    Mesh lampPole, lampHead, lampPool; Material lampPoleMat, lampHeadMat, lampHeadOffMat, lampPoolMat; bool lampsOn;
    readonly Matrix4x4[] lampBuf = new Matrix4x4[1023];
    const float LampCell = 256f;
    public int LampCount { get; private set; }

    // Lamps clear of other geometry (V13 "路灯穿模"); a lamp is skipped when
    //   R1 another road's carriageway + 0.5 m holds the pole, with that road's surface between 3 m
    //      below the lamp's road and the lamp top (bridge lamps included: twin decks); plus its
    //      sidewalk where that surface is more than 1 m above the lamp's foot
    //   R2 another road's bridge deck (carriageway + 0.5 m) is over the pole or the head and cuts it:
    //      underside (deck road - 1.1 m) below the lamp part's top + 0.1 m, parapet top (+ 0.85 m)
    //      above its foot + 0.5 m
    //   R3 an HK building within 0.3 m, or `blocked` (lan's buildings, PeakRoadGame)
    //   R4 a pier within 1.2 m
    // The pole reaches 1 m below its foot, so ground drawn up to 1 m lower does not leave it floating.
    public void BuildLamps(Func<Vector2, bool> blocked = null) {
        int r1 = 0, r2 = 0, r3 = 0, r4 = 0;
        for (int w = 0; w < Roads.Count; w++) {
            var r = Roads[w];
            if (r.cls > 4 || (r.flags & (TunnelFlag | PeakRoadFlag)) != 0 || r.pts.Length < 2) continue;
            var pts = r.pts; var rights = roadRight[w]; var lift = roadLift[w];
            float acc = 12f; int k = 0; float spacing = r.cls <= 2 ? 36f : 42f;
            bool bridge = (r.flags & BridgeFlag) != 0;
            for (int i = 0; i + 1 < pts.Length; i++) {
                float len = Vector3.Distance(pts[i], pts[i + 1]);
                for (; acc < len; acc += spacing) {
                    float side = (k++ & 1) == 0 ? 1f : -1f;
                    var c = Vector3.Lerp(pts[i], pts[i + 1], acc / len);
                    float half = Mathf.Lerp(r.halfs[i], r.halfs[i + 1], acc / len);   // the half at the lamp's station
                    var basePos = c + rights[i] * side * (half + (bridge ? 0.25f : 0.9f)) + Vector3.up * (lift[i] + (bridge ? 0.55f : 0f));
                    var b2 = new Vector2(basePos.x, basePos.z);
                    if (IsPhoto(b2)) continue;
                    var over = new Vector2(-rights[i].x * side, -rights[i].z * side);   // the arm's direction
                    if (LampOnRoad(b2, c.y - 3f, basePos.y + 9.3f, basePos.y + 1f, w)) { r1++; continue; }
                    if (UnderDeck(b2, basePos.y, basePos.y + 9.3f, w) || UnderDeck(b2 + over * 1.9f, basePos.y + 8.75f, basePos.y + 8.95f, w)) { r2++; continue; }
                    if (NearBuilding(b2, 0.3f) || (blocked != null && blocked(b2))) { r3++; continue; }
                    if (NearPier(b2, 1.2f)) { r4++; continue; }
                    var m = Matrix4x4.TRS(basePos, Quaternion.LookRotation(-rights[i] * side), Vector3.one);
                    var cell = new Vector2Int(Mathf.FloorToInt(basePos.x / LampCell), Mathf.FloorToInt(basePos.z / LampCell));
                    if (!lampCells.TryGetValue(cell, out var l)) lampCells[cell] = l = new List<Matrix4x4>();
                    l.Add(m); LampCount++;
                }
                acc -= len;
            }
        }
        lampsOn = SystemInfo.supportsInstancing && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
        if (lampsOn) {
            var pole = new MeshKit();   // local: +z points over the road
            // -1 .. 9 m: hides floats up to 1 m; on bridges the extra metre stays in the parapet and slab
            pole.Box(new Vector3(0, 4.0f, 0), new Vector3(0.18f, 10f, 0.18f), Quaternion.identity);
            pole.Box(new Vector3(0, 8.95f, 1.0f), new Vector3(0.1f, 0.1f, 2.0f), Quaternion.identity);
            lampPole = pole.Build("lamp pole");
            var head = new MeshKit();
            head.Box(new Vector3(0, 8.85f, 1.9f), new Vector3(0.36f, 0.14f, 0.7f), Quaternion.identity);
            lampHead = head.Build("lamp head");
            // material assets with GPU instancing enabled, so the instanced variants are in the build
            lampPoleMat = new Material(Resources.Load<Material>("PeakRoad/materials/LampPole")) { enableInstancing = true };
            lampHeadMat = new Material(Resources.Load<Material>("PeakRoad/materials/LampHead")) { enableInstancing = true };
            // daytime/dusk: lamp heads are plain grey fixtures, not lit
            // (lan 2027-01-02: 白天不开路灯; dusk no lights either, night only)
            lampHeadOffMat = new Material(lampHeadMat) { enableInstancing = true };
            lampHeadOffMat.SetColor("_BaseColor", new Color(0.55f, 0.56f, 0.58f));
            lampHeadOffMat.SetColor("_EmissionColor", Color.black);
            lampHeadOffMat.DisableKeyword("_EMISSION");
            // light pool on the asphalt under the head (lan 2027-01-01):
            // additive ellipse, long along the road, night only
            var pool = new MeshKit();
            int pc = pool.Vertex(new Vector3(0, 0.06f, 2.4f), new Vector2(0.5f, 0.5f));
            for (int i = 0; i <= 24; i++) {
                float a = Mathf.PI * 2 * i / 24;
                pool.Vertex(new Vector3(Mathf.Cos(a) * 15f, 0.06f, 2.4f + Mathf.Sin(a) * 10.5f),
                            new Vector2(0.5f + Mathf.Cos(a) * 0.5f, 0.5f + Mathf.Sin(a) * 0.5f));
                if (i > 0) pool.Tri(pc, pc + i, pc + i + 1);
            }
            lampPool = pool.Build("lamp pool", false);
            lampPoolMat = new Material(Resources.Load<Material>("PeakRoad/materials/LampPool")) { enableInstancing = true };
        }
        Debug.Log($"CorridorWorld: {LampCount} street lamps (instanced: {lampsOn}); skipped: other road {r1}, under a deck {r2}, building {r3}, pier {r4}");
    }

    // lamp R1: another road's (not `exclude`, not a tunnel) carriageway + 0.5 m holds p with its surface
    // (lift included) between lo and hi; its sidewalk counts too where that surface is above swAbove
    // (a higher road's sidewalk cuts the pole; at the lamp's level a pole on a sidewalk is fine, and
    // counting those removed about 1,700 lamps beside junctions)
    bool LampOnRoad(Vector2 p, float lo, float hi, float swAbove, int exclude) {
        if (!grid.TryGetValue(Key(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell)), out var l)) return false;
        foreach (var i in l) {
            var s = segs[i];
            if (s.road == exclude || (s.flags & TunnelFlag) != 0) continue;
            var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            float y = Mathf.Lerp(s.a.y, s.b.y, t) + s.lift;
            if (y <= lo || y >= hi) continue;
            // within the grid's verge margin (sidewalks <= 3 m)
            float r = HalfAt(s, t) + 0.5f + (y > swAbove ? Roads[s.road].sidewalk : 0f);
            if ((a + ab * t - p).sqrMagnitude <= r * r) return true;
        }
        return false;
    }

    // lamp R2: another road's bridge deck (carriageway + 0.5 m) over p cuts the span foot .. top:
    // underside (road - 1.1 m) below top + 0.1 m and parapet top (road + 0.85 m) above foot + 0.5 m
    bool UnderDeck(Vector2 p, float foot, float top, int exclude) {
        if (!grid.TryGetValue(Key(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell)), out var l)) return false;
        foreach (var i in l) {
            var s = segs[i];
            if (s.road == exclude || (s.flags & BridgeFlag) == 0) continue;
            var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            float r = HalfAt(s, t) + 0.5f;
            if ((a + ab * t - p).sqrMagnitude > r * r) continue;
            float h = Mathf.Lerp(s.a.y, s.b.y, t) + s.lift;
            if (h - 1.1f < top + 0.1f && h + 0.85f > foot + 0.5f) return true;
        }
        return false;
    }

    void LateUpdate() {
        CullDetails();
        if (!lampsOn || follow == null) return;
        var c = transform.InverseTransformPoint(follow.position);
        var toRender = transform.localToWorldMatrix;
        int cx = Mathf.FloorToInt(c.x / LampCell), cz = Mathf.FloorToInt(c.z / LampCell), n = 0;
        int R = Mathf.RoundToInt(8 * Urp.DetailScale);   // cells: ~2 km (less on the frame guard's lower rungs)
        for (int dz = -R; dz <= R; dz++)
            for (int dx = -R; dx <= R; dx++) {
                if (!lampCells.TryGetValue(new Vector2Int(cx + dx, cz + dz), out var l)) continue;
                foreach (var m in l) {
                    lampBuf[n++] = toRender * m;
                    if (n == lampBuf.Length) { DrawLamps(n); n = 0; }
                }
            }
        if (n > 0) DrawLamps(n);
    }

    void DrawLamps(int n) {
        Graphics.DrawMeshInstanced(lampPole, 0, lampPoleMat, lampBuf, n, null, UnityEngine.Rendering.ShadowCastingMode.Off, false, Urp.NoReflectLayer);
        Graphics.DrawMeshInstanced(lampHead, 0, PeakRoadGame.LightMode == 2 ? lampHeadMat : lampHeadOffMat, lampBuf, n, null, UnityEngine.Rendering.ShadowCastingMode.Off, false, Urp.NoReflectLayer);
        if (PeakRoadGame.LightMode == 2)
            Graphics.DrawMeshInstanced(lampPool, 0, lampPoolMat, lampBuf, n, null, UnityEngine.Rendering.ShadowCastingMode.Off, false, Urp.NoReflectLayer);
    }

    // ------------------------------------------------------------ Hong Kong buildings
    // OSM footprints along the route with heights from their tags or estimated by type and size
    // (corridor_build.py): "BLD1" | n | (u16 points, u8 kind, u8 photo, f32 height, points x f32 z f32).
    // photo = 1: the real building comes from the LandsD photomesh (Corridor/photo tiles, streamed
    // by PhotoTiles), so no box is drawn; otherwise a box with lan's facade textures. All
    // footprints are solid for the car.
    public int PhotoBuildings { get; private set; }
    readonly Dictionary<long, List<int>> bldGrid = new Dictionary<long, List<int>>();
    readonly List<Vector2[]> blds = new List<Vector2[]>();
    readonly List<Vector2> bldSpan = new List<Vector2>();     // base, top (world y)
    public int BuildingCount => blds.Count;

    // Is any footprint point within `radius` m of a carriageway edge? (roadside buildings keep
    // the full-size facade array; the rest use the 50% one, trial 2026-12-25)
    public bool Roadside(IList<Vector2> pts, float radius) {
        if (segs.Count == 0) return true;
        Vector2 mn = pts[0], mx = pts[0];
        foreach (var q in pts) { mn = Vector2.Min(mn, q); mx = Vector2.Max(mx, q); }
        float r = radius + 16f;   // carriageway half widths
        for (int gx = Mathf.FloorToInt((mn.x - r) / Cell); gx <= Mathf.FloorToInt((mx.x + r) / Cell); gx++)
            for (int gy = Mathf.FloorToInt((mn.y - r) / Cell); gy <= Mathf.FloorToInt((mx.y + r) / Cell); gy++) {
                if (!grid.TryGetValue(Key(gx, gy), out var l)) continue;
                foreach (var i in l) {
                    var sg = segs[i];
                    var a = new Vector2(sg.a.x, sg.a.z); var ab = new Vector2(sg.b.x, sg.b.z) - a;
                    float len2 = Mathf.Max(1e-4f, ab.sqrMagnitude);
                    foreach (var q in pts) {
                        float t = Mathf.Clamp01(Vector2.Dot(q - a, ab) / len2);
                        if (Vector2.Distance(q, a + ab * t) - HalfAt(sg, t) <= radius) return true;
                    }
                }
            }
        return false;
    }

    // point in footprint polygon (bbox reject first; used for the ICC
    // site, whose podium footprint centre is 186 m from the tower)
    static bool ContainsPoint(List<Vector2> pts, Vector2 q) {
        float mnx = float.MaxValue, mxx = float.MinValue, mnz = float.MaxValue, mxz = float.MinValue;
        foreach (var p in pts) {
            mnx = Mathf.Min(mnx, p.x); mxx = Mathf.Max(mxx, p.x);
            mnz = Mathf.Min(mnz, p.y); mxz = Mathf.Max(mxz, p.y);
        }
        if (q.x < mnx || q.x > mxx || q.y < mnz || q.y > mxz) return false;
        bool inside = false;
        for (int i = 0, j = pts.Count - 1; i < pts.Count; j = i++) {
            var a = pts[i]; var b = pts[j];
            if ((a.y > q.y) != (b.y > q.y) &&
                q.x < (b.x - a.x) * (q.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
        }
        return inside;
    }

    public void LoadBuildings() {
        var asset = Resources.Load<TextAsset>("Corridor/buildings");
        if (asset == null) return;
        var b = Gunzip(asset.bytes); Resources.UnloadAsset(asset);
        int n = BitConverter.ToInt32(b, 4), o = 8;
        bool v2 = b[3] == (byte)'2';
        // BLD2: clean boxes for every building, coloured with the wall and roof colours measured on
        // the photomesh, a shop-front ground floor in town; facades from the facade texture array
        // (Facades, PeakRoad/Facade) by kind and height, the older single textures as a fallback. Buildings with a photomesh model swap to
        // it between 190 m and 1 km from the camera (PeakRoad/BuildingNear / BuildingFar).
        string[] tex = { "residential", "facade_warm", "facade_grey", "blueglass" };
        var nearTemplate = Resources.Load<Material>("PeakRoad/materials/BuildingNear");
        Material Mat(string t, bool fade) {
            var m = nearTemplate != null ? new Material(nearTemplate) : new Material(Shader.Find("ShenzhenBay/FacadeVertexColor"));
            m.mainTexture = t != null ? Resources.Load<Texture2D>(t) : Texture2D.whiteTexture;
            if (m.HasProperty("_Fade")) m.SetFloat("_Fade", fade ? 1f : 0f);
            if (fade) m.EnableKeyword("PR_FADE"); else m.DisableKeyword("PR_FADE");   // no clip() without a photomesh model
            return m;
        }
        // kits: [fade][facade 0..3, shopfront 4, roof 5]
        var kits = new Dictionary<Vector2Int, MeshKit>[2, 6];
        var mats = new Material[2, 6];
        bool arr0 = Facades.Available;
        for (int f = 0; f < 2; f++) {
            for (int i = 0; i < 6; i++) kits[f, i] = new Dictionary<Vector2Int, MeshKit>();
            if (arr0) continue;                       // the facade texture array below instead
            for (int i = 0; i < 4; i++) mats[f, i] = Mat(tex[i], f == 1);
            mats[f, 4] = Mat("shopfront", f == 1); mats[f, 5] = Mat(null, f == 1);
        }
        var tints = new[] { new Color32(255, 255, 255, 255), new Color32(214, 230, 255, 255), new Color32(255, 240, 216, 255), new Color32(230, 235, 230, 255) };
        int measured = 0, portalSkipped = 0;
        // the facade texture array (PeakRoad/Facade): every building of a chunk in one mesh, a
        // facade chosen by its kind and height, tinted towards the colours measured on the photomesh
        bool arr = arr0;
        // night22 building streaming (lan: memory 1.9G dangerous): the facade-array
        // path no longer builds every Hong Kong building mesh at load (~212 MB
        // resident, spawn area has none of them). Scan only registers a rebuild
        // descriptor per building in its 512 m chunk x height tier; StreamBuildings
        // builds chunk meshes near the camera and destroys far ones, mirroring
        // the night21 surface streaming. Collision footprints (blds) are the
        // descriptor's geometry source and stay resident as before.
        var bldReg = new Dictionary<Vector2Int, BldChunk>[3];
        for (int t = 0; t < 3; t++) bldReg[t] = new Dictionary<Vector2Int, BldChunk>();
        int roadside = 0, nonRoadside = 0;
        var picked = new Dictionary<string, int>();
        // night21 loading peak: all 58,896 buildings' verts sat in MeshKit lists (~200 MB
        // managed) until the final Emit, on top of the resident meshes - a jetsam spike
        // mid-loading. Flush kits into meshes every 6,000 buildings and drop the lists;
        // a cell revisited later just makes another chunk object with the same cull entry.
        void FlushBuildingKits() {
            for (int f = 0; f < 2; f++)
                for (int i = 0; i < 6; i++) { Emit(kits[f, i], "Buildings " + (i < 4 ? tex[i] : i == 4 ? "shopfront" : "roofs") + (f == 1 ? " near" : ""), mats[f, i], cullRadius: 6000f); kits[f, i].Clear(); }
        }
        for (int k = 0; k < n; k++) {
            if (k > 0 && k % 6000 == 0) FlushBuildingKits();
            int np = BitConverter.ToUInt16(b, o); int kind = Mathf.Clamp(b[o + 2], 0, tex.Length - 1); bool photo = b[o + 3] == 1;
            float h = BitConverter.ToSingle(b, o + 4); o += 8;
            Color32 wallC = default, roofC = default; bool hasWall = false, hasRoof = false;
            if (v2) {
                wallC = new Color32(b[o], b[o + 1], b[o + 2], 255); roofC = new Color32(b[o + 3], b[o + 4], b[o + 5], 255); o += 8;
                hasWall = wallC.r + wallC.g + wallC.b > 0; hasRoof = roofC.r + roofC.g + roofC.b > 0;
            }
            var pts = new List<Vector2>(np);
            for (int i = 0; i < np; i++, o += 8) pts.Add(new Vector2(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4)));
            float area = 0; for (int i = 0; i < np; i++) { var a0 = pts[i]; var c0 = pts[(i + 1) % np]; area += a0.x * c0.y - c0.x * a0.y; }
            if (area < 0) pts.Reverse();                               // counter-clockwise, as the walls below expect
            float g = float.MaxValue; foreach (var q in pts) g = Mathf.Min(g, Ground(q));
            float baseY = g - 1.5f, top = g + h;
            var centre = Vector2.zero; foreach (var q in pts) centre += q; centre /= np;
            // Bank of China Tower: our landmark model stands here (BuildHongKongLandmarks)
            // over its underground garage (CorridorGarage), so the OSM box is not drawn;
            // its footprint stays solid on the plaza
            if (h >= 40f && h <= 60f && (centre - new Vector2(12528.7f, -13364.2f)).sqrMagnitude < 4f) {
                AddCollider(pts, baseY, top);
                continue;
            }
            // The Henderson: our 500k landmark stands here (Peak frame
            // E230/N1390 = corridor ~12598,-13277), so the OSM original is
            // not drawn; its footprint stays solid
            if (h >= 25f && (centre - new Vector2(12598f, -13277f)).sqrMagnitude < 45f * 45f) {
                AddCollider(pts, baseY, top);
                continue;
            }
            // Two IFC: Hunyuan landmark model stands here (Peak frame
            // E-85.5/N1937.8 = corridor ~12281,-12730), OSM original not
            // drawn, footprint stays solid
            if (h >= 100f && (centre - new Vector2(12281f, -12730f)).sqrMagnitude < 45f * 45f) {
                AddCollider(pts, baseY, top);
                continue;
            }
            // One IFC: cut-down Hunyuan landmark stands here (Peak frame
            // E-315.6/N1949.9 = corridor ~12052,-12718, OSM h210 footprint
            // 57x57), OSM original not drawn, footprint stays solid
            if (h >= 100f && (centre - new Vector2(12052f, -12718f)).sqrMagnitude < 45f * 45f) {
                AddCollider(pts, baseY, top);
                continue;
            }
            // ICC: Sculta/Blender glass landmark stands here (Peak
            // E17.5/N3974.2 = corridor ~12386,-10693). Measured in
            // buildings.bytes 2026-12-29 (lan: icc原位置的建筑要移除):
            // TWO footprints contain the site - the tower itself
            // (h320, 80x80 m, centre 3 m away) and the Union Square /
            // Elements podium (h58.3, 392x456 m, centre 186 m away,
            // area 129k m2). The old centre-distance test caught only
            // the tower, so the podium still drew as a 58 m solid block
            // around the ICC base. Any footprint containing the site is
            // not drawn now; the tower footprint stays solid, the
            // podium gets no collider (an invisible 58 m wall over
            // 392x456 m of streets would be worse than driving on the
            // procedural ground there; the ICC model's own 86 m podium
            // and the tower footprint still block the tower itself).
            if (ContainsPoint(pts, new Vector2(12386f, -10693f))) {
                if (h >= 100f) AddCollider(pts, baseY, top);
                continue;
            }
            // HKCEC: glass landmark on the Wan Chai waterfront (Peak
            // E1350/N1800 = corridor ~13718,-12867 after the 2026-12-29
            // position re-check, 304 m long). No HKCEC footprint exists
            // in buildings.bytes (nearest centre 141 m away), so this
            // only guards against an original under the model; radius
            // 110 m keeps those neighbours standing.
            if (h < 80f && (centre - new Vector2(13718f, -12867f)).sqrMagnitude < 110f * 110f) {
                AddCollider(pts, baseY, top);
                continue;
            }
            // Ping An Finance Centre: STL landmark model stands here
            // (corridor -6492,15041, lan editor placement 2026-12-26),
            // OSM original not drawn, stays solid
            if (h >= 50f && (centre - new Vector2(-6492f, 15041f)).sqrMagnitude < 70f * 70f) {
                AddCollider(pts, baseY, top);
                continue;
            }
            // Shenzhen Bay Super Headquarters Tower C: Hunyuan landmark model
            // stands here (corridor -7360,13790, lan 2027-01-02), any OSM
            // footprint containing the site is not drawn; solid if tall
            if (ContainsPoint(pts, new Vector2(-7360f, 13790f))) {
                if (h >= 50f) AddCollider(pts, baseY, top);
                continue;
            }
            // a footprint over a tunnel/bridge carriageway (the portal/ventilation
            // building at a tunnel mouth, drawn from a base at road level) would
            // wall the entrance shut, visually and as a collider: skip it whole
            if (FootprintOverStructure(pts, baseY, top)) { portalSkipped++; continue; }
            if (photo) PhotoBuildings++;
            if (hasWall) measured++;
            // the facade textures are mid-grey photos: twice the measured colour brings them to it
            var tint = hasWall ? new Color32((byte)Mathf.Min(255, wallC.r * 2), (byte)Mathf.Min(255, wallC.g * 2), (byte)Mathf.Min(255, wallC.b * 2), 255)
                               : tints[(int)(Mathf.Abs(pts[0].x * 0.37f + pts[0].y * 0.73f)) % tints.Length];
            var roofTint = hasRoof ? new Color32((byte)Mathf.Min(255, roofC.r * 1.2f), (byte)Mathf.Min(255, roofC.g * 1.2f), (byte)Mathf.Min(255, roofC.b * 1.2f), 255)
                                   : new Color32(150, 148, 142, 255);
            bool shop = h > 12f && kind != 1 && !InShenzhen(new Vector3(centre.x, 0, centre.y));
            float shopTop = shop ? g + 4.2f : baseY;
            int fi = 0;   // photomesh buildings off: PR_FADE would hide photo buildings 190 m..PhotoFar ahead
            var key = new Vector2Int(Mathf.FloorToInt(pts[0].x / 1024f), Mathf.FloorToInt(pts[0].y / 1024f));
            if (arr) {
                uint hh = Facades.Hash(centre.x, centre.y);
                float pick = (hh % 1000) / 1000f;
                string fk = kind == 3 ? "office"
                          : kind == 2 ? (h < 30f ? (pick < 0.6f ? "low_office" : "res") : (pick < 0.7f ? "office" : "tower_res"))
                          : kind == 1 ? (pick < 0.6f ? "village" : "res")
                          : h >= 40f ? (pick < 0.6f ? "tower_res" : "res") : (pick < 0.15f ? "village" : "res");
                int slice = Facades.Pick(fk, hh >> 10);
                picked[fk] = picked.TryGetValue(fk, out int pc) ? pc + 1 : 1;
                var want = hasWall ? new Color(wallC.r / 255f, wallC.g / 255f, wallC.b / 255f) : Color.white;
                var wt = hasWall ? Facades.TintTo(slice, want, 0.6f) : Facades.Vary(hh);
                var rt = Facades.TintTo(Facades.Find("roof"), hasRoof ? new Color(roofC.r / 255f, roofC.g / 255f, roofC.b / 255f) : new Color(0.58f, 0.57f, 0.55f), 0.85f);
                bool half = !Roadside(pts, 30f); if (half) nonRoadside++; else roadside++;
                int tier = h < 30f ? 0 : h < 75f ? 1 : 2;
                var fkey = new Vector2Int(Mathf.FloorToInt(centre.x / 512f), Mathf.FloorToInt(centre.y / 512f));
                AddCollider(pts, baseY, top);
                if (!bldReg[tier].TryGetValue(fkey, out var bc))
                    bldReg[tier][fkey] = bc = new BldChunk { tier = tier, centre = new Vector2(fkey.x * 512f + 256f, fkey.y * 512f + 256f) };
                bc.descs.Add(new BldDesc {
                    bldId = blds.Count - 1, baseY = baseY, ground = g, top = top,
                    slice = (byte)slice, shop = shop && fk != "office", half = half,
                    wt = wt, rt = rt, hash = hh,
                });
                continue;
            }
            MeshKit Get(int which) { var d = kits[fi, which]; if (!d.TryGetValue(key, out var mk)) d[key] = mk = new MeshKit(); return mk; }
            var facade = Get(kind); var shopK = shop ? Get(4) : null;
            float run = 0;
            for (int i = 0; i < np; i++) {
                var a0 = pts[i]; var c0 = pts[(i + 1) % np];
                float len = Vector2.Distance(a0, c0); if (len < 0.05f) continue;
                // outward wall of a counter-clockwise footprint (36 m = 12 floors per facade tile;
                // shop fronts 4.2 m high, one tile per 8 m)
                if (shop) {
                    int s0 = shopK.Vertex(new Vector3(a0.x, baseY, a0.y), new Vector2(run / 8f, -0.36f), tint, centre);
                    int s1 = shopK.Vertex(new Vector3(c0.x, baseY, c0.y), new Vector2((run + len) / 8f, -0.36f), tint, centre);
                    int s2 = shopK.Vertex(new Vector3(a0.x, shopTop, a0.y), new Vector2(run / 8f, 1f), tint, centre);
                    int s3 = shopK.Vertex(new Vector3(c0.x, shopTop, c0.y), new Vector2((run + len) / 8f, 1f), tint, centre);
                    shopK.Quad(s1, s0, s3, s2);
                }
                float y0 = shop ? shopTop : baseY;
                int i0 = facade.Vertex(new Vector3(a0.x, y0, a0.y), new Vector2(run / 36f, (y0 - baseY) / 36f), tint, centre);
                int i1 = facade.Vertex(new Vector3(c0.x, y0, c0.y), new Vector2((run + len) / 36f, (y0 - baseY) / 36f), tint, centre);
                int i2 = facade.Vertex(new Vector3(a0.x, top, a0.y), new Vector2(run / 36f, (top - baseY) / 36f), tint, centre);
                int i3 = facade.Vertex(new Vector3(c0.x, top, c0.y), new Vector2((run + len) / 36f, (top - baseY) / 36f), tint, centre);
                facade.Quad(i1, i0, i3, i2);
                run += len;
            }
            var rk = Get(5);
            int r0 = rk.VertexCount;
            rk.Roof(pts, top);
            rk.SetUv1From(r0, centre);
            rk.SetColorFrom(r0, roofTint);
            AddCollider(pts, baseY, top);
        }
        FlushBuildingKits();
        if (arr) {
            bldChunks.Clear();
            int descCount = 0;
            for (int t = 0; t < 3; t++) foreach (var bc in bldReg[t].Values) { bldChunks.Add(bc); descCount += bc.descs.Count; }
            bldMatFull = Facades.Material(false, false);
            bldMatHalf = Facades.Material(false, true);
            Debug.Log($"CorridorWorld: {descCount} Hong Kong buildings registered in {bldChunks.Count} streaming chunks (night22, meshes built near camera only)");
        }
        var kindsUsed = new System.Text.StringBuilder(); foreach (var kv in picked) kindsUsed.Append($" {kv.Key} {kv.Value}");
        Debug.Log($"CorridorWorld: {blds.Count} Hong Kong buildings ({portalSkipped} over tunnel/bridge portals skipped), {PhotoBuildings} with a photomesh model (far), {measured} with measured colours; facades:{(arr ? kindsUsed.ToString() : " old textures")}, roadside {roadside} full / {nonRoadside} half-size");
    }

    // a structure road's centreline runs through this footprint at a height the
    // building would block (its base near the road, its top above the car)
    bool FootprintOverStructure(List<Vector2> pts, float baseY, float top) {
        if (segs == null || segs.Count == 0) return false;
        Vector2 mn = pts[0], mx = pts[0];
        foreach (var q in pts) { mn = Vector2.Min(mn, q); mx = Vector2.Max(mx, q); }
        for (int gx = Mathf.FloorToInt(mn.x / Cell); gx <= Mathf.FloorToInt(mx.x / Cell); gx++)
            for (int gy = Mathf.FloorToInt(mn.y / Cell); gy <= Mathf.FloorToInt(mx.y / Cell); gy++) {
                if (!grid.TryGetValue(Key(gx, gy), out var l)) continue;
                foreach (var i in l) {
                    var s = segs[i];
                    if (s.flags == 0) continue;
                    foreach (var f in new[] { 0f, 0.5f, 1f }) {
                        var q = Vector3.Lerp(s.a, s.b, f);
                        if (q.y + s.lift < baseY - 3f || q.y + s.lift > top - 0.3f) continue;
                        var p = new Vector2(q.x, q.z);
                        bool inside = false;
                        for (int a = 0, c = pts.Count - 1; a < pts.Count; c = a++)
                            if ((pts[a].y > p.y) != (pts[c].y > p.y) &&
                                p.x < (pts[c].x - pts[a].x) * (p.y - pts[a].y) / (pts[c].y - pts[a].y) + pts[a].x) inside = !inside;
                        if (inside) return true;
                    }
                }
            }
        return false;
    }

    void AddCollider(List<Vector2> pts, float baseY, float top) {
        int id = blds.Count; blds.Add(pts.ToArray()); bldSpan.Add(new Vector2(baseY, top));
        Vector2 mn = pts[0], mx = pts[0];
        foreach (var q in pts) { mn = Vector2.Min(mn, q); mx = Vector2.Max(mx, q); }
        for (int gx = Mathf.FloorToInt(mn.x / Cell); gx <= Mathf.FloorToInt(mx.x / Cell); gx++)
            for (int gy = Mathf.FloorToInt(mn.y / Cell); gy <= Mathf.FloorToInt(mx.y / Cell); gy++) {
                long kk = Key(gx, gy);
                if (!bldGrid.TryGetValue(kk, out var l)) bldGrid[kk] = l = new List<int>();
                l.Add(id);
            }
    }

    // push a circle (the car, at height y) out of the building footprints; the outward normal of
    // the deepest contact, or zero. Buildings below a bridge or above a tunnel do not count.
    public Vector2 CollideBuildings(ref Vector2 p, float y, float radius) {
        Vector2 hitN = Vector2.zero;
        if (!bldGrid.TryGetValue(Key(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell)), out var l)) return hitN;
        foreach (var i in l) {
            if (y > bldSpan[i].y - 0.3f || y < bldSpan[i].x - 3f) continue;
            var poly = blds[i];
            bool inside = false;
            for (int a = 0, c = poly.Length - 1; a < poly.Length; c = a++)
                if ((poly[a].y > p.y) != (poly[c].y > p.y) && p.x < (poly[c].x - poly[a].x) * (p.y - poly[a].y) / (poly[c].y - poly[a].y) + poly[a].x) inside = !inside;
            float best = float.MaxValue; Vector2 bestQ = p;
            for (int k = 0, j = poly.Length - 1; k < poly.Length; j = k++) {
                var a = poly[j]; var ab = poly[k] - a;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                var q = a + ab * t; float dd = (p - q).sqrMagnitude;
                if (dd < best) { best = dd; bestQ = q; }
            }
            if (!inside && best >= radius * radius) continue;
            var nrm = inside ? bestQ - p : p - bestQ;
            nrm = nrm.sqrMagnitude > 1e-8f ? nrm.normalized : Vector2.up;
            p = bestQ + nrm * (radius + 0.01f);
            hitN = nrm;
        }
        return hitN;
    }

    // a building footprint within r of p (tree and street furniture placement)
    public bool NearBuilding(Vector2 p, float r) {
        if (!bldGrid.TryGetValue(Key(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell)), out var l)) return false;
        foreach (var i in l) {
            var poly = blds[i];
            bool inside = false;
            for (int a = 0, c = poly.Length - 1; a < poly.Length; c = a++)
                if ((poly[a].y > p.y) != (poly[c].y > p.y) && p.x < (poly[c].x - poly[a].x) * (p.y - poly[a].y) / (poly[c].y - poly[a].y) + poly[a].x) inside = !inside;
            if (inside) return true;
            for (int k = 0, j = poly.Length - 1; k < poly.Length; j = k++) {
                var a = poly[j]; var ab = poly[k] - a;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                if ((a + ab * t - p).sqrMagnitude < r * r) return true;
            }
        }
        return false;
    }

    // The verge beside a road on the ground (BuildVerges): from the road edge down or up to the
    // terrain VergeW further out, for roads within 4 m of height y. False beyond every verge.
    public bool VergeHeight(Vector2 p, float y, out float h) {
        h = 0;
        if (!grid.TryGetValue(Key(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell)), out var l)) return false;
        float best = float.MaxValue;
        foreach (var i in l) {
            var s = segs[i];
            if (s.flags != 0 || (Roads[s.road].flags & PeakRoadFlag) != 0) continue;   // bridges, tunnels, Peak Road: no verge
            var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            var c = a + ab * t; float d = Vector2.Distance(p, c), ht = HalfAt(s, t);
            if (d <= ht || d > ht + VergeW) continue;
            float inner = Mathf.Lerp(s.a.y, s.b.y, t) + s.lift - 0.03f;
            if (Mathf.Abs(inner - y) > 4f || d - ht >= best) continue;
            var o2 = c + (p - c) / d * (ht + VergeW);
            float g = Mathf.Clamp(Ground(o2) - 0.05f, inner - VergeW * 1.5f, inner + VergeW * 1.5f);
            best = d - ht;
            h = Mathf.Lerp(inner, g, best / VergeW);
        }
        return best < float.MaxValue;
    }

    // what the car stands on off the road: the verge next to a road, else the terrain
    public float OffSurface(Vector2 p, float y) => HasSurface ? Ground(p) : VergeHeight(p, y, out float h) ? h : Ground(p);
    public bool IsExpressway(int road) => road >= 0 && road < Roads.Count && (Roads[road].flags & ExpresswayFlag) != 0;

    // ------------------------------------------------------------ forest
    // Trees where ESA WorldCover maps tree cover (country parks, hillsides, parks) near the roads,
    // positions from corridor_build.py: "TRE1" | n | (x, z float, height cm uint16, seed, rotation byte)
    public TreeImpostors LoadForest(Func<Vector2, bool> blocked = null, Func<Vector2, Vector2> relocate = null) {
        var asset = Resources.Load<TextAsset>("Corridor/trees");
        if (asset == null) return null;
        var b = Gunzip(asset.bytes); Resources.UnloadAsset(asset);
        int n = BitConverter.ToInt32(b, 4), o = 8;
        var trees = new GameObject("Forest").AddComponent<TreeImpostors>();
        trees.transform.SetParent(transform, false);
        trees.DrawRadius = 2000f;
        for (int i = 0; i < n; i++, o += 12) {
            float x = BitConverter.ToSingle(b, o), z = BitConverter.ToSingle(b, o + 4);
            if (relocate != null) { var rp = relocate(new Vector2(x, z)); x = rp.x; z = rp.y; }
            if (NearBuilding(new Vector2(x, z), 1.5f) || (blocked != null && blocked(new Vector2(x, z)))) continue;
            float h = BitConverter.ToUInt16(b, o + 8) / 100f;
            int seed = b[o + 10], rot = b[o + 11];
            trees.Add(new Vector3(x, Ground(new Vector2(x, z)) - 0.3f, z), h, TreeImpostors.ForHeight(h, seed),
                      rot * (6.2831853f / 256f), 0.78f + 0.3f * (seed % 10) / 10f);
        }
        trees.Build();
        return trees;
    }

    // The road surface under p at the car's level y. Stacked roads at interchanges: the one
    // closest to y, with a 0.3 m preference for preferRoad (the road the car is on), so where a
    // ramp starts beside its road at the same height the car stays on its own carriageway until
    // it really drives onto the ramp. From a structure (bridge/tunnel) or onto one, only within
    // `tolerance`; ground roads may also be up to 3.5 m higher (climbing back onto an embankment).
    // preferLead: the car's current blend lead, kept until another road weighs 1.5 times as much.
    public RoadHit Query(Vector2 p, float y, bool fromStructure, float tolerance = 2.5f, int preferRoad = -1, int preferLead = -1) {
        var best = new RoadHit();
        if (!grid.TryGetValue(Key(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell)), out var l)) return best;
        float bestScore = float.MaxValue;
        int nBlend = 0;
        foreach (var i in l) {
            var s = segs[i];
            var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
            float tRaw = Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude), t = Mathf.Clamp01(tRaw);
            float dd = (a + ab * t - p).sqrMagnitude, ht = HalfAt(s, t);   // the half width at t (tapers)
            if (dd > ht * ht) continue;
            float hy = Mathf.Lerp(s.a.y, s.b.y, t) + s.lift, dy = hy - y;
            bool st = s.flags != 0;
            bool ok = fromStructure || st ? Mathf.Abs(dy) < tolerance : dy > -tolerance && dy < tolerance + 3.5f;
            // past either end of the segment (its round cap) the height is that of the end point:
            // only use it where no segment holds the point (before, on slopes the car stayed on
            // the previous segment's flat cap for a few metres after each road point, then
            // jumped up to 35 cm onto the next one - the constant shaking)
            bool cap = tRaw < -0.001f || tRaw > 1.001f;
            // carriageways under p near the car's level, for the blend below: per road the
            // segment closest to p. Ground roads always; a bridge segment only at a
            // bridge<->ground mouth and within 14 m of the mouth point, so crossing the
            // joint mixes both profiles instead of stepping (B09), while a bridge overhead
            // elsewhere never pulls the height
            bool mouth = segMouth != null && segMouth[i];
            float mouthFade = mouth ? Smooth01(1f - Vector2.Distance(p, segMouthPt[i]) / 14f) : 0f;
            if ((!st || mouthFade > 0f) && !cap && s.road != PeakRoadIndex && Mathf.Abs(dy) < BlendBand) {
                float d = Mathf.Sqrt(dd);
                int k = 0;
                while (k < nBlend && blendRoad[k] != s.road) k++;
                if (k == nBlend && nBlend < BlendMax) { blendRoad[k] = s.road; blendD[k] = float.MaxValue; nBlend++; }
                if (k < nBlend && d < blendD[k]) {
                    blendD[k] = d; blendH[k] = hy; blendHalf[k] = ht;
                    blendMouth[k] = mouth; blendStruct[k] = st; blendFade[k] = mouthFade;
                }
            }
            float score = Mathf.Abs(dy) - (s.road == preferRoad ? 0.3f : 0f) + (cap ? 1.0f : 0f);
            if (!ok || score >= bestScore) continue;
            bestScore = score;
            best = new RoadHit { ok = true, structure = st, h = hy, half = ht, seg = i, road = s.road, lead = s.road };
        }
        // At-grade overlaps (junctions, forks, merges): each ground carriageway keeps its own profile,
        // so the height of the one road picked above jumped (up to 0.66 m at Eastern Street x Queen's
        // Road West) when the car left one carriageway for another. On a ground road the height is
        // the blend of every ground carriageway under p within 1.5 m of the car's level, each weighted
        // by how deep inside its carriageway p lies (0 at its edge), so the height is continuous when
        // the car moves between overlapping carriageways. The road, its walls and the structure flag
        // stay those of the picked segment. Same rule in corridor_check.py, simgame.py and the baked
        // asphalt (road_surface.py). lead = the road with the largest weight (the car eases the
        // step when it changes: a road joins the blend at full weight where the car crosses the
        // end of its last segment, PeakRoadGame.StepCorridor).
        if (best.ok && best.road != PeakRoadIndex && nBlend >= 2) {
            float sw = 0f, swh = 0f, wLead = -1f; int lead = best.road;
            for (int k = 0; k < nBlend; k++) {
                // on a structure, only its own road and mouth segments blend (a ground road
                // passing under the deck must not pull the car down); on the ground, ground
                // roads plus mouth bridge segments (collected above) blend
                if (best.structure && blendRoad[k] != best.road && !blendMouth[k]) continue;
                float w = Smooth01(1f - blendD[k] / blendHalf[k]) * Smooth01((BlendBand - Mathf.Abs(blendH[k] - y)) / BlendSoft);
                // the mouth fade only gates the other kind of carriageway crossing the joint;
                // same-kind roads keep their full at-grade weight
                if (blendMouth[k] && blendStruct[k] != best.structure) w *= blendFade[k];
                sw += w; swh += w * blendH[k];
                float wl = blendRoad[k] == preferLead ? w * 1.5f : w;
                if (!best.structure && wl > wLead) { wLead = wl; lead = blendRoad[k]; }
            }
            if (sw > 1e-6f) { best.h = swh / sw; best.lead = lead; }
        }
        return best;
    }

    // at-grade blend (Query): carriageways within BlendBand of the car's level, the last BlendSoft
    // of it fading out; scratch per road (Query runs on the main thread only, no allocations)
    const float BlendBand = 1.5f, BlendSoft = 0.5f;
    const int BlendMax = 16;
    static readonly int[] blendRoad = new int[BlendMax];
    static readonly float[] blendD = new float[BlendMax], blendH = new float[BlendMax], blendHalf = new float[BlendMax];
    static readonly float[] blendFade = new float[BlendMax];
    static readonly bool[] blendMouth = new bool[BlendMax], blendStruct = new bool[BlendMax];

    static float Smooth01(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

    // keep p inside a segment's carriageway (minus margin); inward = unit vector from the edge into the road
    public Vector2 ClampToSegment(int seg, Vector2 p, float margin, out Vector2 inward) {
        var s = segs[seg];
        var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
        var c = a + ab * t; var off = p - c; float d = off.magnitude;
        float lim = Mathf.Max(0.05f, HalfAt(s, t) - margin);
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
            float r = HalfAt(s, t) + margin;
            if ((a + ab * t - p).sqrMagnitude > r * r) continue;
            if (Mathf.Abs(Mathf.Lerp(s.a.y, s.b.y, t) - y) < 3f) return true;
        }
        return false;
    }

    // pier placement (LoadRoads): station shifts along the deck, footprint samples (centre, corners,
    // edge midpoints) as (along, right) in half sizes
    static readonly float[] PierShifts = { 0f, 4f, -4f, 8f, -8f, 12f, -12f, 16f, -16f };
    static readonly float[] PierFoot = { 0, 0, 1, 1, 1, -1, -1, 1, -1, -1, 1, 0, -1, 0, 0, 1, 0, -1 };

    // a size x size pier at c (`along` the unit road direction) from foot to top stands clear of
    // every other road's carriageway + 0.3 m whose surface lies between its foot and top
    // (tunnels do not count)
    bool PierClear(Vector2 c, Vector2 along, float size, float foot, float top, int road) {
        var right = new Vector2(along.y, -along.x);
        for (int k = 0; k < 9; k++) {
            var q = c + (along * PierFoot[2 * k] + right * PierFoot[2 * k + 1]) * (size * 0.5f);
            if (!grid.TryGetValue(Key(Mathf.FloorToInt(q.x / Cell), Mathf.FloorToInt(q.y / Cell)), out var l)) continue;
            foreach (var i in l) {
                var s = segs[i];
                if (s.road == road || (s.flags & TunnelFlag) != 0) continue;
                var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
                float t = Mathf.Clamp01(Vector2.Dot(q - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                float r = HalfAt(s, t) + 0.3f;
                if ((a + ab * t - q).sqrMagnitude >= r * r) continue;
                float y = Mathf.Lerp(s.a.y, s.b.y, t) + s.lift;
                if (y > foot && y < top) return false;
            }
        }
        return true;
    }

    // the placed piers: x, z, half size, in 32 m cells by footprint (turned with the deck, so the
    // cells cover up to the half diagonal); pierBox: the deck's along direction (x, z), the pier's
    // foot and top heights (collision)
    readonly List<Vector3> piers = new List<Vector3>();
    readonly List<Vector4> pierBox = new List<Vector4>();
    readonly Dictionary<long, List<int>> pierGrid = new Dictionary<long, List<int>>();
    public int PierCount => piers.Count;
    // public so the sea-circuit bridge registers its piers in the same
    // collision system as road bridge piers (same construction standard)
    public void AddPier(Vector2 c, float hs, Vector2 along, float foot, float top) {
        int id = piers.Count; piers.Add(new Vector3(c.x, c.y, hs));
        along = along.sqrMagnitude > 1e-8f ? along.normalized : Vector2.up;
        pierBox.Add(new Vector4(along.x, along.y, foot, top));
        float e = hs * 1.415f;
        for (int gx = Mathf.FloorToInt((c.x - e) / Cell); gx <= Mathf.FloorToInt((c.x + e) / Cell); gx++)
            for (int gy = Mathf.FloorToInt((c.y - e) / Cell); gy <= Mathf.FloorToInt((c.y + e) / Cell); gy++) {
                long kk = Key(gx, gy);
                if (!pierGrid.TryGetValue(kk, out var l)) pierGrid[kk] = l = new List<int>();
                l.Add(id);
            }
    }

    // Piers are solid for the car, like walls (user: "树和桥墩跟墙一样"). Push a circle (the car, at
    // height y) out of the piers' square footprints, as CollideBuildings does; returns the outward
    // normal of the last contact, or zero. Only while the pier rises above the car's road (its top
    // more than 0.1 m above y): a car on the deck it carries, or on a deck beside it whose slab
    // hides the pier's top (West Kowloon Hwy 40.7 km, ways 2709/2710), never touches it.
    public Vector2 CollidePiers(ref Vector2 p, float y, float radius) {
        Vector2 hitN = Vector2.zero;
        float reach = radius + 1.3f;
        for (int gx = Mathf.FloorToInt((p.x - reach) / Cell); gx <= Mathf.FloorToInt((p.x + reach) / Cell); gx++)
            for (int gy = Mathf.FloorToInt((p.y - reach) / Cell); gy <= Mathf.FloorToInt((p.y + reach) / Cell); gy++) {
                if (!pierGrid.TryGetValue(Key(gx, gy), out var l)) continue;
                foreach (var i in l) {
                    var b = pierBox[i];
                    if (y < b.z - 0.5f || y > b.w - 0.1f) continue;
                    var q = piers[i]; float hs = q.z;
                    var c = new Vector2(q.x, q.y); var ax = new Vector2(b.x, b.y); var az = new Vector2(-ax.y, ax.x);
                    var d = p - c;
                    float lx = Vector2.Dot(d, ax), lz = Vector2.Dot(d, az);
                    float cx = Mathf.Clamp(lx, -hs, hs), cz = Mathf.Clamp(lz, -hs, hs);
                    Vector2 nLocal;
                    if (cx == lx && cz == lz) {   // the centre inside the pier: out through the nearest side
                        if (hs - Mathf.Abs(lx) < hs - Mathf.Abs(lz)) { nLocal = new Vector2(Mathf.Sign(lx), 0); cx = Mathf.Sign(lx) * hs; }
                        else { nLocal = new Vector2(0, Mathf.Sign(lz)); cz = Mathf.Sign(lz) * hs; }
                    } else {
                        var dl = new Vector2(lx - cx, lz - cz); float dd = dl.magnitude;
                        if (dd >= radius) continue;
                        nLocal = dl / dd;
                    }
                    var nW = ax * nLocal.x + az * nLocal.y;
                    p = c + ax * cx + az * cz + nW * (radius + 0.01f);
                    hitN = nW;
                }
            }
        return hitN;
    }

    // a pier within r of p (box test on the pier's square footprint; street furniture placement)
    public bool NearPier(Vector2 p, float r) {
        for (int gx = Mathf.FloorToInt((p.x - r) / Cell); gx <= Mathf.FloorToInt((p.x + r) / Cell); gx++)
            for (int gy = Mathf.FloorToInt((p.y - r) / Cell); gy <= Mathf.FloorToInt((p.y + r) / Cell); gy++) {
                if (!pierGrid.TryGetValue(Key(gx, gy), out var l)) continue;
                foreach (var i in l) {
                    var q = piers[i];
                    if (Mathf.Abs(p.x - q.x) < r + q.z && Mathf.Abs(p.y - q.y) < r + q.z) return true;
                }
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
            float r = HalfAt(s, t) + margin;
            if ((a + ab * t - p).sqrMagnitude <= r * r) return true;
        }
        return false;
    }

    // ------------------------------------------------------------ terrain and sea
    // satTex (lan's satellite image over satRect in satFrame coordinates) is draped over the
    // terrain inside that rectangle; elsewhere grass/forest ground blending into rock on slopes
    // ------------------------------------------------------------ baked surface
    [Serializable] class SurfaceIndex { public float chunk, x0, z0; public int[] surfaceFlat, detailsFlat; }
    // objects shown near the car only: centre, radius, object, radius follows the quality level (Urp.DetailScale)
    readonly List<(Vector2 c, float r, GameObject go, bool detail, float half)> culled = new List<(Vector2, float, GameObject, bool, float)>();
    float nextCull, idxChunk = 960f;

    static Texture2D NoiseTex(int size, int baseGrey, int amp, int seed, int tile = 0, int joint = 0) {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, anisoLevel = 8 };
        var px = new Color32[size * size]; var rnd = new System.Random(seed);
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++) {
            int g = baseGrey + (int)((rnd.NextDouble() - 0.5) * amp) + (rnd.NextDouble() < 0.015 ? amp / 2 : 0);
            if (tile > 0 && (x % tile < joint || y % tile < joint)) g -= 28;          // paving joints
            byte v = (byte)Mathf.Clamp(g, 0, 255);
            px[y * size + x] = new Color32(v, v, (byte)Mathf.Clamp(g + 3, 0, 255), 255);
        }
        tex.SetPixels32(px); tex.Apply(true);
        return tex;
    }

    // "SRF1" chunks (road_surface.py): surface_XX_YY = ground, ground in lan's city, asphalt,
    // sidewalk, concrete; details_XX_YY = lane markings, guardrails (drawn near the car only)
    // night21 (lan: night16 last entered, 17+ cannot): Tuen Mun pushed the all-resident
    // surface+details meshes (5.65M verts, ~270 MB unified memory) over the iPhone 13
    // jetsam limit during loading. Chunks now stream: only cells near the camera are
    // loaded (surface centre < 7 km, details < 1.9 km, unload 900/700 m past that),
    // nearest first under a per-check time budget; PreloadSurface fills the spawn area
    // synchronously before ready. Visibility culling (culled) is unchanged.
    class SurfChunk {
        public string path; public bool details; public Vector2 centre;
        public readonly List<GameObject> gos = new List<GameObject>();
        public bool loaded;
    }
    readonly List<SurfChunk> surfChunks = new List<SurfChunk>();
    // night22: Hong Kong building streaming (see LoadBuildings). One descriptor
    // per building; chunk = 512 m cell x height tier, rebuilt on approach with
    // Facades.Building from the collision footprint, destroyed past the unload
    // radius. Load radius >= visibility radius + 362 (half diagonal) + 512
    // (one chunk of preload margin), so the picture is unchanged; unload is
    // +800 m past load (hysteresis, no boundary rebuild thrash). Radii do not
    // follow Urp.DetailScale: the quality guard must not turn into mesh
    // build/destroy churn (same rule as surface streaming).
    struct BldDesc {
        public int bldId; public float baseY, ground, top;
        public Color32 wt, rt; public uint hash;
        public byte slice; public bool shop, half;
    }
    class BldChunk {
        public Vector2 centre; public int tier;
        public readonly List<BldDesc> descs = new List<BldDesc>();
        public readonly List<GameObject> gos = new List<GameObject>();
        public bool loaded; public int verts;
    }
    readonly List<BldChunk> bldChunks = new List<BldChunk>();
    Material bldMatFull, bldMatHalf;
    public int BldLoaded { get; private set; }
    public long BldLoadedVerts { get; private set; }
    Material[] surfMats, detailMats; Transform surfFrame; Rect surfRect; bool surfSatUV;
    public int SurfLoaded { get; private set; }

    public void LoadSurface(Transform satFrame, Rect satRect, Texture2D satTex) {
        var ia = Resources.Load<TextAsset>("Corridor/surface_index");
        var json = ia.text.Replace("\"surface\":", "\"surfaceFlat\":").Replace("\"details\":", "\"detailsFlat\":").Replace("[[", "[").Replace("]]", "]").Replace("],[", ",");
        var idx = JsonUtility.FromJson<SurfaceIndex>(json);
        idxChunk = idx.chunk;
        var ground = TerrainMaterial();
        Material sat = satTex != null && satFrame != null && satRect.width > 0 ? Urp.Unlit(Color.white, satTex) : ground;
        // CC0 PBR texture sets (ambientCG): asphalt, paving blocks, concrete (kerbs, headwalls)
        var asphalt = Urp.PbrSurface("asphalt", new Color(0.6f, 0.6f, 0.62f), 3.0f, 0.05f, 0.55f, 1f, false);
        var paving = Urp.PbrSurface("paving", new Color(0.86f, 0.86f, 0.86f), 1.6f, 0.05f, 0.5f);
        var concrete = Urp.PbrSurface("concrete", new Color(1.5f, 1.5f, 1.45f), 2.5f, 0.05f, 0.4f, 1f, false);
        var marks = new Material(Shader.Find("ShenzhenBay/FacadeVertexColor")) { mainTexture = Texture2D.whiteTexture };
        var steel = MeshKit.Lit(new Color(0.80f, 0.81f, 0.84f), 0.6f, 0.5f);
        surfMats = new[] { ground, sat, asphalt, paving, concrete };
        detailMats = new[] { marks, steel };
        surfFrame = satFrame; surfRect = satRect; surfSatUV = sat != ground;
        void Register(int[] flat, string kind, bool details) {
            for (int k = 0; k + 1 < flat.Length; k += 2)
                surfChunks.Add(new SurfChunk {
                    path = $"Corridor/{kind}_{flat[k]:00}_{flat[k + 1]:00}", details = details,
                    centre = new Vector2(idx.x0 + flat[k] * idx.chunk + idx.chunk / 2, idx.z0 + flat[k + 1] * idx.chunk + idx.chunk / 2),
                });
        }
        Register(idx.surfaceFlat, "surface", false);
        Register(idx.detailsFlat, "details", true);
        Debug.Log($"CorridorWorld: baked surface {idx.surfaceFlat.Length / 2} + {idx.detailsFlat.Length / 2} chunks registered for streaming (night21, not all resident)");
    }

    static float SurfLoadR(bool details) => details ? 1900f : 7000f;
    static float SurfUnloadR(bool details) => details ? 2600f : 7900f;

    // synchronous fill around a world position (spawn / teleport target) before ready
    public void PreloadSurface(Vector3 worldPos) {
        var lp = transform.InverseTransformPoint(worldPos);
        StreamSurface(new Vector2(lp.x, lp.z), float.MaxValue);
    }

    void StreamSurface(Vector2 p, float budgetMs) {
        if (surfChunks.Count == 0) return;
        float t0 = Time.realtimeSinceStartup;
        // unload far chunks first (frees memory before loading new ones)
        foreach (var c in surfChunks) {
            if (!c.loaded) continue;
            float r = SurfUnloadR(c.details);
            if ((c.centre - p).sqrMagnitude > r * r) UnloadSurfChunk(c);
        }
        // load nearest first until the budget runs out (at least one chunk)
        while (true) {
            SurfChunk best = null; float bestD = float.MaxValue;
            foreach (var c in surfChunks) {
                if (c.loaded) continue;
                float d = (c.centre - p).sqrMagnitude, r = SurfLoadR(c.details);
                if (d < r * r && d < bestD) { bestD = d; best = c; }
            }
            if (best == null) return;
            LoadSurfChunk(best);
            if ((Time.realtimeSinceStartup - t0) * 1000f > budgetMs) return;
        }
    }

    static float BldTierR(int tier) => tier == 0 ? 1900f : tier == 1 ? 3200f : 6000f;
    static float BldLoadR(int tier) => BldTierR(tier) + 362f + 512f;
    static float BldUnloadR(int tier) => BldLoadR(tier) + 800f;

    // synchronous fill around a world position (spawn / teleport target)
    public void PreloadBuildings(Vector3 worldPos) {
        var lp = transform.InverseTransformPoint(worldPos);
        StreamBuildings(new Vector2(lp.x, lp.z), float.MaxValue);
        Debug.Log($"CorridorWorld: buildings streamed in {BldLoaded}/{bldChunks.Count} chunks, {BldLoadedVerts} verts resident");
    }

    void StreamBuildings(Vector2 p, float budgetMs) {
        if (bldChunks.Count == 0) return;
        float t0 = Time.realtimeSinceStartup;
        foreach (var c in bldChunks) {   // unload far first, frees before loading
            if (!c.loaded) continue;
            float r = BldUnloadR(c.tier);
            if ((c.centre - p).sqrMagnitude > r * r) UnloadBldChunk(c);
        }
        while (true) {   // nearest first until the budget runs out (at least one)
            BldChunk best = null; float bestD = float.MaxValue;
            foreach (var c in bldChunks) {
                if (c.loaded) continue;
                float d = (c.centre - p).sqrMagnitude, r = BldLoadR(c.tier);
                if (d < r * r && d < bestD) { bestD = d; best = c; }
            }
            if (best == null) return;
            LoadBldChunk(best);
            if ((Time.realtimeSinceStartup - t0) * 1000f > budgetMs) return;
        }
    }

    void LoadBldChunk(BldChunk c) {
        c.loaded = true; BldLoaded++;
        var kits = new[] { new MeshKit(), new MeshKit() };   // full / half facade array
        foreach (var d in c.descs)
            Facades.Building(kits[d.half ? 1 : 0], blds[d.bldId], d.baseY, d.ground, d.top,
                             d.slice, d.shop, d.wt, d.rt, c.centre, d.hash);
        for (int hh2 = 0; hh2 < 2; hh2++) {
            if (kits[hh2].VertexCount == 0) continue;
            var mesh = kits[hh2].Build("Buildings" + (hh2 == 1 ? " half" : "") + " t" + c.tier);
            var go = MeshKit.Object($"Buildings{(hh2 == 1 ? " half" : "")} t{c.tier} {c.centre.x},{c.centre.y}",
                                    mesh, hh2 == 1 ? bldMatHalf : bldMatFull, transform);
            CullChunk(c.centre, BldTierR(c.tier), go, 362f);
            mesh.UploadMeshData(true);
            c.gos.Add(go); c.verts += kits[hh2].VertexCount; BldLoadedVerts += kits[hh2].VertexCount;
        }
    }

    void UnloadBldChunk(BldChunk c) {
        foreach (var go in c.gos) {
            if (go == null) continue;
            var mf = go.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) Destroy(mf.sharedMesh);
            Destroy(go);
        }
        if (c.gos.Count > 0) culled.RemoveAll(e => c.gos.Contains(e.go));
        c.gos.Clear(); c.loaded = false; BldLoaded--;
        BldLoadedVerts -= c.verts; c.verts = 0;
    }

    void UnloadSurfChunk(SurfChunk c) {
        foreach (var go in c.gos) {
            if (go == null) continue;
            var mf = go.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) Destroy(mf.sharedMesh);
            Destroy(go);
        }
        if (c.gos.Count > 0) culled.RemoveAll(e => c.gos.Contains(e.go));
        c.gos.Clear(); c.loaded = false; SurfLoaded--;
    }

    void LoadSurfChunk(SurfChunk c) {
        c.loaded = true; SurfLoaded++;
        int tris = 0;
        LoadChunk(c.path, c.details ? detailMats : surfMats,
                  c.details ? null : surfFrame, c.details ? new Rect() : surfRect,
                  !c.details && surfSatUV, idxChunk, c.details ? 1f : 0f, ref tris, c.gos);
    }

    // one chunk -> one object per non-empty submesh (submesh 1 needs satellite UVs);
    // details: markings shown within 700 m of the car, guardrails within 1.6 km
    int LoadChunk(string path, Material[] mats, Transform satFrame, Rect satRect, bool satUV, float chunk, float details, ref int tris, List<GameObject> collect = null) {
        var a = Resources.Load<TextAsset>(path);
        if (a == null) { Debug.LogWarning("CorridorWorld: missing " + path); return 0; }
        var b = Gunzip(a.bytes); Resources.UnloadAsset(a);
        int nsub = BitConverter.ToInt32(b, 4); float ox = BitConverter.ToSingle(b, 8), oz = BitConverter.ToSingle(b, 12);
        int o = 16, total = 0;
        for (int q = 0; q < nsub; q++) {
            int nv = BitConverter.ToInt32(b, o), ni = BitConverter.ToInt32(b, o + 4); bool hc = b[o + 8] != 0, hu = b[o + 9] != 0; o += 12;
            var v = new Vector3[nv];
            for (int i = 0; i < nv; i++, o += 12) v[i] = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
            Color32[] col = null;
            if (hc) { col = new Color32[nv]; for (int i = 0; i < nv; i++, o += 4) col[i] = new Color32(b[o], b[o + 1], b[o + 2], b[o + 3]); }
            // city ground (submesh 1) has no baked colours; without this the COLOR
            // attribute defaults to alpha 1, which TerrainBlend reads as full rock
            // and the plan-image zone colours never show
            else if (q == 1) { col = new Color32[nv]; for (int i = 0; i < nv; i++) col[i] = new Color32(255, 255, 255, 0); }
            Vector2[] uv = null;
            if (hu) { uv = new Vector2[nv]; for (int i = 0; i < nv; i++, o += 8) uv[i] = new Vector2(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4)); }
            var t = new int[ni];
            Buffer.BlockCopy(b, o, t, 0, ni * 4); o += ni * 4;
            if (nv == 0 || ni == 0) continue;
            if (uv == null) {
                uv = new Vector2[nv];
                if (q == 1 && satUV) for (int i = 0; i < nv; i++) {
                    var lp = satFrame.InverseTransformPoint(v[i]);
                    uv[i] = new Vector2((lp.x - satRect.xMin) / satRect.width, (lp.z - satRect.yMin) / satRect.height);
                }
                else { float sc = q == 3 ? 1f / 2.4f : 1f / 6f; for (int i = 0; i < nv; i++) uv[i] = new Vector2(v[i].x * sc, v[i].z * sc); }
            }
            var m = new Mesh { name = path, indexFormat = nv > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            m.vertices = v; m.uv = uv; if (col != null) m.colors32 = col;
            m.triangles = t; m.RecalculateNormals(); m.RecalculateBounds();
            var go = MeshKit.Object(path + "/" + q, m, mats[Mathf.Min(q, mats.Length - 1)], transform);
            collect?.Add(go);
            var r = go.GetComponent<MeshRenderer>();
            var cc = new Vector2(ox + chunk / 2, oz + chunk / 2);
            if (details > 0) {   // markings and guardrails: not in the car's reflections either
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; go.layer = Urp.NoReflectLayer;
                culled.Add((cc, q == 0 ? 700f : 1600f, go, true, idxChunk * 0.71f));
            } else {
                r.receiveShadows = true;
                // the ground, the asphalt and the sidewalks cast no shadows worth drawing (each
                // 960 m chunk would be drawn into both shadow cascades); kerbs and walls do
                if (q <= 3) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (q >= 3) culled.Add((cc, 1600f, go, false, idxChunk * 0.71f));          // sidewalks, kerbs: within 1.6 km (night18)
                else if (q == 2) culled.Add((cc, 2800f, go, true, idxChunk * 0.71f));      // asphalt detail: ground beneath stays (night18)
                else culled.Add((cc, 6000f, go, true, idxChunk * 0.71f));                  // ground: within 6 km (horizon)
            }
            m.UploadMeshData(true);
            total += nv; tris += ni / 3;
        }
        return total;
    }

    void CullDetails() {
        if (follow == null || Time.time < nextCull) return;
        nextCull = Time.time + 0.25f;
        // centre on the camera, not the car: driving they are metres apart, but the
        // city editor / autoshot aerial camera flies kilometres from the parked car
        var centre = Camera.main != null ? Camera.main.transform.position : follow.position;
        var lp = transform.InverseTransformPoint(centre);   // world coordinates (floating origin)
        var p = new Vector2(lp.x, lp.z);
        StreamSurface(p, 5f);   // night21: load/unload surface+details chunks near the camera
        StreamBuildings(p, 5f); // night22: Hong Kong building chunks likewise
        float scale = Urp.DetailScale;
        foreach (var c in culled) {
            if (c.go == null) continue;
            float r = (c.detail ? c.r * scale : c.r) + c.half;   // per-chunk half-diagonal (512 m building chunks: 362, not 682)
            // hysteresis (night18, lan flicker): a chunk on the boundary toggled every
            // 0.25 s check as the car/camera jittered across the exact radius. Once on,
            // stay on until 90 m past the radius; turn on at the radius as before.
            if (c.go.activeSelf) r += 90f;
            bool on = (c.c - p).sqrMagnitude < r * r;
            if (c.go.activeSelf != on) c.go.SetActive(on);
        }
    }

    public void BuildTerrain(Transform satFrame, Rect satRect, Texture2D satTex) {
        var mat = TerrainMaterial();
        Material sat = null;
        if (satTex != null && satFrame != null && satRect.width > 0) sat = Urp.Unlit(Color.white, satTex);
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
            CullChunk(new Vector2(m.bounds.center.x, m.bounds.center.z), 6000f, go);
            m.UploadMeshData(true);
            chunks++;
        }
        Debug.Log($"CorridorWorld: {chunks} terrain chunks, {satTris} triangles with the Shenzhen satellite image");
    }

    // Water over the sea cells of the height grid (the curved sea surface), in strips of up to
    // 16 cells (~1 km, so the strips follow the earth's curvature), plus open sea beyond the grid;
    // wind waves, sky reflections and the sun's glitter from PeakRoad/Water.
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
        var seaMesh = mk.Build("sea", false);
        var sea = MeshKit.Object("Sea", seaMesh, Urp.Water(new Color(0.17f, 0.34f, 0.4f)), transform);
        sea.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        sea.GetComponent<MeshRenderer>().receiveShadows = true;
        seaMesh.UploadMeshData(true);
        Debug.Log($"CorridorWorld: sea in {strips} strips");
    }
}
