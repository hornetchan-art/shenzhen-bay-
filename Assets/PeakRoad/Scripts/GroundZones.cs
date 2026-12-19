using System;
using System.Collections.Generic;
using UnityEngine;

// Ground by zone in lan's Shenzhen frame (x east, z north), classified from the real
// map (OSM footprints/roads + coastline, satellite used as reference only, never as a
// texture - lan, 2026-12-19): the sea in front of Chunsun (south of the Houhai coast)
// is water, the ground under and around buildings is stone paving, and the golf course
// beside Shahe West Road (Sand River Golf Club, east of the road) is manicured grass
// with trees. Everything else keeps the procedural TerrainBlend ground. The zones are
// thin overlays following the ground height, so both the Shenzhen map (DEM ground) and
// the merged corridor map (baked surface) get the same treatment.
public static class GroundZones {
    // Sand River Golf Club: east of Shahe West Road (x ~2500-2850), south of Baishi
    // Road, north of Binhai Avenue; the building-free green block in game_data
    public static readonly Rect Golf = Rect.MinMaxRect(2950f, -50f, 4050f, 2050f);

    public static bool IsGolf(Vector2 p) => Golf.Contains(p);

    // coastline south of Houhai: Chunsun (680,-798) faces the bay, the shore runs
    // east past Shenzhen Bay Park; west of the Shekou peninsula and in Qianhai Bay
    // the water is on the other sides
    // the real Shenzhen Bay shoreline is one long concave arc: south of Chunsun/
    // Houhai it runs east almost straight, then curves north-east past Shenzhen
    // Bay Park. Quadratic Bezier (400,-1280) -> control (2200,-1250) -> (5143,-560),
    // not two straight segments.
    static float CoastY(float x) {
        float t = Mathf.Clamp01((x - 400f) / 4743f), u = 1f - t;
        return u * u * -1280f + 2f * u * t * -1250f + t * t * -560f;
    }
    public static bool IsSea(Vector2 p) {
        // Shenzhen Bay south of the Houhai coast, in front of Chunsun; the west
        // bays keep the existing sea plane / corridor sea (land and water mix there)
        return p.x > 400f && p.y < CoastY(p.x);
    }

    // parent: the Shenzhen frame (corridor) or the scene root (Shenzhen map);
    // height(x,z): ground height in that frame; open: road/building tests in lan's frame
    public static void Build(Transform parent, CityBuilder city, Func<float, float, float> height, OpenRoads open, float groundLift = 0f) {
        if (city == null || city.data == null) return;
        open ??= new OpenRoads(city);
        int pads = BuildPaving(parent, city, height, groundLift);
        int golf = BuildGolf(parent, height, open, groundLift);
        int sea = BuildWaterfront(parent, height, open, groundLift);
        Debug.Log($"GroundZones: {pads} stone-paving pads under buildings, {golf} golf-course grass quads, {sea} waterfront promenade quads in front of Chunsun/coast (sea itself is the real sea plane, no overlay)");
    }

    // stone paving under and around every building: the footprint dilated by ~6 m,
    // chunked 1 km like the buildings; skipped on the golf course and in the sea
    static int BuildPaving(Transform parent, CityBuilder city, Func<float, float, float> height, float lift) {
        var kits = new Dictionary<Vector2Int, MeshKit>();
        int n = 0;
        foreach (var b in city.data.buildings) {
            if (b.p == null || b.p.Count < 6) continue;
            var pts = new List<Vector2>();
            for (int i = 0; i + 1 < b.p.Count; i += 2) {
                var q = new Vector2(b.p[i], b.p[i + 1]);
                if (pts.Count == 0 || (q - pts[pts.Count - 1]).sqrMagnitude > 1e-4f) pts.Add(q);
            }
            if (pts.Count > 1 && (pts[0] - pts[pts.Count - 1]).sqrMagnitude < 1e-4f) pts.RemoveAt(pts.Count - 1);
            if (pts.Count < 3) continue;
            var centre = Vector2.zero; foreach (var q in pts) centre += q; centre /= pts.Count;
            if (IsGolf(centre) || IsSea(centre)) continue;
            float g = float.MaxValue;
            var pad = new List<Vector2>(pts.Count);
            foreach (var q in pts) {
                var d = q - centre;
                pad.Add(q + (d.sqrMagnitude > 1e-4f ? d.normalized * 6f : Vector2.zero));
                g = Mathf.Min(g, height(q.x, q.y));
            }
            var key = new Vector2Int(Mathf.FloorToInt(centre.x / 1024f), Mathf.FloorToInt(centre.y / 1024f));
            if (!kits.TryGetValue(key, out var k)) kits[key] = k = new MeshKit();
            k.Roof(pad, g + lift + 0.12f);
            n++;
        }
        var mat = Urp.PbrSurface("paving", new Color(0.84f, 0.86f, 0.88f), 4.5f, 0.05f, 0.5f, 1f, false);
        foreach (var kv in kits) {
            if (kv.Value.VertexCount == 0) continue;
            var mesh = kv.Value.Build("stone paving");
            var go = MeshKit.Object($"StonePaving {kv.Key.x},{kv.Key.y}", mesh, mat, parent);
            go.GetComponent<MeshRenderer>().receiveShadows = true;
            go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mesh.UploadMeshData(true);
        }
        return n;
    }

