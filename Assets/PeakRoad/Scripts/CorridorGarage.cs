using UnityEngine;

// The Bank of China Tower's underground garage (merged maps only), under the tower's
// footprint: a 60 x 60 m hall (floor world y -21, ceiling -17.6, plaza slab -17.3) about
// the footprint centre, entered by a ramp from Garden Road on the west (u -58..-10,
// |v| <= 6.5, smoothstep from the road at -15.7 down to the floor). u/v are metres along
// the footprint axes U/V from the centre. The baked surface is cut over the trench and
// inside the box by PR_GarageClip (PeakRoadURP.hlsl, same numbers); PeakRoadGame drives
// on GarageHeight while inGarage and skips the surface collisions underground.
public partial class CorridorWorld {
    static readonly Vector2 GCentre = new Vector2(12528.7f, -13364.2f);
    static readonly Vector2 GU = new Vector2(0.962f, -0.274f);
    static readonly Vector2 GV = new Vector2(0.274f, 0.962f);
    const float GarageFloorY = -21f, GarageCeilY = -17.6f, GaragePlazaY = -17.3f;
    public const float GarageSpeedCap = 8.3f;   // ~30 km/h underground (PeakRoadGame)

    static float RampH(float u) {
        float t = Mathf.Clamp01((u + 58f) / 48f);
        return Mathf.Lerp(-15.7f, GarageFloorY, t * t * (3f - 2f * t));
    }
    static void GarageUV(Vector2 p, out float u, out float v) {
        var d = p - GCentre; u = Vector2.Dot(d, GU); v = Vector2.Dot(d, GV);
    }
    static Vector2 GarageP2(float u, float v) => GCentre + GU * u + GV * v;
    static Vector3 GarageP(float u, float v, float y) { var p = GarageP2(u, v); return new Vector3(p.x, y, p.y); }

    // the garage/ramp surface under p, for a car already near its level (yref): on the ramp
    // outside the box within 1.1 m of it, inside the box only below the plaza (yref < -18.2,
    // so driving over the plaza never captures the car). In the ramp strip inside the box a
    // car on the floor stays on the floor (the slab is solid from below, CollideGarage)
    // until the merge zone at its east end, where floor and ramp meet.
    public bool GarageHeight(Vector2 p, float yref, out float h) {
        h = 0f; GarageUV(p, out float u, out float v);
        if (u >= -59f && u <= -10f && Mathf.Abs(v) <= 6.5f) {
            float r = RampH(u);
            if (u < -30f) { if (Mathf.Abs(yref - r) > 1.1f) return false; h = r; return true; }
            if (yref >= -18.2f) return false;
            h = yref > GarageFloorY + 0.15f || u > -18f ? Mathf.Max(GarageFloorY, r) : GarageFloorY;
            return true;
        }
        if (Mathf.Abs(u) <= 30f && Mathf.Abs(v) <= 30f && yref < -18.2f) { h = GarageFloorY; return true; }
        return false;
    }

    // driving east into the ramp mouth from Garden Road (PeakRoadGame engages the garage)
    public bool GarageMouth(Vector2 p, Vector2 dir) {
        GarageUV(p, out float u, out float v);
        return u >= -59.5f && u <= -50f && Mathf.Abs(v) <= 6.5f && Vector2.Dot(dir, GU) > 0.35f;
    }

    // the hall or the ramp trench (trees and lamps keep out)
    public bool InGarageArea(Vector2 p, float margin) {
        GarageUV(p, out float u, out float v);
        return (Mathf.Abs(u) <= 30f + margin && Mathf.Abs(v) <= 30f + margin)
            || (u >= -58f - margin && u <= -10f && Mathf.Abs(v) <= 6.5f + margin);
    }

    // columns (u, v) and the central core (u, v, half u, half v): drawn and solid
    static readonly Vector2[] GarageColumns = {
        new Vector2(-20, -20), new Vector2(-20, -10), new Vector2(-20, 10), new Vector2(-20, 20),
        new Vector2(0, -20), new Vector2(0, -10), new Vector2(0, 10), new Vector2(0, 20),
        new Vector2(20, -20), new Vector2(20, 0), new Vector2(20, 20),
    };
    static readonly Vector4 GarageCore = new Vector4(0, 0, 7, 7);

