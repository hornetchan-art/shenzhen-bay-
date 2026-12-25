using System;
using System.Collections.Generic;
using UnityEngine;

// Guardrails of the corridor map, as 3D steel near the car:
//   W-beam guardrails along the expressways on the ground (Corridor/rails, road_surface.py): a
//     corrugated galvanised beam on posts every 2 m with spacer blocks and amber reflectors,
//     in sections of up to 4 m. The car scrapes along them, or - hitting one at more than
//     BreakSpeed across it - crashes through: the sections break off and tumble, the car loses
//     some speed. Broken sections are put back once the car is far away.
//   Railings on the bridge parapets (from the bridge roads, CorridorWorld.LoadRoads): posts and two
//     rails on top of the concrete; the bridge edge itself stays a wall.
// Drawn instanced (Graphics.DrawMeshInstanced) within ~350 m (W-beams) and ~500 m (railings), less
// on the frame-rate guard's lower rungs; not in the car's reflections. This object sits in the
// CorridorWorld frame, so section coordinates are world coordinates.
public class Rails : MonoBehaviour {
    public const byte WBeam = 0, Railing = 1, WBeamFixed = 2;   // fixed: drawn, not hit (Peak Road: its edges are walls)
    public const byte WBeamSolid = 3;   // same W-beam, solid: bridge-deck edges (sea circuit) - scrapes, never breaks through
    public const float BreakSpeed = 6f;        // m/s across the rail (~22 km/h): slower scrapes along
    // ~285,000 sections (395 km of W-beams, both sides of every bridge): kept small, their
    // matrices made when drawn
    struct Section { public Vector3 a, b; public byte type; public bool broken; public float brokenAt; public int next, prev; }
    readonly List<Section> secs = new List<Section>();
    readonly Dictionary<long, List<int>> grid = new Dictionary<long, List<int>>();          // W-beams, 32 m cells
    readonly Dictionary<Vector2Int, List<int>> cells = new Dictionary<Vector2Int, List<int>>(); // drawing, 128 m cells
    const float Cell = 32f, DrawCell = 128f;
    static long Key(int x, int y) => ((long)x << 32) ^ (uint)y;
    readonly List<int> broken = new List<int>();
    public Transform follow;                   // the car (render coordinates)
    public Func<Vector2, float> Ground;        // debris rests on this (world coordinates)
    public Action<float> OnBreak;              // impact strength 0..1 (sound, camera)
    public int Count => secs.Count;
    public int Broken => broken.Count;
    public int WBeams { get; private set; }

    Mesh beam, railing, debrisBeam;
    Material mat;
    readonly Matrix4x4[] buf = new Matrix4x4[1023];

