using System;
using UnityEngine;

// Ground zones, kept deliberately simple after the overlay version read messy on
// device (lan, 2026-12-19): no paving/golf/waterfront overlay quads at all. The
// base ground carries the zone look through its textures + height tints, the sea
// is the real water plane, and the only added water is a lake in front of
// Chunsun (south of the tower, between Binhai Avenue and the shore) using the
// exact same water material as the sea.
public static class GroundZones {
    public static readonly Rect Golf = Rect.MinMaxRect(2950f, -50f, 4050f, 2050f);
    public static bool IsGolf(Vector2 p) => Golf.Contains(p);

    // Shenzhen Bay shoreline arc (classification only, no overlay geometry)
    static float CoastY(float x) {
        float t = Mathf.Clamp01((x - 400f) / 4743f), u = 1f - t;
        return u * u * -1280f + 2f * u * t * -1250f + t * t * -560f;
    }
    public static bool IsSea(Vector2 p) => p.x > 400f && p.y < CoastY(p.x);

    public static void Build(Transform parent, CityBuilder city, Func<float, float, float> height, OpenRoads open, float groundLift = 0f) {
        if (city == null || city.data == null) return;
        open ??= new OpenRoads(city);
        int lake = BuildChunsunLake(parent, open, groundLift);
        Debug.Log($"GroundZones: Chunsun front lake {lake} quads, sea/lake same water material, no overlays");
    }

    // elliptical lake in front of Chunsun (680,-798): centre (680,-1110),
    // radii 430 x 145 m, flat at sea level, same Urp.Water as the sea
    static int BuildChunsunLake(Transform parent, OpenRoads open, float lift) {
        var mk = new MeshKit();
        const float step = 25f, cx = 680f, cz = -1110f, rx = 430f, rz = 145f;
        float y = lift + 0.35f;
        int quads = 0;
        for (float x = cx - rx; x < cx + rx; x += step)
            for (float z = cz - rz; z < cz + rz; z += step) {
                var c = new Vector2(x + step / 2, z + step / 2);
                float e = (c.x - cx) * (c.x - cx) / (rx * rx) + (c.y - cz) * (c.y - cz) / (rz * rz);
                if (e > 1f || open.OnRoad(c) || open.InBuilding(c, 4f)) continue;
                int a = mk.Vertex(new Vector3(x, y, z));
                int b = mk.Vertex(new Vector3(x + step, y, z));
                int cc = mk.Vertex(new Vector3(x, y, z + step));
                int d = mk.Vertex(new Vector3(x + step, y, z + step));
                mk.Quad(a, cc, b, d);
                quads++;
            }
        var mesh = mk.Build("chunsun lake");
        var go = MeshKit.Object("ChunsunLake", mesh, Urp.Water(new Color(0.16f, 0.36f, 0.4f)), parent);
        go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mesh.UploadMeshData(true);
        return quads;
    }
}
