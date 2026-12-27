using System.Threading;
using UnityEngine;

// The HUD's heading-up minimap in the style of Apple Maps' dark mode: the road network, the route
// in blue and the sea, around the car. A worker thread rasterises a square around a centre into a
// 640 x 640 coverage texture (r: minor roads, g: major roads, b: the route and any navigation
// route over it, a: water). Road and route values are distances clamped to a ramp of a few texels,
// so the PeakRoad/HudMap shader draws sharp, anti-aliased lines at any zoom; Draw also passes
// per-channel thresholds so line widths stay in points, not metres, when zoomed right in or out
// (lan 2026-12-27: 放大也不够大 - the fullscreen map now zooms 250 m to 11 km across, and the
// raster span follows the zoom, 1 km to 16 km, instead of always 3.2 km). The main thread uploads
// a finished texture (1.6 MB) and orders the next one when the view would reach the edge of the
// current one. The shader turns the map with the car's heading and cuts the panel's rounded
// corners. Plain data and Mathf only on the worker (no Unity objects).
public class MiniMap {
    public const int N = 640;
    const float Ramp = 2f;                             // texels from fully off to fully on

    public Texture2D Tex { get; private set; }
    public Vector2 Origin { get; private set; }        // world x, z of the texture's lower left corner
    public float Span { get; private set; } = 3200f;   // metres across the current raster
    public float Texel => Span / N;
    public bool Valid { get; private set; }
    public int Builds { get; private set; }
    public string Stats { get; private set; } = "";

    readonly Vector3[][] roads; readonly bool[] major; readonly Vector4[] box;   // box: min x, min z, max x, max z
    readonly Vector3[] route;
    Vector3[] navRoute; bool navDirty;                 // navigation route, stroked wider over the timed route
    readonly System.Func<Vector2, bool> water;
    Material mat;
    byte[] buf;
    volatile bool busy, done;
    Vector2 jobOrigin; float jobSpan; Vector3[] jobNav; string jobStats, jobError;
    static readonly int CarId = Shader.PropertyToID("_Car"), ViewId = Shader.PropertyToID("_View"),
        RectId = Shader.PropertyToID("_Rect"), ThreshId = Shader.PropertyToID("_Thresh");

