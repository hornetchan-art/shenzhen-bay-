using System.Collections.Generic;
using UnityEngine;

// Sea circuit (lan 2026-12-20/21): Zhuhai International Circuit layout
// shape at 1:1 scale, code-generated, not Blender. Fine-tuned to lan's
// yellow sketch on his device screenshot (2026-12-21 22:48, "大概这样
// 可以吗 你懂不懂什么叫微调"): small adjustments only - from the fix29
// position shifted 60 m west / 80 m south and rotated 3 degrees, so the
// top tucks south of the stadium dome, the east main straight sits
// inside the coast road, the S-section runs through the middle and the
// bottom loop reaches west, all in the open land between the west road,
// Binhai Ave and the coast road. Measured from the centreline below
// (Catmull-Rom, 16 subdivisions): lap 4.285 km (real 4.319 km, 99.2%),
// main straight 900 m, footprint x 510..1267, z -1795..-475 in
// Shenzhen-local metres. Offline vs game_data: road-crossing samples
// 4 (fix29: 17, fix25: 64), buildings suppressed 3, the 246 m tower
// east of Chunsun (footprint x 748..794, z -780..-734) explicitly
// protected, ~90 m clear of the centreline.
// Raised +5 m on a BRIDGE deck built to the ROAD BRIDGE standard
// (lan 2026-12-22, device screenshot under the circuit with a road
// bridge behind: "两个桥一样吗 边缘会掉落 柱子也能过 跟桥一样的
// 建造标准 当然柱子可以少一点"): concrete parapet with the road
// bridges' exact profile (sloped foot, 0.85 m face, outer face down
// to the -1.1 m soffit), steel railing on top (Rails.Railing), CC0
// concrete PBR material, twin 1.6 m square piers at longer spans
// registered in CorridorWorld's pier collision (solid, like road
// piers). The parapet is a solid wall (SeaContain): the car cannot
// fall off the edge. NO infield landscaping (lan: 内场没有草地
// 赛道就是赛道), white-sand texture beach on the sea/inlet edge.
// Trees on the track are moved aside, not deleted. Layout only, no
// ZIC name/branding. Not part of OSM network.
// fix33 (lan 2026-12-22 device photos: 引道从这里进入停车区 pit房？
// 过渡修自然一点 怪怪的 赛道到引道那里就掉下去 墙也有bug): the old
// Chunsun ramp merged into T1 at ~135 degrees through a ~64 m parapet
// opening, and the ramp surface test used a fixed 5.2 m radius under a
// deck up to 6.5 m half width, so the car fell at the junction. Now:
// a pit lane inside T1 (samples 58..108, entry/exit tapers, pit wall
// between track and lane), a pit building south of it, a ground
// parking apron in lan's white-marked infield south of the east-west
// road (the road band is z -662..-698 in game_data, so the apron is
// z -800..-710, x 1010..1180), and an access ramp from the parking
// area across that road at grade, then rising (grade < 12%) to merge
// tangentially westbound into the pit lane east end. Surface and
// containment are one union over circuit + pit lane + ramp + parking
// with each deck's real half width; parapet openings only where decks
// actually join, with tapered end returns.
// fix34 (lan 2026-12-22 15:12, pointing at the ground_17 parking
// aerial normalised x0.223 y0.574, west of the parking area beside
// the west S-section: "我说的是从这里上赛道"): the main circuit
// access is a WEST ramp from the existing west road (the small loop
// west of the S-section, south end ~(820,-728) in game_data) through
// lan's marked point (~848,-740 back-projected from the ground_17
// camera), rising east then south-east outside the S-section and
// merging tangentially into the circuit at samples 146..157 (on the
// centreline at 157, tail overlapping to 162). Length ~211 m, rise
// over ~150 m, grade well under 12%. Outside parapet opening only
// samples 142..156 with tapered returns. The fix33 parking->pit
// ramp is KEPT as pit/parking access (east side, no conflict): pit
// lane, pit building and parking stay reachable exactly as fix33,
// and the west ramp is the direct road->circuit entry. Protected
// 246 m tower is ~31 m from the west ramp centreline, untouched.
// fix35 (lan 2026-12-22 16:21, white-painted west infield between
// the west road and the S-bend: 从这边接入路网 全部都在这边): ALL
// access/parking/pit moves WEST, superseding the fix33 east parking
// (x1010..1180 z-800..-710), T1 pit lane/building (samples 58..108)
// and east ramp, which are REMOVED (east ground restored, T1
// parapet/edge lines continuous both sides, no stubs). Pit lane now
// OUTSIDE (+side, north) the west section, samples 156..192: entry
// taper 156-168 (just after the west-ramp merge 146-157, so access
// traffic can enter the pit), parallel 168-180, exit taper 180-192,
// centre offset Edge+0.5 -> Edge+6.0, half 4.5 m, same deck height.
// The circuit outside parapet is the pit wall, openings ONLY at the
// west merge (142..156) and pit entry/exit crossings (162..168,
// 182..188), tapered returns. Pit building samples 168..180 at
// Edge+17 (+side), garage doors facing the pit lane, solid; >90 m
// from the protected tower. Parking apron ground level x655..752
// z-872..-798 (game_data: the suggested x665..785 box is cut by the
// diagonal west-road legs at its east/south edges, so the apron sits
// west of them) with entry strip x752..802 z-830..-814 east to the
// west road at grade. Route: parking <-> west road <-> west ramp
// <-> circuit <-> pit (no direct pit-parking deck: the circuit
// itself lies between pit lane and parking, a connector would cross
// it; the west-road route is the natural one).
// fix37 (lan 2026-12-22 replying to the fix35 west aerial: 接入道路
// 那么难吗 停车场是怎么回事): the fix35 apron sat WEST of the west
// road under Chunsun (680,-798 at its NW corner), so it read as the
// tower's podium lot and its entry strip cut diagonally across the
// road legs - not as circuit parking in lan's white-painted west
// infield. Parking moves EAST of the west road into that infield:
// apron x842..892 z-834..-786, clear open ground south of the west
// ramp (NE corner ~10 m from its centreline), north of the pit
// building (SE corner ~6 m clear), no building/road overlap, the
// protected 246 m tower (x748..794 z-780..-734, west of the road)
// untouched. Entrance is a straight T-junction off the west road:
// entry band x782..842 z-820..-808 crossing both road legs at grade
// with a flared mouth (x782..812 widening to z-824..-804), aligned
// with the internal east-west aisle. Chain reads in aerial: west
// road -> parking entrance (east), west road -> ramp (north-east)
// -> circuit -> pit. Old west-of-road apron removed, ground restored.
public static class SeaCircuitArea {
    // control points, Shenzhen-local metres (x east, z north): fine-tuned
    // to lan's yellow sketch (-60 W / -80 S / -3 deg from fix29)
    public static readonly Vector2[] ControlPts = {
        new Vector2(1220,-1534), new Vector2(1236,-1234), new Vector2(1251,-934), new Vector2(1267,-635),   // main straight 900 m
        new Vector2(1243,-518), new Vector2(1130,-477), new Vector2(989,-490), new Vector2(865,-574),    // T1/T2 south of stadium
        new Vector2(906,-741), new Vector2(959,-784), new Vector2(986,-830), new Vector2(919,-872),
        new Vector2(804,-876), new Vector2(882,-1010), new Vector2(1086,-1131), new Vector2(1111,-1318), // esses + infield
        new Vector2(924,-1458), new Vector2(673,-1375), new Vector2(534,-1533), new Vector2(517,-1672),  // back straight + SW hairpin
        new Vector2(612,-1757), new Vector2(821,-1785), new Vector2(1016,-1788), new Vector2(1137,-1689),
        new Vector2(1191,-1612),   // final corners
    };
    static Vector2[] centreline;
    // smoothed closed centreline (Catmull-Rom, 16 subdivisions, ~12 m samples,
    // min corner radius ~20 m: no polygonal kinks)
    public static Vector2[] Centreline {
        get {
            if (centreline != null) return centreline;
            var pts = new List<Vector2>();
            int n = ControlPts.Length;
            for (int i = 0; i < n; i++) {
                var p0 = ControlPts[(i + n - 1) % n]; var p1 = ControlPts[i];
                var p2 = ControlPts[(i + 1) % n]; var p3 = ControlPts[(i + 2) % n];
                for (int k = 0; k < 16; k++) {
                    float t = k / 16f, t2 = t * t, t3 = t2 * t;
                    pts.Add(0.5f * ((2f * p1) + (-p0 + p2) * t +
                            (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                            (-p0 + 3f * p1 - 3f * p2 + p3) * t3));
                }
            }
            centreline = pts.ToArray();
            return centreline;
        }
    }
    public static float LapLength {
        get {
            var c = Centreline; float L = 0f;
            for (int i = 0; i < c.Length; i++) L += Vector2.Distance(c[i], c[(i + 1) % c.Length]);
            return L;
        }
    }
    // distance from a Shenzhen-local point to the centreline
    public static float Dist(Vector2 p) {
        if (p.x < 380f || p.x > 1400f || p.y < -1950f || p.y > -330f) return 9999f;
        var c = Centreline; float best = float.MaxValue;
        for (int i = 0; i < c.Length; i++) {
            var a = c[i]; var ab = c[(i + 1) % c.Length] - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            float d = (a + ab * t - p).sqrMagnitude;
            if (d < best) best = d;
        }
        return Mathf.Sqrt(best);
    }
    // nearest centreline point + the right-hand side direction there
    public static float Nearest(Vector2 p, out Vector2 closest, out Vector2 side) {
        closest = p; side = Vector2.right;
        if (p.x < 380f || p.x > 1400f || p.y < -1950f || p.y > -330f) return 9999f;
        var c = Centreline; float best = float.MaxValue;
        for (int i = 0; i < c.Length; i++) {
            var a = c[i]; var ab = c[(i + 1) % c.Length] - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            var q = a + ab * t; float d = (q - p).sqrMagnitude;
            if (d < best) {
                best = d; closest = q;
                var dir = ab.normalized; side = new Vector2(dir.y, -dir.x);   // right of travel
            }
        }
        return Mathf.Sqrt(best);
    }
    // a tree on the track moves aside (lan: 赛道有树就移到旁边), never
    // deleted: pushed perpendicular to just outside the guardrail
    // (deck edge ~13 m from the centreline at the widest kerb)
    public static bool MovedAside(Vector2 p, float clearance, out Vector2 moved) {
        moved = p;
        // west access ramp footprint (fix34): trees move aside, never deleted
        if (p.x > 760f && p.x < 1030f && p.y > -890f && p.y < -660f &&
            DistToLine(p, WestRampLineLocal(), out var qw) < 11f) {
            var away = p - qw;
            moved = qw + (away.sqrMagnitude > 1f ? away.normalized
                                                 : new Vector2(0f, -1f)) * 14f;
            return true;
        }
        // west pit/parking footprint (fix35): trees move aside,
        // never deleted
        if (p.x > 600f && p.x < 1030f && p.y > -950f && p.y < -660f) {
            if (InParking(p)) { moved = new Vector2(ParkMax.x + 12f, p.y); return true; }   // east, clear of pit lane south
            if (DistToLine(p, PitBuildingLocal(), out var qb) < 15f) {
                var away = p - qb;
                moved = qb + (away.sqrMagnitude > 1f ? away.normalized
                                                     : new Vector2(0f, -1f)) * 18f;
                return true;
            }
            if (DistToLine(p, PitLineLocal(), out var qp) < 9f) {
                var away = p - qp;
                moved = qp + (away.sqrMagnitude > 1f ? away.normalized
                                                     : new Vector2(0f, 1f)) * 13f;
                return true;
            }
        }
        float d = Nearest(p, out var q, out var side);
        if (d >= clearance) return false;
        float sgn = Vector2.Dot(p - q, side) >= 0f ? 1f : -1f;
        moved = q + side * (sgn * (clearance + 3f));
        return true;
    }
    // west pit lane / pit building / parking footprints (fix35/37,
    // Shenzhen-local), for building suppression and tree moves.
    // Parking apron EAST of the west road in lan's white-painted
    // infield (fix37), entry band west across both road legs at
    // grade, flared mouth at the road (see InParking).
    public static readonly Vector2 ParkMin = new Vector2(842f, -834f);
    public static readonly Vector2 ParkMax = new Vector2(892f, -786f);
    public static readonly Vector2 ParkEntryMin = new Vector2(782f, -820f);
    public static readonly Vector2 ParkEntryMax = new Vector2(842f, -808f);
    public const int PitFirst = 156, PitLast = 192;   // centreline samples
    static Vector2 SideAt(int i) {
        var c = Centreline; int n = c.Length;
        var d = c[(i + 1) % n] - c[(i + n - 1) % n];
        return new Vector2(d.y, -d.x).normalized;   // +side = outside
    }
    // pit lane centreline (local, approx Edge+6 outside; Edge ~9.5)
    public static Vector2[] PitLineLocal() {
        var c = Centreline; var pts = new Vector2[PitLast - PitFirst + 1];
        for (int i = PitFirst; i <= PitLast; i++) {
            float off = 15.5f;
            if (i < 168) off = Mathf.Lerp(10f, 15.5f, (i - PitFirst) / 12f);
            if (i > 180) off = Mathf.Lerp(15.5f, 10f, (i - 180) / 12f);
            pts[i - PitFirst] = c[i] + SideAt(i) * off;
        }
        return pts;
    }
    // pit building centreline (local, samples 168..180, ~Edge+17 outside)
    public static Vector2[] PitBuildingLocal() {
        var c = Centreline; var pts = new Vector2[13];
        for (int i = 168; i <= 180; i++) pts[i - 168] = c[i] + SideAt(i) * 26.5f;
        return pts;
    }
    // west access ramp (fix34, lan: 从这里上赛道): west road south
    // end -> lan's marked point (848,-740) -> outside the S-section
    // -> tangential merge samples 146 (offset 14) / 152 (offset 6) /
    // 157 (centreline) / 162 (tail overlap, same height merge)
    public const int WestMergeSample = 152;
    public static readonly Vector2[] WestRampCtrl = {
        new Vector2(820,-728), new Vector2(848,-740),
        new Vector2(878,-758), new Vector2(908,-788),
    };
    public static Vector2[] WestRampLineLocal() {
        var c = Centreline;
        Vector2 Off(int i, float o) => c[i] + SideAt(i) * o;   // +side = outside
        return new[] { WestRampCtrl[0], WestRampCtrl[1], WestRampCtrl[2],
                       WestRampCtrl[3], Off(146, 14f), Off(152, 6f),
                       c[157], c[162] };
    }
    static float DistToLine(Vector2 p, Vector2[] line, out Vector2 closest) {
        closest = p; float best = float.MaxValue;
        for (int i = 0; i + 1 < line.Length; i++) {
            var a = line[i]; var ab = line[i + 1] - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) /
                                    Mathf.Max(1e-4f, ab.sqrMagnitude));
            var q = a + ab * t; float d = (q - p).sqrMagnitude;
            if (d < best) { best = d; closest = q; }
        }
        return Mathf.Sqrt(best);
    }
    public static bool InParking(Vector2 p) {
        if (p.x >= ParkMin.x && p.x <= ParkMax.x &&
            p.y >= ParkMin.y && p.y <= ParkMax.y) return true;
        if (p.x >= ParkEntryMin.x && p.x <= ParkEntryMax.x &&
            p.y >= ParkEntryMin.y && p.y <= ParkEntryMax.y) return true;
        // flared entrance mouth at the west road: x782..812 widening
        // from the 12 m entry band to 20 m at the road (tapered
        // transition, no square corners at the junction)
        if (p.x >= 782f && p.x <= 812f) {
            float half = Mathf.Lerp(10f, 6f, (p.x - 782f) / 30f);
            if (Mathf.Abs(p.y + 814f) <= half) return true;
        }
        return false;
    }

    // inside the circuit loop
    public static bool Inside(Vector2 p) {
        if (p.x < 470f || p.x > 1330f || p.y < -1860f || p.y > -400f) return false;
        var c = Centreline; bool inside = false;
        for (int i = 0; i < c.Length; i++) {
            var a = c[i]; var b = c[(i + 1) % c.Length];
            if ((a.y > p.y) != (b.y > p.y) &&
                p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
        }
        return inside;
    }
    public const float BuildingMargin = 25f;
    // building footprint (flat [x,z,...]) within BuildingMargin of the
    // centreline: suppressed so the raised
    // bridge circuit fits (lan: 把建筑去掉). The tower east of Chunsun
    // is explicitly protected (lan: 不要动我这栋楼).
    public static bool BuildingSuppressed(IList<float> p) {
        if (p == null || p.Count < 6) return false;
        float mnx = float.MaxValue, mnz = float.MaxValue, mxx = -mnx, mxz = -mnz;
        var centroid = Vector2.zero; int cnt = 0;
        for (int i = 0; i + 1 < p.Count; i += 2) {
            mnx = Mathf.Min(mnx, p[i]); mxx = Mathf.Max(mxx, p[i]);
            mnz = Mathf.Min(mnz, p[i + 1]); mxz = Mathf.Max(mxz, p[i + 1]);
            centroid += new Vector2(p[i], p[i + 1]); cnt++;
        }
        if (mxx < 380f || mnx > 1400f || mxz < -1950f || mnz > -330f) return false;
        if (cnt > 0) {
            var c0 = centroid / cnt;
            // protected: the 246 m tower immediately east of Chunsun
            if (c0.x > 735f && c0.x < 810f && c0.y > -795f && c0.y < -720f) return false;
        }
        for (int i = 0; i + 1 < p.Count; i += 2) {
            var v = new Vector2(p[i], p[i + 1]);
            var w = new Vector2(p[(i + 2) % p.Count], p[(i + 3) % p.Count]);
            if (Dist(v) < BuildingMargin || Dist((v + w) * 0.5f) < BuildingMargin) return true;
            // west pit lane / pit building / parking footprint (fix35;
            // protected tower already returned above, never suppressed)
            if (InParking(v)) return true;
            if (v.x > 600f && v.x < 1030f && v.y > -950f && v.y < -660f &&
                (DistToLine(v, PitBuildingLocal(), out _) < 13f ||
                 DistToLine(v, PitLineLocal(), out _) < 9f)) return true;
            // west access ramp footprint (fix34; protected tower
            // already returned above, ~31 m clear of the centreline)
            if (v.x > 760f && v.x < 1030f && v.y > -890f && v.y < -660f &&
                DistToLine(v, WestRampLineLocal(), out _) < 11f) return true;
        }
        return false;
    }
}