    // ------------------------------------------------------------ data
    public void LoadWBeams() {
        var a = Resources.Load<TextAsset>("Corridor/rails");
        if (a == null) { Debug.LogWarning("Rails: no Corridor/rails"); return; }
        var b = CorridorWorld.Gunzip(a.bytes); Resources.UnloadAsset(a);
        // "RAL1" | u32 n | per line: u16 points, u8 type, u8 0, f32 xyz[points] (road on the right)
        int n = BitConverter.ToInt32(b, 4), o = 8, lines = 0;
        var all = new List<(byte type, List<Vector3> pts)>();
        for (int k = 0; k < n; k++) {
            int np = BitConverter.ToUInt16(b, o); byte type = b[o + 2]; o += 4;
            var pts = new List<Vector3>();
            for (int i = 0; i < np; i++, o += 12) pts.Add(new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8)));
            all.Add((type, pts));
        }
        // Terminal treatment (lan device photos 2026-12-25, bridge connections): a W-beam line
        // that truly ends (no other line end within 2 m - offline: 2,864 of 3,176 ends) stopped
        // square at full height where it met a bridge parapet or a junction opening. Ramp the
        // last 8 m down 0.55 m and flare it 0.6 m away from the road (the road is on the line's
        // right, so outward is its left), like a real guardrail terminal / parapet transition.
        // Ends that continue another line keep full height: no dip at the joint.
        var endGrid = new Dictionary<long, List<Vector3>>();
        foreach (var (_, pts) in all) foreach (var e in new[] { pts[0], pts[pts.Count - 1] }) {
            long k = Key(Mathf.FloorToInt(e.x / 4f), Mathf.FloorToInt(e.z / 4f));
            if (!endGrid.TryGetValue(k, out var l)) endGrid[k] = l = new List<Vector3>();
            l.Add(e);
        }
        bool Continues(Vector3 e) {
            int gx = Mathf.FloorToInt(e.x / 4f), gz = Mathf.FloorToInt(e.z / 4f), near = 0;
            for (int dx = -1; dx <= 1; dx++) for (int dz = -1; dz <= 1; dz++)
                if (endGrid.TryGetValue(Key(gx + dx, gz + dz), out var l))
                    foreach (var f in l)
                        if (Mathf.Abs(f.x - e.x) < 2f && Mathf.Abs(f.z - e.z) < 2f && Mathf.Abs(f.y - e.y) < 1f) near++;
            return near > 1;   // its own end plus another line's
        }
        int terminals = 0;
        foreach (var (type, pts) in all) {
            if (type == WBeam && pts.Count >= 2) {
                float total = 0f;
                for (int i = 1; i < pts.Count; i++) total += Vector2.Distance(new Vector2(pts[i].x, pts[i].z), new Vector2(pts[i - 1].x, pts[i - 1].z));
                if (total > 20f) foreach (var atStart in new[] { true, false }) {
                    var e = atStart ? pts[0] : pts[pts.Count - 1];
                    if (Continues(e)) continue;
                    terminals++;
                    float run = 0f;
                    for (int k = 0; k < pts.Count; k++) {
                        int i = atStart ? k : pts.Count - 1 - k;
                        if (k > 0) {
                            int pv = atStart ? i - 1 : i + 1;
                            run += Vector2.Distance(new Vector2(pts[i].x, pts[i].z), new Vector2(pts[pv].x, pts[pv].z));
                        }
                        if (run >= 8f) break;
                        float f = 1f - run / 8f; f = f * f * (3f - 2f * f);
                        // outward: left of the line's direction of travel at this end
                        var nb = pts[atStart ? Mathf.Min(1, pts.Count - 1) : Mathf.Max(0, pts.Count - 2)];
                        var dir = atStart ? e - nb : e - nb; dir.y = 0f;
                        dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
                        var outward = new Vector3(dir.z, 0f, -dir.x) * (atStart ? 1f : -1f);   // left of travel: away from the road on the right
                        pts[i] += outward * (0.6f * f) + Vector3.down * (0.55f * f);
                    }
                }
            }
            if (AddLine(pts, type, 0f) > 0) lines++;
        }
        Debug.Log($"Rails: {WBeams} W-beam sections in {lines} lines, {terminals} terminals ramped/flared");
    }

    // a line with its road on the right; sections of at most 4 m; the line's height + lift
    public int AddLine(IList<Vector3> pts, byte type, float lift) {
        int first = secs.Count, added = 0;
        for (int i = 0; i + 1 < pts.Count; i++) {
            Vector3 p0 = pts[i] + Vector3.up * lift, p1 = pts[i + 1] + Vector3.up * lift;
            float len = new Vector2(p1.x - p0.x, p1.z - p0.z).magnitude;
            if (len < 0.05f) continue;
            int pieces = Mathf.Max(1, Mathf.CeilToInt(len / 4.05f));
            for (int k = 0; k < pieces; k++) {
                var a = Vector3.Lerp(p0, p1, k / (float)pieces); var c = Vector3.Lerp(p0, p1, (k + 1) / (float)pieces);
                AddSection(a, c, type, added > 0 ? secs.Count - 1 : -1);
                added++;
            }
        }
        return added;
    }

    void AddSection(Vector3 a, Vector3 b, byte type, int prev) {
        var d = b - a; var flat = new Vector3(d.x, 0, d.z);
        if (flat.sqrMagnitude < 1e-6f) return;
        int id = secs.Count;
        secs.Add(new Section { a = a, b = b, type = type, prev = prev, next = -1 });
        if (prev >= 0) { var p = secs[prev]; p.next = id; secs[prev] = p; }
        var ck = new Vector2Int(Mathf.FloorToInt((a.x + b.x) * 0.5f / DrawCell), Mathf.FloorToInt((a.z + b.z) * 0.5f / DrawCell));
        if (!cells.TryGetValue(ck, out var cl)) cells[ck] = cl = new List<int>();
        cl.Add(id);
        if (type != WBeam && type != WBeamSolid) return;
        WBeams++;
        Vector2 mn = Vector2.Min(new Vector2(a.x, a.z), new Vector2(b.x, b.z)) - Vector2.one * 2f, mx = Vector2.Max(new Vector2(a.x, a.z), new Vector2(b.x, b.z)) + Vector2.one * 2f;
        for (int gx = Mathf.FloorToInt(mn.x / Cell); gx <= Mathf.FloorToInt(mx.x / Cell); gx++)
            for (int gy = Mathf.FloorToInt(mn.y / Cell); gy <= Mathf.FloorToInt(mx.y / Cell); gy++) {
                long k = Key(gx, gy);
                if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<int>();
                l.Add(id);
            }
    }

    // ------------------------------------------------------------ meshes
    // local frame of a section: x 0..1 from its start to its end (4 m nominal), y up (m), z away
    // from the road (m); the beam's face is on the road side (-z)
    static void Part(List<Vector3> v, List<Vector3> nr, List<Color32> col, List<Vector2> sf, List<Vector2> ex, List<int> t,
                     Vector3[] quad, Vector3 n, Color32 c, float metal, float smooth, float emit) {
        int b = v.Count;
        foreach (var q in quad) { v.Add(q); nr.Add(n); col.Add(c); sf.Add(new Vector2(metal, smooth)); ex.Add(new Vector2(emit, 0)); }
        if (Vector3.Dot(Vector3.Cross(quad[1] - quad[0], quad[2] - quad[0]), n) < 0) { t.Add(b); t.Add(b + 2); t.Add(b + 1); t.Add(b + 1); t.Add(b + 2); t.Add(b + 3); }
        else { t.Add(b); t.Add(b + 1); t.Add(b + 2); t.Add(b + 1); t.Add(b + 3); t.Add(b + 2); }
    }
    // a box in section space: x in nominal metres (0..4), y, z in metres
    static void Box(List<Vector3> v, List<Vector3> nr, List<Color32> col, List<Vector2> sf, List<Vector2> ex, List<int> t,
                    float x0, float x1, float y0, float y1, float z0, float z1, Color32 c, float metal, float smooth, float emit = 0, float L = 4f) {
        x0 /= L; x1 /= L;
        Vector3 P(float x, float y, float z) => new Vector3(x, y, z);
        Part(v, nr, col, sf, ex, t, new[] { P(x0, y0, z0), P(x1, y0, z0), P(x0, y1, z0), P(x1, y1, z0) }, Vector3.back, c, metal, smooth, emit);
        Part(v, nr, col, sf, ex, t, new[] { P(x1, y0, z1), P(x0, y0, z1), P(x1, y1, z1), P(x0, y1, z1) }, Vector3.forward, c, metal, smooth, emit);
        Part(v, nr, col, sf, ex, t, new[] { P(x0, y1, z0), P(x1, y1, z0), P(x0, y1, z1), P(x1, y1, z1) }, Vector3.up, c, metal, smooth, emit);
        Part(v, nr, col, sf, ex, t, new[] { P(x0, y0, z1), P(x0, y0, z0), P(x0, y1, z1), P(x0, y1, z0) }, Vector3.left, c, metal, smooth, emit);
        Part(v, nr, col, sf, ex, t, new[] { P(x1, y0, z0), P(x1, y0, z1), P(x1, y1, z0), P(x1, y1, z1) }, Vector3.right, c, metal, smooth, emit);
    }
    static Mesh Make(string name, List<Vector3> v, List<Vector3> nr, List<Color32> col, List<Vector2> sf, List<Vector2> ex, List<int> t, float shiftX = 0) {
        var m = new Mesh { name = name };
        if (shiftX != 0) { var s = new List<Vector3>(v.Count); foreach (var p in v) s.Add(new Vector3(p.x + shiftX, p.y, p.z)); m.SetVertices(s); }
        else m.SetVertices(v);
        m.SetNormals(nr); m.SetColors(col); m.SetUVs(0, sf); m.SetUVs(1, ex); m.SetTriangles(t, 0);
        m.bounds = new Bounds(new Vector3(0.5f + shiftX, 0.2f, 0), new Vector3(1.2f, 2f, 1.2f));   // instanced: grown by the matrix
        return m;
    }

    void BuildMeshes() {
        var v = new List<Vector3>(); var nr = new List<Vector3>(); var col = new List<Color32>(); var sf = new List<Vector2>(); var ex = new List<Vector2>(); var t = new List<int>();
        var zinc = new Color32(168, 172, 176, 255); var post = new Color32(126, 129, 133, 255);
        // the W-beam: two corrugations, 31 cm high, its top at 0.76 m; a front face and a back face
        Vector2[] prof = { new Vector2(0.0f, 0.76f), new Vector2(-0.03f, 0.745f), new Vector2(-0.075f, 0.705f), new Vector2(-0.083f, 0.675f),
                           new Vector2(-0.05f, 0.63f), new Vector2(-0.04f, 0.6f), new Vector2(-0.05f, 0.57f), new Vector2(-0.083f, 0.525f),
                           new Vector2(-0.075f, 0.495f), new Vector2(-0.03f, 0.455f), new Vector2(0.0f, 0.44f) };
        for (int i = 0; i + 1 < prof.Length; i++) {
            Vector2 p0 = prof[i], p1 = prof[i + 1];
            var dir = (p1 - p0).normalized; var nz = new Vector3(0, dir.x, -dir.y);   // (y, z) normal facing the road (-z)
            if (nz.z > 0) nz = -nz;
            Vector3 A(float x, Vector2 p, float off) => new Vector3(x, p.y, p.x + off);
            Part(v, nr, col, sf, ex, t, new[] { A(0, p0, 0), A(1, p0, 0), A(0, p1, 0), A(1, p1, 0) }, nz.normalized, zinc, 0.9f, 0.6f, 0);
            Part(v, nr, col, sf, ex, t, new[] { A(1, p0, 0.004f), A(0, p0, 0.004f), A(1, p1, 0.004f), A(0, p1, 0.004f) }, -nz.normalized, zinc, 0.9f, 0.45f, 0);
        }
        foreach (float px in new[] { 0f, 2f }) {
            Box(v, nr, col, sf, ex, t, px - 0.075f, px + 0.075f, -0.6f, 0.72f, 0.1f, 0.22f, post, 0.8f, 0.4f);       // C-post
            Box(v, nr, col, sf, ex, t, px - 0.07f, px + 0.07f, 0.5f, 0.7f, 0.004f, 0.1f, post, 0.8f, 0.35f);       // spacer block
        }
        Box(v, nr, col, sf, ex, t, -0.03f, 0.03f, 0.575f, 0.625f, -0.05f, -0.035f, new Color32(255, 150, 30, 255), 0f, 0.8f, 1.6f);  // reflector
        beam = Make("w-beam", v, nr, col, sf, ex, t);
        debrisBeam = Make("w-beam debris", v, nr, col, sf, ex, t, -0.5f);

        v.Clear(); nr.Clear(); col.Clear(); sf.Clear(); ex.Clear(); t.Clear();
        var paint = new Color32(150, 160, 162, 255);
        foreach (float px in new[] { 0f, 2f }) Box(v, nr, col, sf, ex, t, px - 0.035f, px + 0.035f, 0f, 0.55f, -0.035f, 0.035f, paint, 0.6f, 0.5f);
        Box(v, nr, col, sf, ex, t, 0f, 4f, 0.5f, 0.58f, -0.04f, 0.04f, paint, 0.6f, 0.55f);       // top rail
        Box(v, nr, col, sf, ex, t, 0f, 4f, 0.25f, 0.29f, -0.02f, 0.02f, paint, 0.6f, 0.5f);       // middle rail
        railing = Make("railing", v, nr, col, sf, ex, t);

        mat = new Material(Resources.Load<Material>("PeakRoad/materials/Rail")) { enableInstancing = true, name = "rails" };
    }

    // ------------------------------------------------------------ drawing
    bool drawOk;
    void Start() {
        BuildMeshes();
        drawOk = SystemInfo.supportsInstancing && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
        Debug.Log($"Rails: {secs.Count} sections ({WBeams} W-beam), instanced {drawOk}");
    }

    void LateUpdate() {
        UpdateDebris(Time.deltaTime);
        if (Time.time >= nextRepair) Repair();
        if (!drawOk || follow == null) return;
        var c = transform.InverseTransformPoint(follow.position);
        var toRender = transform.localToWorldMatrix;
        float scale = Urp.DetailScale;
        Draw(c, toRender, WBeam, WBeamFixed, beam, 350f * scale);
        Draw(c, toRender, WBeamSolid, WBeamSolid, beam, 350f * scale);
        Draw(c, toRender, Railing, Railing, railing, 500f * scale);
    }

    void Draw(Vector3 c, Matrix4x4 toRender, byte type, byte type2, Mesh mesh, float radius) {
        int cx = Mathf.FloorToInt(c.x / DrawCell), cz = Mathf.FloorToInt(c.z / DrawCell), R = Mathf.CeilToInt(radius / DrawCell), n = 0;
        float r2 = (radius + DrawCell * 0.71f) * (radius + DrawCell * 0.71f);
        for (int dz = -R; dz <= R; dz++)
            for (int dx = -R; dx <= R; dx++) {
                float ox = (cx + dx + 0.5f) * DrawCell - c.x, oz = (cz + dz + 0.5f) * DrawCell - c.z;
                if (ox * ox + oz * oz > r2 || !cells.TryGetValue(new Vector2Int(cx + dx, cz + dz), out var l)) continue;
                foreach (int i in l) {
                    var s = secs[i];
                    if ((s.type != type && s.type != type2) || s.broken) continue;
                    buf[n++] = toRender * Matrix(s.a, s.b);
                    if (n == buf.Length) { Flush(mesh, n); n = 0; }
                }
            }
        if (n > 0) Flush(mesh, n);
    }
    // section space -> world: x from a to b, y up, z away from the road (left of a -> b)
    static Matrix4x4 Matrix(Vector3 a, Vector3 b) {
        var d = b - a;
        float fl = Mathf.Sqrt(d.x * d.x + d.z * d.z);
        float ax = -d.z / fl, az = d.x / fl;                                 // Cross(flat direction, up)
        var m = new Matrix4x4();
        m.m00 = d.x; m.m10 = d.y; m.m20 = d.z;
        m.m01 = 0; m.m11 = 1; m.m21 = 0;
        m.m02 = ax; m.m12 = 0; m.m22 = az;
        m.m03 = a.x; m.m13 = a.y; m.m23 = a.z; m.m33 = 1;
        return m;
    }
    void Flush(Mesh mesh, int n) =>
        Graphics.DrawMeshInstanced(mesh, 0, mat, buf, n, null, UnityEngine.Rendering.ShadowCastingMode.On, true, Urp.NoReflectLayer);

    // ------------------------------------------------------------ the car
    // Pushes the car (circle at p moving to np, at tyre height y) out of intact W-beams, or breaks
    // the beam it hits at more than BreakSpeed across it. Returns the outward normal of a scrape
    // (zero if none); broke = it went through (no push).
    public Vector2 Collide(Vector2 p, ref Vector2 np, float y, Vector2 fwd, float v, float radius, out bool broke, out float speedAcross) {
        broke = false; speedAcross = 0;
        if (!grid.TryGetValue(Key(Mathf.FloorToInt(np.x / Cell), Mathf.FloorToInt(np.y / Cell)), out var l)) return Vector2.zero;
        Vector2 hitN = Vector2.zero;
        var vel = fwd * v;
        foreach (int i in l) {
            var s = secs[i];
            if (s.broken) continue;
            var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
            float t = Mathf.Clamp01(Vector2.Dot(np - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            var q = a + ab * t;
            float ry = Mathf.Lerp(s.a.y, s.b.y, t);
            if (y < ry - 1.2f || y > ry + 1.4f) continue;                      // under a bridge, over a cutting
            var off = np - q; float d = off.magnitude;
            // crossed the line in this step: the car is on the side it came from
            float sideNow = ab.x * (np.y - a.y) - ab.y * (np.x - a.x), sidePrev = ab.x * (p.y - a.y) - ab.y * (p.x - a.x);
            bool crossed = sideNow * sidePrev < 0 && t > 0f && t < 1f;
            if (!crossed && d >= radius) continue;
            var nrm = new Vector2(-ab.y, ab.x).normalized * Mathf.Sign(sidePrev == 0 ? 1 : sidePrev);   // towards the side it came from
            float across = -Vector2.Dot(vel, nrm);                              // > 0: moving into the rail
            if (across <= 0.05f) continue;
            if (across > BreakSpeed && s.type == WBeam) {   // solid deck rails never break: the car stays on the bridge
                Break(i, q, vel, nrm, across);
                broke = true; speedAcross = Mathf.Max(speedAcross, across);
                continue;
            }
            np = q + nrm * radius;
            hitN = nrm; speedAcross = Mathf.Max(speedAcross, across);
        }
        return hitN;
    }

    void Break(int i, Vector2 at, Vector2 vel, Vector2 nrm, float across) {
        BreakOne(i, vel, nrm, across);
        var s = secs[i];
        // the neighbouring section on the side of the hit comes off with it
        float t = Vector2.Dot(at - new Vector2(s.a.x, s.a.z), new Vector2(s.b.x - s.a.x, s.b.z - s.a.z)) / Mathf.Max(1e-4f, (new Vector2(s.b.x - s.a.x, s.b.z - s.a.z)).sqrMagnitude);
        int j = t > 0.5f ? s.next : s.prev;
        if (j >= 0 && !secs[j].broken) BreakOne(j, vel * 0.8f, nrm, across * 0.7f);
        OnBreak?.Invoke(Mathf.Clamp01(across / 25f));
    }

    void BreakOne(int i, Vector2 vel, Vector2 nrm, float across) {
        var s = secs[i];
        s.broken = true; s.brokenAt = Time.time; secs[i] = s;
        broken.Add(i);
        Spawn(s, vel, nrm, across);
    }

    // put broken sections back once the car is 400 m away and 20 s have passed
    float nextRepair;
    void Repair() {
        nextRepair = Time.time + 2f;
        if (broken.Count == 0 || follow == null) return;
        var c = transform.InverseTransformPoint(follow.position);
        for (int k = broken.Count - 1; k >= 0; k--) {
            var s = secs[broken[k]];
            float dx = (s.a.x + s.b.x) * 0.5f - c.x, dz = (s.a.z + s.b.z) * 0.5f - c.z;
            if (Time.time - s.brokenAt < 20f || dx * dx + dz * dz < 400f * 400f) continue;
            s.broken = false; secs[broken[k]] = s; broken.RemoveAt(k);
        }
    }

    // ------------------------------------------------------------ debris
    class Piece { public GameObject go; public Vector3 pos, vel, spin; public Quaternion rot; public float t, len; public bool live; }
    readonly List<Piece> pieces = new List<Piece>();
    readonly System.Random rnd = new System.Random(5);
    float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);

    void Spawn(Section s, Vector2 vel, Vector2 nrm, float across) {
        Piece p = null;
        foreach (var q in pieces) if (!q.live) { p = q; break; }
        if (p == null && pieces.Count < 16) {
            p = new Piece { go = new GameObject("guardrail debris") };
            p.go.transform.SetParent(transform, false);
            p.go.layer = Urp.NoReflectLayer;
            p.go.AddComponent<MeshFilter>().sharedMesh = debrisBeam;
            p.go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            pieces.Add(p);
        }
        if (p == null) { p = pieces[0]; foreach (var q in pieces) if (q.t > p.t) p = q; }   // the oldest
        var d = s.b - s.a; var flat = new Vector3(d.x, 0, d.z);
        p.len = flat.magnitude;
        p.pos = (s.a + s.b) * 0.5f;
        p.rot = Quaternion.LookRotation(Vector3.Cross(flat.normalized, Vector3.up), Vector3.up);
        var v3 = new Vector3(vel.x, 0, vel.y);
        p.vel = v3 * R(0.45f, 0.75f) - new Vector3(nrm.x, 0, nrm.y) * R(0.5f, 2f) + Vector3.up * R(2f, 3.5f + across * 0.15f);
        p.spin = new Vector3(R(-4f, 4f), R(-6f, 6f), R(-5f, 5f)) * Mathf.Clamp01(across / 15f + 0.3f);
        p.t = 0; p.live = true;
        p.go.SetActive(true);
        p.go.transform.localScale = new Vector3(p.len, 1, 1);
        Place(p);
    }

    void Place(Piece p) { p.go.transform.localPosition = p.pos; p.go.transform.localRotation = p.rot; }

    void UpdateDebris(float dt) {
        if (pieces.Count == 0) return;
        dt = Mathf.Min(dt, 0.05f);
        foreach (var p in pieces) {
            if (!p.live) continue;
            p.t += dt;
            if (p.t > 25f) { p.live = false; p.go.SetActive(false); continue; }
            if (p.t > 8f && p.vel.sqrMagnitude < 0.01f) continue;                 // at rest
            p.vel += Vector3.down * 9.81f * dt;
            p.pos += p.vel * dt;
            p.rot = Quaternion.Euler(p.spin * (dt * Mathf.Rad2Deg)) * p.rot;
            float g = Ground != null ? Ground(new Vector2(p.pos.x, p.pos.z)) : p.pos.y - 1f;
            if (p.pos.y < g + 0.12f) {                                            // on the ground: bounce, scrape, settle
                p.pos.y = g + 0.12f;
                if (p.vel.y < 0) p.vel.y *= -0.25f;
                p.vel.x *= 0.82f; p.vel.z *= 0.82f; p.spin *= 0.7f;
                if (p.vel.sqrMagnitude < 0.04f) { p.vel = Vector3.zero; p.spin = Vector3.zero; }
                // lie flat: ease the beam towards resting on its face
                var up = p.rot * Vector3.forward;
                p.rot = Quaternion.Slerp(p.rot, Quaternion.FromToRotation(up, up.y >= 0 ? Vector3.up : Vector3.down) * p.rot, dt * 3f);
            }
            Place(p);
        }
    }

    // the nearest intact W-beam point within maxDist of p (tests)
    public bool Nearest(Vector2 p, float maxDist, out Vector2 q, out Vector2 dir) {
        q = dir = Vector2.zero; float best = maxDist * maxDist; bool ok = false;
        for (int gx = -1; gx <= 1; gx++) for (int gy = -1; gy <= 1; gy++) {
            if (!grid.TryGetValue(Key(Mathf.FloorToInt(p.x / Cell) + gx, Mathf.FloorToInt(p.y / Cell) + gy), out var l)) continue;
            foreach (int i in l) {
                var s = secs[i]; if (s.broken) continue;
                var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
                var c = a + ab * Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                float d = (c - p).sqrMagnitude;
                if (d < best) { best = d; q = c; dir = ab.normalized; ok = true; }
            }
        }
        return ok;
    }

    public void ClearDebris() { foreach (var p in pieces) { p.live = false; p.go.SetActive(false); } }
}