    // roads: polylines in the car's frame (x, z used); major: drawn wider and lighter; route: the
    // timed route; water: true over the sea (called on the worker thread), may be null
    public MiniMap(Vector3[][] roads, bool[] major, Vector3[] route, System.Func<Vector2, bool> water) {
        this.roads = roads ?? new Vector3[0][]; this.major = major ?? new bool[this.roads.Length];
        this.route = route ?? new Vector3[0]; this.water = water;
        box = new Vector4[this.roads.Length];
        for (int i = 0; i < this.roads.Length; i++) {
            var p = this.roads[i];
            var b = new Vector4(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
            if (p != null) foreach (var q in p) { b.x = Mathf.Min(b.x, q.x); b.y = Mathf.Min(b.y, q.z); b.z = Mathf.Max(b.z, q.x); b.w = Mathf.Max(b.w, q.z); }
            box[i] = b;
        }
        buf = new byte[N * N * 4];
        Tex = new Texture2D(N, N, TextureFormat.RGBA32, false, true) { name = "minimap", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave };
        var t = Resources.Load<Material>("PeakRoad/materials/HudMap");
        if (t != null) mat = new Material(t) { name = "minimap" };
        else Debug.LogWarning("MiniMap: material PeakRoad/materials/HudMap missing, no map in the HUD");
    }

    public bool CanDraw => mat != null;

    // the navigation route (world x,z points), or null to clear it; the next raster carries it
    public void SetNavRoute(Vector2[] pts) {
        if (pts == null || pts.Length < 2) navRoute = null;
        else {
            navRoute = new Vector3[pts.Length];
            for (int i = 0; i < pts.Length; i++) navRoute[i] = new Vector3(pts[i].x, 0f, pts[i].y);
        }
        navDirty = true;
    }

    // a finished raster: upload it (main thread)
    void Upload() {
        if (!done) return;
        done = false;
        if (jobError == null) {
            Tex.SetPixelData(buf, 0); Tex.Apply(false, false);
            Origin = jobOrigin; Span = jobSpan; Valid = true; Builds++; Stats = jobStats;
        } else { Debug.LogWarning("MiniMap: " + jobError); jobError = null; }
        busy = false;
    }

    void Queue(Vector2 centre, float span) {
        jobOrigin = new Vector2(Mathf.Round(centre.x - span / 2), Mathf.Round(centre.y - span / 2));
        jobSpan = span; jobNav = navRoute; navDirty = false;
        busy = true;
        ThreadPool.QueueUserWorkItem(_ => Build());
    }

    // call every frame with the car (x, z) and heading; reachM: how far from the car the view goes
    public void Update(Vector2 car, float yaw, float reachM) {
        Upload();
        if (busy) return;
        // a new raster when the view would leave this one (or there is none yet, or the fullscreen
        // map left a different span behind, or the navigation route changed); centred a little
        // ahead of the car, which then has more road to cover before the next one
        var c = Origin + new Vector2(Span / 2, Span / 2);
        float off = Mathf.Max(Mathf.Abs(car.x - c.x), Mathf.Abs(car.y - c.y));
        if (Valid && !navDirty && Mathf.Abs(Span - 3200f) < 1f && off + reachM < Span / 2 - 60f) return;
        var fwd = new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw));
        var centre = car + fwd * Mathf.Max(0f, 1600f - reachM - 120f) * 0.6f;
        Queue(centre, 3200f);
    }

    // fullscreen map: keep a raster centred near an arbitrary point (north-up view), its span
    // following the zoom so zooming in gains detail and zooming out still has roads
    public void UpdateCentre(Vector2 centre, float reachM, float viewM) {
        Upload();
        if (busy) return;
        float want = Mathf.Clamp(viewM * 1.45f, 1000f, 16000f);
        var c = Origin + new Vector2(Span / 2, Span / 2);
        float off = Mathf.Max(Mathf.Abs(centre.x - c.x), Mathf.Abs(centre.y - c.y));
        bool fits = Valid && off + reachM < Span / 2 - 60f;
        bool scaleOk = Span > want / 1.8f && Span < want * 1.8f;
        if (fits && scaleOk && !navDirty) return;
        Queue(centre, want);
    }

    // the same raster on the calling thread (smoke test), after any running one has finished
    public string BuildNow(Vector2 centre) {
        var wait = System.Diagnostics.Stopwatch.StartNew();
        while (busy && !done && wait.ElapsedMilliseconds < 10000) Thread.Sleep(5);
        Upload();
        jobOrigin = new Vector2(Mathf.Round(centre.x - 1600f), Mathf.Round(centre.y - 1600f));
        jobSpan = 3200f; jobNav = navRoute; navDirty = false;
        busy = true; Build(); Upload();
        return Stats;
    }

    // half widths in metres, and the cap in texels the stroke uses (the shader threshold then
    // narrows or fattens the line to a point width; a capped stroke keeps the distance ramp
    // unsaturated where the threshold cuts it, even zoomed right in)
    static float HalfTexels(float halfM, float texel, float cap) => Mathf.Clamp(halfM / texel, 0.55f, cap);

    void Build() {
        try {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            System.Array.Clear(buf, 0, buf.Length);
            var o = jobOrigin;
            float span = jobSpan, texel = span / N;
            int waterTexels = 0;
            if (water != null) {                       // the sea at 4-texel blocks, smoothed up
                const int k = 4, M = N / k;
                var w = new float[M * M];
                for (int j = 0; j < M; j++) for (int i = 0; i < M; i++)
                    w[j * M + i] = water(new Vector2(o.x + (i + 0.5f) * texel * k, o.y + (j + 0.5f) * texel * k)) ? 1f : 0f;
                for (int j = 0; j < N; j++) {
                    float v = (j + 0.5f) / k - 0.5f; int j0 = Mathf.Clamp(Mathf.FloorToInt(v), 0, M - 1), j1 = Mathf.Min(M - 1, j0 + 1); float fv = Mathf.Clamp01(v - j0);
                    for (int i = 0; i < N; i++) {
                        float u = (i + 0.5f) / k - 0.5f; int i0 = Mathf.Clamp(Mathf.FloorToInt(u), 0, M - 1), i1 = Mathf.Min(M - 1, i0 + 1); float fu = Mathf.Clamp01(u - i0);
                        float a = Mathf.Lerp(Mathf.Lerp(w[j0 * M + i0], w[j0 * M + i1], fu), Mathf.Lerp(w[j1 * M + i0], w[j1 * M + i1], fu), fv);
                        if (a > 0) { buf[(j * N + i) * 4 + 3] = (byte)(a * 255f); if (a > 0.5f) waterTexels++; }
                    }
                }
            }
            int segs = 0;
            float pad = texel * 4f;
            float x0 = o.x - pad, z0 = o.y - pad, x1 = o.x + span + pad, z1 = o.y + span + pad;
            float minorHw = HalfTexels(3.5f, texel, 1.15f), majorHw = HalfTexels(5.75f, texel, 1.3f);
            for (int r = 0; r < roads.Length; r++) {
                var b = box[r]; var p = roads[r];
                if (p == null || b.z < x0 || b.x > x1 || b.w < z0 || b.y > z1) continue;
                bool big = major[r];
                for (int i = 0; i + 1 < p.Length; i++) segs += Stroke(o, texel, p[i], p[i + 1], big ? 1 : 0, big ? majorHw : minorHw);
            }
            int routeSegs = 0;
            float routeHw = HalfTexels(8f, texel, 1.25f);
            for (int i = 0; i + 1 < route.Length; i++) routeSegs += Stroke(o, texel, route[i], route[i + 1], 2, routeHw);
            int navSegs = 0;
            if (jobNav != null) {
                float navHw = HalfTexels(11f, texel, 1.8f);   // wider than the timed route under it
                for (int i = 0; i + 1 < jobNav.Length; i++) navSegs += Stroke(o, texel, jobNav[i], jobNav[i + 1], 2, navHw);
            }
            jobStats = $"{N}x{N} span {span:0} m ({texel:0.0} m/texel), {segs} road segments, {routeSegs} route, {navSegs} nav, water {waterTexels * 100f / (N * N):0}%, {sw.ElapsedMilliseconds} ms";
        } catch (System.Exception e) { jobError = e.GetType().Name + ": " + e.Message; }
        done = true;
    }

    // one segment into channel ch (0 r, 1 g, 2 b) with half width hw texels; returns 1 if drawn
    int Stroke(Vector2 o, float texel, Vector3 a3, Vector3 b3, int ch, float hw) {
        float ax = (a3.x - o.x) / texel - 0.5f, az = (a3.z - o.y) / texel - 0.5f;
        float bx = (b3.x - o.x) / texel - 0.5f, bz = (b3.z - o.y) / texel - 0.5f;
        float reach = hw + Ramp;
        int i0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ax, bx) - reach)), i1 = Mathf.Min(N - 1, Mathf.CeilToInt(Mathf.Max(ax, bx) + reach));
        int j0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(az, bz) - reach)), j1 = Mathf.Min(N - 1, Mathf.CeilToInt(Mathf.Max(az, bz) + reach));
        if (i0 > i1 || j0 > j1) return 0;
        float ex = bx - ax, ez = bz - az, l2 = ex * ex + ez * ez;
        float inv = l2 > 1e-6f ? 1f / l2 : 0f;
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++) {
                float px = i - ax, pz = j - az;
                float t = Mathf.Clamp01((px * ex + pz * ez) * inv);
                float dx = px - ex * t, dz = pz - ez * t;
                float d = Mathf.Sqrt(dx * dx + dz * dz);
                float v = 0.5f + (hw - d) / Ramp;
                if (v <= 0f) continue;
                int k = (j * N + i) * 4 + ch;
                byte val = (byte)(Mathf.Min(1f, v) * 255f);
                if (val > buf[k]) buf[k] = val;
            }
        return 1;
    }

    // draw into a GUI rect (pixels, inside OnGUI's Repaint): the car at pivot (0..1 across, 0..1 up
    // from the bottom), viewM metres across ptW points, corners rounded by radiusPx
    public void Draw(Rect px, Vector2 car, float yaw, float viewM, Vector2 pivot, float radiusPx, float opacity = 1f, float ptW = 0f) {
        if (mat == null || Event.current.type != EventType.Repaint) return;
        var uv = Valid ? (car - Origin) / Span : new Vector2(-10f, -10f);   // nothing yet: plain land
        mat.SetVector(CarId, new Vector4(uv.x, uv.y, Mathf.Cos(yaw), Mathf.Sin(yaw)));
        mat.SetVector(ViewId, new Vector4(viewM / Span, px.width / Mathf.Max(1f, px.height), pivot.x, pivot.y));
        mat.SetVector(RectId, new Vector4(px.width, px.height, radiusPx, opacity));
        // line widths in points at any zoom: threshold t cuts the distance ramp at the desired
        // half width (see HalfTexels); zoomed out the cap keeps lines visible, zoomed in the
        // floor keeps them from covering the map
        float mPerPt = viewM / Mathf.Max(1f, ptW > 0f ? ptW : px.width / 3f);
        float Thresh(float halfM, float cap, float targetHalfPt, float minHalfM) {
            float hwTex = HalfTexels(halfM, Texel, cap);
            float wantM = Mathf.Clamp(targetHalfPt * mPerPt, minHalfM, halfM * 2.5f);
            return Mathf.Clamp(0.5f + (hwTex - wantM / Texel) / Ramp, 0.04f, 0.93f);
        }
        float routeT = Thresh(8f, 1.25f, 2.2f, 1.1f);
        mat.SetVector(ThreshId, new Vector4(
            Thresh(3.5f, 1.15f, 1.0f, 0.7f),
            Thresh(5.75f, 1.3f, 1.5f, 0.9f),
            routeT,
            Mathf.Max(0.03f, routeT - 0.28f)));
        Graphics.DrawTexture(px, Tex, mat);
    }

    public void Dispose() {
        if (Tex != null) Object.Destroy(Tex);
        if (mat != null) Object.Destroy(mat);
    }
}
