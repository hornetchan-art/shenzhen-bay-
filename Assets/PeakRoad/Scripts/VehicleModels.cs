using System;
using System.Collections.Generic;
using UnityEngine;

// Detailed traffic vehicles, built in code (no model files): bodies as rounded extrusions of a
// side profile - bumpers, bonnet, wheel arches, boot -, a cabin leaning inwards with its window
// openings cut out (lan 2026-12-28: traffic glass all cut out - no glass material anywhere on a
// traffic car; openings show seats and interior, pillars and frame stay - a solid dark core
// read as a black block in the rear window on device, and bus/truck window bands painted
// matte black were not cut at all, so those side walls and windscreens are real holes now),
// wheels in the arches (tyres with shoulders,
// dished rims with spokes, hubs), head and tail lights, indicators, grilles, number plates (Hong
// Kong: white front, yellow rear; Shenzhen: green NEV plates on 90% of cars, else blue,
// yellow on large vehicles), mirrors, door lines,
// sill trim; taxis with their roof sign, buses and minibuses with window bands, doors on the kerb
// side, destination displays and their liveries. Each vertex carries its colour and its surface
// in uv0 (smoothness, metalness, emission, clear coat) for PeakRoad/Vehicle, so a vehicle is one
// mesh and one draw call. Vehicle frame: x right, y up, z forward, origin on the ground at the
// centre. Traffic draws these near the camera and its simple box models further away.
public static class VehicleModels {
    // kinds, in the order of Traffic.Kind
    public const int Sedan = 0, Suv = 1, Taxi = 2, Van = 3, Minibus = 4, DoubleDecker = 5, Bus = 6, Truck = 7, E6Taxi = 8;   // BYD e6 wagon/MPV taxi (Shenzhen)
    public enum P { Paint, Accent, Roof, Window, Tyre, Rim, Hub, Head, Tail, Amber, Trim, Black, Chrome, Plate, PlateRear, Display, Sign, PlateText, PlateTop, PlateMid, Interior, Count }

    static Color32 C(int r, int g, int b) => new Color32((byte)r, (byte)g, (byte)b, 255);

    // colours (sRGB) and surfaces (smoothness, metalness, emission, clear coat) of every part
    public static void Palette(Color32 paint, Color32 accent, Color32 roof, bool hk, bool large, bool nev, float metallic, float coat,
                               out Color32[] col, out Vector4[] surf) {
        int n = (int)P.Count;
        var cs = new Color32[n]; var ss = new Vector4[n];
        col = cs; surf = ss;
        void Set(P p, Color32 c, float smooth, float metal, float emit = 0, float clear = 0) { cs[(int)p] = c; ss[(int)p] = new Vector4(smooth, metal, emit, clear); }
        Set(P.Paint, paint, 0.55f, metallic, 0, coat);
        Set(P.Accent, accent, 0.55f, metallic * 0.5f, 0, coat);
        Set(P.Roof, roof, 0.55f, metallic * 0.5f, 0, coat);
        Set(P.Window, C(12, 14, 16), 0.12f, 0f);   // far box models' window band only - detailed models have real openings
        Set(P.Interior, C(74, 70, 66), 0.25f, 0f);   // seats / dash seen through the cut-out windows, matte grey-brown
        Set(P.Tyre, C(24, 24, 25), 0.3f, 0f);
        Set(P.Rim, C(178, 181, 186), 0.72f, 1f);
        Set(P.Hub, C(96, 98, 102), 0.6f, 1f);
        Set(P.Head, C(236, 236, 230), 0.92f, 0f, 0.8f);       // daytime running lights
        Set(P.Tail, C(150, 14, 16), 0.85f, 0f, 0.35f);
        Set(P.Amber, C(232, 132, 22), 0.85f, 0f, 0.2f);
        Set(P.Trim, C(40, 42, 44), 0.35f, 0f);
        Set(P.Black, C(10, 10, 11), 0.2f, 0f);
        Set(P.Chrome, C(205, 207, 211), 0.85f, 1f);
        var blue = C(0, 71, 171); var white = C(248, 248, 244); var yellow = C(255, 204, 0);   // rich plate blue / clean white / vivid yellow
        var green = C(0, 176, 116);     // Shenzhen NEV plate green (lower half of the gradient)
        Set(P.Plate, hk ? white : nev ? green : large ? yellow : blue, 0.5f, 0f);
        Set(P.PlateRear, hk ? yellow : nev ? green : large ? yellow : blue, 0.5f, 0f);
        Set(P.PlateText, hk || nev || large ? C(18, 20, 24) : white, 0.5f, 0f);   // glyphs: black on white/yellow/green, white on blue
        Set(P.PlateTop, nev && !hk ? C(226, 248, 232) : hk ? white : large ? yellow : blue, 0.5f, 0f);   // NEV gradient top (pale)
        Set(P.PlateMid, nev && !hk ? C(120, 224, 176) : hk ? white : large ? yellow : blue, 0.5f, 0f);   // NEV gradient middle (mint)
        Set(P.Display, C(255, 150, 30), 0.6f, 0f, 2.2f);       // LED destination display
        Set(P.Sign, C(240, 240, 236), 0.6f, 0f, 0.4f);         // taxi roof sign
    }

