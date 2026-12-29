using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

// Navigation over the corridor road network (lan 2026-12-27): the graph is every road polyline
// point, points shared between ways (OSM nodes, same x/z to 5 cm, as Traffic's junctions) merged
// into one node; each polyline segment is an edge, one-way roads (OneWayFlag) only in the
// polyline's direction. A* shortest path (edge cost = length, with a small class penalty so a
// near-equal main road wins over an alley), graph build and searches on worker threads, results
// handed back through a queue the main thread drains (Poll). Plain data only off the main thread.
public class NavRoute {
    public bool Ready { get; private set; }
    public string Stats { get; private set; } = "";
    public string Error { get; private set; }

    // graph (written by the build worker, read by search workers after Ready)
    float[] nx, nz;                 // node positions
    int[] head, edgeTo, edgeNext;   // adjacency as linked lists
    float[] edgeCost;
    // segments for snapping a point to the network
    float[] sax, saz, sbx, sbz;
    int[] segA, segB;
    bool[] segOneWay;
    readonly Dictionary<long, List<int>> segGrid = new Dictionary<long, List<int>>();
    const float Cell = 128f;

    readonly Queue<Action> done = new Queue<Action>();
    readonly object gate = new object();
    int searchSeq;                  // only the newest search's result is delivered

    static long Key(float x, float z) => ((long)Mathf.RoundToInt(x * 20f) << 32) ^ (uint)Mathf.RoundToInt(z * 20f);
    static long CellKey(float x, float z) => ((long)Mathf.FloorToInt(x / Cell) << 32) ^ (uint)Mathf.FloorToInt(z / Cell);

    public NavRoute(List<CorridorWorld.RoadInfo> roads) {
        // snapshot the polylines (the world keeps its own; pts arrays are not mutated after load)
        var snap = new List<CorridorWorld.RoadInfo>(roads);
        ThreadPool.QueueUserWorkItem(_ => Build(snap));
    }

    void Build(List<CorridorWorld.RoadInfo> roads) {
        try {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var id = new Dictionary<long, int>();
            var px = new List<float>(); var pz = new List<float>();
            var eFrom = new List<int>(); var eTo = new List<int>(); var eCost = new List<float>();
            var sAx = new List<float>(); var sAz = new List<float>(); var sBx = new List<float>(); var sBz = new List<float>();
            var sA = new List<int>(); var sB = new List<int>(); var sOne = new List<bool>();
            int Node(Vector3 p) {
                long k = Key(p.x, p.z);
                if (id.TryGetValue(k, out int i)) return i;
                i = px.Count; id[k] = i; px.Add(p.x); pz.Add(p.z);
                return i;
            }
            foreach (var r in roads) {
                if (r.pts == null || r.pts.Length < 2) continue;
                bool one = (r.flags & CorridorWorld.OneWayFlag) != 0;
                float factor = 1f + Mathf.Min(5, (int)r.cls) * 0.02f;   // near-equal: prefer the bigger road
                for (int i = 0; i + 1 < r.pts.Length; i++) {
                    var a = r.pts[i]; var b = r.pts[i + 1];
                    float dx = b.x - a.x, dz = b.z - a.z;
                    float len = Mathf.Sqrt(dx * dx + dz * dz);
                    if (len < 0.05f) continue;
                    int na = Node(a), nb = Node(b);
                    if (na == nb) continue;
                    eFrom.Add(na); eTo.Add(nb); eCost.Add(len * factor);
                    if (!one) { eFrom.Add(nb); eTo.Add(na); eCost.Add(len * factor); }
                    sAx.Add(a.x); sAz.Add(a.z); sBx.Add(b.x); sBz.Add(b.z);
                    sA.Add(na); sB.Add(nb); sOne.Add(one);
                }
            }
            nx = px.ToArray(); nz = pz.ToArray();
            head = new int[nx.Length];
            for (int i = 0; i < head.Length; i++) head[i] = -1;
            edgeTo = eTo.ToArray(); edgeCost = eCost.ToArray(); edgeNext = new int[eTo.Count];
            for (int e = 0; e < eTo.Count; e++) { edgeNext[e] = head[eFrom[e]]; head[eFrom[e]] = e; }
            sax = sAx.ToArray(); saz = sAz.ToArray(); sbx = sBx.ToArray(); sbz = sBz.ToArray();
            segA = sA.ToArray(); segB = sB.ToArray(); segOneWay = sOne.ToArray();
            for (int s = 0; s < sax.Length; s++) {
                // register in every cell the segment's box touches (segments are short; a few are long)
                int x0 = Mathf.FloorToInt(Mathf.Min(sax[s], sbx[s]) / Cell), x1 = Mathf.FloorToInt(Mathf.Max(sax[s], sbx[s]) / Cell);
                int z0 = Mathf.FloorToInt(Mathf.Min(saz[s], sbz[s]) / Cell), z1 = Mathf.FloorToInt(Mathf.Max(saz[s], sbz[s]) / Cell);
                if ((x1 - x0 + 1) * (z1 - z0 + 1) > 64) { x1 = x0; z1 = z0; }   // freak long segment: start cell only, snap may miss it
                for (int cx = x0; cx <= x1; cx++)
                    for (int cz = z0; cz <= z1; cz++) {
                        long k = ((long)cx << 32) ^ (uint)cz;
                        if (!segGrid.TryGetValue(k, out var l)) segGrid[k] = l = new List<int>();
                        l.Add(s);
                    }
            }
            Stats = $"{nx.Length} nodes, {edgeTo.Length} directed edges, {sax.Length} segments, built {sw.ElapsedMilliseconds} ms";
            Ready = true;
        } catch (Exception e) { Error = e.GetType().Name + ": " + e.Message; }
    }