public partial class PeakRoadGame {
    // fix35: east access ramp / T1 pit / east parking removed; all
    // access is west (west ramp + west pit lane + west parking).
    const int SeaSpawnSample = 37;    // main straight start gantry (1257,-834)
    Vector2[] seaWorld; float seaY; float[] seaH; float[] seaKerb; float[] seaHalf;
    // west access ramp (fix34): west road -> circuit samples 146..162
    Vector2[] westWorld; float[] westH; float[] westHalf; Vector2[] westLocal;
    float[] westGround; float westLen; float westMaxGrade;
    Vector2[] pitWorld; float[] pitH; float[] seaEdge;
    Vector2[] connEntry, connExit; float[] connEntryH, connExitH;
    Vector2 pitBuildingCentre; float pitBuildingFoot, pitBuildingTop;
    // placed circuit/ramp piers (centre, half size, foot, top) for the probe
    readonly List<(Vector2 c, float hs, float foot, float top)> seaPiers =
        new List<(Vector2, float, float, float)>();
    int seaRailSections;
    public bool SeaCircuitBuilt => seaBuilt;
    bool seaBuilt;
    // welcome-page "海上春笋赛道" entry: GameMenu sets this, the game then
    // spawns on the circuit main straight instead of the Binhai start
    public static bool SpawnSeaCircuit;

    void BuildSeaCircuit() {
        if (seaBuilt || world == null || world.ShenzhenRoot == null) return;
        seaBuilt = true;
        var pts = SeaCircuitArea.Centreline;
        int n = pts.Length;
        seaWorld = new Vector2[n];
        var groundYs = new List<float>();
        for (int i = 0; i < n; i++) {
            // ShenzhenToWorld was captured at load (absolute world);
            // TransformPoint would double-shift under WorldRoot after a
            // floating-origin recentre
            var w = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(pts[i].x, 0f, pts[i].y));
            seaWorld[i] = new Vector2(w.x, w.z);
            groundYs.Add(world.Ground(seaWorld[i]));
        }
        // road crossings: a baked road surface under the sample. The bridge
        // deck spans over them; piers are shifted off the carriageway
        // below (finished ends, no step, no wall across the road)
        var cross = new bool[n];
        for (int i = 0; i < n; i++) {
            var hit = world.Query(seaWorld[i], groundYs[i] + 1f, false, 4f);
            if (hit.ok && !hit.structure) cross[i] = true;
        }
        // deck height: smoothed ground + 5.55 m (was +0.55, lan: 整体升高5米).
        // Uniform raise, no at-grade blends: every road crossing is a bridge
        // with ~5 m clearance under the deck structure.
        seaH = new float[n];
        for (int i = 0; i < n; i++) {
            float sum = 0f;
            for (int k = -6; k <= 6; k++) sum += groundYs[(i + k + n) % n];
            seaH[i] = sum / 13f + 5.55f;
        }
        for (int pass = 0; pass < 2; pass++) {
            var src = (float[])seaH.Clone();
            for (int i = 0; i < n; i++) {
                float sum = 0f;
                for (int k = -3; k <= 3; k++) sum += src[(i + k + n) % n];
                seaH[i] = sum / 7f;
            }
        }
        seaY = seaH[SeaSpawnSample];
        // curvature -> large corner kerbs: 1.2 m on straights, up to 2.8 m
        // in corners, continuous over bridges; asphalt 13 m, 14 m main straight
        seaKerb = new float[n]; seaHalf = new float[n];
        var curv = new float[n];
        for (int i = 0; i < n; i++) {
            var d0 = (pts[i] - pts[(i + n - 1) % n]).normalized;
            var d1 = (pts[(i + 1) % n] - pts[i]).normalized;
            curv[i] = Vector2.Angle(d0, d1);   // degrees per ~12 m sample
        }
        for (int i = 0; i < n; i++) {
            float c = 0f;
            for (int k = -4; k <= 4; k++) c = Mathf.Max(c, curv[(i + k + n) % n]);
            float corner = SeaSmooth((c - 2.5f) / 7f);
            seaKerb[i] = Mathf.Lerp(1.2f, 2.8f, corner);   // fix33: 4 m flat band read oversized at T1
            seaHalf[i] = Mathf.Lerp(6.5f, 7.0f, 1f - corner);
        }

        seaEdge = new float[n];
        for (int i = 0; i < n; i++) seaEdge[i] = seaHalf[i] + seaKerb[i];
        float EdgeAt(int i) => seaEdge[((i % n) + n) % n];

        // pit lane outside the west section (fix35): follows samples
        // 156..192 offset +side (north), centre offset tapering
        // Edge+0.5 -> Edge+6.0 on entry (156-168), parallel Edge+6.0
        // (168-180), exit taper back to Edge+0.5 (180-192).
        // Half width 4.5 m, deck height = the sample's seaH (same
        // height in the overlap, natural merge, no step).
        int pitN = SeaCircuitArea.PitLast - SeaCircuitArea.PitFirst + 1;
        pitWorld = new Vector2[pitN]; pitH = new float[pitN];
        var pitLocal = new Vector2[pitN];
        for (int k = 0; k < pitN; k++) {
            int i = SeaCircuitArea.PitFirst + k;
            float off = EdgeAt(i) + PitOffsetExtra(i);
            var d = seaWorld[(i + 1) % n] - seaWorld[(i + n - 1) % n];
            var sd = new Vector2(d.y, -d.x).normalized;
            pitWorld[k] = seaWorld[i] + sd * off;
            pitH[k] = seaH[i];
            var dl = pts[(i + 1) % n] - pts[(i + n - 1) % n];
            var sdl = new Vector2(dl.y, -dl.x).normalized;
            pitLocal[k] = pts[i] + sdl * off;
        }

        // pit entry/exit connector decks: the union bridge across the
        // gap between track edge and pit lane inner edge during the
        // tapers, so the crossing path is inside the union (no
        // invisible wall / fall at the junction)
        connEntry = new[] { seaWorld[162],
            Vector2.Lerp(seaWorld[165], pitWorld[165 - SeaCircuitArea.PitFirst], 0.5f),
            pitWorld[168 - SeaCircuitArea.PitFirst] };
        connEntryH = new[] { seaH[162], seaH[165], seaH[168] };
        connExit = new[] { pitWorld[180 - SeaCircuitArea.PitFirst],
            Vector2.Lerp(seaWorld[185], pitWorld[185 - SeaCircuitArea.PitFirst], 0.5f),
            seaWorld[188] };
        connExitH = new[] { seaH[180], seaH[185], seaH[188] };

