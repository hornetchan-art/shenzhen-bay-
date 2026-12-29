using System.Collections.Generic;
using UnityEngine;

// Street props (lan 2026-12-29: 车站 栏杆 红绿灯好像不怎么深港): bus stops,
// pedestrian railings and traffic lights in Shenzhen / Hong Kong styles,
// scattered along ordinary ground roads of the merged world. Style follows
// CorridorWorld.InShenzhen: Shenzhen = green/white bus shelter with glass
// back and blue sign pole, black traffic-light housing with countdown box,
// green-and-white railing; Hong Kong = yellow bus-stop pole with red band,
// grey signal pole with pedestrian box and push button, dark-green railing.
// Everything is merged into vertex-coloured kits per 512 m cell (one lit
// draw + a few glow draws per cell), placed clear of the carriageway.
public partial class PeakRoadGame {
    public int StreetPropCount { get; private set; }

    void BuildStreetProps() {
        if (world == null || worldRoot == null) return;
        var lit = new Dictionary<Vector2Int, MeshKit>();
        var glow = new Dictionary<(Vector2Int, int), MeshKit>();
        var glowColors = new[] {
            new Color(1.6f, 0.15f, 0.08f),   // red lamp
            new Color(1.6f, 0.85f, 0.1f),    // amber lamp
            new Color(0.15f, 1.5f, 0.35f),   // green lamp
            new Color(1.5f, 1.15f, 0.65f),   // warm sign / shelter light
        };
        MeshKit Lit(Vector3 p) {
            var cell = new Vector2Int(Mathf.FloorToInt(p.x / 512f), Mathf.FloorToInt(p.z / 512f));
            if (!lit.TryGetValue(cell, out var k)) lit[cell] = k = new MeshKit();
            return k;
        }
        MeshKit Glow(Vector3 p, int c) {
            var cell = new Vector2Int(Mathf.FloorToInt(p.x / 512f), Mathf.FloorToInt(p.z / 512f));
            if (!glow.TryGetValue((cell, c), out var k)) glow[(cell, c)] = k = new MeshKit();
            return k;
        }

        var rnd = new System.Random(20261229);
        int bus = 0, sig = 0, rail = 0;
        for (int ri = 0; ri < world.Roads.Count; ri++) {
            var r = world.Roads[ri];
            if (r.cls < 2 || r.cls > 4 || r.pts == null || r.pts.Length < 2) continue;
            if ((r.flags & (CorridorWorld.BridgeFlag | CorridorWorld.TunnelFlag |
                            CorridorWorld.LinkFlag | CorridorWorld.PeakRoadFlag |
                            CorridorWorld.ExpresswayFlag)) != 0) continue;
            float busNext = 120f + (float)rnd.NextDouble() * 500f;
            float sigNext = 80f + (float)rnd.NextDouble() * 420f;
            float railNext = 30f + (float)rnd.NextDouble() * 90f;
            float run = 0f;
            for (int i = 0; i + 1 < r.pts.Length; i++) {
                var a = r.pts[i]; var b = r.pts[i + 1];
                float len = Vector3.Distance(a, b);
                if (len < 0.5f) continue;
                var dir3 = (b - a) / len; dir3.y = 0f;
                if (dir3.sqrMagnitude < 0.5f) { run += len; continue; }
                dir3.Normalize();
                var right3 = new Vector3(dir3.z, 0f, -dir3.x);   // road right (x east, z north)
                void Place(float at, float spacing, System.Action<Vector3, Vector3, Vector3, bool> build) {
                    float t = at / len;
                    var c = Vector3.Lerp(a, b, t);
                    float half = r.halfs != null && i + 1 < r.halfs.Length
                        ? Mathf.Lerp(r.halfs[i], r.halfs[i + 1], t) : r.width / 2f;
                    float side = rnd.NextDouble() < 0.5 ? -1f : 1f;
                    var toRoad = -right3 * side;
                    var basePos = c + right3 * side * (half + r.sidewalk * 0.55f + 0.7f);
                    var p2 = new Vector2(basePos.x, basePos.z);
                    if (!world.InBounds(p2) || world.IsWater(p2) || world.IsPhoto(p2)) return;
                    if (world.NearBuilding(p2, 1.2f) || world.InGarageArea(p2, 1f)) return;
                    basePos.y = world.Ground(p2);
                    if (Mathf.Abs(basePos.y - c.y) > 2.5f) return;   // not on a bank / cutting wall
                    build(basePos, dir3, toRoad, CorridorWorld.InShenzhen(basePos));
                    StreetPropCount++;
                }
                while (busNext < run + len) {
                    Place(busNext - run, 700f, (p, d, tr, sz) => BusStop(Lit, Glow, p, d, tr, sz));
                    bus++; busNext += 620f + (float)rnd.NextDouble() * 260f;
                }
                if (r.cls <= 3) while (sigNext < run + len) {
                    Place(sigNext - run, 550f, (p, d, tr, sz) => TrafficLight(Lit, Glow, p, d, tr, sz));
                    sig++; sigNext += 480f + (float)rnd.NextDouble() * 240f;
                }
                while (railNext < run + len) {
                    Place(railNext - run, 120f, (p, d, tr, sz) => Railing(Lit, p, d, tr, sz));
                    rail++; railNext += 110f + (float)rnd.NextDouble() * 70f;
                }
                run += len;
            }
        }

        var holder = new GameObject("StreetProps");
        holder.transform.SetParent(worldRoot, false);
        var litMat = new Material(Shader.Find("ShenzhenBay/FacadeVertexColor")) { mainTexture = Texture2D.whiteTexture };
        foreach (var kv in lit) {
            var go = MeshKit.Object("StreetProps " + kv.Key, kv.Value.Build("street props"), litMat, holder.transform);
            go.GetComponent<MeshRenderer>().receiveShadows = true;
            Urp.NoReflect(go);
        }
        foreach (var kv in glow) {
            var go = MeshKit.Object("StreetGlow " + kv.Key.Item1, kv.Value.Build("street glow"),
                MeshKit.Glow(glowColors[kv.Key.Item2]), holder.transform);
            Urp.NoReflect(go);
        }
        Debug.Log($"StreetProps: {bus} bus stops, {sig} traffic lights, {rail} railing runs, {lit.Count} cells");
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
                 Vector3 o, Vector3 along, Vector3 toRoad, bool sz) {
        var k = lit(o);
        if (sz) {
            // Shenzhen: green/white shelter, glass back, bench, blue sign pole
            PBox(k, o, along, toRoad, 0f, 2.55f, 0f, 6.4f, 0.14f, 1.7f, CSzGreen);          // roof
            PBox(k, o, along, toRoad, 0f, 2.42f, 0.8f, 6.4f, 0.22f, 0.08f, CWhite);        // fascia
            GBox(glow(o, 3), o, along, toRoad, 0f, 2.42f, 0.85f, 5.6f, 0.1f, 0.03f);       // lit name strip
            foreach (float px in new[] { -3f, 3f })
                PBox(k, o, along, toRoad, px, 1.25f, -0.7f, 0.14f, 2.5f, 0.14f, CGrey);    // posts
            PBox(k, o, along, toRoad, 0f, 1.25f, -0.72f, 6.0f, 1.7f, 0.05f, CGlass);       // glass back
            PBox(k, o, along, toRoad, 0f, 0.5f, -0.35f, 5.4f, 0.08f, 0.45f, CGrey);        // bench
            PBox(k, o, along, toRoad, 3.9f, 1.6f, 0.3f, 0.1f, 3.2f, 0.1f, CBlue);          // sign pole
            PBox(k, o, along, toRoad, 3.9f, 2.9f, 0.3f, 0.9f, 0.7f, 0.06f, CBlue);         // sign board
            PBox(k, o, along, toRoad, 3.9f, 2.9f, 0.34f, 0.74f, 0.5f, 0.02f, CWhite);
        } else {
            // Hong Kong: yellow pole, round sign with red band, queue rail, small shelter
            PBox(k, o, along, toRoad, 0f, 1.7f, 0.2f, 0.09f, 3.4f, 0.09f, CYellow);        // pole
            PBox(k, o, along, toRoad, 0f, 3.25f, 0.2f, 0.78f, 0.78f, 0.05f, CYellow);      // sign disc (box)
            PBox(k, o, along, toRoad, 0f, 3.25f, 0.24f, 0.78f, 0.24f, 0.02f, CRed);        // red band
            PBox(k, o, along, toRoad, 0f, 2.55f, 0.2f, 0.6f, 0.5f, 0.04f, CWhite);         // route plate
            PBox(k, o, along, toRoad, 2.6f, 2.5f, -0.3f, 4.6f, 0.12f, 1.4f, CHkGreen);     // shelter roof
            foreach (float px in new[] { 0.5f, 4.7f })
                PBox(k, o, along, toRoad, px, 1.25f, -0.85f, 0.12f, 2.5f, 0.12f, CGrey);
            PBox(k, o, along, toRoad, 2.6f, 0.5f, -0.5f, 4.2f, 0.08f, 0.4f, CGrey);        // bench
            for (int i = 0; i < 5; i++)                                                     // queue rail
                PBox(k, o, along, toRoad, -2.4f + i * 1.1f, 0.45f, 0.75f, 0.06f, 0.9f, 0.06f, CHkGreen);
            PBox(k, o, along, toRoad, -0.2f, 0.88f, 0.75f, 4.6f, 0.06f, 0.06f, CHkGreen);
        }
    }

