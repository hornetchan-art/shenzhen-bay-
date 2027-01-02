using System.Collections.Generic;
using UnityEngine;

// Small procedural mesh helpers. Unity is left-handed with clockwise front faces:
// triangle (a, b, c) faces the side Vector3.Cross(b - a, c - a) points to.
public class MeshKit {
    readonly List<Vector3> v = new List<Vector3>();
    readonly List<Vector2> uv = new List<Vector2>();
    readonly List<Color32> col = new List<Color32>();
    readonly List<Vector2> uv1 = new List<Vector2>();
    readonly List<Vector2> uv2 = new List<Vector2>();
    readonly List<int> t = new List<int>();
    bool hasColors, hasUv1, hasUv2;
    public int VertexCount => v.Count;

    // uv1/uv2 are lazy (night21 loading peak): most kits never use them, but every
    // vertex used to append both - 16 B/vertex of pure waste, ~87 MB across the
    // 5.4M building verts held in kits during LoadBuildings. Backfill zeros only
    // when a channel is first used.
    void EnsureUv1() { if (!hasUv1) { hasUv1 = true; while (uv1.Count < v.Count) uv1.Add(Vector2.zero); } }
    void EnsureUv2() { if (!hasUv2) { hasUv2 = true; while (uv2.Count < v.Count) uv2.Add(Vector2.zero); } }
    public int Vertex(Vector3 p, Vector2 u = default) { v.Add(p); uv.Add(u); col.Add(new Color32(255, 255, 255, 255)); if (hasUv1) uv1.Add(Vector2.zero); if (hasUv2) uv2.Add(Vector2.zero); return v.Count - 1; }
    public int Vertex(Vector3 p, Vector2 u, Color32 c) { v.Add(p); uv.Add(u); col.Add(c); if (hasUv1) uv1.Add(Vector2.zero); if (hasUv2) uv2.Add(Vector2.zero); hasColors = true; return v.Count - 1; }
    // with a second UV channel (e.g. the building centre for the near/far building shaders)
    public int Vertex(Vector3 p, Vector2 u, Color32 c, Vector2 u1) { v.Add(p); uv.Add(u); col.Add(c); EnsureUv1(); uv1.Add(u1); if (hasUv2) uv2.Add(Vector2.zero); hasColors = true; return v.Count - 1; }
    // and a third (the facade texture array slice of PeakRoad/Facade)
    public int Vertex(Vector3 p, Vector2 u, Color32 c, Vector2 u1, Vector2 u2) { v.Add(p); uv.Add(u); col.Add(c); EnsureUv1(); uv1.Add(u1); EnsureUv2(); uv2.Add(u2); hasColors = true; return v.Count - 1; }
    // the third UV of every vertex added since `from`
    public void SetUv2From(int from, Vector2 u2) { EnsureUv2(); for (int i = from; i < uv2.Count; i++) uv2[i] = u2; }
    // the first UV of every vertex added since `from`, from its position (x, z) / size
    public void SetUvFromXZ(int from, float size) { for (int i = from; i < uv.Count; i++) uv[i] = new Vector2(v[i].x / size, v[i].z / size); }
    // the colour of every vertex added since `from`
    public void SetColorFrom(int from, Color32 c) { for (int i = from; i < col.Count; i++) col[i] = c; hasColors = true; }
    // the second UV of every vertex added since `from`
    public void SetUv1From(int from, Vector2 u1) { EnsureUv1(); for (int i = from; i < uv1.Count; i++) uv1[i] = u1; }
    public void Tri(int a, int b, int c) { t.Add(a); t.Add(b); t.Add(c); }
    // a = bottom-left, b = bottom-right, c = top-left, d = top-right; faces Cross(b - a, c - a)
    public void Quad(int a, int b, int c, int d) { Tri(a, b, c); Tri(b, d, c); }

    // caps = false: only the four sides (a column whose top and bottom are hidden, e.g. a pier
    // between the ground and a deck: 16 vertices instead of 24)
    public void Box(Vector3 centre, Vector3 size, Quaternion rot, bool caps = true) {
        var h = size * 0.5f;
        Vector3 P(float x, float y, float z) => centre + rot * new Vector3(x * h.x, y * h.y, z * h.z);
        // each face: four corners, outward normal via winding
        Face(P(-1, -1, 1), P(1, -1, 1), P(-1, 1, 1), P(1, 1, 1));    // +z
        Face(P(1, -1, -1), P(-1, -1, -1), P(1, 1, -1), P(-1, 1, -1)); // -z
        Face(P(1, -1, 1), P(1, -1, -1), P(1, 1, 1), P(1, 1, -1));    // +x
        Face(P(-1, -1, -1), P(-1, -1, 1), P(-1, 1, -1), P(-1, 1, 1)); // -x
        if (!caps) return;
        Face(P(-1, 1, 1), P(1, 1, 1), P(-1, 1, -1), P(1, 1, -1));    // +y
        Face(P(-1, -1, -1), P(1, -1, -1), P(-1, -1, 1), P(1, -1, 1)); // -y
    }

    // quad facing Cross(br - bl, tl - bl)
    public void Face(Vector3 bl, Vector3 br, Vector3 tl, Vector3 tr) {
        int a = Vertex(bl, new Vector2(0, 0)), b = Vertex(br, new Vector2(1, 0));
        int c = Vertex(tl, new Vector2(0, 1)), d = Vertex(tr, new Vector2(1, 1));
        Quad(a, b, c, d);
    }