    // manicured golf grass: 25 m grid over the course, mowing stripes in the vertex
    // tint, kept off roads and buildings
    static int BuildGolf(Transform parent, Func<float, float, float> height, OpenRoads open, float lift) {
        var mk = new MeshKit();
        const float step = 25f;
        int quads = 0;
        for (float x = Golf.xMin; x < Golf.xMax; x += step)
            for (float z = Golf.yMin; z < Golf.yMax; z += step) {
                var c = new Vector2(x + step / 2, z + step / 2);
                if (open.OnRoad(c) || open.InBuilding(c, 18f) || IsSea(c)) continue;
                if (open.OnRoad(new Vector2(x, z)) || open.OnRoad(new Vector2(x + step, z + step))) continue;
                bool light = Mathf.FloorToInt((x + z) / 36f) % 2 == 0;   // mowing stripes
                var col = light ? new Color32(190, 255, 190, 0) : new Color32(130, 220, 140, 0);
                int a = mk.Vertex(new Vector3(x, height(x, z) + lift + 0.16f, z), Vector2.zero, col);
                int b = mk.Vertex(new Vector3(x + step, height(x + step, z) + lift + 0.16f, z), Vector2.zero, col);
                int cc = mk.Vertex(new Vector3(x, height(x, z + step) + lift + 0.16f, z + step), Vector2.zero, col);
                int d = mk.Vertex(new Vector3(x + step, height(x + step, z + step) + lift + 0.16f, z + step), Vector2.zero, col);
                mk.Quad(a, cc, b, d);   // Cross(north, east) = up
                quads++;
            }
        var mat = Urp.Terrain();
        var grass = Resources.Load<Texture2D>("PeakRoad/textures/ground_grass");
        mat.SetTexture("_Ground", grass); mat.SetTexture("_Ground2", grass);
        mat.SetFloat("_Scale", 9f); mat.name = "golf grass";
        var mesh = mk.Build("golf grass");
        var go = MeshKit.Object("GolfCourse", mesh, mat, parent);
        go.GetComponent<MeshRenderer>().receiveShadows = true;
        go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mesh.UploadMeshData(true);
        return quads;
    }

    // Chunsun waterfront (Shenzhen Bay Park side): no sea overlay - the sea is the
    // real water plane. Landward of the curved shore: seawall edge, stone promenade,
    // then a grass band with trees, following the arc in front of Chunsun eastward.
    static int BuildWaterfront(Transform parent, Func<float, float, float> height, OpenRoads open, float lift) {
        var stone = new MeshKit(); var grass = new MeshKit();
        const float step = 12.5f;
        int quads = 0;
        for (float x = 400f; x < 4200f; x += step) {
            float coast = CoastY(x + step / 2);
            for (float d = 0f; d < 84f; d += step) {
                float z = coast + d;
                var c = new Vector2(x + step / 2, z + step / 2);
                if (open.OnRoad(c) || open.InBuilding(c, 4f)) continue;
                var mk = d < 42f ? stone : grass;   // promenade stone, then grass
                float y0 = Mathf.Max(height(x, z), 0.8f) + lift + 0.18f;
                float y1 = Mathf.Max(height(x + step, z + step), 0.8f) + lift + 0.18f;
                var col = d < 42f ? new Color32(255, 255, 255, 0)
                        : ((int)(x / 36f) % 2 == 0 ? new Color32(185, 250, 185, 0) : new Color32(140, 225, 145, 0));
                int a = mk.Vertex(new Vector3(x, y0, z), Vector2.zero, col);
                int b = mk.Vertex(new Vector3(x + step, y0, z), Vector2.zero, col);
                int cc = mk.Vertex(new Vector3(x, y1, z + step), Vector2.zero, col);
                int dd = mk.Vertex(new Vector3(x + step, y1, z + step), Vector2.zero, col);
                mk.Quad(a, cc, b, dd);
                quads++;
            }
        }
        var stoneMesh = stone.Build("waterfront promenade");
        var go1 = MeshKit.Object("WaterfrontPromenade", stoneMesh,
            Urp.PbrSurface("paving", new Color(0.88f, 0.89f, 0.90f), 4.5f, 0.05f, 0.5f, 1f, false), parent);
        go1.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        stoneMesh.UploadMeshData(true);
        var gmat = Urp.Terrain();
        var gtex = Resources.Load<Texture2D>("PeakRoad/textures/ground_grass");
        gmat.SetTexture("_Ground", gtex); gmat.SetTexture("_Ground2", gtex);
        gmat.SetFloat("_Scale", 9f); gmat.name = "waterfront grass";
        var grassMesh = grass.Build("waterfront grass");
        var go2 = MeshKit.Object("WaterfrontGrass", grassMesh, gmat, parent);
        go2.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        grassMesh.UploadMeshData(true);
        return quads;
    }

    // palm-like shade trees along the promenade grass band, every ~36 m
    public static List<Vector2> WaterfrontTreeSpots(OpenRoads open) {
        var spots = new List<Vector2>();
        for (float x = 460f; x < 4100f; x += 36f) {
            var p = new Vector2(x, CoastY(x) + 58f);
            if (open != null && (open.OnRoad(p) || open.InBuilding(p, 6f))) continue;
            spots.Add(p);
        }
        return spots;
    }

    // tree spots on the golf course (lan's frame): jittered 48 m grid, off roads,
    // buildings and the fairway centre lines are not modelled - trees cluster in
    // roughs by keeping a deterministic ~55% of spots
    public static List<Vector2> GolfTreeSpots(OpenRoads open) {
        var spots = new List<Vector2>();
        var rnd = new System.Random(19);
        for (float x = Golf.xMin + 24f; x < Golf.xMax; x += 48f)
            for (float z = Golf.yMin + 24f; z < Golf.yMax; z += 48f) {
                var p = new Vector2(x + (float)(rnd.NextDouble() - 0.5) * 30f,
                                    z + (float)(rnd.NextDouble() - 0.5) * 30f);
                if (rnd.NextDouble() < 0.45) continue;
                if (open != null && (open.OnRoad(p) || open.InBuilding(p, 8f))) continue;
                if (IsSea(p)) continue;
                spots.Add(p);
            }
        return spots;
    }
}