    // nearest points on the network within maxDist, closest first. Several candidates, not
    // one: the nearest segment can be the wrong carriageway of a one-way pair, a ramp, or a
    // bridge deck over the road meant, and then no route exists to it at all.
    struct Snap { public int seg; public float t, dist; public Vector2 at; }
    List<Snap> SnapList(Vector2 p, float maxDist, int maxCount) {
        var found = new List<Snap>();
        int rings = Mathf.CeilToInt(maxDist / Cell);
        int cx = Mathf.FloorToInt(p.x / Cell), cz = Mathf.FloorToInt(p.y / Cell);
        var seenSeg = new HashSet<int>();
        for (int gx = cx - rings; gx <= cx + rings; gx++)
            for (int gz = cz - rings; gz <= cz + rings; gz++) {
                if (!segGrid.TryGetValue(((long)gx << 32) ^ (uint)gz, out var l)) continue;
                foreach (int s in l) {
                    if (!seenSeg.Add(s)) continue;
                    float ex = sbx[s] - sax[s], ez = sbz[s] - saz[s];
                    float l2 = ex * ex + ez * ez; if (l2 < 1e-4f) continue;
                    float t = Mathf.Clamp01(((p.x - sax[s]) * ex + (p.y - saz[s]) * ez) / l2);
                    float qx = sax[s] + ex * t, qz = saz[s] + ez * t;
                    float d = Mathf.Sqrt((p.x - qx) * (p.x - qx) + (p.y - qz) * (p.y - qz));
                    if (d <= maxDist) found.Add(new Snap { seg = s, t = t, dist = d, at = new Vector2(qx, qz) });
                }
            }
        found.Sort((a, b) => a.dist.CompareTo(b.dist));
        var picked = new List<Snap>();
        foreach (var c in found) {
            bool near = false;
            foreach (var q in picked) if ((q.at - c.at).sqrMagnitude < 16f) { near = true; break; }
            if (!near) picked.Add(c);
            if (picked.Count >= maxCount) break;
        }
        return picked;
    }

    // plan from -> dest (world x,z); yaw is the car's heading (a start against the heading costs
    // extra, so the route does not begin with a U-turn when the other way round is near-equal).
    // onDone(path points x,z or null, length m, error or null) runs on the main thread via Poll.
    public void Plan(Vector2 from, float yaw, Vector2 dest, Action<Vector2[], float, string> onDone) {
        int seq = Interlocked.Increment(ref searchSeq);
        ThreadPool.QueueUserWorkItem(_ => {
            Vector2[] path = null; float length = 0f; string err = null;
            try {
                // the graph may still be building on first use: wait for it here, not on the main thread
                var wait = System.Diagnostics.Stopwatch.StartNew();
                while (!Ready && Error == null && wait.ElapsedMilliseconds < 30000) Thread.Sleep(10);
                if (!Ready) err = Error ?? "路网还没准备好";
                else path = Search(from, yaw, dest, out length, out err);
            } catch (Exception e) { err = e.GetType().Name + ": " + e.Message; }
            lock (gate) done.Enqueue(() => { if (seq == searchSeq) onDone(path, length, err); });
        });
    }

    // call on the main thread every frame
    public void Poll() {
        while (true) {
            Action a;
            lock (gate) { if (done.Count == 0) return; a = done.Dequeue(); }
            a();
        }
    }