    // walls, trench sides, the ramp slab's sides, core and columns are solid; returns the
    // inward normal of the last push, or zero. Underground (y < -18.2) the car is kept in
    // the hall (west wall open only at the portal), in the trench and out of the boxes; at
    // plaza level (y > -17) only the trench sides block, so the car cannot drop in sideways
    // or float over the cut (the mouth west of u -56 stays open to Garden Road).
    public Vector2 CollideGarage(ref Vector2 p, float y, float radius) {
        GarageUV(p, out float u, out float v);
        Vector2 n = Vector2.zero; bool moved = false;
        void Push(float nu, float nv, Vector2 normal) { u = nu; v = nv; n = normal; moved = true; }
        if (y < -18.2f) {
            if (u > -34f && u < 34f && v > -34f && v < 34f) {
                if (u > 30f - radius) Push(30f - radius, v, -GU);
                if (v > 30f - radius) Push(u, 30f - radius, -GV);
                if (v < -30f + radius) Push(u, -30f + radius, GV);
                if (u < -30f + radius && u > -32f && Mathf.Abs(v) > 6.5f - radius) Push(-30f + radius, v, GU);
            }
            if (u >= -56f && u < -30f && Mathf.Abs(v) > 6.5f - radius)   // trench walls
                Push(u, Mathf.Sign(v) * (6.5f - radius), -GV * Mathf.Sign(v));
            if (u >= -30f && u <= -18f && Mathf.Abs(v) < 6.5f + radius && y < RampH(u) - 0.45f) {   // under the ramp slab
                float s = v == 0f ? 1f : Mathf.Sign(v);
                Push(u, s * (6.5f + radius), GV * s);
            }
            BoxCollide(ref u, ref v, GarageCore.x, GarageCore.y, GarageCore.z, GarageCore.w, radius, ref n, ref moved);
            foreach (var c in GarageColumns) BoxCollide(ref u, ref v, c.x, c.y, 0.4f, 0.4f, radius, ref n, ref moved);
        } else if (y > -17f) {
            if (u >= -56f && u <= -30f && Mathf.Abs(v) < 6.5f + radius && y > RampH(u) + 0.5f) {
                float s = v == 0f ? 1f : Mathf.Sign(v);
                Push(u, s * (6.5f + radius), GV * s);
            }
        }
        if (moved) p = GarageP2(u, v);
        return n == Vector2.zero ? Vector2.zero : n.normalized;
    }

    // a circle (centre u/v, radius) out of an axis-aligned box in the footprint frame
    static void BoxCollide(ref float u, ref float v, float cu, float cv, float hu, float hv, float radius, ref Vector2 n, ref bool moved) {
        float du = u - cu, dv = v - cv;
        float qu = Mathf.Clamp(du, -hu, hu), qv = Mathf.Clamp(dv, -hv, hv);
        if (qu == du && qv == dv) {   // centre inside: out through the nearest expanded side
            float pu = hu + radius - Mathf.Abs(du), pv = hv + radius - Mathf.Abs(dv);
            if (pu < pv) { float s = du == 0f ? 1f : Mathf.Sign(du); u = cu + s * (hu + radius); n = GU * s; }
            else { float s = dv == 0f ? 1f : Mathf.Sign(dv); v = cv + s * (hv + radius); n = GV * s; }
            moved = true; return;
        }
        var d = new Vector2(du - qu, dv - qv); float dd = d.magnitude;
        if (dd >= radius || dd < 1e-6f) return;
        var dl = d / dd;
        u = cu + qu + dl.x * radius; v = cv + qv + dl.y * radius;
        n = GU * dl.x + GV * dl.y; moved = true;
    }