    public void Cylinder(Vector3 centre, float radius, float length, Quaternion rot, int seg = 16) {
        // axis along local x
        for (int i = 0; i < seg; i++) {
            float a0 = Mathf.PI * 2 * i / seg, a1 = Mathf.PI * 2 * (i + 1) / seg;
            Vector3 R(float a, float x) => centre + rot * new Vector3(x, Mathf.Cos(a) * radius, Mathf.Sin(a) * radius);
            Face(R(a1, -length / 2), R(a1, length / 2), R(a0, -length / 2), R(a0, length / 2)); // outward
            foreach (var x in new[] { -length / 2, length / 2 }) {
                int c = Vertex(centre + rot * new Vector3(x, 0, 0)), p = Vertex(R(a0, x)), q = Vertex(R(a1, x));
                if (x > 0) Tri(c, p, q); else Tri(c, q, p);
            }
        }
    }

    // Extrude a simple polygon (in the local z/y plane) across local x from -w/2 to +w/2.
    public void Extrude(IList<Vector2> poly, float w) {
        int n = poly.Count;
        var tris = EarClip(poly);
        // side walls below assume a counter-clockwise outline
        float area = 0; for (int i = 0; i < n; i++) { var p0 = poly[i]; var p1 = poly[(i + 1) % n]; area += p0.x * p1.y - p1.x * p0.y; }
        if (area < 0) { var rev = new List<Vector2>(poly); rev.Reverse(); poly = rev; tris = EarClip(poly); }
        foreach (var side in new[] { -1f, 1f }) {
            int baseIdx = v.Count;
            foreach (var p in poly) Vertex(new Vector3(side * w / 2, p.y, p.x));
            // EarClip returns caps facing +x (outline made counter-clockwise in (z, y))
            for (int i = 0; i < tris.Count; i += 3) {
                if (side > 0) Tri(baseIdx + tris[i], baseIdx + tris[i + 1], baseIdx + tris[i + 2]);
                else Tri(baseIdx + tris[i], baseIdx + tris[i + 2], baseIdx + tris[i + 1]);
            }
        }
        for (int i = 0; i < n; i++) {
            var a = poly[i]; var b = poly[(i + 1) % n];
            int p0 = Vertex(new Vector3(-w / 2, a.y, a.x)), p1 = Vertex(new Vector3(w / 2, a.y, a.x));
            int q0 = Vertex(new Vector3(-w / 2, b.y, b.x)), q1 = Vertex(new Vector3(w / 2, b.y, b.x));
            Tri(p0, p1, q0); Tri(p1, q1, q0); // outward for a counter-clockwise outline
        }
    }

    // flat roof over a footprint given in (x, z); faces up
    public void Roof(IList<Vector2> poly, float y) {
        int baseIdx = v.Count;
        foreach (var p in poly) Vertex(new Vector3(p.x, y, p.y), new Vector2(p.x / 8f, p.y / 8f));
        var tris = EarClip(poly); // CCW ear (a, b, c) emitted as (a, c, b): Cross(c - a, b - a) = +y
        for (int i = 0; i < tris.Count; i += 3) Tri(baseIdx + tris[i], baseIdx + tris[i + 1], baseIdx + tris[i + 2]);
    }

    // ear clipping; returns indices with a consistent orientation for a +x facing cap
    static List<int> EarClip(IList<Vector2> poly) {
        var idx = new List<int>(); for (int i = 0; i < poly.Count; i++) idx.Add(i);
        float area = 0; for (int i = 0; i < poly.Count; i++) { var a = poly[i]; var b = poly[(i + 1) % poly.Count]; area += a.x * b.y - b.x * a.y; }
        if (area < 0) idx.Reverse();
        var outT = new List<int>(); int guard = 0;
        while (idx.Count > 3 && guard++ < 1000) {
            bool cut = false;
            for (int i = 0; i < idx.Count; i++) {
                int i0 = idx[(i + idx.Count - 1) % idx.Count], i1 = idx[i], i2 = idx[(i + 1) % idx.Count];
                Vector2 a = poly[i0], b = poly[i1], c = poly[i2];
                if ((b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x) <= 0) continue; // reflex
                bool inside = false;
                foreach (var j in idx) {
                    if (j == i0 || j == i1 || j == i2) continue;
                    if (InTri(poly[j], a, b, c)) { inside = true; break; }
                }
                if (inside) continue;
                outT.Add(i0); outT.Add(i2); outT.Add(i1);
                idx.RemoveAt(i); cut = true; break;
            }
            if (!cut) break;
        }
        if (idx.Count == 3) { outT.Add(idx[0]); outT.Add(idx[2]); outT.Add(idx[1]); }
        return outT;
    }
    static bool InTri(Vector2 p, Vector2 a, Vector2 b, Vector2 c) {
        float d1 = (p.x - b.x) * (a.y - b.y) - (a.x - b.x) * (p.y - b.y);
        float d2 = (p.x - c.x) * (b.y - c.y) - (b.x - c.x) * (p.y - c.y);
        float d3 = (p.x - a.x) * (c.y - a.y) - (c.x - a.x) * (p.y - a.y);
        bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
        return !(neg && pos);
    }

    public Mesh Build(string name, bool normals = true) {
        var m = new Mesh { name = name };
        if (v.Count > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(t, 0);
        if (hasColors) m.SetColors(col);
        if (hasUv1) m.SetUVs(1, uv1);
        if (hasUv2) m.SetUVs(2, uv2);
        if (normals) m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    public static GameObject Object(string name, Mesh mesh, Material mat, Transform parent) {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        return go;
    }

    public static Material Lit(Color c, float metallic = 0, float smooth = 0.3f) => Urp.Lit(c, metallic, smooth);
    public static Material Glow(Color c) => Urp.Unlit(c);
}