    void TrafficLight(System.Func<Vector3, MeshKit> lit, System.Func<Vector3, int, MeshKit> glow,
                      Vector3 o, Vector3 along, Vector3 toRoad, bool sz) {
        var k = lit(o);
        var housing = sz ? CDark : new Color32(70, 76, 80, 255);
        PBox(k, o, along, toRoad, 0f, 2.9f, 0f, 0.16f, 5.8f, 0.16f, housing);              // pole
        PBox(k, o, along, toRoad, 0f, 5.55f, 1.5f, 0.12f, 0.12f, 3.0f, housing);           // arm over road
        PBox(k, o, along, toRoad, 0f, 4.85f, 2.9f, 0.42f, 1.25f, 0.3f, housing);           // head
        for (int i = 0; i < 3; i++) {                                                       // lamps face back along -along? face traffic: -x
            float y = 5.28f - i * 0.42f;
            GBox(glow(o, i), o, along, toRoad, -0.22f, y, 2.9f, 0.03f, 0.3f, 0.3f);
            PBox(k, o, along, toRoad, -0.26f, y + 0.18f, 2.9f, 0.22f, 0.04f, 0.36f, housing); // visor
        }
        if (sz) {
            PBox(k, o, along, toRoad, 0f, 4.0f, 2.9f, 0.5f, 0.42f, 0.28f, CDark);          // countdown box
            GBox(glow(o, 0), o, along, toRoad, -0.26f, 4.0f, 2.9f, 0.03f, 0.3f, 0.34f);
            PBox(k, o, along, toRoad, 0f, 2.6f, 0.25f, 0.34f, 0.8f, 0.14f, CDark);         // ped signal
            GBox(glow(o, 2), o, along, toRoad, 0f, 2.45f, 0.33f, 0.24f, 0.24f, 0.03f);
        } else {
            PBox(k, o, along, toRoad, 0f, 2.7f, 0.22f, 0.36f, 0.62f, 0.16f, CYellow);      // ped box
            GBox(glow(o, 0), o, along, toRoad, 0f, 2.86f, 0.31f, 0.24f, 0.2f, 0.03f);
            PBox(k, o, along, toRoad, 0f, 1.35f, 0.18f, 0.22f, 0.34f, 0.12f, CYellow);     // push button
            PBox(k, o, along, toRoad, 0f, 0.5f, 0f, 0.5f, 1.0f, 0.4f, CGrey);              // controller cabinet
        }
    }

    void Railing(System.Func<Vector3, MeshKit> lit, Vector3 o, Vector3 along, Vector3 toRoad, bool sz) {
        var k = lit(o);
        var main = sz ? CSzGreen : CHkGreen;
        const float len = 15f;
        PBox(k, o, along, toRoad, 0f, 1.02f, 0f, len, 0.09f, 0.09f, main);                 // top rail
        PBox(k, o, along, toRoad, 0f, 0.55f, 0f, len, 0.06f, 0.06f, sz ? CWhite : main);   // mid rail
        for (int i = 0; i <= 10; i++) {
            float x = -len / 2f + i * (len / 10f);
            PBox(k, o, along, toRoad, x, 0.5f, 0f, 0.07f, 1.0f, 0.07f, main);              // posts
            if (sz && i % 2 == 0)
                PBox(k, o, along, toRoad, x, 1.02f, 0.06f, 0.16f, 0.1f, 0.03f, CRed);      // reflector
        }
        if (!sz) PBox(k, o, along, toRoad, 0f, 0.12f, 0f, len, 0.24f, 0.05f, CGrey);       // HK kick plate
    }
}