    // ------------------------------------------------------------ geometry
    public void BuildGarage() {
        var plain = new MeshKit();     // Tunnel, vertex colours (floor, ramp, ceiling, columns, core)
        var tiles = new MeshKit();     // Tunnel tiles (walls, trench sides)
        var slab = new MeshKit();      // plaza slab over the ceiling (sun-lit)
        var linesW = new MeshKit(); var linesY = new MeshKit(); var lamps = new MeshKit(); var sign = new MeshKit();
        var up = Vector3.up;
        Vector3 Dir(Vector2 a) => new Vector3(a.x, 0, a.y);
        var rot = Quaternion.LookRotation(Dir(GV), up);   // local x = U, z = V (MeshKit.Box)
        void Quad(MeshKit k, float u0, float v0, float u1, float v1, float y, Vector3 towards, Color32 col, float uvScale = 0.34f) =>
            Face4(k, GarageP(u0, v0, y), GarageP(u1, v0, y), GarageP(u0, v1, y), GarageP(u1, v1, y), towards, col,
                  Vector2.zero, new Vector2(Mathf.Abs(u1 - u0) * uvScale, Mathf.Abs(v1 - v0) * uvScale));
        void WallU(MeshKit k, float u, float v0, float v1, float y0, float y1, Vector3 towards, Color32 col) =>
            Face4(k, GarageP(u, v0, y0), GarageP(u, v1, y0), GarageP(u, v0, y1), GarageP(u, v1, y1), towards, col,
                  Vector2.zero, new Vector2(Mathf.Abs(v1 - v0) / 3f, (y1 - y0) / 3f));
        void WallV(MeshKit k, float v, float u0, float u1, float y0, float y1, Vector3 towards, Color32 col) =>
            Face4(k, GarageP(u0, v, y0), GarageP(u1, v, y0), GarageP(u0, v, y1), GarageP(u1, v, y1), towards, col,
                  Vector2.zero, new Vector2(Mathf.Abs(u1 - u0) / 3f, (y1 - y0) / 3f));
        void Box(MeshKit k, float u, float v, float y0, float y1, float du, float dv, Color32 col) {
            int s = k.VertexCount;
            k.Box(GarageP(u, v, (y0 + y1) / 2f), new Vector3(du, y1 - y0, dv), rot);
            k.SetColorFrom(s, col);
        }
        var white = new Color32(255, 255, 255, 255);

        // floor and the ramp slab (top, sides) down from Garden Road
        Quad(plain, -30, -30, 30, 30, GarageFloorY, up, new Color32(82, 84, 88, 255), 1f / 6f);
        for (float u = -58f; u < -10f; u += 4f) {
            float u1 = u + 4f, h0 = RampH(u) + 0.02f, h1 = RampH(u1) + 0.02f;
            Face4(plain, GarageP(u, -6.5f, h0), GarageP(u1, -6.5f, h1), GarageP(u, 6.5f, h0), GarageP(u1, 6.5f, h1), up,
                  new Color32(96, 98, 102, 255), Vector2.zero, new Vector2(4f / 6f, 13f / 6f));
            foreach (var sd in new[] { -1f, 1f })
                Face4(plain, GarageP(u, sd * 6.5f, h0 - 0.6f), GarageP(u1, sd * 6.5f, h1 - 0.6f),
                      GarageP(u, sd * 6.5f, h0), GarageP(u1, sd * 6.5f, h1), Dir(GV) * sd, new Color32(70, 72, 76, 255));
            // yellow centre dashes on the ramp
            Face4(linesY, GarageP(u + 0.8f, -0.09f, RampH(u + 0.8f) + 0.05f), GarageP(u + 3.2f, -0.09f, RampH(u + 3.2f) + 0.05f),
                  GarageP(u + 0.8f, 0.09f, RampH(u + 0.8f) + 0.05f), GarageP(u + 3.2f, 0.09f, RampH(u + 3.2f) + 0.05f), up, white);
        }
        // trench retaining walls, top following the ground from Garden Road to the plaza
        float TopH(float u) => Mathf.Lerp(-15.3f, -17.1f, Smooth01((u + 58f) / 28f));
        for (float u = -58f; u < -30f; u += 4f) {
            float u1 = u + 4f;
            foreach (var sd in new[] { -1f, 1f })
                Face4(tiles, GarageP(u, sd * 6.5f, RampH(u) - 0.3f), GarageP(u1, sd * 6.5f, RampH(u1) - 0.3f),
                      GarageP(u, sd * 6.5f, TopH(u)), GarageP(u1, sd * 6.5f, TopH(u1)), -Dir(GV) * sd, white,
                      Vector2.zero, new Vector2(4f / 3f, 1.2f));
        }
        // hall walls (west open at the portal), ceiling with a slot over the ramp, plaza slab above it
        WallU(tiles, 30, -30, 30, GarageFloorY, GaragePlazaY, -Dir(GU), white);
        WallV(tiles, 30, -30, 30, GarageFloorY, GaragePlazaY, -Dir(GV), white);
        WallV(tiles, -30, -30, 30, GarageFloorY, GaragePlazaY, Dir(GV), white);
        WallU(tiles, -30, -30, -6.5f, GarageFloorY, GaragePlazaY, Dir(GU), white);
        WallU(tiles, -30, 6.5f, 30, GarageFloorY, GaragePlazaY, Dir(GU), white);
        var ceilCol = new Color32(68, 70, 74, 255); var slabCol = new Color32(168, 166, 160, 255);
        foreach (var (u0, v0, u1, v1) in new[] { (-30f, -30f, 30f, -6.5f), (-30f, 6.5f, 30f, 30f), (-10f, -6.5f, 30f, 6.5f) }) {
            Quad(plain, u0, v0, u1, v1, GarageCeilY, -up, ceilCol, 1f / 6f);
            Quad(slab, u0, v0, u1, v1, GaragePlazaY, up, slabCol, 1f / 6f);
        }
        // ceiling beams and lamp strips
        var beamCol = new Color32(104, 106, 110, 255);
        Box(plain, 0, 0, GarageCeilY - 0.45f, GarageCeilY, 0.6f, 60f, beamCol);
        Box(plain, 20, 0, GarageCeilY - 0.45f, GarageCeilY, 0.6f, 60f, beamCol);
        Box(plain, -20, -18.25f, GarageCeilY - 0.45f, GarageCeilY, 0.6f, 23.5f, beamCol);
        Box(plain, -20, 18.25f, GarageCeilY - 0.45f, GarageCeilY, 0.6f, 23.5f, beamCol);
        foreach (float v in new[] { -22f, -15f, 15f, 22f })
            foreach (var (u0, u1) in new[] { (-26f, -14f), (-10f, 2f), (6f, 18f), (22f, 28f) })
                Quad(lamps, u0, v - 0.6f, u1, v + 0.6f, GarageCeilY - 0.06f, -up, white, 1f);
        // core (lift/stair lobby, lit west face) and columns with yellow bases
        Box(plain, GarageCore.x, GarageCore.y, GarageFloorY, GarageCeilY, GarageCore.z * 2, GarageCore.w * 2, new Color32(116, 118, 122, 255));
        WallU(lamps, -7.03f, -3f, 3f, GarageFloorY + 0.2f, GarageFloorY + 2.6f, -Dir(GU), white);
        WallU(plain, -7.06f, -1f, 1f, GarageFloorY, GarageFloorY + 2.2f, -Dir(GU), new Color32(40, 42, 46, 255));
        foreach (var c in GarageColumns) {
            Box(plain, c.x, c.y, GarageFloorY, GarageCeilY, 0.8f, 0.8f, new Color32(150, 152, 154, 255));
            Box(plain, c.x, c.y, GarageFloorY, GarageFloorY + 0.9f, 0.92f, 0.92f, new Color32(204, 164, 34, 255));
        }
        // parking bays round the walls (lines only) and a dashed centre lane to the east bays
        float ly = GarageFloorY + 0.03f;
        for (float v = -26f; v <= 26f; v += 2.6f) Quad(linesW, 24.5f, v - 0.06f, 29.6f, v + 0.06f, ly, up, white, 1f);
        for (float u = -26f; u <= 26f; u += 2.6f) {
            Quad(linesW, u - 0.06f, 24.5f, u + 0.06f, 29.6f, ly, up, white, 1f);
            Quad(linesW, u - 0.06f, -29.6f, u + 0.06f, -24.5f, ly, up, white, 1f);
        }
        for (float v = -26f; v <= -10f; v += 2.6f) Quad(linesW, -29.6f, v - 0.06f, -24.5f, v + 0.06f, ly, up, white, 1f);
        for (float v = 10f; v <= 26f; v += 2.6f) Quad(linesW, -29.6f, v - 0.06f, -24.5f, v + 0.06f, ly, up, white, 1f);
        for (float u = -6f; u < 22f; u += 4f) Quad(linesY, u, -0.09f, u + 2.4f, 0.09f, ly, up, white, 1f);
        // portal sign over the trench mouth, facing Garden Road
        foreach (var sd in new[] { -1f, 1f }) Box(plain, -54, sd * 7.3f, -15.7f, -12.3f, 0.35f, 0.35f, new Color32(72, 92, 112, 255));
        Box(sign, -54, 0, -13.7f, -12.3f, 0.3f, 15.6f, white);
        var label = new GameObject("GarageSign").AddComponent<TextMesh>();
        label.transform.SetParent(transform, false);
        label.transform.localPosition = GarageP(-54.3f, 0, -13f);
        label.transform.localRotation = Quaternion.LookRotation(-Dir(GU), up);
        label.text = "P 停车场 PARKING"; label.anchor = TextAnchor.MiddleCenter; label.alignment = TextAlignment.Center;
        label.characterSize = 0.11f; label.fontSize = 64; label.color = Color.white;
        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (font != null) { label.font = font; label.GetComponent<MeshRenderer>().sharedMaterial = font.material; }

        void EmitKit(MeshKit k, string name, Material mat, bool receive) {
            var mesh = k.Build(name);
            var go = MeshKit.Object(name, mesh, mat, transform);
            var r = go.GetComponent<MeshRenderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = receive;
            mesh.UploadMeshData(true);
        }
        EmitKit(plain, "Garage", Urp.Tunnel(null, 0.3f), false);
        EmitKit(tiles, "GarageWalls", Urp.Tunnel(Resources.Load<Texture2D>("PeakRoad/textures/tunnel_tiles"), 0.55f), false);
        EmitKit(slab, "GaragePlaza", MeshKit.Lit(new Color(0.66f, 0.65f, 0.62f), 0f, 0.25f), true);
        EmitKit(linesW, "GarageLines", MeshKit.Glow(new Color(0.72f, 0.75f, 0.78f)), false);
        EmitKit(linesY, "GarageDashes", MeshKit.Glow(new Color(0.85f, 0.66f, 0.16f)), false);
        EmitKit(lamps, "GarageLamps", MeshKit.Glow(new Color(1.5f, 1.38f, 1.1f)), false);
        EmitKit(sign, "GaragePortal", MeshKit.Glow(new Color(0.05f, 0.25f, 0.65f)), false);
        Debug.Log("CorridorWorld: BOC underground garage built (60 x 60, ramp from Garden Road)");
    }
}
