using System;
using System.Collections.Generic;
using UnityEngine;

// Plan footprints of the baked road signs, read before the street trees, the forest and the street
// lamps are placed, so that none of them stands inside a sign: a trunk or pole whose point lies
// within a structure leg's disc + Clear, or inside a panel's plan rectangle (width x 0.06 m) grown
// by Clear, is not placed. Reads Corridor/signs (SGN1) and the legs of Corridor/sign_models (SGM1)
// only: no meshes, textures, materials or objects (RoadSigns.Load reads both files again).
// World data frame (as CorridorWorld.Roads), 32 m grid cells.
public class SignFootprints {
    public const float Clear = 0.5f;
    const float Cell = 32f, PanelHalfThick = 0.03f;

    readonly List<Vector3> discs = new List<Vector3>();                              // x, z, radius + Clear
    readonly List<(Vector2 c, Vector2 along, float hw, float hd)> rects = new List<(Vector2, Vector2, float, float)>();
    readonly Dictionary<long, List<int>> grid = new Dictionary<long, List<int>>();   // >= 0 disc, < 0 rect ~i
    public int Signs { get; private set; }

    static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

    void Insert(int id, Vector2 c, float reach) {
        int x0 = Mathf.FloorToInt((c.x - reach) / Cell), x1 = Mathf.FloorToInt((c.x + reach) / Cell);
        int z0 = Mathf.FloorToInt((c.y - reach) / Cell), z1 = Mathf.FloorToInt((c.y + reach) / Cell);
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++) {
                if (!grid.TryGetValue(Key(x, z), out var l)) grid[Key(x, z)] = l = new List<int>();
                l.Add(id);
            }
    }

    // null when there is no sign data
    public static SignFootprints Load() {
        var ma = Resources.Load<TextAsset>("Corridor/sign_models");
        var sa = Resources.Load<TextAsset>("Corridor/signs");
        if (ma == null || sa == null) return null;
        var mb = CorridorWorld.Gunzip(ma.bytes); Resources.UnloadAsset(ma);
        var b = CorridorWorld.Gunzip(sa.bytes); Resources.UnloadAsset(sa);
        if (mb.Length < 8 || mb[0] != 'S' || mb[1] != 'G' || mb[2] != 'M' || mb[3] != '1') return null;
        if (b.Length < 12 || b[0] != 'S' || b[1] != 'G' || b[2] != 'N' || b[3] != '1') return null;

        // SGM1: per model only its legs (x, z, radius); the mesh arrays are skipped
        int nm = BitConverter.ToInt32(mb, 4), o = 8;
        var legs = new Vector3[nm][];
        for (int i = 0; i < nm; i++) {
            o += 1 + mb[o];
            int nLegs = mb[o + 1]; o += 4 + 20;
            legs[i] = new Vector3[nLegs];
            for (int k = 0; k < nLegs; k++, o += 12)
                legs[i][k] = new Vector3(BitConverter.ToSingle(mb, o), BitConverter.ToSingle(mb, o + 4), BitConverter.ToSingle(mb, o + 8));
            int nv = BitConverter.ToInt32(mb, o), ni = BitConverter.ToInt32(mb, o + 4);
            o += 8 + 24 * nv + 4 * ni;
        }

        var f = new SignFootprints();
        int n = BitConverter.ToInt32(b, 4), nPages = BitConverter.ToUInt16(b, 8), flags = BitConverter.ToUInt16(b, 10);
        o = 12;
        for (int k = 0; k < nPages; k++) o += 1 + b[o] + ((flags & 1) != 0 ? 8 : 0);
        for (int si = 0; si < n; si++) {
            int ns = b[o + 2], np = b[o + 3];
            o += 24;
            for (int k = 0; k < ns; k++, o += 20) {
                int model = b[o];
                if (model >= nm) continue;
                var p = new Vector2(BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 12));
                var rot = Quaternion.Euler(0f, BitConverter.ToSingle(b, o + 16) * Mathf.Rad2Deg, 0f);
                foreach (var leg in legs[model]) {
                    var d = rot * new Vector3(leg.x, 0f, leg.y);
                    var c = new Vector2(p.x + d.x, p.y + d.z);
                    float r = leg.z + Clear;
                    f.Insert(f.discs.Count, c, r);
                    f.discs.Add(new Vector3(c.x, c.y, r));
                }
            }
            for (int k = 0; k < np; k++, o += 44) {
                var c = new Vector2(BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 12));
                float yaw = BitConverter.ToSingle(b, o + 16), w = BitConverter.ToSingle(b, o + 20);
                var along = new Vector2(Mathf.Cos(yaw), -Mathf.Sin(yaw));      // across the face normal (RoadSigns.PanelSamples)
                float hw = w * 0.5f + Clear, hd = PanelHalfThick + Clear;
                f.Insert(~f.rects.Count, c, hw + hd);
                f.rects.Add((c, along, hw, hd));
            }
            f.Signs++;
        }
        return f;
    }

    // is p (world x, z) inside a sign's footprint?
    public bool Blocks(Vector2 p) {
        if (!grid.TryGetValue(Key(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell)), out var l)) return false;
        foreach (int id in l) {
            if (id >= 0) {
                var d = discs[id];
                if ((new Vector2(d.x, d.y) - p).sqrMagnitude < d.z * d.z) return true;
            } else {
                var r = rects[~id];
                var q = p - r.c;
                float u = Vector2.Dot(q, r.along), v = Vector2.Dot(q, new Vector2(-r.along.y, r.along.x));
                if (Mathf.Abs(u) < r.hw && Mathf.Abs(v) < r.hd) return true;
            }
        }
        return false;
    }
}