    // ------------------------------------------------------------ mesh kit
    class Kit {
        readonly List<Vector3> v = new List<Vector3>();
        readonly List<Color32> col = new List<Color32>();
        readonly List<Vector4> surf = new List<Vector4>();
        readonly List<int> tri = new List<int>();
        readonly Color32[] pc; readonly Vector4[] ps;
        public Kit(Color32[] partCol, Vector4[] partSurf) { pc = partCol; ps = partSurf; }
        public int V(Vector3 p, P part) { v.Add(p); col.Add(pc[(int)part]); surf.Add(ps[(int)part]); return v.Count - 1; }
        // triangle facing n (Unity's front face: Cross(b - a, c - a))
        public void Tri(int a, int b, int c, Vector3 n) {
            if (Vector3.Dot(Vector3.Cross(v[b] - v[a], v[c] - v[a]), n) < 0) { int k = b; b = c; c = k; }
            tri.Add(a); tri.Add(b); tri.Add(c);
        }
        // a, b on one edge, c, d on the next
        public void Strip(int a, int b, int c, int d, Vector3 n) { Tri(a, b, c, n); Tri(b, d, c, n); }
        // a convex polygon facing n
        public void Poly(IList<Vector3> pts, P part, Vector3 n) {
            if (pts.Count < 3) return;
            int b = v.Count;
            foreach (var p in pts) V(p, part);
            for (int i = 1; i + 1 < pts.Count; i++) Tri(b, b + i, b + i + 1, n);
        }
        public void Box(Vector3 c, Vector3 s, P part) {
            var h = s * 0.5f;
            void F(Vector3 n, Vector3 u, Vector3 w) {
                var o = c + Vector3.Scale(n, h);
                var du = Vector3.Scale(u, h); var dw = Vector3.Scale(w, h);
                Poly(new[] { o - du - dw, o + du - dw, o + du + dw, o - du + dw }, part, n);
            }
            F(Vector3.right, Vector3.up, Vector3.forward); F(Vector3.left, Vector3.up, Vector3.forward);
            F(Vector3.up, Vector3.right, Vector3.forward); F(Vector3.down, Vector3.right, Vector3.forward);
            F(Vector3.forward, Vector3.right, Vector3.up); F(Vector3.back, Vector3.right, Vector3.up);
        }
        public Mesh Build(string name) {
            var m = new Mesh { name = name };
            if (v.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(v); m.SetColors(col); m.SetUVs(0, surf); m.SetTriangles(tri, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }
    }

    // ------------------------------------------------------------ 2D helpers (profiles in z, y)
    struct Pt { public Vector2 p; public P part; public float r; public Pt(float z, float y, P part, float r) { p = new Vector2(z, y); this.part = part; this.r = r; } }

    static float Area(IList<Vector2> p) {
        float a = 0;
        for (int i = 0; i < p.Count; i++) { var u = p[i]; var w = p[(i + 1) % p.Count]; a += u.x * w.y - w.x * u.y; }
        return a * 0.5f;
    }
    static float Cross(Vector2 a, Vector2 b, Vector2 c) => (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);

    // triangles of a simple counter-clockwise polygon (ear clipping)
    static List<int> EarClip(IList<Vector2> p) {
        var idx = new List<int>(); for (int i = 0; i < p.Count; i++) idx.Add(i);
        var tris = new List<int>();
        for (int guard = 0; idx.Count > 3 && guard < 10000; guard++) {
            bool cut = false;
            for (int k = 0; k < idx.Count; k++) {
                int i0 = idx[(k + idx.Count - 1) % idx.Count], i1 = idx[k], i2 = idx[(k + 1) % idx.Count];
                float cr = Cross(p[i0], p[i1], p[i2]);
                if (Mathf.Abs(cr) < 1e-7f) { idx.RemoveAt(k); cut = true; break; }   // collinear: drop the point
                if (cr < 0) continue;                                                 // reflex
                bool ear = true;
                for (int m = 0; m < idx.Count && ear; m++) {
                    int j = idx[m]; if (j == i0 || j == i1 || j == i2) continue;
                    var q = p[j];
                    if (Cross(p[i0], p[i1], q) > 0 && Cross(p[i1], p[i2], q) > 0 && Cross(p[i2], p[i0], q) > 0) ear = false;
                }
                if (!ear) continue;
                tris.Add(i0); tris.Add(i1); tris.Add(i2); idx.RemoveAt(k); cut = true; break;
            }
            if (!cut) break;
        }
        for (int k = 1; k + 1 < idx.Count; k++) { tris.Add(idx[0]); tris.Add(idx[k]); tris.Add(idx[k + 1]); }
        return tris;
    }

    // a convex counter-clockwise polygon moved inwards by d on every edge
    static List<Vector2> Inset(IList<Vector2> p, float d) {
        int n = p.Count; var o = new List<Vector2>(n);
        for (int i = 0; i < n; i++) {
            Vector2 a0 = p[(i + n - 1) % n], a1 = p[i], a2 = p[(i + 1) % n];
            Vector2 e0 = (a1 - a0).normalized, e1 = (a2 - a1).normalized;
            Vector2 p0 = a0 + new Vector2(-e0.y, e0.x) * d, p1 = a1 + new Vector2(-e1.y, e1.x) * d;
            float den = e0.x * e1.y - e0.y * e1.x;
            if (Mathf.Abs(den) < 1e-5f) { o.Add(p1); continue; }
            float t = ((p1.x - p0.x) * e1.y - (p1.y - p0.y) * e1.x) / den;
            o.Add(p0 + e0 * t);
        }
        return o;
    }
    // the part of a polygon with min <= z <= max
    static List<Vector2> ClipZ(IList<Vector2> poly, float min, float max) => Half(Half(poly, min, 1), max, -1);
    // the part of a polygon with min <= y <= max
    static List<Vector2> ClipY(IList<Vector2> poly, float min, float max) {
        List<Vector2> HalfY(IList<Vector2> p, float c, float s) {
            var o = new List<Vector2>();
            for (int i = 0; i < p.Count; i++) {
                var a = p[i]; var b = p[(i + 1) % p.Count];
                float da = s * (a.y - c), db = s * (b.y - c);
                if (da >= 0) o.Add(a);
                if ((da >= 0) != (db >= 0)) o.Add(Vector2.Lerp(a, b, da / (da - db)));
            }
            return o;
        }
        return HalfY(HalfY(poly, min, 1), max, -1);
    }
    static List<Vector2> Half(IList<Vector2> poly, float c, float s) {
        var o = new List<Vector2>();
        for (int i = 0; i < poly.Count; i++) {
            var a = poly[i]; var b = poly[(i + 1) % poly.Count];
            float da = s * (a.x - c), db = s * (b.x - c);
            if (da >= 0) o.Add(a);
            if ((da >= 0) != (db >= 0)) o.Add(Vector2.Lerp(a, b, da / (da - db)));
        }
        return o;
    }
    // the front-most (front) or rear-most z of a profile at height y
    static float EndZ(IList<Vector2> p, float y, bool front) {
        float best = front ? float.MinValue : float.MaxValue;
        for (int i = 0; i < p.Count; i++) {
            var a = p[i]; var b = p[(i + 1) % p.Count];
            if ((a.y > y) == (b.y > y) || Mathf.Abs(b.y - a.y) < 1e-6f) continue;
            float z = Mathf.Lerp(a.x, b.x, (y - a.y) / (b.y - a.y));
            best = front ? Mathf.Max(best, z) : Mathf.Min(best, z);
        }
        return best == float.MinValue || best == float.MaxValue ? 0 : best;
    }

    // the bottom of a body from z0 (rear) to z1 (front) at height y, with arches of radius
    // R + clearance over the axles (rear to front), centred a little below the axle height
    static void Bottom(List<Pt> pts, float z0, float z1, float y, float R, float[] axles, float clearance = 0.06f) {
        float ra = R + clearance, yc = R - 0.03f;
        pts.Add(new Pt(z0, y, P.Black, 0.02f));
        foreach (var a in axles) {
            float phi0 = yc >= y ? 0 : Mathf.Asin(Mathf.Clamp01((y - yc) / ra));
            if (yc > y + 0.005f) pts.Add(new Pt(a - ra, y, P.Black, 0.01f));
            const int steps = 10;
            for (int i = 0; i <= steps; i++) {
                float phi = Mathf.Lerp(Mathf.PI - phi0, phi0, i / (float)steps);
                pts.Add(new Pt(a + ra * Mathf.Cos(phi), yc + ra * Mathf.Sin(phi), P.Black, 0.01f));
            }
            if (yc > y + 0.005f) pts.Add(new Pt(a + ra, y, P.Black, 0.01f));
        }
        pts.Add(new Pt(z1, y, P.Black, 0.02f));
    }

    // ------------------------------------------------------------ rounded extrusion
    // The side profile pts (z, y; counter-clockwise: along the bottom to the front, over the top to
    // the rear) extruded across x with half width hw(y). The sides at x = +-hw are the profile
    // inset by each point's radius r; quarter circles join them to the surface across the top,
    // front, back and bottom, which takes each segment's part (from point k to k + 1). Returns the
    // side face outline (the inset profile).
    // sideHoles: window rectangles (z0, y0, z1, y1) cut out of each side wall
    // (bus/minibus/truck - lan 2026-12-28: their glass was only painted matte
    // black, not cut). Profile segments marked P.Window are cut out of the
    // surface too (windscreens / rear windows) whenever cutGlass or sideHoles.
    static List<Vector2> Extrude(Kit k, List<Pt> pts, Func<float, float> hw, P side, int arc = 3, bool cutGlass = false,
                                 Func<float, List<Vector4>> sideHoles = null) {
        int n = pts.Count;
        var p = new List<Vector2>(n); foreach (var q in pts) p.Add(q.p);
        if (Area(p) < 0) Debug.LogWarning("VehicleModels: profile is clockwise");
        var outN = new Vector2[n]; var nk = new Vector2[n]; var s = new float[n]; var smooth = new bool[n];
        for (int i = 0; i < n; i++) { var d = (p[(i + 1) % n] - p[i]).normalized; outN[i] = new Vector2(d.y, -d.x); }
        for (int i = 0; i < n; i++) {
            var o0 = outN[(i + n - 1) % n]; var o1 = outN[i];
            var m = (o0 + o1); nk[i] = m.sqrMagnitude > 1e-6f ? m.normalized : o1;
            s[i] = pts[i].r / Mathf.Max(0.4f, Vector2.Dot(nk[i], o1));
            smooth[i] = Vector2.Dot(o0, o1) > 0.77f;      // under ~40 degrees: shared vertices, smooth shading
        }
        int rib = 2 * (arc + 1);
        Vector3 RibPoint(int i, int j, out Vector3 normal) {
            bool right = j > arc; int a = right ? j - (arc + 1) : arc - j;   // a = 0 on the top, arc at the side
            float th = 0.5f * Mathf.PI * a / arc, sg = right ? 1 : -1;
            var q = p[i] + nk[i] * (s[i] * (Mathf.Cos(th) - 1));
            float r = Mathf.Min(pts[i].r, hw(q.y) * 0.9f);
            normal = new Vector3(sg * Mathf.Sin(th), nk[i].y * Mathf.Cos(th), nk[i].x * Mathf.Cos(th));
            return new Vector3(sg * (hw(q.y) - r + r * Mathf.Sin(th)), q.y, q.x);
        }
        int[] MakeRib(int i, P part, Vector3[] nrm) {
            var ids = new int[rib];
            for (int j = 0; j < rib; j++) { ids[j] = k.V(RibPoint(i, j, out var nn), part); nrm[j] = nn; }
            return ids;
        }
        int[] prev = null; P prevPart = P.Count; var prevN = new Vector3[rib];
        for (int i = 0; i < n; i++) {
            int i1 = (i + 1) % n; var part = pts[i].part;
            if ((cutGlass || sideHoles != null) && part == P.Window) { prev = null; prevPart = P.Count; continue; }   // windscreen / rear window cut out
            var n0 = new Vector3[rib]; var n1 = new Vector3[rib];
            int[] r0 = prev != null && prevPart == part && smooth[i] ? prev : MakeRib(i, part, n0);
            if (r0 == prev) Array.Copy(prevN, n0, rib);
            int[] r1 = MakeRib(i1, part, n1);
            for (int j = 0; j + 1 < rib; j++)
                k.Strip(r0[j], r0[j + 1], r1[j], r1[j + 1], n0[j] + n0[j + 1] + n1[j] + n1[j + 1]);
            prev = r1; prevPart = part; Array.Copy(n1, prevN, rib);
        }
        // the sides: the inset profile, triangulated
        var inset = new List<Vector2>(n);
        for (int i = 0; i < n; i++) inset.Add(p[i] - nk[i] * s[i]);
        if (cutGlass) {
            // side window opening cut out: only the frame ring between the
            // profile and its 55 mm inset stays, in the side colour; the
            // seats/interior (Car) show through the opening
            var inner = Inset(inset, 0.055f);
            foreach (float sg in new[] { 1f, -1f }) {
                var outerIds = new int[n]; var innerIds = new int[n];
                for (int i = 0; i < n; i++) {
                    outerIds[i] = k.V(new Vector3(sg * hw(inset[i].y), inset[i].y, inset[i].x), side);
                    innerIds[i] = k.V(new Vector3(sg * hw(inner[i].y), inner[i].y, inner[i].x), side);
                }
                for (int i = 0; i < n; i++) {
                    int i1 = (i + 1) % n;
                    k.Strip(outerIds[i], outerIds[i1], innerIds[i], innerIds[i1], new Vector3(sg, 0, 0));
                }
            }
            return inset;
        }
        void SideFace(IList<Vector2> poly, float sg) {
            if (poly.Count < 3) return;
            var tris = EarClip(poly);
            int b = -1;
            for (int i = 0; i < poly.Count; i++) { int id = k.V(new Vector3(sg * hw(poly[i].y), poly[i].y, poly[i].x), side); if (i == 0) b = id; }
            for (int t = 0; t + 2 < tris.Count; t += 3) k.Tri(b + tris[t], b + tris[t + 1], b + tris[t + 2], new Vector3(sg, 0, 0));
        }
        foreach (float sg in new[] { 1f, -1f }) {
            var holes = sideHoles != null ? sideHoles(sg) : null;
            if (holes == null || holes.Count == 0) { SideFace(inset, sg); continue; }
            // side wall with window holes: solid clipped bands below, between
            // and above the window bands; inside a band only the pillars and
            // the profile ends stay, the panes are real openings
            var bands = new List<Vector2>();
            foreach (var h in holes) {
                var band = new Vector2(h.y, h.w);
                if (!bands.Contains(band)) bands.Add(band);
            }
            bands.Sort((a, b) => a.x.CompareTo(b.x));
            float yCursor = float.MinValue;
            foreach (var band in bands) {
                SideFace(ClipY(inset, yCursor, band.x), sg);
                var panes = holes.FindAll(h => h.y == band.x && h.w == band.y);
                panes.Sort((a, b) => a.x.CompareTo(b.x));
                // solid pieces: rear profile edge -> pane -> pillar -> ... -> front edge
                float zRear0 = EndZ(inset, band.x, false), zRear1 = EndZ(inset, band.y, false);
                float zFront0 = EndZ(inset, band.x, true), zFront1 = EndZ(inset, band.y, true);
                float left0 = zRear0, left1 = zRear1;
                foreach (var pane in panes) {
                    if (pane.x > left0 + 0.01f)
                        SidePoly(k, new[] { new Vector2(left0, band.x), new Vector2(pane.x, band.x),
                                            new Vector2(pane.x, band.y), new Vector2(left1, band.y) }, sg, hw, side, 0f);
                    left0 = left1 = pane.z;
                }
                if (zFront0 > left0 + 0.01f)
                    SidePoly(k, new[] { new Vector2(left0, band.x), new Vector2(zFront0, band.x),
                                        new Vector2(zFront1, band.y), new Vector2(left1, band.y) }, sg, hw, side, 0f);
                yCursor = band.y;
            }
            SideFace(ClipY(inset, yCursor, float.MaxValue), sg);
        }
        return inset;
    }

    // ------------------------------------------------------------ details
    // a convex polygon (z, y) on a side face at x = side * (hw(y) + lift)
    static void SidePoly(Kit k, IList<Vector2> zy, float side, Func<float, float> hw, P part, float lift = 0.008f) {
        if (zy.Count < 3) return;
        var pts = new Vector3[zy.Count];
        for (int i = 0; i < zy.Count; i++) pts[i] = new Vector3(side * (hw(zy[i].y) + lift), zy[i].y, zy[i].x);
        k.Poly(pts, part, new Vector3(side, 0, 0));
    }
    static void SideRect(Kit k, float z0, float z1, float y0, float y1, float side, Func<float, float> hw, P part, float lift = 0.008f) =>
        SidePoly(k, new[] { new Vector2(z0, y0), new Vector2(z1, y0), new Vector2(z1, y1), new Vector2(z0, y1) }, side, hw, part, lift);
    // a rectangle on the front (front = true) or back face of a profile, following its slope
    static void EndRect(Kit k, IList<Vector2> profile, bool front, float x0, float x1, float y0, float y1, P part, float lift = 0.01f) {
        float d = front ? lift : -lift;
        float za = EndZ(profile, y0, front) + d, zb = EndZ(profile, y1, front) + d;
        k.Poly(new[] { new Vector3(x0, y0, za), new Vector3(x1, y0, za), new Vector3(x1, y1, zb), new Vector3(x0, y1, zb) }, part, new Vector3(0, 0, front ? 1 : -1));
    }
    // the same on both sides of the centre line (x0 < x1, both >= 0)
    static void EndPair(Kit k, IList<Vector2> profile, bool front, float x0, float x1, float y0, float y1, P part, float lift = 0.01f) {
        EndRect(k, profile, front, x0, x1, y0, y1, part, lift); EndRect(k, profile, front, -x1, -x0, y0, y1, part, lift);
    }

    // Number plates to the actual standards (lan 2026-12-26):
    //  Shenzhen NEV: green gradient plate (pale top, green bottom), black
    //    text, 8 characters - \u7ca4B + D (BEV) / F (PHEV) + 5 serial.
    //  Shenzhen fuel/large: blue (yellow on large) plate, 7 - \u7ca4B + 5.
    //  Hong Kong: white front / yellow rear, black text, 2 letters + random 4/5 digits.
    //  Suffix counts (lan): Shenzhen green 6 (D/F + 5), blue/yellow 5.
    // Glyphs (fix97, lan: real plate font, not pixels): original procedural
    // stroke skeletons drawn for BaySpeed in the style of real registration
    // plates - monospaced, bold uniform stroke, condensed tall proportions,
    // rounded corners. No font file and no licensed typeface data is bundled.
    // Grid x 0..10, y 0..16 (y up), centreline points; strokes separated by
    // ';', points by ' '. Rendered as stroke quads with round joints/caps just
    // proud of the plate face, same number front and rear.
    static int plateSeed; static bool plateHk, plateNev;
    static readonly System.Collections.Generic.Dictionary<char, string> PlateGlyphData =
        new System.Collections.Generic.Dictionary<char, string> {
        { '0', "8.6,8.0 8.4,10.1 7.9,12.0 7.1,13.5 6.1,14.5 5.0,14.8 3.9,14.5 2.9,13.5 2.1,12.0 1.6,10.1 1.4,8.0 1.6,5.9 2.1,4.0 2.9,2.5 3.9,1.5 5.0,1.2 6.1,1.5 7.1,2.5 7.9,4.0 8.4,5.9 8.6,8.0" },
        { '1', "2.2,11.8 5.4,14.8 5.4,1.2;2.2,1.2 8.2,1.2" },
        { '2', "1.4,11.2 1.6,12.2 2.0,13.2 2.7,14.0 3.6,14.5 4.6,14.8 5.6,14.7 6.6,14.4 7.5,13.8 8.1,13.0 8.5,12.0 8.6,11.0 8.4,10.0 2.0,1.2 8.6,1.2" },
        { '3', "1.9,13.2 2.7,14.1 3.8,14.7 5.1,14.8 6.3,14.5 7.3,13.7 8.0,12.7 8.2,11.5 7.9,10.3 7.2,9.3 6.1,8.7 4.9,8.4 3.6,8.6;3.6,8.0 5.0,8.2 6.3,7.9 7.5,7.0 8.2,5.8 8.4,4.4 8.1,3.1 7.2,1.9 6.0,1.2 4.6,1.0 3.3,1.3 2.1,2.2 1.4,3.4" },
        { '4', "6.8,14.8 1.8,5.2 8.8,5.2;6.8,14.8 6.8,1.2" },
        { '5', "8.4,14.8 2.2,14.8 2.2,9.6 2.3,8.1 3.4,9.1 4.7,9.6 6.0,9.4 7.2,8.7 8.1,7.5 8.5,5.9 8.4,4.3 7.8,2.9 6.8,1.8 5.5,1.2 4.2,1.3 3.0,2.0 2.0,3.2 1.6,4.7" },
        { '6', "7.2,14.6 6.3,15.1 5.4,15.2 4.5,14.9 3.6,14.2 3.0,13.2 2.6,12.0 2.4,10.7 2.5,9.3 2.9,8.1 3.5,7.1 3.2,8.1 2.1,7.1 1.5,5.8 1.4,4.3 1.9,2.9 2.8,1.8 4.1,1.1 5.5,1.0 6.8,1.5 7.9,2.5 8.5,3.8 8.6,5.3 8.1,6.7 7.2,7.8 5.9,8.5 4.5,8.6 3.2,8.1" },
        { '7', "1.6,14.8 8.8,14.8 4.6,1.2" },
        { '8', "8.2,11.6 8.0,12.8 7.3,13.9 6.2,14.6 5.0,14.8 3.8,14.6 2.7,13.9 2.0,12.8 1.8,11.6 2.0,10.4 2.7,9.3 3.8,8.6 5.0,8.4 6.2,8.6 7.3,9.3 8.0,10.4 8.2,11.6;8.7,4.6 8.4,6.1 7.6,7.3 6.4,8.1 5.0,8.4 3.6,8.1 2.4,7.3 1.6,6.1 1.3,4.6 1.6,3.1 2.4,1.9 3.6,1.1 5.0,0.8 6.4,1.1 7.6,1.9 8.4,3.1 8.7,4.6" },
        { '9', "8.6,11.2 8.3,12.7 7.5,13.9 6.4,14.7 5.0,15.0 3.6,14.7 2.5,13.9 1.7,12.7 1.4,11.2 1.7,9.7 2.5,8.5 3.6,7.7 5.0,7.4 6.4,7.7 7.5,8.5 8.3,9.7 8.6,11.2;6.0,1.4 6.7,2.3 7.3,3.4 7.6,4.7 7.6,6.0 7.3,7.3 6.8,8.5 6.0,9.3 5.2,9.9 4.2,10.0 3.3,9.7" },
        { 'A', "1.4,1.2 5.0,14.8 8.6,1.2;2.9,5.6 7.1,5.6" },
        { 'B', "2.2,1.2 2.2,14.8 5.6,14.8 5.6,14.8 6.5,14.6 7.3,14.2 7.9,13.4 8.4,12.5 8.5,11.4 8.4,10.3 7.9,9.4 7.3,8.6 6.5,8.2 5.6,8.0 2.2,8.0;2.2,8.0 5.8,8.0 5.8,8.0 6.8,7.8 7.6,7.4 8.3,6.6 8.7,5.7 8.9,4.6 8.7,3.5 8.3,2.6 7.6,1.8 6.8,1.4 5.8,1.2 2.2,1.2" },
        { 'C', "7.6,13.6 6.7,14.4 5.6,14.8 4.6,14.7 3.6,14.0 2.8,13.0 2.2,11.5 1.7,9.8 1.6,8.0 1.7,6.2 2.2,4.5 2.8,3.0 3.6,2.0 4.6,1.3 5.6,1.2 6.7,1.6 7.6,2.4" },
        { 'D', "2.2,1.2 2.2,14.8 4.6,14.8 4.6,14.8 5.5,14.6 6.3,14.1 7.0,13.3 7.6,12.2 8.1,11.0 8.4,9.5 8.5,8.0 8.4,6.5 8.1,5.0 7.6,3.8 7.0,2.7 6.3,1.9 5.5,1.4 4.6,1.2 2.2,1.2" },
        { 'E', "8.4,14.8 2.2,14.8 2.2,1.2 8.4,1.2;2.2,8.0 7.4,8.0" },
        { 'F', "8.4,14.8 2.2,14.8 2.2,1.2;2.2,8.2 7.2,8.2" },
        { 'G', "7.6,13.6 6.6,14.5 5.4,14.8 4.3,14.5 3.3,13.7 2.4,12.3 1.9,10.5 1.6,8.6 1.7,6.5 2.1,4.6 2.8,3.0 3.7,1.9 4.8,1.3 6.0,1.3 7.0,1.9 8.0,3.0 8.7,4.6 5.2,6.8 8.8,6.8 8.8,3.4" },
        { 'H', "2.0,1.2 2.0,14.8;8.0,1.2 8.0,14.8;2.0,8.0 8.0,8.0" },
        { 'I', "5.0,14.8 5.0,1.2;2.4,14.8 7.6,14.8;2.4,1.2 7.6,1.2" },
        { 'J', "8.2,14.8 8.2,4.6 8.2,4.6 8.0,3.5 7.5,2.5 6.7,1.7 5.8,1.3 4.7,1.2 3.7,1.5 2.8,2.1 2.2,3.0 1.8,4.1 1.8,5.2" },
        { 'K', "2.2,1.2 2.2,14.8;8.4,14.8 2.6,7.6;4.2,9.2 8.6,1.2" },
        { 'L', "2.2,14.8 2.2,1.2 8.6,1.2" },
        { 'M', "1.6,1.2 1.6,14.8 5.0,8.6 8.4,14.8 8.4,1.2" },
        { 'N', "2.0,1.2 2.0,14.8 8.0,1.2 8.0,14.8" },
        { 'O', "8.7,8.0 8.5,10.1 8.0,12.0 7.2,13.5 6.1,14.5 5.0,14.8 3.9,14.5 2.8,13.5 2.0,12.0 1.5,10.1 1.3,8.0 1.5,5.9 2.0,4.0 2.8,2.5 3.9,1.5 5.0,1.2 6.1,1.5 7.2,2.5 8.0,4.0 8.5,5.9 8.7,8.0" },
        { 'P', "2.2,1.2 2.2,14.8 5.6,14.8 5.6,14.8 6.4,14.7 7.1,14.3 7.7,13.7 8.2,13.0 8.5,12.1 8.6,11.2 8.5,10.3 8.2,9.4 7.7,8.7 7.1,8.1 6.4,7.7 5.6,7.6 2.2,7.6" },
        { 'Q', "8.7,8.2 8.5,10.2 8.0,12.1 7.2,13.5 6.1,14.5 5.0,14.8 3.9,14.5 2.8,13.5 2.0,12.1 1.5,10.2 1.3,8.2 1.5,6.2 2.0,4.3 2.8,2.9 3.9,1.9 5.0,1.6 6.1,1.9 7.2,2.9 8.0,4.3 8.5,6.2 8.7,8.2;6.2,4.4 9.0,1.0" },
        { 'R', "2.2,1.2 2.2,14.8 5.6,14.8 5.6,14.8 6.4,14.7 7.1,14.3 7.7,13.7 8.2,13.0 8.5,12.1 8.6,11.2 8.5,10.3 8.2,9.4 7.7,8.7 7.1,8.1 6.4,7.7 5.6,7.6 2.2,7.6;5.2,7.6 8.8,1.2" },
        { 'S', "6.9,14.3 6.0,14.7 5.1,14.8 4.2,14.6 3.3,14.2 2.6,13.6 2.1,12.8 1.8,11.9 1.8,11.0 2.1,10.1 2.5,9.3 3.2,8.6 4.0,8.2 6.0,8.0 7.2,7.3 8.1,6.1 8.4,4.8 8.2,3.4 7.5,2.2 6.3,1.3 5.0,1.0 3.6,1.2 2.4,1.9 1.5,3.1 1.2,4.4 1.4,5.8" },
        { 'T', "1.4,14.8 8.6,14.8;5.0,14.8 5.0,1.2" },
        { 'U', "2.0,14.8 2.0,5.0 2.0,5.0 2.1,4.0 2.4,3.1 2.9,2.3 3.5,1.7 4.2,1.3 5.0,1.2 5.8,1.3 6.5,1.7 7.1,2.3 7.6,3.1 7.9,4.0 8.0,5.0 8.0,14.8" },
        { 'V', "1.4,14.8 5.0,1.2 8.6,14.8" },
        { 'W', "0.9,14.8 2.9,1.2 5.0,10.4 7.1,1.2 9.1,14.8" },
        { 'X', "1.8,14.8 8.2,1.2;8.2,14.8 1.8,1.2" },
        { 'Y', "1.6,14.8 5.0,8.4 8.4,14.8;5.0,8.4 5.0,1.2" },
        { 'Z', "1.8,14.8 8.4,14.8 1.8,1.2 8.6,1.2" },
        { '\u7ca4', "6.4,15.6 2.6,12.9;6.4,15.6 6.4,12.6;2.4,12.4 8.6,12.4 8.6,9.9 2.4,9.9 2.4,12.4;1.4,8.2 9.2,8.2;3.2,8.2 3.2,4.6 8.4,4.6;6.6,7.6 3.8,3.2;7.2,6.8 7.2,1.6 8.6,2.6" },
    };
    static System.Collections.Generic.Dictionary<char, Vector2[][]> plateGlyphCache;
    static Vector2[][] PlateGlyph(char ch) {
        plateGlyphCache ??= new System.Collections.Generic.Dictionary<char, Vector2[][]>();
        if (plateGlyphCache.TryGetValue(ch, out var g)) return g;
        var strokes = new System.Collections.Generic.List<Vector2[]>();
        if (PlateGlyphData.TryGetValue(ch, out var enc))
            foreach (var st in enc.Split(';')) {
                var pts = new System.Collections.Generic.List<Vector2>();
                foreach (var pt in st.Split(' ')) {
                    var xy = pt.Split(',');
                    pts.Add(new Vector2(float.Parse(xy[0], System.Globalization.CultureInfo.InvariantCulture),
                                        float.Parse(xy[1], System.Globalization.CultureInfo.InvariantCulture)));
                }
                strokes.Add(pts.ToArray());
            }
        g = strokes.ToArray(); plateGlyphCache[ch] = g; return g;
    }
    static string PlateText() {
        var rnd = new System.Random(plateSeed * 7919 + 17);
        const string letters = "ABCDEFGHJKLMNPQRSTUVWXYZ";   // no I/O on mainland plates
        const string serial = "0123456789ABCDEFGHJKLMNPQRSTUVWXYZ";
        if (plateHk) {
            var t = "" + letters[rnd.Next(letters.Length)] + letters[rnd.Next(letters.Length)];
            int digits = 2 + rnd.Next(2);   // Hong Kong: 4 or 5 characters TOTAL (lan 2026-12-26)
            for (int i = 0; i < digits; i++) t += (char)('0' + rnd.Next(10));
            return t;   // e.g. AB12 / AB123
        }
        var s = "\u7ca4B" + (plateNev ? (rnd.Next(4) == 0 ? "F" : "D") : "");
        for (int i = 0; i < 5; i++) s += serial[rnd.Next(serial.Length)];
        return s;       // NEV: \u7ca4BD12345 (8), fuel: \u7ca4B12345 (7)
    }
    static float PlateWidth() => plateHk ? 0.40f : plateNev ? 0.48f : 0.44f;   // 480 mm NEV, 440 mm fuel, HK narrower
    static void PlateGlyphs(Kit k, IList<Vector2> profile, bool front, float y0, float y1) {
        string text = PlateText();
        float w = PlateWidth();
        // layout units: \u7ca4 is wider, Hong Kong has a gap after the letters
        var units = new float[text.Length]; float total = 0;
        for (int i = 0; i < text.Length; i++) { units[i] = text[i] == '\u7ca4' ? 1.45f : 1f; total += units[i]; }
        if (plateHk) total += 0.55f;
        float unit = w / total, gy0 = y0 + 0.014f, gy1 = y1 - 0.014f, gh = gy1 - gy0;
        float lift = front ? 0.020f : -0.020f;
        float za = EndZ(profile, y0, front) + lift, zb = EndZ(profile, y1, front) + lift;
        Vector3 P3(Vector2 q) => new Vector3(front ? -q.x : q.x, q.y,
                                             za + (zb - za) * (q.y - y0) / (y1 - y0));
        var nrm = new Vector3(0, 0, front ? 1 : -1);
        float x = -w / 2;
        for (int i = 0; i < text.Length; i++) {
            if (plateHk && i == 2) x += 0.55f * unit;
            float cw = units[i] * unit, gw = cw * 0.86f, gx = x + cw * 0.07f;
            float sw = gh * 0.14f * (text[i] == '\u7ca4' ? 0.72f : 1f);   // bold plate stroke; \u7ca4 finer so it stays legible
            foreach (var stroke in PlateGlyph(text[i])) {
                var pts = new Vector2[stroke.Length];
                for (int j = 0; j < stroke.Length; j++)
                    pts[j] = new Vector2(gx + stroke[j].x / 10f * gw, gy0 + stroke[j].y / 16f * gh);
                for (int j = 0; j + 1 < pts.Length; j++) {
                    var d = pts[j + 1] - pts[j];
                    if (d.sqrMagnitude < 1e-10f) continue;
                    var o = new Vector2(-d.y, d.x).normalized * (sw * 0.5f);
                    k.Poly(new[] { P3(pts[j] - o), P3(pts[j] + o), P3(pts[j + 1] + o), P3(pts[j + 1] - o) },
                           P.PlateText, nrm);
                }
                foreach (var q in pts) {   // round joints and caps
                    var disc = new Vector3[6];
                    for (int j = 0; j < 6; j++) {
                        float a = j * Mathf.PI / 3f;
                        disc[j] = P3(q + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (sw * 0.5f));
                    }
                    k.Poly(disc, P.PlateText, nrm);
                }
            }
            x += cw;
        }
    }
    static void Plate(Kit k, IList<Vector2> profile, bool front, float y0, float y1) {
        float hw = PlateWidth() / 2;
        if (plateNev && !plateHk) {   // green gradient in three bands: pale / mint / green
            float yA = y0 + (y1 - y0) / 3f, yB = y0 + (y1 - y0) * 2f / 3f;
            EndRect(k, profile, front, -hw, hw, yB, y1, P.PlateTop, 0.014f);
            EndRect(k, profile, front, -hw, hw, yA, yB, P.PlateMid, 0.014f);
            EndRect(k, profile, front, -hw, hw, y0, yA, front ? P.Plate : P.PlateRear, 0.014f);
        } else EndRect(k, profile, front, -hw, hw, y0, y1, front ? P.Plate : P.PlateRear, 0.014f);
        PlateGlyphs(k, profile, front, y0, y1);
    }

    // a wheel on the ground at axle z, outer face at x = side * xOut: tyre with rounded shoulders,
    // a dished rim with five spokes, a hub
    static void Wheel(Kit k, float xOut, float z, float R, float w, float side, int segs = 16) {
        float sh = Mathf.Min(0.04f, R * 0.12f);
        float[] xs = { xOut - w, xOut - w + sh, xOut - sh, xOut };
        float[] rs = { R - sh, R, R, R - sh };
        var rings = new int[4, segs];
        for (int r = 0; r < 4; r++)
            for (int i = 0; i < segs; i++) {
                float a = 2 * Mathf.PI * i / segs;
                rings[r, i] = k.V(new Vector3(side * xs[r], R + rs[r] * Mathf.Sin(a), z + rs[r] * Mathf.Cos(a)), P.Tyre);
            }
        for (int r = 0; r < 3; r++)
            for (int i = 0; i < segs; i++) {
                int i1 = (i + 1) % segs; float a = 2 * Mathf.PI * (i + 0.5f) / segs;
                var n = new Vector3(side * (r == 0 ? -0.7f : r == 2 ? 0.7f : 0), Mathf.Sin(a), Mathf.Cos(a));
                k.Strip(rings[r, i], rings[r, i1], rings[r + 1, i], rings[r + 1, i1], n);
            }
        var c = new Vector3(side * xOut, R, z);
        var outward = new Vector3(side, 0, 0);
        // sidewall ring down to the rim, the rim recessed 2.5 cm, spokes, the hub
        float rimR = R * 0.64f;
        var wall = new int[segs]; var wallIn = new int[segs];
        for (int i = 0; i < segs; i++) {
            float a = 2 * Mathf.PI * i / segs;
            var dir = new Vector3(0, Mathf.Sin(a), Mathf.Cos(a));
            wall[i] = k.V(c + dir * (R - sh), P.Tyre); wallIn[i] = k.V(c + dir * rimR, P.Tyre);
        }
        for (int i = 0; i < segs; i++) { int i1 = (i + 1) % segs; k.Strip(wall[i], wall[i1], wallIn[i], wallIn[i1], outward); }
        var dish = c - outward * 0.025f;
        var barrel = new int[segs]; var barrelIn = new int[segs];   // the rim's edge down into the dish
        for (int i = 0; i < segs; i++) {
            float a = 2 * Mathf.PI * i / segs; var dir = new Vector3(0, Mathf.Sin(a), Mathf.Cos(a));
            barrel[i] = k.V(c + dir * rimR, P.Rim); barrelIn[i] = k.V(dish + dir * rimR, P.Rim);
        }
        for (int i = 0; i < segs; i++) {
            int i1 = (i + 1) % segs; float a = 2 * Mathf.PI * (i + 0.5f) / segs;
            k.Strip(barrel[i], barrel[i1], barrelIn[i], barrelIn[i1], -new Vector3(0, Mathf.Sin(a), Mathf.Cos(a)));
        }
        var rim = new Vector3[segs];
        for (int i = 0; i < segs; i++) { float a = 2 * Mathf.PI * i / segs; rim[i] = dish + new Vector3(0, Mathf.Sin(a), Mathf.Cos(a)) * rimR; }
        k.Poly(rim, P.Rim, outward);
        for (int sp = 0; sp < 5; sp++) {   // dark gaps between five spokes
            float a0 = 2 * Mathf.PI * (sp + 0.18f) / 5, a1 = 2 * Mathf.PI * (sp + 0.82f) / 5;
            Vector3 D(float a, float r) => dish + outward * 0.004f + new Vector3(0, Mathf.Sin(a), Mathf.Cos(a)) * r;
            k.Poly(new[] { D(a0, rimR * 0.36f), D(a1, rimR * 0.36f), D(a1, rimR * 0.86f), D(a0, rimR * 0.86f) }, P.Black, outward);
        }
        var hub = new Vector3[8];
        for (int i = 0; i < 8; i++) { float a = 2 * Mathf.PI * i / 8; hub[i] = dish + outward * 0.01f + new Vector3(0, Mathf.Sin(a), Mathf.Cos(a)) * R * 0.17f; }
        k.Poly(hub, P.Hub, outward);
    }

    static void Wheels(Kit k, float xOut, float R, float w, params float[] axles) {
        foreach (var z in axles) { Wheel(k, xOut, z, R, w, 1); Wheel(k, xOut, z, R, w, -1); }
    }

    // ------------------------------------------------------------ cars: sedan, SUV, taxi, van
    // lower body profile, glasshouse profile and the glasshouse's half width at the belt and roof
    struct CarShape {
        public List<Pt> body, glass; public float hw, gBelt, gRoof, yBelt, yRoof, R, track;
        public float[] axles, pillars;   // pillars: z of the B (and C) pillars between side windows
        public float headY0, headY1, tailY0, tailY1, plateY;
    }

    static CarShape SedanShape(bool taxi) {
        var s = new CarShape { hw = 0.9f, R = 0.32f, axles = new[] { -1.42f, 1.42f } };
        var b = new List<Pt> { new Pt(-2.30f, 0.37f, P.Black, 0.10f) };
        Bottom(b, -2.08f, 2.08f, 0.30f, s.R, s.axles);
        b.AddRange(new[] {
            new Pt(2.30f, 0.37f, P.Paint, 0.12f), new Pt(2.37f, 0.50f, P.Paint, 0.14f), new Pt(2.37f, 0.64f, P.Paint, 0.14f),
            new Pt(2.30f, 0.76f, P.Paint, 0.10f), new Pt(2.02f, 0.83f, P.Paint, 0.07f), new Pt(1.45f, 0.89f, P.Paint, 0.05f),
            new Pt(0.98f, 0.94f, P.Paint, 0.04f), new Pt(-1.28f, 0.97f, P.Paint, 0.04f), new Pt(-1.55f, 0.99f, P.Paint, 0.05f),
            new Pt(-2.12f, 1.00f, P.Paint, 0.07f), new Pt(-2.31f, 0.94f, P.Paint, 0.11f), new Pt(-2.37f, 0.80f, P.Paint, 0.14f),
            new Pt(-2.37f, 0.50f, P.Paint, 0.14f) });
        s.body = b;
        if (taxi)   // Toyota Crown Comfort: upright and square
            s.glass = new List<Pt> {
                new Pt(-1.42f, 0.93f, P.Paint, 0.02f), new Pt(0.98f, 0.91f, P.Window, 0.03f), new Pt(0.38f, 1.47f, P.Roof, 0.06f),
                new Pt(-0.88f, 1.49f, P.Roof, 0.06f), new Pt(-1.06f, 1.45f, P.Window, 0.06f) };
        else
            s.glass = new List<Pt> {
                new Pt(-1.48f, 0.93f, P.Paint, 0.02f), new Pt(1.02f, 0.90f, P.Window, 0.03f), new Pt(0.22f, 1.39f, P.Roof, 0.07f),
                new Pt(-0.12f, 1.44f, P.Roof, 0.08f), new Pt(-0.62f, 1.43f, P.Roof, 0.08f), new Pt(-0.92f, 1.37f, P.Window, 0.07f) };
        s.yBelt = 0.92f; s.yRoof = taxi ? 1.49f : 1.44f; s.gBelt = 0.86f; s.gRoof = taxi ? 0.74f : 0.71f;
        s.pillars = new[] { taxi ? -0.20f : -0.16f };
        s.headY0 = 0.60f; s.headY1 = 0.72f; s.tailY0 = 0.72f; s.tailY1 = 0.88f; s.plateY = 0.40f; s.track = 0.25f;
        return s;
    }

    static CarShape SuvShape() {
        var s = new CarShape { hw = 0.95f, R = 0.36f, axles = new[] { -1.45f, 1.45f } };
        var b = new List<Pt> { new Pt(-2.36f, 0.45f, P.Black, 0.10f) };
        Bottom(b, -2.12f, 2.12f, 0.40f, s.R, s.axles);
        b.AddRange(new[] {
            new Pt(2.36f, 0.45f, P.Paint, 0.12f), new Pt(2.43f, 0.58f, P.Paint, 0.15f), new Pt(2.43f, 0.80f, P.Paint, 0.15f),
            new Pt(2.35f, 0.96f, P.Paint, 0.10f), new Pt(1.92f, 1.03f, P.Paint, 0.07f), new Pt(1.30f, 1.08f, P.Paint, 0.05f),
            new Pt(1.04f, 1.11f, P.Paint, 0.04f), new Pt(-2.22f, 1.15f, P.Paint, 0.05f), new Pt(-2.37f, 1.10f, P.Paint, 0.11f),
            new Pt(-2.43f, 0.95f, P.Paint, 0.15f), new Pt(-2.43f, 0.58f, P.Paint, 0.15f) });
        s.body = b;
        s.glass = new List<Pt> {
            new Pt(-2.30f, 1.10f, P.Paint, 0.02f), new Pt(1.08f, 1.07f, P.Window, 0.03f), new Pt(0.36f, 1.66f, P.Roof, 0.08f),
            new Pt(-0.60f, 1.72f, P.Roof, 0.09f), new Pt(-1.90f, 1.71f, P.Roof, 0.09f), new Pt(-2.22f, 1.66f, P.Window, 0.07f) };
        s.yBelt = 1.08f; s.yRoof = 1.72f; s.gBelt = 0.91f; s.gRoof = 0.78f;
        s.pillars = new[] { -0.10f, -1.30f };
        s.headY0 = 0.80f; s.headY1 = 0.92f; s.tailY0 = 0.90f; s.tailY1 = 1.06f; s.plateY = 0.50f; s.track = 0.27f;
        return s;
    }

    static CarShape VanShape() {
        var s = new CarShape { hw = 0.95f, R = 0.33f, axles = new[] { -1.65f, 1.65f } };
        var b = new List<Pt> { new Pt(-2.48f, 0.41f, P.Black, 0.08f) };
        Bottom(b, -2.25f, 2.25f, 0.36f, s.R, s.axles);
        b.AddRange(new[] {
            new Pt(2.48f, 0.41f, P.Paint, 0.10f), new Pt(2.53f, 0.62f, P.Paint, 0.13f), new Pt(2.49f, 0.86f, P.Paint, 0.12f),
            new Pt(2.32f, 0.98f, P.Paint, 0.07f), new Pt(2.07f, 1.03f, P.Paint, 0.04f), new Pt(-2.42f, 1.07f, P.Paint, 0.04f),
            new Pt(-2.53f, 1.02f, P.Paint, 0.08f), new Pt(-2.53f, 0.50f, P.Paint, 0.10f) });
        s.body = b;
        s.glass = new List<Pt> {
            new Pt(-2.50f, 1.04f, P.Paint, 0.02f), new Pt(2.10f, 1.01f, P.Window, 0.03f), new Pt(1.50f, 1.92f, P.Roof, 0.10f),
            new Pt(0.90f, 2.02f, P.Roof, 0.10f), new Pt(-2.32f, 2.03f, P.Roof, 0.10f), new Pt(-2.50f, 1.95f, P.Window, 0.07f),
            new Pt(-2.50f, 1.38f, P.Paint, 0.04f) };   // rear hatch window segment cut out like the windscreen
        s.yBelt = 1.03f; s.yRoof = 2.03f; s.gBelt = 0.93f; s.gRoof = 0.87f;
        s.pillars = new[] { 1.05f, -0.75f };
        s.headY0 = 0.70f; s.headY1 = 0.84f; s.tailY0 = 0.70f; s.tailY1 = 1.00f; s.plateY = 0.46f; s.track = 0.25f;
        return s;
    }


    // BYD e6 (lan 2026-12-26: Shenzhen taxis are e6 wagon/MPV, not sedans):
    // 4.56 m long, 1.82 m wide, 1.63 m tall, 2.83 m wheelbase - short nose,
    // high beltline, long flat roof running to a near-vertical hatch, three
    // side windows. Taxi roof sign and livery stripe added in Car().
    static CarShape E6Shape() {
        var s = new CarShape { hw = 0.91f, R = 0.34f, axles = new[] { -1.42f, 1.42f } };
        var b = new List<Pt> { new Pt(-2.26f, 0.40f, P.Black, 0.09f) };
        Bottom(b, -2.04f, 2.04f, 0.32f, s.R, s.axles);
        b.AddRange(new[] {
            new Pt(2.26f, 0.40f, P.Paint, 0.11f), new Pt(2.32f, 0.55f, P.Paint, 0.13f), new Pt(2.30f, 0.72f, P.Paint, 0.12f),
            new Pt(2.18f, 0.88f, P.Paint, 0.08f), new Pt(1.85f, 0.97f, P.Paint, 0.05f), new Pt(1.35f, 1.02f, P.Paint, 0.04f),
            new Pt(-2.05f, 1.04f, P.Paint, 0.04f), new Pt(-2.24f, 1.00f, P.Paint, 0.08f), new Pt(-2.30f, 0.82f, P.Paint, 0.11f),
            new Pt(-2.30f, 0.48f, P.Paint, 0.12f) });
        s.body = b;
        s.glass = new List<Pt> {
            new Pt(-2.16f, 1.00f, P.Paint, 0.02f), new Pt(1.30f, 0.99f, P.Window, 0.03f), new Pt(0.55f, 1.58f, P.Roof, 0.07f),
            new Pt(-0.40f, 1.62f, P.Roof, 0.08f), new Pt(-1.85f, 1.62f, P.Roof, 0.08f), new Pt(-2.14f, 1.54f, P.Window, 0.06f) };
        s.yBelt = 1.00f; s.yRoof = 1.62f; s.gBelt = 0.88f; s.gRoof = 0.80f;
        s.pillars = new[] { 0.05f, -1.05f };   // B and C pillars: three side windows
        s.headY0 = 0.68f; s.headY1 = 0.82f; s.tailY0 = 0.82f; s.tailY1 = 0.98f; s.plateY = 0.44f; s.track = 0.26f;
        return s;
    }

    static void Car(Kit k, CarShape s, int kind) {
        bool isTaxi = kind == Taxi || kind == E6Taxi;
        Func<float, float> hwBody = y => s.hw;
        Func<float, float> hwGlass = y => Mathf.Lerp(s.gBelt, s.gRoof, Mathf.InverseLerp(s.yBelt, s.yRoof, y));
        Extrude(k, s.body, hwBody, P.Paint);
        Extrude(k, s.glass, hwGlass, isTaxi ? P.Roof : P.Paint, 3, true);   // window openings cut out, frame ring only
        var bodyProfile = new List<Vector2>(); foreach (var q in s.body) bodyProfile.Add(q.p);
        var gProfile = new List<Vector2>(); foreach (var q in s.glass) gProfile.Add(q.p);

        // interior behind the cut-out window openings: seats with headrests
        // and a dashboard, set well inside the cabin - the solid dark core
        // box tried first read as a black block filling the rear window on
        // device (lan 2026-12-28), so nothing here spans the whole cabin
        {
            float zRear = EndZ(gProfile, s.yBelt + 0.10f, false);
            float zFront = EndZ(gProfile, s.yBelt + 0.10f, true);
            float seatW = s.gRoof - 0.10f;   // half width available for seats
            // cabin floor / lower tub, top just under the beltline
            k.Box(new Vector3(0, s.yBelt - 0.16f, (zFront + zRear) / 2),
                  new Vector3(2 * seatW, 0.28f, Mathf.Max(0.4f, zFront - zRear - 0.1f)), P.Trim);
            // rear bench back + two headrests (what the rear window shows)
            float benchZ = zRear + 0.42f;
            k.Box(new Vector3(0, s.yBelt + 0.04f, benchZ), new Vector3(2 * seatW - 0.24f, 0.36f, 0.16f), P.Interior);
            foreach (float sg in new[] { 1f, -1f })
                k.Box(new Vector3(sg * seatW * 0.48f, s.yBelt + 0.31f, benchZ - 0.02f), new Vector3(0.24f, 0.16f, 0.12f), P.Interior);
            // front seat backs + headrests
            float frontZ = Mathf.Min(zFront - 0.85f, benchZ + 0.85f);
            foreach (float sg in new[] { 1f, -1f }) {
                k.Box(new Vector3(sg * seatW * 0.50f, s.yBelt + 0.10f, frontZ), new Vector3(seatW * 0.74f, 0.46f, 0.16f), P.Interior);
                k.Box(new Vector3(sg * seatW * 0.50f, Mathf.Min(s.yBelt + 0.47f, s.yRoof - 0.16f), frontZ - 0.02f), new Vector3(0.26f, 0.18f, 0.12f), P.Interior);
            }
            if (kind == Van) {   // a middle bench row in the long cabin
                float midZ = (benchZ + frontZ) / 2;
                k.Box(new Vector3(0, s.yBelt + 0.04f, midZ), new Vector3(2 * seatW - 0.24f, 0.36f, 0.16f), P.Interior);
                foreach (float sg in new[] { 1f, -1f })
                    k.Box(new Vector3(sg * seatW * 0.48f, s.yBelt + 0.31f, midZ - 0.02f), new Vector3(0.24f, 0.16f, 0.12f), P.Interior);
            }
            // dashboard under the windscreen
            k.Box(new Vector3(0, s.yBelt + 0.02f, zFront - 0.22f), new Vector3(2 * seatW, 0.24f, 0.34f), P.Trim);
        }
        foreach (float sg in new[] { 1f, -1f }) {
            foreach (var z in s.pillars) SideRect(k, z - 0.05f, z + 0.05f, s.yBelt + 0.02f, s.yRoof - 0.09f, sg, hwGlass, P.Trim, 0.007f);
            // door lines, sill trim, a door handle per door
            float dz0 = EndZ(gProfile, s.yBelt + 0.03f, true) - 0.02f;
            var doors = new List<float> { dz0 }; doors.AddRange(s.pillars);
            if (kind != Van) doors.Add(s.pillars[s.pillars.Length - 1] - 1.05f);
            foreach (var z in doors) SideRect(k, z - 0.006f, z + 0.006f, 0.36f + (kind == Suv ? 0.08f : 0), s.yBelt - 0.03f, sg, hwBody, P.Black, 0.004f);
            for (int d = 0; d + 1 < doors.Count; d++) {
                float hz = doors[d] - 0.32f, hy = s.yBelt - 0.12f;
                SideRect(k, hz - 0.11f, hz + 0.02f, hy, hy + 0.035f, sg, hwBody, P.Chrome, 0.006f);
            }
            float sill = s.R - 0.02f;
            SideRect(k, s.axles[0] + s.R + 0.08f, s.axles[1] - s.R - 0.08f, sill, sill + 0.09f, sg, hwBody, P.Trim, 0.005f);
            // mirror at the base of the windscreen pillar
            k.Box(new Vector3(sg * (s.hw + 0.07f), s.yBelt + 0.07f, dz0 - 0.12f), new Vector3(0.16f, 0.11f, 0.08f), P.Paint);
        }
        // front: lights, indicators, grille, plate, lower intake
        float hx = s.hw - 0.13f;
        EndPair(k, bodyProfile, true, hx - 0.38f, hx, s.headY0, s.headY1, P.Head);
        EndPair(k, bodyProfile, true, hx - 0.46f, hx - 0.40f, s.headY0 + 0.02f, s.headY1 - 0.02f, P.Amber);
        EndRect(k, bodyProfile, true, -0.30f, 0.30f, s.headY0 - 0.02f, s.headY1 - 0.01f, kind == Taxi ? P.Chrome : P.Black);   // e6: closed EV grille panel
        if (kind == E6Taxi) EndRect(k, bodyProfile, true, -0.72f, 0.72f, s.headY1 + 0.005f, s.headY1 + 0.035f, P.Chrome);   // e6 chrome brow bar
        Plate(k, bodyProfile, true, s.plateY, s.plateY + 0.12f);
        EndRect(k, bodyProfile, true, -s.hw + 0.22f, s.hw - 0.22f, s.plateY - 0.05f, s.plateY - 0.005f, P.Trim);
        // rear: tail lights, reflectors, plate, bumper trim, rear window wiper side
        EndPair(k, bodyProfile, false, hx - 0.34f, hx, s.tailY0, s.tailY1, P.Tail);
        EndPair(k, bodyProfile, false, hx - 0.10f, hx, s.tailY0 + 0.01f, s.tailY0 + 0.06f, P.Amber, 0.012f);
        Plate(k, bodyProfile, false, s.plateY + 0.08f, s.plateY + 0.20f);
        EndRect(k, bodyProfile, false, -s.hw + 0.18f, s.hw - 0.18f, s.plateY - 0.04f, s.plateY + 0.03f, P.Trim);
        if (kind == Suv)    // roof rails
            foreach (float sg in new[] { 1f, -1f }) k.Box(new Vector3(sg * (s.gRoof - 0.1f), s.yRoof + 0.035f, -0.85f), new Vector3(0.05f, 0.05f, 2.1f), P.Trim);
        if (isTaxi) {  // roof sign
            k.Box(new Vector3(0, s.yRoof + 0.08f, -0.22f), new Vector3(0.58f, 0.13f, 0.26f), P.Sign);
            k.Box(new Vector3(0, s.yRoof + 0.01f, -0.22f), new Vector3(0.40f, 0.03f, 0.18f), P.Trim);
        }
        if (kind == E6Taxi) {   // Shenzhen taxi livery stripe (broken at the arches) + full-width tail bar
            foreach (float sg in new[] { 1f, -1f })
                foreach (var seg in new[] { (-2.15f, -1.86f), (-1.00f, 1.00f), (1.86f, 2.15f) })
                    SideRect(k, seg.Item1, seg.Item2, 0.62f, 0.70f, sg, hwBody, P.Accent, 0.005f);
            EndRect(k, bodyProfile, false, -0.70f, 0.70f, s.tailY0 + 0.04f, s.tailY1 - 0.02f, P.Tail, 0.012f);
        }
        // shape details: chrome belt line under the windows, a door crease,
        // shark-fin aerial, front splitter, rear diffuser with exhaust tips
        foreach (float sg in new[] { 1f, -1f }) {
            float wz0 = EndZ(gProfile, s.yBelt + 0.03f, false) + 0.04f;
            float wz1 = EndZ(gProfile, s.yBelt + 0.03f, true) - 0.04f;
            SideRect(k, wz0, wz1, s.yBelt - 0.015f, s.yBelt + 0.02f, sg, hwGlass, P.Chrome, 0.009f);
            SideRect(k, s.axles[0] + s.R + 0.10f, s.axles[1] - s.R - 0.10f,
                     s.yBelt - 0.34f, s.yBelt - 0.315f, sg, hwBody, P.Trim, 0.004f);
        }
        if (kind != Van) k.Box(new Vector3(0, s.yRoof + 0.045f, -0.72f), new Vector3(0.035f, 0.09f, 0.22f), P.Paint);
        float fz = EndZ(bodyProfile, s.plateY - 0.10f, true);
        k.Box(new Vector3(0, s.plateY - 0.13f, fz - 0.02f), new Vector3(s.hw * 1.72f, 0.045f, 0.16f), P.Black);
        float rz = EndZ(bodyProfile, s.plateY - 0.02f, false);
        k.Box(new Vector3(0, s.plateY - 0.06f, rz + 0.03f), new Vector3(s.hw * 1.55f, 0.10f, 0.10f), P.Black);
        foreach (float sg in new[] { 1f, -1f })
            k.Box(new Vector3(sg * (s.hw - 0.24f), s.plateY - 0.05f, rz - 0.01f), new Vector3(0.13f, 0.055f, 0.05f), P.Chrome);
        Wheels(k, s.hw - 0.012f, s.R, s.track, s.axles);
    }

    // ------------------------------------------------------------ minibus, buses, truck
    // a box-like body: one profile; the sides carry window bands, doors and livery stripes
    // frontWin / rearWin: windscreen and rear window height intervals, cut
    // out of the profile surface as P.Window segments (lan 2026-12-28)
    static List<Pt> BusProfile(float L, float H, float R, float[] axles, float sill, float frontRake, float roofR,
                               Vector2[] frontWin = null, Vector2[] rearWin = null) {
        float h = L / 2;
        var b = new List<Pt> { new Pt(-h + 0.03f, sill + 0.05f, P.Black, 0.06f) };
        Bottom(b, -h + 0.3f, h - 0.3f, sill, R, axles, 0.07f);
        b.Add(new Pt(h - 0.03f, sill + 0.05f, P.Paint, 0.10f));
        bool InWin(Vector2[] wins, float y) {
            if (wins == null) return false;
            foreach (var w in wins) if (y > w.x && y < w.y) return true;
            return false;
        }
        // front face, bottom to top: vertical to 2.0, then raked to the roof
        float FrontZ(float y) => y <= 2.0f ? h : h - frontRake * (y - 2.0f) / Mathf.Max(0.1f, H - 0.30f - 2.0f);
        {
            var ys = new List<float> { sill + 0.25f, 2.0f, H - 0.30f };
            if (frontWin != null) foreach (var w in frontWin) { ys.Add(w.x); ys.Add(w.y); }
            ys.Sort();
            for (int i = 0; i < ys.Count; i++) {
                if (i > 0 && ys[i] - ys[i - 1] < 0.01f) continue;
                float yNext = i + 1 < ys.Count ? ys[i + 1] : ys[i] + 0.1f;
                var part = InWin(frontWin, (ys[i] + yNext) / 2) ? P.Window : P.Paint;
                b.Add(new Pt(FrontZ(ys[i]), ys[i], part, 0.12f));
            }
        }
        b.AddRange(new[] {
            new Pt(h - frontRake - 0.18f, H - 0.04f, P.Paint, roofR),
            new Pt(h - frontRake - 0.45f, H, P.Paint, roofR), new Pt(-h + 0.30f, H, P.Paint, roofR), new Pt(-h + 0.03f, H - 0.20f, P.Paint, 0.14f) });
        // rear face, top to bottom
        {
            var ys = new List<float> { H - 0.45f, sill + 0.25f };
            if (rearWin != null) foreach (var w in rearWin) { ys.Add(w.x); ys.Add(w.y); }
            ys.Sort((a, c) => c.CompareTo(a));
            for (int i = 0; i < ys.Count; i++) {
                if (i > 0 && ys[i - 1] - ys[i] < 0.01f) continue;
                float yNext = i + 1 < ys.Count ? ys[i + 1] : ys[i] - 0.1f;
                var part = InWin(rearWin, (ys[i] + yNext) / 2) ? P.Window : P.Paint;
                b.Add(new Pt(-h, ys[i], part, 0.12f));
            }
        }
        return b;
    }

    // window pane rectangles of a band from z0 (rear) to z1 (front), pane
    // width about pane, pillars of 0.12 m - cut out of the side wall by Extrude
    static List<Vector4> WindowHoles(float z0, float z1, float y0, float y1, float pane) {
        var holes = new List<Vector4>();
        int n = Mathf.Max(1, Mathf.RoundToInt((z1 - z0) / pane));
        float w = (z1 - z0) / n;
        for (int i = 0; i < n; i++) holes.Add(new Vector4(z0 + i * w + 0.06f, y0, z0 + (i + 1) * w - 0.06f, y1));
        return holes;
    }

    // rows of seat backs seen through the cut-out bus windows: two blocks per
    // row with a centre aisle, headrests above the sill line. skipSide/skipZ
    // keeps the kerb-side doorways clear.
    static void SeatRows(Kit k, float z0, float z1, float step, float hw, float floorY, float backTop,
                         float skipSide = 0, float skipZ0 = 0, float skipZ1 = 0) {
        for (float z = z0; z <= z1 + 0.01f; z += step) {
            foreach (float sg in new[] { 1f, -1f }) {
                if (sg == skipSide && z > skipZ0 - 0.4f && z < skipZ1 + 0.4f) continue;
                float cx = sg * (hw - 0.55f);
                k.Box(new Vector3(cx, (floorY + backTop) / 2, z), new Vector3(0.92f, backTop - floorY, 0.16f), P.Interior);
                k.Box(new Vector3(cx, backTop + 0.11f, z - 0.02f), new Vector3(0.62f, 0.22f, 0.12f), P.Interior);
            }
        }
    }

    // a livery band along a side, broken at the wheel arches
    static void SideBand(Kit k, float z0, float z1, float y0, float y1, float side, Func<float, float> hw, P part, float[] axles, float ra) {
        float a = z0;
        foreach (var ax in axles) {
            if (ax - ra > a) SideRect(k, a, ax - ra, y0, y1, side, hw, part, 0.005f);
            a = ax + ra;
        }
        if (z1 > a) SideRect(k, a, z1, y0, y1, side, hw, part, 0.005f);
    }

    static void MinibusBody(Kit k, bool hk) {
        float L = 7.0f, hw = 1.03f, R = 0.40f; var axles = new[] { -2.35f, 2.35f };
        Func<float, float> fw = y => hw - 0.04f * Mathf.Clamp01((y - 1.2f) / 1.4f);
        var prof = BusProfile(L, 2.64f, R, axles, 0.42f, 0.22f, 0.22f,
                              new[] { new Vector2(1.18f, 2.04f) }, new[] { new Vector2(1.35f, 2.20f) });
        for (int i = 0; i < prof.Count; i++) if (prof[i].p.y > 2.2f && prof[i].part == P.Paint) prof[i] = new Pt(prof[i].p.x, prof[i].p.y, P.Roof, prof[i].r);
        float kerb = hk ? -1 : 1;
        Extrude(k, ToAccent(prof), fw, P.Accent, 3, false, sg => {
            var holes = WindowHoles(-3.25f, sg == kerb ? 2.15f : 3.0f, 1.30f, 2.04f, 0.82f);
            if (sg == kerb) holes.Add(new Vector4(2.32f, 1.30f, 2.90f, 2.04f));   // door window
            return holes;
        });
        var p2 = new List<Vector2>(); foreach (var q in prof) p2.Add(q.p);
        SeatRows(k, -2.85f, 1.75f, 0.92f, hw, 0.55f, 1.52f, kerb, 2.2f, 3.0f);
        k.Box(new Vector3(0, 1.02f, 3.18f), new Vector3(1.8f, 0.30f, 0.36f), P.Trim);   // dashboard
        foreach (float sg in new[] { 1f, -1f }) {
            SideBand(k, -3.45f, 3.45f, 2.12f, 2.58f, sg, fw, P.Roof, new float[0], 0);      // the roof colour comes down the sides
            if (sg == kerb) {   // door panel below its window, with outline
                SideRect(k, 2.22f, 2.98f, 0.50f, 1.30f, sg, fw, P.Accent, 0.006f);
                SideRect(k, 2.19f, 2.21f, 0.48f, 2.06f, sg, fw, P.Black, 0.01f);
                SideRect(k, 2.99f, 3.01f, 0.48f, 2.06f, sg, fw, P.Black, 0.01f);
            }
            SideBand(k, -3.45f, 3.45f, 0.44f, 0.60f, sg, fw, P.Trim, axles, R + 0.07f);
        }
        EndRect(k, p2, true, -0.70f, 0.70f, 2.08f, 2.30f, P.Display, 0.016f);
        EndPair(k, p2, true, 0.62f, 0.96f, 0.72f, 0.88f, P.Head);
        EndPair(k, p2, true, 0.54f, 0.60f, 0.74f, 0.86f, P.Amber);
        EndRect(k, p2, true, -0.45f, 0.45f, 0.70f, 0.90f, P.Black);
        Plate(k, p2, true, 0.52f, 0.64f);
        EndRect(k, p2, true, -1.0f, 1.0f, 0.44f, 0.50f, P.Trim);
        EndPair(k, p2, false, 0.70f, 0.98f, 0.70f, 1.10f, P.Tail);
        Plate(k, p2, false, 0.56f, 0.68f);
        EndRect(k, p2, false, -1.0f, 1.0f, 0.44f, 0.52f, P.Trim);
        foreach (float sg in new[] { 1f, -1f }) k.Box(new Vector3(sg * (hw + 0.10f), 1.85f, 3.35f), new Vector3(0.06f, 0.30f, 0.14f), P.Black);
        Wheels(k, hw - 0.012f, R, 0.24f, axles);
    }
    static List<Pt> ToAccent(List<Pt> prof) {   // the minibus body is the accent (cream) colour
        var o = new List<Pt>(prof.Count);
        foreach (var q in prof) o.Add(new Pt(q.p.x, q.p.y, q.part == P.Paint ? P.Accent : q.part, q.r));
        return o;
    }

    static void BusBody(Kit k, bool decker, bool hk) {
        float L = 12.0f, H = decker ? 4.40f : 3.20f, hw = decker ? 1.275f : 1.25f, R = 0.50f;
        var axles = decker ? new[] { -2.55f, 3.45f } : new[] { -2.75f, 3.25f };
        Func<float, float> fw = y => hw;
        var prof = decker
            ? BusProfile(L, H, R, axles, 0.36f, 0.10f, 0.24f,
                         new[] { new Vector2(0.95f, 2.26f), new Vector2(2.72f, 3.98f) },
                         new[] { new Vector2(3.05f, 3.85f) })
            : BusProfile(L, H, R, axles, 0.36f, 0.06f, 0.24f,
                         new[] { new Vector2(0.85f, 2.76f) },
                         new[] { new Vector2(1.70f, 2.70f) });
        float kerb = hk ? -1 : 1, ra = R + 0.07f;
        Extrude(k, prof, fw, P.Paint, 3, false, sg => {
            bool doors = sg == kerb;
            var holes = new List<Vector4>();
            if (decker) {
                holes.AddRange(WindowHoles(-5.55f, doors ? 4.30f : 5.55f, 1.28f, 2.22f, 1.30f));
                holes.AddRange(WindowHoles(-5.55f, 5.62f, 2.76f, 3.86f, 1.40f));
                if (doors) holes.Add(new Vector4(4.55f, 1.28f, 5.52f, 2.22f));   // front door window
            } else {
                holes.AddRange(WindowHoles(-5.50f, doors ? 4.20f : 5.50f, 1.20f, 2.55f, 1.40f));
                if (doors) holes.Add(new Vector4(4.55f, 1.20f, 5.52f, 2.55f));
            }
            return holes;
        });
        var p2 = new List<Vector2>(); foreach (var q in prof) p2.Add(q.p);
        // interior seat rows behind the openings (doorways kept clear)
        if (decker) {
            SeatRows(k, -5.0f, 3.9f, 1.02f, hw, 0.50f, 1.48f, kerb, 0.0f, 1.35f);
            SeatRows(k, -5.0f, 4.6f, 1.02f, hw, 2.68f, 3.50f);
        } else SeatRows(k, -5.0f, 3.9f, 1.05f, hw, 0.50f, 1.42f, kerb, 0.0f, 1.35f);
        k.Box(new Vector3(0, 0.92f, 5.55f), new Vector3(2.1f, 0.34f, 0.40f), P.Trim);   // dashboard
        foreach (float sg in new[] { 1f, -1f }) {
            bool doors = sg == kerb;
            SideBand(k, -5.9f, 5.9f, 0.40f, 1.02f, sg, fw, P.Accent, axles, ra);           // skirt
            if (decker) SideBand(k, -5.9f, 5.9f, 2.30f, 2.62f, sg, fw, P.Accent, new float[0], 0);   // between the decks
            else SideBand(k, -5.9f, 5.9f, 2.62f, 2.76f, sg, fw, P.Accent, new float[0], 0);
            if (doors) {   // door panels below their cut-out windows, kerb side
                float top = decker ? 2.22f : 2.55f, sillY = decker ? 1.28f : 1.20f;
                SideRect(k, 4.45f, 5.62f, 0.45f, sillY, sg, fw, P.Accent, 0.012f);
                SideRect(k, 5.02f, 5.05f, 0.45f, top, sg, fw, P.Black, 0.016f);
                SideRect(k, 0.10f, 1.25f, 0.45f, sillY, sg, fw, P.Accent, 0.012f);
                SideRect(k, 0.66f, 0.69f, 0.45f, top, sg, fw, P.Black, 0.016f);
            }
            k.Box(new Vector3(sg * (hw + 0.12f), 2.05f, 5.75f), new Vector3(0.06f, 0.36f, 0.16f), P.Black);   // mirrors
        }
        if (decker) EndRect(k, p2, true, -0.95f, 0.95f, 2.32f, 2.60f, P.Display, 0.016f);
        else EndRect(k, p2, true, -0.95f, 0.95f, 2.82f, 3.06f, P.Display, 0.016f);
        EndPair(k, p2, true, 0.72f, 1.12f, 0.55f, 0.74f, P.Head);
        EndPair(k, p2, true, 0.62f, 0.69f, 0.57f, 0.72f, P.Amber);
        EndRect(k, p2, true, -hw + 0.12f, hw - 0.12f, 0.38f, 0.52f, P.Trim);
        Plate(k, p2, true, 0.60f, 0.72f);
        EndPair(k, p2, false, 0.88f, 1.15f, 0.70f, 1.45f, P.Tail);
        EndRect(k, p2, false, -0.80f, 0.80f, 0.90f, 1.45f, P.Trim);                  // engine grille
        Plate(k, p2, false, 0.62f, 0.74f);
        EndRect(k, p2, false, -hw + 0.12f, hw - 0.12f, 0.38f, 0.52f, P.Trim);
        Wheels(k, hw - 0.015f, R, 0.30f, axles);
    }

    static void TruckBody(Kit k) {
        float hw = 1.20f, R = 0.50f;
        // cab
        var cab = new List<Pt> { new Pt(2.02f, 0.62f, P.Black, 0.04f) };
        Bottom(cab, 2.20f, 4.05f, 0.60f, R, new[] { 2.95f }, 0.07f);
        cab.AddRange(new[] {
            new Pt(4.22f, 0.64f, P.Paint, 0.10f), new Pt(4.28f, 0.90f, P.Paint, 0.13f), new Pt(4.28f, 1.70f, P.Paint, 0.13f),
            new Pt(4.269f, 1.86f, P.Window, 0.08f), new Pt(4.204f, 2.80f, P.Paint, 0.08f),   // windscreen cut out
            new Pt(4.20f, 2.85f, P.Paint, 0.13f), new Pt(4.02f, 3.05f, P.Paint, 0.16f), new Pt(2.10f, 3.05f, P.Paint, 0.10f),
            new Pt(2.02f, 2.90f, P.Paint, 0.06f) });
        Func<float, float> fw = y => hw;
        Extrude(k, cab, fw, P.Paint, 3, false,
                sg => new List<Vector4> { new Vector4(2.40f, 1.86f, 3.88f, 2.72f) });   // side windows cut out
        var c2 = new List<Vector2>(); foreach (var q in cab) c2.Add(q.p);
        foreach (float sg in new[] { 1f, -1f }) {   // cab seats + headrests
            k.Box(new Vector3(sg * 0.55f, 1.55f, 2.75f), new Vector3(0.72f, 1.05f, 0.16f), P.Interior);
            k.Box(new Vector3(sg * 0.55f, 2.22f, 2.73f), new Vector3(0.34f, 0.26f, 0.12f), P.Interior);
        }
        k.Box(new Vector3(0, 1.62f, 3.92f), new Vector3(2.05f, 0.36f, 0.42f), P.Trim);   // dashboard
        EndRect(k, c2, true, -0.62f, 0.62f, 1.02f, 1.68f, P.Trim);
        for (int i = 0; i < 4; i++) EndRect(k, c2, true, -0.60f, 0.60f, 1.10f + i * 0.15f, 1.13f + i * 0.15f, P.Chrome, 0.016f);
        EndPair(k, c2, true, 0.68f, 1.05f, 0.86f, 1.04f, P.Head);
        EndPair(k, c2, true, 1.06f, 1.12f, 0.88f, 1.02f, P.Amber);
        EndRect(k, c2, true, -1.12f, 1.12f, 0.62f, 0.84f, P.Trim);
        Plate(k, c2, true, 0.68f, 0.80f);
        foreach (float sg in new[] { 1f, -1f }) {
            SideRect(k, 2.26f, 2.28f, 0.70f, 2.80f, sg, fw, P.Black, 0.004f);
            k.Box(new Vector3(sg * (hw + 0.14f), 2.20f, 3.98f), new Vector3(0.06f, 0.42f, 0.18f), P.Black);
            k.Box(new Vector3(sg * (hw - 0.22f), 0.70f, 1.55f), new Vector3(0.40f, 0.20f, 0.80f), P.Trim);   // step / tank
        }
        // cargo box
        var box = new List<Pt> {
            new Pt(-4.25f, 1.15f, P.Accent, 0.04f), new Pt(1.95f, 1.15f, P.Accent, 0.05f),
            new Pt(1.95f, 3.45f, P.Accent, 0.05f), new Pt(-4.25f, 3.45f, P.Accent, 0.05f) };
        Func<float, float> bw = y => 1.22f;
        Extrude(k, box, bw, P.Accent, 2);
        var b2 = new List<Vector2>(); foreach (var q in box) b2.Add(q.p);
        EndRect(k, b2, false, -0.006f, 0.006f, 1.2f, 3.4f, P.Black);
        foreach (float x in new[] { -0.9f, 0.9f }) EndRect(k, b2, false, x - 0.02f, x + 0.02f, 1.25f, 3.35f, P.Chrome);
        foreach (float sg in new[] { 1f, -1f }) SideBand(k, -4.2f, 1.9f, 1.16f, 1.28f, sg, bw, P.Trim, new float[0], 0);
        // chassis, mudguards, rear lights and underrun bar
        k.Box(new Vector3(0, 0.85f, -1.15f), new Vector3(1.70f, 0.42f, 6.20f), P.Black);
        foreach (float sg in new[] { 1f, -1f }) k.Box(new Vector3(sg * 0.95f, 1.12f, -2.65f), new Vector3(0.62f, 0.05f, 2.40f), P.Black);
        k.Box(new Vector3(0, 0.55f, -4.15f), new Vector3(2.2f, 0.12f, 0.10f), P.Trim);
        foreach (float sg in new[] { 1f, -1f }) {
            k.Box(new Vector3(sg * 0.95f, 0.95f, -4.24f), new Vector3(0.34f, 0.14f, 0.04f), P.Tail);
            k.Box(new Vector3(sg * 0.66f, 0.95f, -4.24f), new Vector3(0.12f, 0.14f, 0.04f), P.Amber);
        }
        k.Box(new Vector3(0, 0.80f, -4.25f), new Vector3(0.52f, 0.12f, 0.02f), P.PlateRear);
        PlateGlyphs(k, new List<Vector2> { new Vector2(-4.26f, 0.6f), new Vector2(-4.20f, 0.6f), new Vector2(-4.20f, 1.0f), new Vector2(-4.26f, 1.0f) }, false, 0.74f, 0.86f);
        Wheel(k, hw - 0.015f, 2.95f, R, 0.30f, 1); Wheel(k, hw - 0.015f, 2.95f, R, 0.30f, -1);
        foreach (var z in new[] { -2.0f, -3.3f })
            foreach (float sg in new[] { 1f, -1f }) { Wheel(k, hw - 0.015f, z, R, 0.26f, sg); Wheel(k, hw - 0.30f, z, R, 0.26f, sg); }
    }

    // ------------------------------------------------------------ entry
    // the detailed model of a kind in its livery: paint = body (minibus: the roof colour), accent =
    // the second colour (taxi roof, minibus body, bus skirt and stripes, truck box)
    // a kind's palette: private cars in metallic paint, taxis, buses and trucks in solid colours
    public static void KindPalette(int kind, Color32 paint, Color32 accent, bool hk, bool nev, out Color32[] col, out Vector4[] surf) {
        bool large = kind >= Minibus && kind != E6Taxi, solid = kind == Taxi || kind == E6Taxi || large;
        Palette(paint, accent, kind == Taxi || kind == E6Taxi ? accent : paint, hk, large, nev, solid ? 0.05f : 0.45f, large ? 0.5f : 1f, out col, out surf);
    }

    public static Mesh Detailed(int kind, Color32 paint, Color32 accent, bool hk, bool nev = false, int seed = 0) {
        plateSeed = seed; plateHk = hk; plateNev = nev;
        KindPalette(kind, paint, accent, hk, nev, out var col, out var surf);
        var k = new Kit(col, surf);
        switch (kind) {
            case Sedan: Car(k, SedanShape(false), kind); break;
            case Taxi: Car(k, SedanShape(true), kind); break;
            case E6Taxi: Car(k, E6Shape(), kind); break;
            case Suv: Car(k, SuvShape(), kind); break;
            case Van: Car(k, VanShape(), kind); break;
            case Minibus: MinibusBody(k, hk); break;
            case DoubleDecker: BusBody(k, true, hk); break;
            case Bus: BusBody(k, false, hk); break;
            default: TruckBody(k); break;
        }
        return k.Build("traffic " + kind);
    }
}