    Vector2[] Search(Vector2 from, float yaw, Vector2 dest, out float length, out string err) {
        length = 0f; err = null;
        var starts = SnapList(from, 400f, 12);
        if (starts.Count == 0) { err = "附近没有路"; return null; }
        var goals = SnapList(dest, 400f, 16);
        if (goals.Count == 0) { err = "目的地附近没有路，换个地点"; return null; }
        float SegLen(int s) { float dx = sbx[s] - sax[s], dz = sbz[s] - saz[s]; return Mathf.Sqrt(dx * dx + dz * dz); }
        // same segment, reachable directly (start and destination on one stretch of road)
        float directLen = float.MaxValue; Vector2 directA = default, directB = default;
        foreach (var s0 in starts) foreach (var s1 in goals) {
            if (s0.seg != s1.seg || (segOneWay[s0.seg] && s1.t < s0.t)) continue;
            float l = Mathf.Abs(s1.t - s0.t) * SegLen(s0.seg) + (s0.dist + s1.dist) * 2f;
            if (l < directLen) { directLen = l; directA = s0.at; directB = s1.at; }
        }
        int n = nx.Length;
        var g = new float[n]; var came = new int[n]; var closed = new bool[n];
        for (int i = 0; i < n; i++) { g[i] = float.MaxValue; came[i] = -1; }
        var seedAt = new Dictionary<int, Vector2>();   // seed node -> where the route joins the road
        // binary heap of (f, node)
        var heapF = new List<float>(); var heapN = new List<int>();
        void Push(float f, int node) {
            heapF.Add(f); heapN.Add(node);
            int i = heapF.Count - 1;
            while (i > 0) { int par = (i - 1) / 2; if (heapF[par] <= heapF[i]) break;
                (heapF[par], heapF[i]) = (heapF[i], heapF[par]); (heapN[par], heapN[i]) = (heapN[i], heapN[par]); i = par; }
        }
        int Pop(out float f) {
            f = heapF[0]; int node = heapN[0], last = heapF.Count - 1;
            heapF[0] = heapF[last]; heapN[0] = heapN[last];
            heapF.RemoveAt(last); heapN.RemoveAt(last);
            int i = 0;
            while (true) {
                int l = 2 * i + 1, r = l + 1, m = i;
                if (l < heapF.Count && heapF[l] < heapF[m]) m = l;
                if (r < heapF.Count && heapF[r] < heapF[m]) m = r;
                if (m == i) break;
                (heapF[m], heapF[i]) = (heapF[i], heapF[m]); (heapN[m], heapN[i]) = (heapN[i], heapN[m]); i = m;
            }
            return node;
        }
        float H(int node) { float dx = nx[node] - dest.x, dz = nz[node] - dest.y; return Mathf.Max(0f, Mathf.Sqrt(dx * dx + dz * dz) - 60f); }   // -60: snap penalties make the raw distance inadmissible by a little
        var fwd = new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw));
        foreach (var s0 in starts) {
            float len0 = SegLen(s0.seg);
            var dir0 = new Vector2(sbx[s0.seg] - sax[s0.seg], sbz[s0.seg] - saz[s0.seg]) / Mathf.Max(0.01f, len0);
            void Seed(int node, float cost, Vector2 travel) {
                if (Vector2.Dot(travel, fwd) < -0.3f) cost += 40f;   // starts against the heading: a U-turn
                if (cost < g[node]) { g[node] = cost; came[node] = -2; seedAt[node] = s0.at; Push(cost + H(node), node); }
            }
            Seed(segB[s0.seg], s0.dist * 2f + (1f - s0.t) * len0, dir0);
            if (!segOneWay[s0.seg]) Seed(segA[s0.seg], s0.dist * 2f + s0.t * len0, -dir0);
        }
        // arrival: node -> (extra cost to the snapped destination point, that point)
        var arrive = new Dictionary<int, (float cost, Vector2 at)>();
        foreach (var s1 in goals) {
            float len1 = SegLen(s1.seg);
            void Arrive(int node, float cost) {
                cost += s1.dist * 2f;
                if (!arrive.TryGetValue(node, out var old) || cost < old.cost) arrive[node] = (cost, s1.at);
            }
            Arrive(segA[s1.seg], s1.t * len1);
            if (!segOneWay[s1.seg]) Arrive(segB[s1.seg], (1f - s1.t) * len1);
        }
        float bestTotal = float.MaxValue; int bestNode = -1; Vector2 bestAt = default;
        while (heapF.Count > 0) {
            int node = Pop(out float f);
            if (closed[node]) continue;
            if (f >= bestTotal) break;                 // nothing left can beat the found route
            closed[node] = true;
            if (arrive.TryGetValue(node, out var ar)) {
                float tot = g[node] + ar.cost;
                if (tot < bestTotal) { bestTotal = tot; bestNode = node; bestAt = ar.at; }
            }
            for (int e = head[node]; e >= 0; e = edgeNext[e]) {
                int to = edgeTo[e];
                if (closed[to]) continue;
                float ng = g[node] + edgeCost[e];
                if (ng < g[to]) { g[to] = ng; came[to] = node; Push(ng + H(to), to); }
            }
        }
        if (bestNode < 0 && directLen == float.MaxValue) { err = "没有路线（单行道或路网不连通）"; return null; }
        if (directLen <= bestTotal) {
            length = Vector2.Distance(directA, directB);
            return new[] { directA, directB };
        }
        var rev = new List<Vector2>();
        int seedNode = bestNode;
        for (int node = bestNode; node >= 0; node = came[node]) { rev.Add(new Vector2(nx[node], nz[node])); seedNode = node; }
        rev.Reverse();
        var path = new List<Vector2> { seedAt.TryGetValue(seedNode, out var sa) ? sa : rev[0] };
        foreach (var p in rev) if ((p - path[path.Count - 1]).sqrMagnitude > 1f) path.Add(p);
        if ((bestAt - path[path.Count - 1]).sqrMagnitude > 1f) path.Add(bestAt);
        else path[path.Count - 1] = bestAt;
        length = 0f;
        for (int i = 0; i + 1 < path.Count; i++) length += Vector2.Distance(path[i], path[i + 1]);
        return path.ToArray();
    }

    // distance from p to the path near progress index seg (searched in a window around it, so a
    // route that passes near itself does not snap progress backwards); also the metres left.
    // Returns the new progress segment.
    public static int Track(Vector2[] path, float[] cum, int seg, Vector2 p, out float off, out float remain) {
        off = float.MaxValue; remain = 0f;
        if (path == null || path.Length < 2) return 0;
        // window by DISTANCE along the route, not point count (fix159):
        // +400 points can be kilometres on a cross-border route, so a
        // deviating car matched a later leg of its own route, off read
        // small and deviation replanning never fired (lan: 深港全程
        // 偏离不会重新计算). -150 m .. +300 m around progress only.
        seg = Mathf.Clamp(seg, 0, path.Length - 2);
        int lo = seg, hi = lo;
        while (lo > 0 && cum[seg] - cum[lo] < 150f) lo--;
        while (hi < path.Length - 2 && cum[hi] - cum[seg] < 300f) hi++;
        int bestSeg = seg; float bestAlong = 0f;
        for (int i = lo; i <= hi; i++) {
            var a = path[i]; var e = path[i + 1] - a;
            float l2 = e.sqrMagnitude; if (l2 < 1e-4f) continue;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, e) / l2);
            float d = Vector2.Distance(p, a + e * t);
            if (d < off) { off = d; bestSeg = i; bestAlong = t * Mathf.Sqrt(l2); }
        }
        // far from the window (teleported): search the whole path once,
        // but only accept a match that is actually ON the route (<25 m);
        // otherwise keep the window distance so deviation replanning
        // fires instead of progress snapping to a distant leg (fix159)
        if (off > 200f && (lo > 0 || hi < path.Length - 2)) {
            float winOff = off; int winSeg = bestSeg; float winAlong = bestAlong;
            for (int i = 0; i + 1 < path.Length; i++) {
                if (i >= lo && i <= hi) continue;
                var a = path[i]; var e = path[i + 1] - a;
                float l2 = e.sqrMagnitude; if (l2 < 1e-4f) continue;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, e) / l2);
                float d = Vector2.Distance(p, a + e * t);
                if (d < off) { off = d; bestSeg = i; bestAlong = t * Mathf.Sqrt(l2); }
            }
            if (off >= 25f) { off = winOff; bestSeg = winSeg; bestAlong = winAlong; }
        }
        remain = Mathf.Max(0f, cum[cum.Length - 1] - cum[bestSeg] - bestAlong);
        return bestSeg;
    }

    public static float[] Cumulative(Vector2[] path) {
        var cum = new float[path.Length];
        for (int i = 1; i < path.Length; i++) cum[i] = cum[i - 1] + Vector2.Distance(path[i - 1], path[i]);
        return cum;
    }
}