        // west access ramp centreline (fix34): west road (820,-728)
        // through lan's marked point (848,-740), outside the
        // S-section, converging on the circuit centreline at sample
        // 157 with the tail overlapping to 162 (same height merge,
        // flared half width at the gore, no step, no fall).
        {
            var wctrl = new List<Vector2>(SeaCircuitArea.WestRampLineLocal());
            var wpts = new List<Vector2>();
            for (int i = 0; i + 1 < wctrl.Count; i++) {
                var p0 = wctrl[Mathf.Max(0, i - 1)]; var p1 = wctrl[i];
                var p2 = wctrl[i + 1];
                var p3 = wctrl[Mathf.Min(wctrl.Count - 1, i + 2)];
                for (int k = 0; k < 12; k++) {
                    float t = k / 12f, t2 = t * t, t3 = t2 * t;
                    wpts.Add(0.5f * ((2f * p1) + (-p0 + p2) * t +
                            (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                            (-p0 + 3f * p1 - 3f * p2 + p3) * t3));
                }
            }
            wpts.Add(wctrl[wctrl.Count - 1]);
            westLocal = wpts.ToArray();
            int m = westLocal.Length;
            westWorld = new Vector2[m]; westH = new float[m];
            westHalf = new float[m]; westGround = new float[m];
            var warc = new float[m];
            for (int i = 0; i < m; i++) {
                var w = world.ShenzhenToWorld.MultiplyPoint3x4(
                    new Vector3(westLocal[i].x, 0f, westLocal[i].y));
                westWorld[i] = new Vector2(w.x, w.z);
                if (i > 0) warc[i] = warc[i - 1] +
                    Vector2.Distance(westLocal[i], westLocal[i - 1]);
            }
            westLen = warc[m - 1];
            // arc at the merge (nearest point to sample 152 offset 6)
            float sMergeW = westLen, bestW = float.MaxValue;
            for (int i = 0; i < m; i++) {
                float dd = Vector2.Distance(westLocal[i], wctrl[5]);
                if (dd < bestW) { bestW = dd; sMergeW = warc[i]; }
            }
            // height: at grade across the west-road junction (the east
            // leg crosses ~14 m in), then smoothstep up to deck height
            // by the merge; tail follows seaH 152 -> 162. Ground
            // profile interpolated end to end (baked raster spikes at
            // structures, as fix33 found). Rise ~150 m for ~5.55 m:
            // max grade ~6%, read rule <= 12%.
            // foot height = the west road surface itself (at-grade
            // junction, no step; the ground raster sits ~0.4 m off
            // the road surface here, smoke probe maxHeightStep)
            var footHit = world.Query(westWorld[0],
                                      world.Ground(westWorld[0]) + 1f, false, 4f);
            float gFoot = footHit.ok ? footHit.h - 0.32f
                                     : world.Ground(westWorld[0]);
            float gMerge = groundYs[SeaCircuitArea.WestMergeSample];
            for (int i = 0; i < m; i++) {
                float g = Mathf.Lerp(gFoot, gMerge,
                                     warc[i] / Mathf.Max(1f, westLen)) + 0.03f;
                westGround[i] = g;
                float t = SeaSmooth((warc[i] - 30f) /
                                    Mathf.Max(1f, sMergeW - 30f));
                float h = Mathf.Lerp(g, seaH[SeaCircuitArea.WestMergeSample], t);
                if (warc[i] > sMergeW)
                    h = Mathf.Lerp(seaH[SeaCircuitArea.WestMergeSample], seaH[162],
                                   SeaSmooth((warc[i] - sMergeW) /
                                             Mathf.Max(1f, westLen - sMergeW)));
                westH[i] = h;
                float tt = (float)i / (m - 1);
                // half 4.5, flare at the road foot and the merge gore,
                // tapering on the tail stripe over the circuit deck
                westHalf[i] = 4.5f + 1.5f * SeaSmooth((0.1f - tt) / 0.1f)
                                   + 3f * SeaSmooth((tt - 0.72f) / 0.18f);
                if (warc[i] > sMergeW + 12f)
                    westHalf[i] = Mathf.Lerp(westHalf[i], 3.5f,
                        SeaSmooth((warc[i] - sMergeW - 12f) /
                                  Mathf.Max(1f, westLen - sMergeW - 12f)));
            }
            westH[m - 1] = seaH[162];
            westMaxGrade = 0f;
            for (int i = 0; i < m; i++)
                for (int j = i + 1; j < m; j++) {
                    float run = Vector2.Distance(westWorld[j], westWorld[i]);
                    if (run < 5f) continue;
                    westMaxGrade = Mathf.Max(westMaxGrade,
                        Mathf.Abs(westH[j] - westH[i]) / run);
                    break;
                }
        }

        var root = new GameObject("SeaCircuit").transform;
        // MUST hang under WorldRoot (children use localPosition = absolute
        // world coords): unparented, the floating-origin recentre left the
        // circuit behind (minimap yes, approach no - lan 2026-12-21)
        if (worldRoot != null) root.SetParent(worldRoot, false);

        var centre = new Vector3[n]; var side = new Vector3[n];
        for (int i = 0; i < n; i++) {
            centre[i] = new Vector3(seaWorld[i].x, seaH[i] + 0.32f, seaWorld[i].y);
            var d = seaWorld[(i + 1) % n] - seaWorld[(i + n - 1) % n];
            side[i] = new Vector3(d.y, 0f, -d.x).normalized;   // +side = outside
        }
        Material Flat(Color c, float smooth, float metal = 0f) {
            var m = Urp.Lit(c, metal, smooth);
            m.SetFloat("_Cull", 0f);   // ribbons seen from both sides
            return m;
        }
        var asphaltMat = Flat(new Color(0.16f, 0.16f, 0.17f), 0.15f);
        var railMat = Flat(new Color(0.66f, 0.67f, 0.69f), 0.6f, 0.9f);   // gantry steel
        // same concrete as the road bridges (CorridorWorld.LoadRoads):
        // CC0 concrete PBR, textured upright on vertical faces
        var concreteMat = Urp.PbrSurface("concrete", new Color(1.25f, 1.25f, 1.2f),
                                         2.5f, 0.05f, 0.35f, 1f, false);
        if (concreteMat.HasProperty("_Walls")) concreteMat.SetFloat("_Walls", 1f);
        if (concreteMat.HasProperty("_Cull")) concreteMat.SetFloat("_Cull", 0f);
        // white beach TEXTURE (lan: 我的白色沙滩贴图呢): procedural white
        // sand, Resources/white_sand_tex, tiled by world-metre UVs
        var sandTex = Resources.Load<Texture2D>("white_sand_tex");
        if (sandTex != null) { sandTex.wrapMode = TextureWrapMode.Repeat; }
        var sandMat = Flat(Color.white, 0.12f);
        if (sandTex != null) { sandMat.SetTexture("_BaseMap", sandTex); sandMat.mainTexture = sandTex; }
        var wetSandMat = Flat(new Color(0.86f, 0.82f, 0.72f), 0.25f);
        if (sandTex != null) { wetSandMat.SetTexture("_BaseMap", sandTex); wetSandMat.mainTexture = sandTex; }

        // asphalt (carriageway = asphalt + kerbs; the parapet stands at
        // its edge, exactly as on a road bridge)
        Ribbon(root, "asphalt", centre, side, i => -seaHalf[i], i => seaHalf[i],
               0f, asphaltMat);
        // large red/white corner kerbs, alternating every ~5.3 m, seated
        // against the parapet (fix33 wall-bug proportions)
        var kerbRed = Flat(new Color(0.75f, 0.12f, 0.10f), 0.2f);
        var kerbWhite = Flat(Color.white, 0.2f);
        foreach (var sgn in new[] { -1f, 1f }) {
            var redV = new List<Vector3>(); var redT = new List<int>();
            var whiteV = new List<Vector3>(); var whiteT = new List<int>();
            for (int i = 0; i < n; i++) {
                int j = (i + 1) % n;
                for (int k = 0; k < 2; k++) {   // ~5.3 m red/white blocks
                    var v = (i * 2 + k) % 2 == 0 ? redV : whiteV;
                    var t = (i * 2 + k) % 2 == 0 ? redT : whiteT;
                    float f0 = k * 0.5f, f1 = f0 + 0.5f;
                    Vector3 KerbPt(float f, float extra) =>
                        Vector3.Lerp(centre[i], centre[j], f) +
                        Vector3.Lerp(side[i], side[j], f).normalized *
                        (sgn * (Mathf.Lerp(seaHalf[i], seaHalf[j], f) + extra)) +
                        Vector3.up * 0.04f;
                    float kw0 = Mathf.Lerp(seaKerb[i], seaKerb[j], f0);
                    float kw1 = Mathf.Lerp(seaKerb[i], seaKerb[j], f1);
                    int b = v.Count;
                    v.Add(KerbPt(f0, 0f)); v.Add(KerbPt(f0, kw0));
                    v.Add(KerbPt(f1, 0f)); v.Add(KerbPt(f1, kw1));
                    t.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
                }
            }
            MakeMesh(root, sgn < 0 ? "kerb L red" : "kerb R red", redV, redT, null, kerbRed);
            MakeMesh(root, sgn < 0 ? "kerb L white" : "kerb R white", whiteV, whiteT, null, kerbWhite);
        }

        // BRIDGE to the road-bridge standard (lan 2026-12-22: 两个桥
        // 一样吗 跟桥一样的建造标准): concrete parapet with the exact
        // CorridorWorld profile - foot +0.02 m, slope to +0.17 at 0.25 m,
        // face +0.22 at the 0.85 m top, outer +0.47, outer face down to
        // the soffit at deck -1.1 m - steel railing on top, twin square
        // piers. What differed before: a 3 m concrete apron with the
        // W-beam set 2.6 m beyond the kerb (a band the car could enter
        // and then fall from), flat grey fascia 1.07 m deep, crossbeams
        // road bridges do not have, piers every ~48 m with no collision.
        // inside parapet continuous everywhere (fix35: T1 east side
        // restored, no pit openings). Outside parapet = pit wall
        // between track and west pit lane; openings only where decks
        // actually join: west ramp merge 142..156, pit entry crossing
        // 162..168, pit exit crossing 182..188, tapered end returns.
        float PitWallScale(int i) => 1f;
        float WestWallScale(int i) => Mathf.Min(WestGapScale(i), PitGapScale(i));
        float Edge(int i) => seaHalf[i] + seaKerb[i];   // carriageway edge
        // parapet profile strips (offset beyond edge, height above deck)
        var prof = new[] {
            (0f, 0.01f, 0.02f, 0.01f), (0.02f, 0f, 0.17f, 0.25f),
            (0.17f, 0.25f, 0.22f, 0.85f), (0.22f, 0.85f, 0.47f, 0.85f),
            (0.47f, -1.1f, 0.47f, 0.85f),
        };
        foreach (var sgn in new[] { -1f, 1f }) {
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i < n; i++) {
                int j = (i + 1) % n;
                float scI = sgn < 0 ? PitWallScale(i) : WestWallScale(i);
                float scJ = sgn < 0 ? PitWallScale(j) : WestWallScale(j);
                if (scI <= 0.01f && scJ <= 0.01f) continue;   // west merge / pit opening
                foreach (var (o0, y0, o1, y1) in prof) {
                    int b0 = v.Count;
                    v.Add(centre[i] + side[i] * (sgn * (Edge(i) + o0)) + Vector3.up * (y0 > 0f ? y0 * scI : y0));
                    v.Add(centre[i] + side[i] * (sgn * (Edge(i) + o1)) + Vector3.up * (y1 > 0f ? y1 * scI : y1));
                    v.Add(centre[j] + side[j] * (sgn * (Edge(j) + o0)) + Vector3.up * (y0 > 0f ? y0 * scJ : y0));
                    v.Add(centre[j] + side[j] * (sgn * (Edge(j) + o1)) + Vector3.up * (y1 > 0f ? y1 * scJ : y1));
                    t.AddRange(new[] { b0, b0 + 2, b0 + 1, b0 + 1, b0 + 2, b0 + 3 });
                }
            }
            MakeMesh(root, sgn < 0 ? "bridge parapet L" : "bridge parapet R", v, t, null, concreteMat);
        }
        Ribbon(root, "bridge soffit", centre, side,
               i => -(Edge(i) + 0.47f), i => Edge(i) + 0.47f, -1.1f, concreteMat);
        // steel railing on the parapet top, as on road bridges
        // (Rails.Railing at edge +0.345 m, deck +0.85 m; line with the
        // carriageway on its right)
        seaRailSections = 0;
        if (world.Rails != null) {
            foreach (var sgn in new[] { -1f, 1f }) {
                var line = new List<Vector3>();
                void FlushLine() {
                    if (line.Count >= 2) {
                        if (sgn > 0) line.Reverse();
                        seaRailSections += world.Rails.AddLine(line, Rails.Railing, 0f);
                    }
                    line.Clear();
                }
                for (int i = 0; i <= n; i++) {
                    int k = i % n;
                    if (sgn < 0 && PitWallScale(k) < 0.9f) { FlushLine(); continue; }
                    if (sgn > 0 && WestWallScale(k) < 0.9f) { FlushLine(); continue; }
                    var pt = centre[k] + side[k] * (sgn * (Edge(k) + 0.345f)) + Vector3.up * 0.85f;
                    line.Add(world.transform.InverseTransformPoint(pt));
                }
                FlushLine();
            }
        }
        // piers: road bridges put twin 1.6 m square piers every ~40 m at
        // +/- half*0.5 (single 1.8 m centre pier on narrow decks), top at
        // deck -1.1 m, foot 1 m into the ground, shifted off carriageways
        // below. Lan: 柱子可以少一点 - spans here ~64 m (every 6 samples).
        // Every pier is registered in CorridorWorld.AddPier, the same
        // collision as road piers: solid, cannot be driven through.
        int pillars = 0;
        for (int i = 0; i < n; i += 6) {
            int at = -1;
            for (int shift = 0; shift <= 3 && at < 0; shift++)
                foreach (int cand0 in new[] { i + shift, i - shift }) {
                    int cand = ((cand0 % n) + n) % n;
                    bool clear = true;
                    foreach (var sgn in new[] { -1f, 1f }) {
                        var pp = centre[cand] + side[cand] * (sgn * Edge(cand) * 0.5f);
                        var hit = world.Query(new Vector2(pp.x, pp.z),
                                              world.Ground(new Vector2(pp.x, pp.z)) + 1f, false, 4f);
                        if (hit.ok && !hit.structure) clear = false;
                    }
                    if (clear) { at = cand; break; }
                }
            if (at < 0) continue;
            float top = centre[at].y - 1.1f, foot = groundYs[at] - 1f;
            if (top - groundYs[at] + 1f < 3f) continue;   // road rule: only well above ground
            var tang = (seaWorld[(at + 1) % n] - seaWorld[(at + n - 1) % n]).normalized;
            float yawDeg = Mathf.Atan2(tang.x, tang.y) * Mathf.Rad2Deg;
            foreach (var sgn in new[] { -1f, 1f }) {
                var pp = centre[at] + side[at] * (sgn * Edge(at) * 0.5f);
                var post = GameObject.CreatePrimitive(PrimitiveType.Cube);
                post.name = "bridge pier"; post.transform.SetParent(root, false);
                post.transform.localPosition = new Vector3(pp.x, (top + foot) * 0.5f, pp.z);
                post.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
                post.transform.localScale = new Vector3(1.6f, top - foot, 1.6f);
                post.GetComponent<MeshRenderer>().sharedMaterial = concreteMat;
                Object.Destroy(post.GetComponent<Collider>());
                world.AddPier(new Vector2(pp.x, pp.z), 0.8f, tang, foot, top);
                seaPiers.Add((new Vector2(pp.x, pp.z), 0.8f, foot, top));
                pillars++;
            }
        }

        BuildInletBeach(root, sandMat, wetSandMat);

