using System;
using System.Collections.Generic;
using UnityEngine;

// Track centreline (Peak Road from hk-race/track.json, Binhai Ave from OSM) and queries against it.
// Unity frame: x = east, y = up, z = north, metres from the track origin
// (22.2675 N, 114.1600 E on the WGS84 ellipsoid), same as the baked photomesh.
public class PeakTrack {
    [Serializable] class TrackJson { public float step; public List<float[]> points; }

    public readonly float RoadHalf;   // carriageway half width
    public readonly float Kerb;
    public float RailOff => RoadHalf + Kerb + 0.15f;
    public const float RoadLift = 0.12f;

    public readonly Vector3[] P;      // centreline points
    public readonly Vector3[] Tan;    // horizontal unit tangent
    public readonly Vector3[] Right;  // horizontal unit right vector
    public readonly float[] S;        // arc length
    public readonly float Step;
    public float Length => S[S.Length - 1];
    public int Count => P.Length;

    public struct Query { public int idx; public float s, d, y, grade; public Vector3 tan; }

    public PeakTrack(string json, float roadHalf = 3.8f, float kerb = 0.45f)
        : this(ParsePoints(json, out float step), step, roadHalf, kerb) { }

    // from points in Unity coordinates (e.g. a track moved into the corridor world); P is
    // the given array, so its heights can still be adjusted afterwards
    public PeakTrack(Vector3[] points, float step, float roadHalf, float kerb) {
        RoadHalf = roadHalf; Kerb = kerb; Step = step;
        int n = points.Length;
        P = points; Tan = new Vector3[n]; Right = new Vector3[n]; S = new float[n];
        for (int i = 1; i < n; i++) S[i] = S[i - 1] + Flat(P[i] - P[i - 1]).magnitude;
        for (int i = 0; i < n; i++) {
            var t = Flat(P[Mathf.Min(n - 1, i + 2)] - P[Mathf.Max(0, i - 2)]).normalized;
            Tan[i] = t; Right[i] = new Vector3(t.z, 0, -t.x);
        }
    }

    // JsonUtility can't read nested arrays, so parse the flat "points" array ([e, n, u]) by hand.
    public static Vector3[] ParsePoints(string json, out float step) {
        step = ParseFloatAfter(json, "\"step\":");
        int a = json.IndexOf("\"points\":", StringComparison.Ordinal);
        a = json.IndexOf('[', a) + 1;
        int b = json.LastIndexOf("]]", StringComparison.Ordinal);
        var nums = json.Substring(a, b - a).Replace("[", "").Replace("]", "").Split(',');
        int n = nums.Length / 3;
        var pts = new Vector3[n];
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        for (int i = 0; i < n; i++) {
            float e = float.Parse(nums[i * 3], ci), no = float.Parse(nums[i * 3 + 1], ci), u = float.Parse(nums[i * 3 + 2], ci);
            pts[i] = new Vector3(e, u, no);
        }
        return pts;
    }

    static float ParseFloatAfter(string s, string key) {
        int i = s.IndexOf(key, StringComparison.Ordinal) + key.Length, j = i;
        while (j < s.Length && "0123456789.-".IndexOf(s[j]) >= 0) j++;
        return float.Parse(s.Substring(i, j - i), System.Globalization.CultureInfo.InvariantCulture);
    }

    public static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);

    public Vector3 Edge(int i, float off, float dy = 0) =>
        new Vector3(P[i].x + Right[i].x * off, P[i].y + dy, P[i].z + Right[i].z * off);

    public int IndexAt(float s) => Mathf.Clamp(Mathf.RoundToInt(s / Step), 0, Count - 1);

    // Nearest point on the centreline, searching around a hint index.
    public Query Find(float x, float z, int hint, int window = 25) {
        int lo = Mathf.Max(0, hint - window), hi = Mathf.Min(Count - 2, hint + window);
        int bi = lo; float bt = 0, bdd = float.MaxValue, bpx = 0, bpz = 0;
        for (int i = lo; i <= hi; i++) {
            Vector3 a = P[i], b = P[i + 1];
            float ex = b.x - a.x, ez = b.z - a.z, L2 = ex * ex + ez * ez;
            float t = Mathf.Clamp01(((x - a.x) * ex + (z - a.z) * ez) / Mathf.Max(1e-6f, L2));
            float px = a.x + ex * t, pz = a.z + ez * t, dd = (x - px) * (x - px) + (z - pz) * (z - pz);
            if (dd < bdd) { bdd = dd; bi = i; bt = t; bpx = px; bpz = pz; }
        }
        var r = Vector3.Lerp(Right[bi], Right[bi + 1], bt).normalized;
        return new Query {
            idx = bi,
            s = S[bi] + (S[bi + 1] - S[bi]) * bt,
            d = (x - bpx) * r.x + (z - bpz) * r.z,
            y = Mathf.Lerp(P[bi].y, P[bi + 1].y, bt),
            grade = (P[bi + 1].y - P[bi].y) / Mathf.Max(0.01f, S[bi + 1] - S[bi]),
            tan = Vector3.Lerp(Tan[bi], Tan[bi + 1], bt).normalized,
        };
    }
}