        // west pit lane + pit building + parking apron + west ramp (fix35)
        pillars += BuildPitAndParking(root, centre, side, groundYs,
                                      asphaltMat, concreteMat, railMat, prof);

        // circuit surface markings (lan: 标线路面是赛道): white edge
        // lines, checkered start/finish line and starting grid slots -
        // racetrack markings, no ordinary road lane markings. Structure,
        // bridge and guardrails are the road system; surface is circuit.
        var lineMat = Flat(new Color(0.92f, 0.92f, 0.92f), 0.3f);
        foreach (var sgn in new[] { -1f, 1f }) {
            var ev = new List<Vector3>(); var et = new List<int>();
            for (int i = 0; i < n; i++) {
                int j = (i + 1) % n;
                if (sgn > 0 && i >= 140 && i <= 194) continue;   // west merge gore + pit wall
                int b = ev.Count;
                ev.Add(centre[i] + side[i] * (sgn * (seaHalf[i] - 0.45f)) + Vector3.up * 0.02f);
                ev.Add(centre[i] + side[i] * (sgn * (seaHalf[i] - 0.15f)) + Vector3.up * 0.02f);
                ev.Add(centre[j] + side[j] * (sgn * (seaHalf[j] - 0.45f)) + Vector3.up * 0.02f);
                ev.Add(centre[j] + side[j] * (sgn * (seaHalf[j] - 0.15f)) + Vector3.up * 0.02f);
                et.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
            }
            MakeMesh(root, sgn < 0 ? "edge line L" : "edge line R", ev, et, null, lineMat);
        }
        {
            int i0 = SeaSpawnSample;
            var tang = (centre[(i0 + 1) % n] - centre[(i0 + n - 1) % n]).normalized;
            // checkered start/finish band across the asphalt
            var bv = new List<Vector3>(); var bt = new List<int>();
            var wv = new List<Vector3>(); var wt = new List<int>();
            int cols = 14, rows = 2;
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++) {
                    var v = (r + c) % 2 == 0 ? wv : bv;
                    var t = (r + c) % 2 == 0 ? wt : bt;
                    float lat0 = -seaHalf[i0] + 2f * seaHalf[i0] * c / cols;
                    float lat1 = -seaHalf[i0] + 2f * seaHalf[i0] * (c + 1) / cols;
                    int b = v.Count;
                    v.Add(centre[i0] + side[i0] * lat0 + tang * (r * 0.9f) + Vector3.up * 0.03f);
                    v.Add(centre[i0] + side[i0] * lat1 + tang * (r * 0.9f) + Vector3.up * 0.03f);
                    v.Add(centre[i0] + side[i0] * lat0 + tang * ((r + 1) * 0.9f) + Vector3.up * 0.03f);
                    v.Add(centre[i0] + side[i0] * lat1 + tang * ((r + 1) * 0.9f) + Vector3.up * 0.03f);
                    t.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
                }
            MakeMesh(root, "start finish white", wv, wt, null, lineMat);
            MakeMesh(root, "start finish black", bv, bt, null,
                     Flat(new Color(0.05f, 0.05f, 0.05f), 0.3f));
            // starting grid slots behind the line, staggered two columns
            var gv = new List<Vector3>(); var gt = new List<int>();
            void GridBar(Vector3 c, Vector3 along, Vector3 across, float len, float wid) {
                int b = gv.Count;
                gv.Add(c - along * len * 0.5f - across * wid * 0.5f);
                gv.Add(c - along * len * 0.5f + across * wid * 0.5f);
                gv.Add(c + along * len * 0.5f - across * wid * 0.5f);
                gv.Add(c + along * len * 0.5f + across * wid * 0.5f);
                gt.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
            }
            for (int slot = 0; slot < 10; slot++) {
                int row = slot / 2;
                float lat = (slot % 2 == 0 ? -1f : 1f) * 3.2f;
                float back = 12f + row * 11f + (slot % 2) * 5.5f;
                int si = ((i0 - Mathf.RoundToInt(back / 10.7f)) % n + n) % n;
                var c = centre[si] + side[si] * lat + Vector3.up * 0.03f;
                var tg = (centre[(si + 1) % n] - centre[(si + n - 1) % n]).normalized;
                GridBar(c + tg * 2.6f, side[si], tg, 3.4f, 0.35f);          // front bar
                GridBar(c - side[si] * 1.7f, tg, side[si], 5.6f, 0.3f);     // side bars
                GridBar(c + side[si] * 1.7f, tg, side[si], 5.6f, 0.3f);
            }
            MakeMesh(root, "starting grid", gv, gt, null, lineMat);
        }

        // start gantry on the main straight (local 1257,-834)
        var gw = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(1257f, 0f, -834f));
        var gBase = new Vector3(gw.x, seaH[SeaSpawnSample] + 0.32f, gw.z);
        var gSide = side[SeaSpawnSample];
        foreach (var sgn in new[] { -1f, 1f }) {
            var post = GameObject.CreatePrimitive(PrimitiveType.Cube);
            post.transform.SetParent(root, false);
            post.transform.localPosition = gBase + gSide * (sgn * (seaHalf[SeaSpawnSample] + seaKerb[SeaSpawnSample] + 0.25f)) + Vector3.up * 4f;
            post.transform.localScale = new Vector3(0.6f, 8f, 0.6f);
            post.GetComponent<MeshRenderer>().sharedMaterial = railMat;
            Object.Destroy(post.GetComponent<Collider>());
        }
        var beam = GameObject.CreatePrimitive(PrimitiveType.Cube);
        beam.transform.SetParent(root, false);
        beam.transform.localPosition = gBase + Vector3.up * 8f;
        beam.transform.rotation = Quaternion.LookRotation(new Vector3(gSide.z, 0f, -gSide.x));
        beam.transform.localScale = new Vector3(20f, 1.2f, 0.6f);
        beam.GetComponent<MeshRenderer>().sharedMaterial = Flat(new Color(0.1f, 0.55f, 0.3f), 0.4f);
        Object.Destroy(beam.GetComponent<Collider>());
        int crossN = 0; foreach (var c in cross) if (c) crossN++;
        Debug.Log($"SeaCircuit road-bridge standard: lap {SeaCircuitArea.LapLength:0} m, {n} samples, " +
                  $"deck +5.55 m, parapet 0.85 m + railing at edge+0.345, crossing samples {crossN}, " +
                  $"solid piers {pillars} at ~64 m spans, railing sections {seaRailSections}, deck y {seaY:0.0}, " +
                  $"west pit lane samples {SeaCircuitArea.PitFirst}..{SeaCircuitArea.PitLast}, parking x842..892 z-834..-786 east of west road, T-junction entry x782..842 z-820..-808 flared mouth, east facilities removed, " +
                  $"west ramp (820,-728)->(848,-740)->merge sample {SeaCircuitArea.WestMergeSample} len {westLen:0} m grade {westMaxGrade * 100f:0.0}%");
    }


    // West pit lane, pit building, parking apron and west ramp
    // (fix35, lan: 从这边接入路网 全部都在这边). All decks use
    // the road-bridge construction: concrete parapet profile at the
    // carriageway edge, steel railing on top at edge +0.345 m seated
    // at deck +0.85 m, soffit at deck -1.1 m, solid square piers.
    // Parapet openings only where decks join (pit entry/exit, ramp
    // junction, at-grade west-road junction), tapered returns, no
    // square ends. Returns the number of piers added.
    int BuildPitAndParking(Transform root, Vector3[] centre, Vector3[] side,
                           List<float> groundYs, Material asphaltMat,
                           Material concreteMat, Material railMat,
                           (float, float, float, float)[] prof) {
        int pillars = 0;
        Material Flat(Color c, float smooth, float metal = 0f) {
            var m = Urp.Lit(c, metal, smooth);
            m.SetFloat("_Cull", 0f);
            return m;
        }
        var lineMat = Flat(new Color(0.92f, 0.92f, 0.92f), 0.3f);
        int pitN = pitWorld.Length;
        var pc = new Vector3[pitN]; var ps = new Vector3[pitN];
        for (int k = 0; k < pitN; k++) {
            int i = SeaCircuitArea.PitFirst + k;
            pc[k] = new Vector3(pitWorld[k].x, pitH[k] + 0.34f, pitWorld[k].y);
            ps[k] = side[i];
        }
        // pit lane asphalt + soffit (open ribbon, ends merge into track)
        void OpenRibbon(string name, Vector3[] c, Vector3[] sd,
                        System.Func<int, float> offL, System.Func<int, float> offR,
                        float yOff, Material mat) {
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i + 1 < c.Length; i++) {
                int b = v.Count;
                v.Add(c[i] + sd[i] * offL(i) + Vector3.up * yOff);
                v.Add(c[i] + sd[i] * offR(i) + Vector3.up * yOff);
                v.Add(c[i + 1] + sd[i + 1] * offL(i + 1) + Vector3.up * yOff);
                v.Add(c[i + 1] + sd[i + 1] * offR(i + 1) + Vector3.up * yOff);
                t.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
            }
            MakeMesh(root, name, v, t, null, mat);
        }
        OpenRibbon("pit lane", pc, ps, i => -4.5f, i => 4.5f, 0f, asphaltMat);
        OpenRibbon("pit lane soffit", pc, ps, i => -4.97f, i => 4.97f, -1.12f, concreteMat);
        // white edge lines + pit box markings along the building side
        OpenRibbon("pit edge line N", pc, ps, i => 4.05f, i => 4.35f, 0.02f, lineMat);
        OpenRibbon("pit edge line S", pc, ps, i => -4.35f, i => -4.05f, 0.02f, lineMat);
        {
            var v = new List<Vector3>(); var t = new List<int>();
            void Bar(Vector3 c, Vector3 along, Vector3 across, float len, float wid) {
                int b = v.Count;
                v.Add(c - along * len * 0.5f - across * wid * 0.5f);
                v.Add(c - along * len * 0.5f + across * wid * 0.5f);
                v.Add(c + along * len * 0.5f - across * wid * 0.5f);
                v.Add(c + along * len * 0.5f + across * wid * 0.5f);
                t.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
            }
            for (int sample = 168; sample < 180; sample += 2) {
                int k = sample - SeaCircuitArea.PitFirst;
                var tang = (pc[Mathf.Min(pitN - 1, k + 1)] - pc[Mathf.Max(0, k - 1)]).normalized;
                var c = pc[k] + ps[k] * 2.4f + Vector3.up * 0.03f;   // building side
                Bar(c - tang * 6f, ps[k], tang, 3.4f, 0.18f);
                Bar(c + tang * 6f, ps[k], tang, 3.4f, 0.18f);
                Bar(c + ps[k] * 1.7f, tang, ps[k], 12f, 0.18f);
            }
            MakeMesh(root, "pit boxes", v, t, null, lineMat);
        }
        // parapet strip along a deck edge with per-point height scale
        void Parapet(string name, Vector3[] c, Vector3[] sd, float sgn,
                     System.Func<int, float> edgeOff, System.Func<int, float> scale) {
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i + 1 < c.Length; i++) {
                float scI = scale(i), scJ = scale(i + 1);
                if (scI <= 0.01f && scJ <= 0.01f) continue;
                foreach (var (o0, y0, o1, y1) in prof) {
                    int b = v.Count;
                    v.Add(c[i] + sd[i] * (sgn * (edgeOff(i) + o0)) + Vector3.up * (y0 > 0f ? y0 * scI : y0));
                    v.Add(c[i] + sd[i] * (sgn * (edgeOff(i) + o1)) + Vector3.up * (y1 > 0f ? y1 * scI : y1));
                    v.Add(c[i + 1] + sd[i + 1] * (sgn * (edgeOff(i + 1) + o0)) + Vector3.up * (y0 > 0f ? y0 * scJ : y0));
                    v.Add(c[i + 1] + sd[i + 1] * (sgn * (edgeOff(i + 1) + o1)) + Vector3.up * (y1 > 0f ? y1 * scJ : y1));
                    t.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
                }
            }
            MakeMesh(root, name, v, t, null, concreteMat);
            // railing seated on the parapet top where it is full height
            if (world.Rails == null) return;
            var line = new List<Vector3>();
            void Flush() {
                if (line.Count >= 2) {
                    if (sgn > 0) line.Reverse();   // carriageway on the right
                    seaRailSections += world.Rails.AddLine(line, Rails.Railing, 0f);
                }
                line.Clear();
            }
            for (int i = 0; i < c.Length; i++) {
                if (scale(i) < 0.9f) { Flush(); continue; }
                var pt = c[i] + sd[i] * (sgn * (edgeOff(i) + 0.345f)) + Vector3.up * 0.85f;
                line.Add(world.transform.InverseTransformPoint(pt));
            }
            Flush();
        }
        // pit lane outer parapet (+side, building side): samples
        // 164..186, tapered returns into the entry/exit merges, no
        // openings. Track side is the pit wall (circuit outside
        // parapet, openings at merge/entry/exit only).
        float PitOuterScale(int k) {
            int sample = SeaCircuitArea.PitFirst + k;
            if (sample < 162 || sample > 188) return 0f;
            return SeaSmooth(Mathf.Min(sample - 161, 189 - sample) / 3f);
        }
        Parapet("pit lane parapet out", pc, ps, 1f, i => 4.5f, PitOuterScale);
        // pit lane piers: single 1.8 m centre piers ~64 m spans, solid,
        // shifted/omitted if blocking a carriageway below
        for (int sample = 162; sample <= 186; sample += 6) {
            int k = sample - SeaCircuitArea.PitFirst;
            var hit = world.Query(pitWorld[k], world.Ground(pitWorld[k]) + 1f, false, 4f);
            if (hit.ok && !hit.structure) continue;
            float top = pc[k].y - 1.1f, g = groundYs[sample];
            if (top - g + 1f < 3f) continue;
            float foot = g - 1f;
            var tang = (pitWorld[Mathf.Min(pitN - 1, k + 1)] -
                        pitWorld[Mathf.Max(0, k - 1)]).normalized;
            var post = GameObject.CreatePrimitive(PrimitiveType.Cube);
            post.name = "pit lane pier"; post.transform.SetParent(root, false);
            post.transform.localPosition = new Vector3(pc[k].x, (top + foot) * 0.5f, pc[k].z);
            post.transform.rotation = Quaternion.Euler(0f, Mathf.Atan2(tang.x, tang.y) * Mathf.Rad2Deg, 0f);
            post.transform.localScale = new Vector3(1.8f, top - foot, 1.8f);
            post.GetComponent<MeshRenderer>().sharedMaterial = concreteMat;
            Object.Destroy(post.GetComponent<Collider>());
            world.AddPier(pitWorld[k], 0.9f, tang, foot, top);
            seaPiers.Add((pitWorld[k], 0.9f, foot, top));
            pillars++;
        }

        // pit building outside (+side) of the pit lane, samples
        // 168..180, centre offset Edge+17 (front face Edge+11, just
        // behind the outer parapet), garage bays facing the lane:
        // to deck level, roller doors, canopy slab, window band, roof.
        // Solid: AddPier squares along the footprint (like walls).
        {
            var wallMat = Flat(new Color(0.82f, 0.83f, 0.84f), 0.25f);
            var doorMat = Flat(new Color(0.28f, 0.30f, 0.33f), 0.5f, 0.6f);
            var glassMat = Flat(new Color(0.12f, 0.22f, 0.30f), 0.8f, 0.4f);
            var accentMat = Flat(new Color(0.10f, 0.55f, 0.30f), 0.4f);
            void Box(string name, Vector3 c, float yawDeg, Vector3 size, Material mat) {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = name; go.transform.SetParent(root, false);
                go.transform.localPosition = c;
                go.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
                go.transform.localScale = size;
                go.GetComponent<MeshRenderer>().sharedMaterial = mat;
                Object.Destroy(go.GetComponent<Collider>());
            }
            for (int sample = 168; sample < 180; sample += 2) {
                int i0 = sample, i1 = sample + 2, im = sample + 1;
                float edge = seaEdge[im];
                var cMid = centre[im] + side[im] * (edge + 17f);
                var tang2 = (seaWorld[i1] - seaWorld[i0]).normalized;
                float yawDeg = Mathf.Atan2(tang2.x, tang2.y) * Mathf.Rad2Deg;
                float bayLen = Vector2.Distance(seaWorld[i0], seaWorld[i1]) + 0.3f;
                float g = groundYs[im], deckY = seaH[im] + 0.32f;
                float roofY = deckY + 3.6f;   // ~9.5 m over ground, above deck
                // main block (podium + garage level + upper band)
                Box("pit building", new Vector3(cMid.x, (g - 1f + roofY) * 0.5f, cMid.z),
                    yawDeg, new Vector3(12f, roofY - g + 1f, bayLen), wallMat);
                var front = centre[im] + side[im] * (edge + 10.9f);
                // roller door facing the pit lane
                Box("pit garage door", new Vector3(front.x, deckY + 1.35f, front.z),
                    yawDeg, new Vector3(0.25f, 2.7f, bayLen * 0.62f), doorMat);
                // window band above the doors
                Box("pit window band", new Vector3(front.x, deckY + 3.05f, front.z),
                    yawDeg, new Vector3(0.25f, 0.8f, bayLen * 0.92f), glassMat);
                // canopy slab over the pit boxes + accent stripe + roof
                var canopy = centre[im] + side[im] * (edge + 9.2f);
                Box("pit canopy", new Vector3(canopy.x, deckY + 2.85f, canopy.z),
                    yawDeg, new Vector3(3.6f, 0.22f, bayLen), accentMat);
                Box("pit roof", new Vector3(cMid.x, roofY + 0.15f, cMid.z),
                    yawDeg, new Vector3(13f, 0.3f, bayLen + 0.4f), doorMat);
                if (sample == 174) {
                    pitBuildingCentre = new Vector2(cMid.x, cMid.z);
                    pitBuildingFoot = g - 1f; pitBuildingTop = roofY;
                }
            }
            // solid collision squares along the footprint
            for (int sample = 168; sample <= 180; sample++) {
                var cMid = centre[sample] + side[sample] * (seaEdge[sample] + 17f);
                var tang2 = (seaWorld[sample + 1] - seaWorld[sample - 1]).normalized;
                world.AddPier(new Vector2(cMid.x, cMid.z), 6f, tang2,
                              groundYs[sample] - 1f, seaH[sample] + 3.9f);
            }
        }

        // parking apron (ground, drivable, fix37): asphalt grid at
        // ground +0.35 m east of the west road, marked bay rows,
        // entry band west to a flared T-junction mouth on the road.
        // No parapet containment on the ground apron.
        {
            var parkMat = Flat(new Color(0.20f, 0.20f, 0.21f), 0.15f);
            Vector3 LocalPt(float x, float z, float lift) {
                var w = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(x, 0f, z));
                float g = world.Ground(new Vector2(w.x, w.z));
                float y = lift > 0.3f && lift < 0.45f
                    ? ParkHeight(new Vector2(x, z), new Vector2(w.x, w.z)) + (lift - 0.35f)
                    : g + lift;
                return new Vector3(w.x, y, w.z);
            }
            void Apron(float x0, float z0, float x1, float z1) {
                var v = new List<Vector3>(); var t = new List<int>();
                int nx = Mathf.Max(1, Mathf.RoundToInt((x1 - x0) / 10f));
                int nz = Mathf.Max(1, Mathf.RoundToInt((z1 - z0) / 10f));
                for (int j = 0; j <= nz; j++)
                    for (int i = 0; i <= nx; i++)
                        v.Add(LocalPt(Mathf.Lerp(x0, x1, (float)i / nx),
                                      Mathf.Lerp(z0, z1, (float)j / nz), 0.35f));
                for (int j = 0; j < nz; j++)
                    for (int i = 0; i < nx; i++) {
                        int b = j * (nx + 1) + i;
                        t.AddRange(new[] { b, b + nx + 1, b + 1, b + 1, b + nx + 1, b + nx + 2 });
                    }
                MakeMesh(root, "parking apron", v, t, null, parkMat);
            }
            Apron(SeaCircuitArea.ParkMin.x, SeaCircuitArea.ParkMin.y,
                  SeaCircuitArea.ParkMax.x, SeaCircuitArea.ParkMax.y);
            Apron(SeaCircuitArea.ParkEntryMin.x, SeaCircuitArea.ParkEntryMin.y,
                  SeaCircuitArea.ParkEntryMax.x, SeaCircuitArea.ParkEntryMax.y);
            // flared entrance mouth: trapezoid x782..812, 20 m wide
            // at the west road tapering to the 12 m entry band
            {
                var fv = new List<Vector3>(); var ft = new List<int>();
                for (int j = 0; j <= 4; j++)
                    for (int i = 0; i <= 3; i++) {
                        float x = Mathf.Lerp(782f, 812f, i / 3f);
                        float half = Mathf.Lerp(10f, 6f, i / 3f);
                        fv.Add(LocalPt(x, -814f + Mathf.Lerp(-half, half, j / 4f), 0.35f));
                    }
                for (int j = 0; j < 4; j++)
                    for (int i = 0; i < 3; i++) {
                        int b = j * 4 + i;
                        ft.AddRange(new[] { b, b + 4, b + 1, b + 1, b + 4, b + 5 });
                    }
                MakeMesh(root, "parking entry flare", fv, ft, null, parkMat);
            }
            // sloped shoulders around apron + entry band: the apron
            // sits ~1 m over the median grass at the junction, so a
            // bare edge read as a floating causeway in the ground
            // view (fix37 autoshot ground_22); skirt slopes 3 m out
            // to ground level, tapered transition, no floating edge
            {
                var sv = new List<Vector3>(); var st = new List<int>();
                void Skirt(float x0, float z0, float x1, float z1,
                           float ox, float oz) {
                    int seg = Mathf.Max(1, Mathf.RoundToInt(
                        Vector2.Distance(new Vector2(x0, z0),
                                         new Vector2(x1, z1)) / 8f));
                    for (int i = 0; i < seg; i++) {
                        float f0 = (float)i / seg, f1 = (float)(i + 1) / seg;
                        float ax = Mathf.Lerp(x0, x1, f0), az = Mathf.Lerp(z0, z1, f0);
                        float bx = Mathf.Lerp(x0, x1, f1), bz = Mathf.Lerp(z0, z1, f1);
                        int bb = sv.Count;
                        sv.Add(LocalPt(ax, az, 0.35f));
                        sv.Add(LocalPt(ax + ox, az + oz, -0.05f));
                        sv.Add(LocalPt(bx, bz, 0.35f));
                        sv.Add(LocalPt(bx + ox, bz + oz, -0.05f));
                        st.AddRange(new[] { bb, bb + 2, bb + 1, bb + 1, bb + 2, bb + 3 });
                    }
                }
                // apron perimeter (west side split around the entry)
                Skirt(842f, -786f, 892f, -786f, 0f, 3f);
                Skirt(892f, -786f, 892f, -834f, 3f, 0f);
                Skirt(892f, -834f, 842f, -834f, 0f, -3f);
                Skirt(842f, -834f, 842f, -820f, -3f, 0f);
                Skirt(842f, -808f, 842f, -786f, -3f, 0f);
                // entry band sides across the road median
                Skirt(782f, -820f, 842f, -820f, 0f, -3f);
                Skirt(842f, -808f, 782f, -808f, 0f, 3f);
                MakeMesh(root, "parking shoulders", sv, st, null, parkMat);
            }
            // parking bay markings: north perimeter row, centre
            // back-to-back double row, south row; the east-west
            // aisle z-809.5..-821 aligns with the entry band
            var v = new List<Vector3>(); var t = new List<int>();
            void Line(float x0, float z0, float x1, float z1) {
                var a = LocalPt(x0, z0, 0.38f); var b = LocalPt(x1, z1, 0.38f);
                var d = (b - a).normalized; var sd = new Vector3(d.z, 0f, -d.x) * 0.07f;
                int bb = v.Count;
                v.Add(a - sd); v.Add(a + sd); v.Add(b - sd); v.Add(b + sd);
                t.AddRange(new[] { bb, bb + 2, bb + 1, bb + 1, bb + 2, bb + 3 });
            }
            foreach (float rowZ in new[] { -786f, -798.5f, -809.5f, -821f }) {
                // centre south row faces the entry aisle, others south
                float depth = rowZ == -809.5f ? 5.5f : -5.5f;
                Line(845f, rowZ, 889f, rowZ);
                Line(845f, rowZ + depth, 889f, rowZ + depth);
                for (float x = 845f; x <= 889f; x += 2.7f)
                    Line(x, rowZ, x, rowZ + depth);
            }
            // apron edge border + dashed centre line down the entry
            // aisle to the road, so the access chain reads in aerial
            Line(842f, -786f, 892f, -786f); Line(892f, -786f, 892f, -834f);
            Line(892f, -834f, 842f, -834f);
            Line(842f, -834f, 842f, -820f); Line(842f, -808f, 842f, -786f);
            for (float x = 788f; x < 884f; x += 6f)
                Line(x, -814f, x + 3f, -814f);
            MakeMesh(root, "parking bays", v, t, null, lineMat);
        }

        // west access ramp deck (fix34): west road -> circuit merge
        // samples 146..162, road-bridge standard like the pit ramp.
        // Parapet open at the at-grade west-road junction (height
        // above ground < ~0.5 m, tapered in as it rises), track-side
        // parapet faded out through the merge gore so no wall stands
        // between ramp and circuit, outside parapet continuous into
        // the circuit parapet and tapered on the tail stripe.
        {
            int m = westWorld.Length;
            var rc = new Vector3[m]; var rs = new Vector3[m];
            for (int i = 0; i < m; i++) {
                // +0.30: 2 cm under the circuit deck where the tail
                // overlaps it (no z-fighting on the merge apron)
                rc[i] = new Vector3(westWorld[i].x, westH[i] + 0.30f, westWorld[i].y);
                var d = westWorld[Mathf.Min(m - 1, i + 1)] - westWorld[Mathf.Max(0, i - 1)];
                rs[i] = new Vector3(d.y, 0f, -d.x).normalized;   // +side = outside (SW)
            }
            OpenRibbon("west access ramp", rc, rs, i => -westHalf[i], i => westHalf[i], 0f, asphaltMat);
            OpenRibbon("west ramp soffit", rc, rs,
                       i => -(westHalf[i] + 0.47f), i => westHalf[i] + 0.47f, -1.1f, concreteMat);
            OpenRibbon("west ramp edge line L", rc, rs,
                       i => -(westHalf[i] - 0.45f), i => -(westHalf[i] - 0.15f), 0.02f, lineMat);
            OpenRibbon("west ramp edge line R", rc, rs,
                       i => westHalf[i] - 0.45f, i => westHalf[i] - 0.15f, 0.02f, lineMat);
            float RiseScale(int i) =>
                SeaSmooth((westH[i] - westGround[i] - 0.5f) / 1.5f);
            float WestScaleOut(int i) {
                float t = (float)i / (m - 1);
                return RiseScale(i) * SeaSmooth((1f - t) / 0.05f);
            }
            float WestScaleIn(int i) {
                float t = (float)i / (m - 1);
                // open through the merge gore (t > ~0.68)
                return RiseScale(i) * SeaSmooth((0.86f - t) / 0.18f);
            }
            Parapet("west ramp parapet out", rc, rs, 1f, i => westHalf[i], WestScaleOut);
            Parapet("west ramp parapet in", rc, rs, -1f, i => westHalf[i], WestScaleIn);
            // piers on the elevated stretch, solid, off carriageways
            // below and out of the merge gore under the circuit edge
            for (int i = 8; i < m - 4; i += 7) {
                if (westH[i] - westGround[i] < 2.2f) continue;   // at grade
                if (SeaCircuitArea.Dist(westLocal[i]) < 14f) continue;
                int at = -1;
                for (int shift = 0; shift <= 2 && at < 0; shift++)
                    foreach (int cand in new[] { i + shift, i - shift }) {
                        if (cand < 2 || cand >= m - 2) continue;
                        var hit = world.Query(westWorld[cand],
                                              world.Ground(westWorld[cand]) + 1f, false, 4f);
                        if (!hit.ok || hit.structure) { at = cand; break; }
                    }
                if (at < 0) continue;
                float top = rc[at].y - 1.1f;
                float g = world.Ground(westWorld[at]);
                if (top - g + 1f < 3f) continue;
                float foot = g - 1f, hp = westHalf[at];
                var tang = (westWorld[Mathf.Min(m - 1, at + 1)] -
                            westWorld[Mathf.Max(0, at - 1)]).normalized;
                float yawDeg = Mathf.Atan2(tang.x, tang.y) * Mathf.Rad2Deg;
                var lats = hp > 6f ? new[] { -hp * 0.5f, hp * 0.5f } : new[] { 0f };
                float size = hp > 6f ? 1.6f : 1.8f;
                foreach (float lat in lats) {
                    var pp = rc[at] + rs[at] * lat;
                    var post = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    post.name = "west ramp pier"; post.transform.SetParent(root, false);
                    post.transform.localPosition = new Vector3(pp.x, (top + foot) * 0.5f, pp.z);
                    post.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
                    post.transform.localScale = new Vector3(size, top - foot, size);
                    post.GetComponent<MeshRenderer>().sharedMaterial = concreteMat;
                    Object.Destroy(post.GetComponent<Collider>());
                    world.AddPier(new Vector2(pp.x, pp.z), size * 0.5f, tang, foot, top);
                    seaPiers.Add((new Vector2(pp.x, pp.z), size * 0.5f, foot, top));
                    pillars++;
                }
            }
        }
        return pillars;
    }

    // curved white beach around the bay inlet mouth east of the circuit:
    // a smooth arc of sand between the sea edge and the coast road,
    // sloping into the water (lan: 海的边缘 / 入海口 / 弧度的白色沙滩)
    void BuildInletBeach(Transform root, Material sandMat, Material wetSandMat) {
        // shoreline arc, Shenzhen-local: from the inlet's north shore,
        // around the mouth, down the coast road side to Binhai Ave
        var ctrl = new[] {
            new Vector2(1135,-880), new Vector2(1185,-960), new Vector2(1215,-1080),
            new Vector2(1225,-1230), new Vector2(1210,-1400), new Vector2(1180,-1580),
            new Vector2(1150,-1740),
        };
        var shore = new List<Vector2>();
        for (int i = 0; i + 1 < ctrl.Length; i++) {
            var p0 = ctrl[Mathf.Max(0, i - 1)]; var p1 = ctrl[i];
            var p2 = ctrl[i + 1]; var p3 = ctrl[Mathf.Min(ctrl.Length - 1, i + 2)];
            for (int k = 0; k < 10; k++) {
                float t = k / 10f, t2 = t * t, t3 = t2 * t;
                shore.Add(0.5f * ((2f * p1) + (-p0 + p2) * t +
                        (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                        (-p0 + 3f * p1 - 3f * p2 + p3) * t3));
            }
        }
        shore.Add(ctrl[ctrl.Length - 1]);
        // profile across the beach, land side -> sea side (east = +side):
        // dry sand by the road, wet sand at the waterline, into the sea
        float[] off = { -16f, -6f, 2f, 12f };
        var v = new List<Vector3>(); var tri = new List<int>(); var uv = new List<Vector2>();
        var vw = new List<Vector3>(); var tw = new List<int>(); var uvw = new List<Vector2>();
        for (int i = 0; i + 1 < shore.Count; i++) {
            for (int s = 0; s + 1 < off.Length; s++) {
                var vv = s < 2 ? v : vw; var tt = s < 2 ? tri : tw;
                var uu = s < 2 ? uv : uvw;
                int b = vv.Count;
                foreach (var k in new[] { i, i + 1 }) {
                    var d = shore[Mathf.Min(shore.Count - 1, k + 1)] -
                            shore[Mathf.Max(0, k - 1)];
                    var sd = new Vector2(d.y, -d.x).normalized;   // east, to sea
                    var w0 = world.ShenzhenToWorld.MultiplyPoint3x4(
                        new Vector3(shore[k].x, 0f, shore[k].y));
                    float sea = world.SeaLevel(new Vector2(w0.x, w0.z)) + 0.3f;
                    float[] ys = { sea + 1.1f, sea + 0.45f, sea + 0.05f, sea - 0.5f };
                    float taper = SeaSmooth(Mathf.Min(k, shore.Count - 1 - k) / 8f);
                    foreach (var e in new[] { s, s + 1 }) {
                        var lp = shore[k] + sd * (off[e] * Mathf.Lerp(0.25f, 1f, taper));
                        var w = world.ShenzhenToWorld.MultiplyPoint3x4(
                            new Vector3(lp.x, 0f, lp.y));
                        vv.Add(new Vector3(w.x, ys[e], w.z));
                        uu.Add(new Vector2(lp.x / 6f, lp.y / 6f));   // sand texture tiling
                    }
                }
                tt.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
            }
        }
        MakeMeshUV(root, "inlet white beach", v, tri, uv, sandMat);
        MakeMeshUV(root, "inlet wet sand", vw, tw, uvw, wetSandMat);
    }

    // smoke probe: lap, parapet railing sections, containment clamp
    // (straight, corner, T1 east restored both sides, west pit wall
    // both sides, west merge), solid pier/building collision, and
    // driven paths west road->parking, parking->west ramp->circuit
    // ->pit and back, track->pit->track: surface at every 2 m step,
    // height step < 0.35 m (fix33 junction fall regression).
    public string ProbeSeaCircuit(out bool ok) {
        BuildSeaCircuit();
        ok = seaBuilt && seaWorld != null && seaPiers.Count > 0;
        int contained = 0, tries = 0;
        foreach (int i in new[] { SeaSpawnSample, 100, 200, 300 }) {
            int j = (i + 1) % seaWorld.Length;
            var tang = (seaWorld[j] - seaWorld[i]).normalized;
            var side = new Vector2(tang.y, -tang.x);
            float ys = seaH[i] + 0.32f;
            foreach (float sgn in new[] { -1f, 1f }) {
                tries++;
                var p0 = seaWorld[i];
                var np = p0 + side * (sgn * (seaHalf[i] + seaKerb[i] + 12f));
                SeaContain(p0, ref np, ys, 1.14f, out _, out _);
                if (!SeaOutside(np, ys, 1.14f, out _, out _, out _)) contained++;
                else Debug.Log($"SeaCircuit probe contain fail generic sample {i} sgn {sgn}");
            }
        }
        // T1 east restored (fix35): both parapets solid at sample 84
        // (east pit lane/building/ramp/parking gone, no opening)
        {
            int sample = 84;
            var tang = (seaWorld[sample + 1] - seaWorld[sample - 1]).normalized;
            var side = new Vector2(tang.y, -tang.x);
            float ys = seaH[sample] + 0.32f;
            foreach (float sgn in new[] { -1f, 1f }) {
                tries++;
                var p0 = seaWorld[sample];
                var np = p0 + side * (sgn * (seaEdge[sample] + 12f));
                SeaContain(p0, ref np, ys, 1.14f, out _, out _);
                if (!SeaOutside(np, ys, 1.14f, out _, out _, out _)) contained++;
                else Debug.Log($"SeaCircuit probe contain fail T1 sgn {sgn}");
            }
        }
        // west pit wall: from the track centre stepping +side across
        // the pit wall, and from the pit lane centre stepping -side
        // (pit wall) / +side (outer parapet), must clamp in the union
        foreach (int sample in new[] { 172, 176, 180 }) {
            int k = sample - SeaCircuitArea.PitFirst;
            var tang = (seaWorld[sample + 1] - seaWorld[sample - 1]).normalized;
            var side = new Vector2(tang.y, -tang.x);   // +side outside/north
            float ys = seaH[sample] + 0.32f;
            foreach (var (p0, step) in new[] {
                         (seaWorld[sample] + side * (seaEdge[sample] - 1.2f), side * 2.5f),
                         (seaWorld[sample] + side * (seaEdge[sample] - 1.2f), side * 14f),
                         (pitWorld[k] - side * 3.2f, -side * 2.5f),
                         (pitWorld[k] + side * 3.2f, side * 2.5f) }) {
                tries++;
                var np = p0 + step;
                bool hit = SeaContain(p0, ref np, ys, 1.14f, out _, out _);
                if (hit && !SeaOutside(np, ys, 1.14f, out _, out _, out _)) contained++;
                else {
                    DeckMeasure(pitWorld, pitH, i => 4.5f, false, true, true, np,
                                out float o1, out float dh1, out _, out _, out float la1, out float ha1, out float di1);
                    DeckMeasure(seaWorld, seaH, i => seaEdge[i], true, false, false, np,
                                out float o2, out float dh2, out _, out _, out float la2, out float ha2, out float di2);
                    DeckMeasure(westWorld, westH, i => westHalf[i], false, true, true, np,
                                out float o3, out float dh3, out _, out _, out float la3, out float ha3, out float di3);
                    Debug.Log($"SeaCircuit probe contain fail pitwall sample {sample} step {step} hit {hit} ys {ys:0.00} pit o{o1:0.00} dh{dh1:0.00} lat{la1:0.00} half{ha1:0.00} dist{di1:0.00} sea o{o2:0.00} dh{dh2:0.00} lat{la2:0.00} half{ha2:0.00} dist{di2:0.00} west o{o3:0.00} dh{dh3:0.00} lat{la3:0.00} dist{di3:0.00}");
                }
            }
        }
        // west ramp containment (fix34): mid-ramp both sides clamp;
        // circuit outside parapet still solid away from the merge
        // opening (samples 128 and 168); at the merge (sample 150) a
        // step out of the circuit lands on the ramp deck (open
        // junction, not a fall and not a wall)
        bool westMergeOpen = false;
        if (westWorld != null && westWorld.Length > 20) {
            int i = westWorld.Length / 2;
            var tang = (westWorld[i + 1] - westWorld[i]).normalized;
            var side = new Vector2(tang.y, -tang.x);
            foreach (float sgn in new[] { -1f, 1f }) {
                tries++;
                var p0 = westWorld[i];
                var np = p0 + side * (sgn * 16f);
                SeaContain(p0, ref np, westH[i] + 0.32f, 1.14f, out _, out _);
                if (!SeaOutside(np, westH[i] + 0.32f, 1.14f, out _, out _, out _)) contained++;
                else Debug.Log($"SeaCircuit probe contain fail westramp sgn {sgn}");
            }
            foreach (int sample in new[] { 128, 210 }) {
                tries++;
                var tg = (seaWorld[sample + 1] - seaWorld[sample - 1]).normalized;
                var sd = new Vector2(tg.y, -tg.x);   // +side outside
                var p0 = seaWorld[sample];
                var np = p0 + sd * (seaHalf[sample] + seaKerb[sample] + 12f);
                SeaContain(p0, ref np, seaH[sample] + 0.32f, 1.14f, out _, out _);
                if (!SeaOutside(np, seaH[sample] + 0.32f, 1.14f, out _, out _, out _)) contained++;
                else Debug.Log($"SeaCircuit probe contain fail westoutside sample {sample}");
            }
            {
                int sample = 150;
                var tg = (seaWorld[sample + 1] - seaWorld[sample - 1]).normalized;
                var sd = new Vector2(tg.y, -tg.x);
                var np = seaWorld[sample] + sd * (seaEdge[sample] + 3f);
                westMergeOpen = !SeaOutside(np, seaH[sample] + 0.32f, 1.14f,
                                            out _, out _, out _) &&
                                SeaCircuitSurface(np, seaH[sample] + 0.32f, out _);
            }
        }
        // driven paths over the deck union
        int pathOk = 0, pathTries = 0; float maxStep = 0f;
        void CheckPath(string name, List<(Vector2 p, float ys)> path0) {
            int ok0 = pathOk, tries0 = pathTries;
            // densify to ~2 m steps: the T1 deck itself climbs ~6%
            // following the stadium mound, so sample-spaced points
            // (~10.7 m) step >0.35 m on grade alone; the junction
            // discontinuity this probe guards is per car-step
            var path = new List<(Vector2, float)>();
            for (int i = 0; i < path0.Count; i++) {
                if (i > 0) {
                    float d = Vector2.Distance(path0[i].p, path0[i - 1].p);
                    int sub = Mathf.Max(1, Mathf.CeilToInt(d / 2f));
                    for (int k = 1; k < sub; k++)
                        path.Add((Vector2.Lerp(path0[i - 1].p, path0[i].p, (float)k / sub),
                                  Mathf.Lerp(path0[i - 1].ys, path0[i].ys, (float)k / sub)));
                }
                path.Add(path0[i]);
            }
            float prevH = float.NaN;
            foreach (var (pt, ys) in path) {
                pathTries++;
                // deck union surface, or the road surface at an
                // at-grade junction foot (west road, fix34)
                bool onDeck = SeaCircuitSurface(pt, ys, out float h);
                if (!onDeck) {
                    var hit = world.Query(pt, ys, false, 4f);
                    if (!hit.ok) {
                        Debug.Log($"SeaCircuit probe path {name} no surface at {pt}");
                        prevH = float.NaN; continue;
                    }
                    h = hit.h;
                }
                bool stepOk = float.IsNaN(prevH) || Mathf.Abs(h - prevH) < 0.35f;
                if (!float.IsNaN(prevH))
                    maxStep = Mathf.Max(maxStep, Mathf.Abs(h - prevH));
                prevH = h;   // successive points, no cascade after a fail
                // containment only applies on a deck: a car on the
                // west road beside the rising ramp foot is outside
                // the deck union but on a road, not falling or walled
                // (fix37 east-leg parking path, 14 such points)
                if (stepOk && (!onDeck ||
                    !SeaOutside(pt, h, 1.14f, out _, out _, out _))) pathOk++;
                else if (pathTries - tries0 <= 200)
                    Debug.Log($"SeaCircuit probe path {name} fail at {pt} h={h:0.00} stepOk={stepOk}");
            }
            Debug.Log($"SeaCircuit probe path {name}: {pathOk - ok0}/{pathTries - tries0}");
        }
        // track -> pit entry -> pit lane -> pit exit -> track (west)
        {
            var path = new List<(Vector2, float)>();
            for (int i = 148; i <= 200; i += 1) {
                float f = i < 168 ? SeaSmooth((i - 156) / 12f)
                        : i > 180 ? 1f - SeaSmooth((i - 180) / 12f) : 1f;
                f = Mathf.Clamp01(f);
                Vector2 pt = seaWorld[i];
                if (i >= SeaCircuitArea.PitFirst && i <= SeaCircuitArea.PitLast)
                    pt = Vector2.Lerp(seaWorld[i],
                                      pitWorld[i - SeaCircuitArea.PitFirst], f);
                path.Add((pt, seaH[i] + 0.32f));
            }
            CheckPath("track-pit-track", path);
        }
        // west road -> parking entry -> parking, and back (fix37):
        // south down the west road west leg (game_data centreline
        // (818,-732)->(806,-777)->(796,-819); a straight x820 line
        // runs down the median between the legs, no road surface -
        // smoke 110/124), east through the flared T-junction mouth
        // across both legs and the entry band into the apron aisle,
        // then a bay-row loop inside the apron
        List<(Vector2, float)> ParkingPath() {
            var path = new List<(Vector2, float)>();
            foreach (var lp in new[] { new Vector2(824f, -706f),
                                       new Vector2(820f, -728f),
                                       new Vector2(813f, -755f),
                                       new Vector2(806f, -777f),
                                       new Vector2(796f, -819f),
                                       new Vector2(820f, -814f),
                                       new Vector2(842f, -814f),
                                       new Vector2(867f, -814f),
                                       new Vector2(886f, -814f),
                                       new Vector2(886f, -795f),
                                       new Vector2(867f, -795f),
                                       new Vector2(867f, -814f) }) {
                var pw = world.ShenzhenToWorld.MultiplyPoint3x4(
                    new Vector3(lp.x, 0f, lp.y));
                var pt = new Vector2(pw.x, pw.z);
                var hit = world.Query(pt, world.Ground(pt) + 1f, false, 4f);
                path.Add((pt, hit.ok ? hit.h : world.Ground(pt) + 0.35f));
            }
            return path;
        }
        {
            var path = ParkingPath();
            CheckPath("westroad-parking", path);
            path.Reverse();
            CheckPath("parking-westroad", path);
        }
        // west road -> west ramp -> circuit, and back (fix34)
        {
            var path = new List<(Vector2, float)>();
            // on the west road leg north of the junction, then the
            // junction foot, up the ramp, onto the circuit to sample 180
            var roadPt = world.ShenzhenToWorld.MultiplyPoint3x4(
                new Vector3(824f, 0f, -706f));
            var rp = new Vector2(roadPt.x, roadPt.z);
            var roadHit = world.Query(rp, world.Ground(rp) + 1f, false, 4f);
            path.Add((rp, roadHit.ok ? roadHit.h : world.Ground(rp) + 0.35f));
            for (int i = 0; i < westWorld.Length; i++)
                path.Add((westWorld[i], westH[i] + 0.32f));
            for (int sample = 163; sample <= 180; sample++)
                path.Add((seaWorld[sample], seaH[sample] + 0.32f));
            CheckPath("westroad-ramp-circuit", path);
            path.Reverse();
            CheckPath("circuit-ramp-westroad", path);
            // parking -> west road -> west ramp -> circuit -> pit,
            // and back pit -> circuit -> west ramp -> parking (the
            // chosen all-west route; no direct pit-parking deck)
            var full = ParkingPath();
            full.Reverse();   // parking -> west road junction
            for (int i = 0; i < westWorld.Length; i++)
                full.Add((westWorld[i], westH[i] + 0.32f));
            for (int sample = 163; sample <= 180; sample++) {
                float f = SeaSmooth((sample - 156) / 12f);
                full.Add((Vector2.Lerp(seaWorld[sample],
                                       pitWorld[sample - SeaCircuitArea.PitFirst],
                                       Mathf.Clamp01(f)),
                          seaH[sample] + 0.32f));
            }
            CheckPath("parking-ramp-circuit-pit", full);
            full.Reverse();
            CheckPath("pit-circuit-ramp-parking", full);
        }
        // west ramp grade already measured (read rule: <= 12%)
        float maxGrade = westMaxGrade;
        // solid pier: a car centre placed inside a pier footprint at
        // ground height must be pushed out by CollidePiers
        bool pierSolid = false;
        if (seaPiers.Count > 0) {
            var pr = seaPiers[seaPiers.Count / 2];
            var c = pr.c;
            float y = Mathf.Min(pr.top - 1f, pr.foot + 2f);
            var n = world.CollidePiers(ref c, y, 1.05f);
            pierSolid = n != Vector2.zero && Vector2.Distance(c, pr.c) > pr.hs;
        }
        // pit building solid at ground and deck height
        bool buildingSolid = false;
        {
            var c = pitBuildingCentre;
            float y = Mathf.Min(pitBuildingTop - 1f, pitBuildingFoot + 2f);
            var n = world.CollidePiers(ref c, y, 1.05f);
            buildingSolid = n != Vector2.zero &&
                            Vector2.Distance(c, pitBuildingCentre) > 5f;
        }
        ok &= contained == tries && pierSolid && buildingSolid &&
              seaRailSections > 0 && pathOk == pathTries && maxGrade <= 0.12f &&
              westMaxGrade <= 0.12f && westMergeOpen;
        return $"sea circuit lap {SeaCircuitArea.LapLength:0} m contained {contained}/{tries} " +
               $"parapetRailingSections={seaRailSections} solidPiers={seaPiers.Count} pierSolid={pierSolid} " +
               $"pitBuildingSolid={buildingSolid} paths {pathOk}/{pathTries} maxHeightStep={maxStep:0.00} " +
               $"westRampLen={westLen:0}m " +
               $"westRampMaxGrade={westMaxGrade * 100f:0.0}% westMergeOpen={westMergeOpen} " +
               $"treesMovedAside={seaTreesMoved}";
    }

    // parking surface height: smoothed ground +0.35 m on the apron,
    // blending to the west-road surface height across the entry
    // band (fix37: road legs at x~790 and x~820, junction centre
    // x~805) so the T-junction is at grade with no step either way.
    float SmoothGround(Vector2 worldPos) {
        float sum = 0f;
        for (int dx = -12; dx <= 12; dx += 12)
            for (int dz = -12; dz <= 12; dz += 12)
                sum += world.Ground(worldPos + new Vector2(dx, dz));
        return sum / 9f;
    }
    float parkRoadHW = float.NaN, parkRoadHE = float.NaN;
    float ParkHeight(Vector2 local, Vector2 worldPos) {
        if (float.IsNaN(parkRoadHW)) {
            // west-road surface heights at the entry junction: the
            // two legs differ by ~1.35 m (smoke probe maxHeightStep
            // 1.35 at the mouth), so blend leg to leg across the
            // entry band, then to the apron height east of the road
            float RoadH(float x, float z) {
                var cw = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(x, 0f, z));
                var cp = new Vector2(cw.x, cw.z);
                var hit = world.Query(cp, world.Ground(cp) + 1f, false, 4f);
                return hit.ok ? hit.h : SmoothGround(cp) + 0.35f;
            }
            parkRoadHW = RoadH(796f, -819f);   // west leg centreline
            parkRoadHE = RoadH(820f, -814f);   // east leg centreline
        }
        float h = SmoothGround(worldPos) + 0.35f;
        if (local.x < SeaCircuitArea.ParkMin.x) {
            float roadH = Mathf.Lerp(parkRoadHW, parkRoadHE,
                                     SeaSmooth((local.x - 790f) / 30f));
            h = local.x <= 820f ? roadH
                : Mathf.Lerp(roadH, h, SeaSmooth((local.x - 820f) / 22f));
        }
        return h;
    }

    // spawn on the circuit main straight under the gantry, heading north
    // (welcome-page 海上春笋赛道 entry and reset while in that mode)
    void SpawnOnSeaCircuit() {
        BuildSeaCircuit();
        if (seaWorld == null) return;
        int i = SeaSpawnSample;
        x = seaWorld[i].x; z = seaWorld[i].y;
        var d = seaWorld[(i + 1) % seaWorld.Length] - seaWorld[(i + seaWorld.Length - 1) % seaWorld.Length];
        yaw = Mathf.Atan2(d.x, d.y);
        y = seaH[i] + 0.32f - PeakTrack.RoadLift;
        v = 0; steer = 0; grade = 0; flyAlt = 0; flyRate = 0; inGarage = false;
        state = State.Free; msg = "海上春笋赛道";
        Recentre(true);
        PlaceCar(0, true);
    }

    static float SeaSmooth(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

    // pit lane centre offset beyond the carriageway edge, by sample
    static float PitOffsetExtra(int i) {
        if (i < 168) return Mathf.Lerp(0.5f, 6f, SeaSmooth((i - 156) / 12f));
        if (i > 180) return Mathf.Lerp(6f, 0.5f, SeaSmooth((i - 180) / 12f));
        return 6f;
    }
    // pit-wall (outside parapet) height scale: 0 in the pit entry
    // (162..168) and exit (182..188) crossings, tapering ~2.5 samples
    static float PitGapScale(int i) {
        float d = float.MaxValue;
        foreach (var (a, b) in new[] { (162, 168), (182, 188) }) {
            if (i >= a && i <= b) return 0f;
            d = Mathf.Min(d, Mathf.Min(Mathf.Abs(i - a), Mathf.Abs(i - b)));
        }
        return SeaSmooth(d / 2.5f);
    }
    // outside-parapet height scale: 0 in the west ramp merge opening
    // (samples 142..156), tapering back over ~2.5 samples (fix34)
    static float WestGapScale(int i) {
        if (i >= 142 && i <= 156) return 0f;
        float d = Mathf.Min(Mathf.Abs(i - 142), Mathf.Abs(i - 156));
        return SeaSmooth(d / 2.5f);
    }

    // flat ribbon mesh between two lateral offsets (merged, one draw call)
    static void Ribbon(Transform parent, string name, Vector3[] centre, Vector3[] side,
                       System.Func<int, float> offL, System.Func<int, float> offR,
                       float yOff, Material mat) {
        int n = centre.Length;
        var v = new List<Vector3>(n * 2); var t = new List<int>(n * 6);
        for (int i = 0; i < n; i++) {
            v.Add(centre[i] + side[i] * offL(i) + Vector3.up * yOff);
            v.Add(centre[i] + side[i] * offR(i) + Vector3.up * yOff);
        }
        for (int i = 0; i < n; i++) {
            int j = (i + 1) % n, b = i * 2, c = j * 2;
            t.AddRange(new[] { b, c, b + 1, b + 1, c, c + 1 });
        }
        MakeMesh(parent, name, v, t, null, mat);
    }

    static void MakeMesh(Transform parent, string name, List<Vector3> v, List<int> t,
                         List<Color> cols, Material mat) {
        if (v.Count == 0 || t.Count == 0) return;
        var go = new GameObject(name); go.transform.SetParent(parent, false);
        var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(v); mesh.SetTriangles(t, 0);
        if (cols != null) mesh.SetColors(cols);
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        go.AddComponent<MeshFilter>().mesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
    }

    static void MakeMeshUV(Transform parent, string name, List<Vector3> v,
                           List<int> t, List<Vector2> uv, Material mat) {
        if (v.Count == 0 || t.Count == 0) return;
        var go = new GameObject(name); go.transform.SetParent(parent, false);
        var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(v); mesh.SetTriangles(t, 0); mesh.SetUVs(0, uv);
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        go.AddComponent<MeshFilter>().mesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
    }

    // closed centreline in world coords for the minimap road list
    Vector3[] SeaMinimapPts() {
        if (world == null) return null;
        var c = SeaCircuitArea.Centreline;
        var pts = new Vector3[c.Length / 4 + 1];
        for (int i = 0; i < pts.Length; i++) {
            var p = c[(i * 4) % c.Length];
            pts[i] = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(p.x, 0f, p.y));
        }
        return pts;
    }
    // west pit lane + west ramp + parking outline, minimap (fix35)
    Vector3[][] SeaPitMinimapPts() {
        if (world == null || pitWorld == null) return null;
        Vector3 W(Vector2 p) => world.ShenzhenToWorld.MultiplyPoint3x4(
            new Vector3(p.x, 0f, p.y));
        var pit = new Vector3[pitWorld.Length];
        for (int i = 0; i < pit.Length; i++)
            pit[i] = new Vector3(pitWorld[i].x, 0f, pitWorld[i].y);
        var west = new Vector3[(westWorld.Length + 2) / 3];
        for (int i = 0; i < west.Length; i++) {
            var p = westWorld[Mathf.Min(westWorld.Length - 1, i * 3)];
            west[i] = new Vector3(p.x, 0f, p.y);
        }
        var park = new[] {
            W(SeaCircuitArea.ParkEntryMin),
            W(new Vector2(SeaCircuitArea.ParkMin.x, SeaCircuitArea.ParkEntryMin.y)),
            W(SeaCircuitArea.ParkMin),
            W(new Vector2(SeaCircuitArea.ParkMax.x, SeaCircuitArea.ParkMin.y)),
            W(SeaCircuitArea.ParkMax),
            W(new Vector2(SeaCircuitArea.ParkMin.x, SeaCircuitArea.ParkMax.y)),
            W(new Vector2(SeaCircuitArea.ParkMin.x, SeaCircuitArea.ParkEntryMax.y)),
            W(new Vector2(SeaCircuitArea.ParkEntryMin.x, SeaCircuitArea.ParkEntryMax.y)),
            W(SeaCircuitArea.ParkEntryMin),
        };
        return new[] { pit, park, west };
    }

    // One deck of the union: nearest segment, signed distance outside
    // its parapet line (half + 0.1 m slope allowance - car radius),
    // deck height, inward normal and direction. Open ends (pit
    // entry/exit, ramp foot/junction) are inside the union where the
    // next deck takes over. Height-gated by the caller.
    bool DeckMeasure(Vector2[] pts, float[] h, System.Func<int, float> half,
                     bool closed, bool openStart, bool openEnd, Vector2 q,
                     out float outD, out float deckH, out Vector2 inward,
                     out Vector2 dir, out float latAbs, out float halfAt, out float dist) {
        outD = float.MaxValue; deckH = 0f; inward = Vector2.zero;
        dir = Vector2.zero; latAbs = float.MaxValue; halfAt = 0f; dist = float.MaxValue;
        if (pts == null || pts.Length < 2) return false;
        float bestD = float.MaxValue; int bi = -1; float bt = 0f;
        int segs = closed ? pts.Length : pts.Length - 1;
        for (int i = 0; i < segs; i++) {
            var a = pts[i]; var ab = pts[(i + 1) % pts.Length] - a;
            float t = Mathf.Clamp01(Vector2.Dot(q - a, ab) /
                                    Mathf.Max(1e-4f, ab.sqrMagnitude));
            float d = (q - (a + ab * t)).sqrMagnitude;
            if (d < bestD) { bestD = d; bi = i; bt = t; }
        }
        dist = Mathf.Sqrt(bestD);
        var qa = pts[bi]; var qab = pts[(bi + 1) % pts.Length] - qa;
        var qq = qa + qab * bt;
        deckH = Mathf.Lerp(h[bi], h[(bi + 1) % pts.Length], bt) + 0.32f;
        var tang = qab.normalized;
        var side = new Vector2(tang.y, -tang.x);
        float lat = Vector2.Dot(q - qq, side);
        latAbs = Mathf.Abs(lat);
        halfAt = Mathf.Lerp(half(bi), half((bi + 1) % pts.Length), bt);
        // Euclidean distance to the segment, not just lateral: beyond
        // a segment end latAbs stays small along the line extension
        // (pit entry connector end exempted pit outer parapet samples
        // 172..180 in the union, smoke probe contained 23/26)
        outD = dist - (halfAt + 0.1f);
        // beyond an open end the next deck / apron takes over, but
        // only in line with this deck: the pit entry connector end
        // (sample 168) otherwise exempted the whole pit outer
        // parapet 172..180, within 40 m beyond it (smoke probe)
        if (openStart && bi == 0 && Vector2.Dot(q - qa, tang) < 0f &&
            Vector2.Distance(q, qa) < 15f && latAbs < halfAt + 1f)
            outD = Mathf.Min(outD, -1f);
        if (openEnd && bi == segs - 1 &&
            Vector2.Dot(q - pts[pts.Length - 1], tang) > 0f &&
            Vector2.Distance(q, pts[pts.Length - 1]) < 15f &&
            latAbs < halfAt + 1f)
            outD = Mathf.Min(outD, -1f);
        inward = side * -Mathf.Sign(lat == 0f ? 1f : lat);
        dir = tang;
        return true;
    }

    // Signed distance outside the deck union (circuit + west pit
    // lane + west ramp + parking apron) at car height ys: > 0 beyond
    // a parapet line. Junctions are inside the union, so they stay
    // open; the pit wall is the gap between track and pit lane decks,
    // so it stays solid. Height-gated: under a bridge or well above
    // the deck is not "outside", it is not on the deck at all. The
    // parking apron has no parapet: inside it is never outside.
    bool SeaOutside(Vector2 q, float ys, float radius,
                    out float deckH, out Vector2 inward, out Vector2 dir) {
        deckH = 0f; inward = Vector2.zero; dir = Vector2.zero;
        if (!seaBuilt || seaWorld == null) return false;
        float best = float.MaxValue; bool anyDeck = false;
        float bestH = 0f; Vector2 bestIn = Vector2.zero, bestDir = Vector2.zero;
        void Consider(Vector2[] pts, float[] h, System.Func<int, float> half,
                      bool closed, bool openStart, bool openEnd,
                      bool gradeExempt = false) {
            if (!DeckMeasure(pts, h, half, closed, openStart, openEnd, q,
                             out float outD, out float dh, out var inw,
                             out var dr, out _, out float halfAt, out float dist)) return;
            if (dist > halfAt + 25f) return;   // far from this deck
            if (Mathf.Abs(ys - dh) >= 3f) return;
            // a ramp deck still at grade is a road junction, not a
            // wall: parapet is open there and road traffic crosses it
            // (west-road junction fix34/35)
            if (gradeExempt && dh - world.Ground(q) < 0.8f) return;
            anyDeck = true;
            float o = outD + radius;
            if (o < best) { best = o; bestH = dh; bestIn = inw; bestDir = dr; }
        }
        Consider(seaWorld, seaH, i => seaEdge[i], true, false, false);
        Consider(pitWorld, pitH, i => 4.5f, false, true, true);
        Consider(westWorld, westH, i => westHalf[i], false, true, true, true);
        Consider(connEntry, connEntryH, i => 6.5f, false, true, true);
        Consider(connExit, connExitH, i => 5.5f, false, true, true);
        // parking apron at ground level: inside = not outside
        var l3 = world.WorldToShenzhen.MultiplyPoint3x4(new Vector3(q.x, 0f, q.y));
        if (SeaCircuitArea.InParking(new Vector2(l3.x, l3.z))) {
            float ph = ParkHeight(new Vector2(l3.x, l3.z), q);
            if (Mathf.Abs(ys - ph) < 3f) {
                anyDeck = true;
                if (-1f < best) { best = -1f; bestH = ph; }
            }
        }
        deckH = bestH; inward = bestIn; dir = bestDir;
        return anyDeck && best > 0f;
    }

    // at deck height on/near the bridge (for the guardrail gate)
    public bool SeaOnDeck(Vector2 p, float ys, float margin) =>
        seaBuilt && seaWorld != null &&
        (SeaCircuitSurface(p, ys, out _) || SeaNearDeckHeight(p, ys, margin));

    bool SeaNearDeckHeight(Vector2 p, float ys, float margin) {
        bool Near(Vector2[] pts, float[] h, System.Func<int, float> half,
                  bool closed, bool openStart, bool openEnd) =>
            DeckMeasure(pts, h, half, closed, openStart, openEnd, p,
                        out _, out float dh, out _, out _,
                        out float latAbs, out float halfAt, out float dist) &&
            dist < halfAt + margin && Mathf.Abs(ys - dh) < 3f;
        return Near(seaWorld, seaH, i => seaEdge[i], true, false, false) ||
               Near(pitWorld, pitH, i => 4.5f, false, true, true) ||
               Near(westWorld, westH, i => westHalf[i], false, true, true) ||
               Near(connEntry, connEntryH, i => 6.5f, false, true, true) ||
               Near(connExit, connExitH, i => 5.5f, false, true, true);
    }

    // Bridge parapet containment (read/DEVELOPMENT.md: 桥上的护墙
    // 不能撞开（防止掉下桥）): the parapet is a solid wall like a road
    // bridge's, never breakable like an expressway W-beam. A car that
    // was on the deck cannot cross the parapet line at any speed or
    // frame step - the step is clamped back to the wall. Only deck
    // junctions (inside the union) stay open.
    public bool SeaContain(Vector2 p, ref Vector2 np, float ys, float radius,
                           out Vector2 inward, out Vector2 dir) {
        inward = Vector2.zero; dir = Vector2.zero;
        if (!seaBuilt || seaWorld == null) return false;
        if (!SeaOutside(np, ys, radius, out _, out inward, out dir)) {
            // tunnelling: a fast step can land inside the next deck
            // across a solid wall (track -> pit lane through the pit
            // wall). If the segment crosses outside the union away
            // from the entry/exit connectors, clamp at the wall.
            if (SeaOutside(p, ys, radius, out _, out _, out _)) return false;
            // sample every ~1 m: the pit-wall gap between decks is
            // ~1.5 m wide, quarter-step samples of a long step jump it
            int sub = Mathf.Clamp(Mathf.CeilToInt(Vector2.Distance(p, np)), 4, 24);
            for (int si = 1; si < sub; si++) {
                float t = (float)si / sub;
                var mid = Vector2.Lerp(p, np, t);
                if (!SeaOutside(mid, ys, radius, out _, out _, out _)) continue;
                bool nearConn =
                    DeckMeasure(connEntry, connEntryH, i => 6.5f, false, true, true,
                                mid, out _, out _, out _, out _, out _, out _, out float d1) && d1 < 9f ||
                    DeckMeasure(connExit, connExitH, i => 5.5f, false, true, true,
                                mid, out _, out _, out _, out _, out _, out _, out float d2) && d2 < 9f;
                if (nearConn) continue;
                float lo2 = 0f, hi2 = t;
                for (int k = 0; k < 12; k++) {
                    float mm = (lo2 + hi2) * 0.5f;
                    if (SeaOutside(Vector2.Lerp(p, np, mm), ys, radius,
                                   out _, out _, out _)) hi2 = mm;
                    else lo2 = mm;
                }
                np = Vector2.Lerp(p, np, lo2);
                SeaOutside(mid, ys, radius, out _, out inward, out dir);
                return true;
            }
            return false;
        }
        // only contain a car that was on the deck (not one at ground
        // level beside/under the bridge): p inside, or just at the wall
        if (SeaOutside(p, ys, radius, out _, out _, out _) &&
            !SeaNearDeckHeight(p, ys, radius + 1.5f)) return false;
        // clamp the step to the parapet line (binary search on the
        // outside measure along p -> np)
        float lo = 0f, hi = 1f;
        for (int k = 0; k < 14; k++) {
            float mid = (lo + hi) * 0.5f;
            if (SeaOutside(Vector2.Lerp(p, np, mid), ys, radius, out _, out _, out _)) hi = mid;
            else lo = mid;
        }
        np = Vector2.Lerp(p, np, lo);
        SeaOutside(np + (np - p).normalized * 0.05f, ys, radius,
                   out _, out inward, out dir);
        return true;
    }

    // Drivable surface over the deck union: circuit asphalt + kerbs,
    // west pit lane, west ramp at its real half width (the old fixed
    // 5.2 m ramp radius dropped the car at the junction), and the
    // parking apron at ground +0.35 m. Where decks overlap heights
    // blend, so no step at pit entry/exit or the west merge.
    bool SeaCircuitSurface(Vector2 p, float ys, out float h) {
        h = seaY + 0.32f;
        if (!seaBuilt || seaWorld == null) return false;
        float bestW = -1f, bestH = 0f, secondW = -1f, secondH = 0f;
        void Consider(Vector2[] pts, float[] hh, System.Func<int, float> half,
                      bool closed, bool openStart, bool openEnd) {
            if (!DeckMeasure(pts, hh, half, closed, openStart, openEnd, p,
                             out float outD, out float dh, out _, out _,
                             out float latAbs, out float halfAt, out float dist)) return;
            if (dist > halfAt + 0.15f) return;
            if (ys < dh - 3f || ys > dh + 6f) return;
            float w = 1f - Mathf.Clamp01(latAbs / Mathf.Max(0.1f, halfAt));
            if (w > bestW) { secondW = bestW; secondH = bestH; bestW = w; bestH = dh; }
            else if (w > secondW) { secondW = w; secondH = dh; }
        }
        Consider(seaWorld, seaH, i => seaEdge[i], true, false, false);
        Consider(pitWorld, pitH, i => 4.5f, false, true, true);
        Consider(westWorld, westH, i => westHalf[i], false, true, true);
        Consider(connEntry, connEntryH, i => 6.5f, false, true, true);
        Consider(connExit, connExitH, i => 5.5f, false, true, true);
        var l3 = world.WorldToShenzhen.MultiplyPoint3x4(new Vector3(p.x, 0f, p.y));
        if (SeaCircuitArea.InParking(new Vector2(l3.x, l3.z))) {
            float ph = ParkHeight(new Vector2(l3.x, l3.z), p);
            if (ys > ph - 3f && ys < ph + 6f && 0.5f > bestW) {
                secondW = bestW; secondH = bestH; bestW = 0.5f; bestH = ph;
            }
        }
        if (bestW < 0f) return false;
        h = bestH;
        if (secondW > 0f && Mathf.Abs(secondH - bestH) < 1.5f) {
            float f = secondW / (bestW + secondW);
            h = Mathf.Lerp(bestH, secondH, f * 0.5f);
        }
        return true;
    }
}
