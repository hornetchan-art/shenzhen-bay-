using System.Collections.Generic;
using UnityEngine;

// Traffic-light cycle (lan 2026-12-30: 随机黄灯闪烁5秒 红灯10秒 车会停):
// every signal pole runs the same 30 s cycle - green 15 s, flashing
// yellow 5 s, red 10 s - with a random per-pole phase offset, so poles
// are not in sync. The lamp shader (PeakRoad/TrafficLamp) computes the
// same state from _Time.y + the phase baked into uv1, and traffic cars
// query this registry for the stop line ahead of them. Keep the cycle
// constants in sync with TrafficLamp.shader.
public static class TrafficSignals {
    public const float Cycle = 30f, GreenT = 15f, YellowT = 5f, RedT = 10f;
    // state: 0 green, 1 flashing yellow, 2 red
    public static int State(float phase, float time) {
        float t = Mathf.Repeat(time + phase, Cycle);
        return t < GreenT ? 0 : t < GreenT + YellowT ? 1 : 2;
    }
    public static float PhaseFor(Vector3 p) {
        // deterministic hash -> 0..Cycle, same pole same phase every run
        float h = Mathf.Sin(p.x * 12.9898f + p.z * 78.233f) * 43758.5453f;
        return (h - Mathf.Floor(h)) * Cycle;
    }

    struct Sig { public Vector3 pos; public Vector2 dir; public float phase; }
    static readonly Dictionary<Vector2Int, List<Sig>> grid = new Dictionary<Vector2Int, List<Sig>>();
    const float Cell = 64f;
    public static int Count { get; private set; }

    public static void Clear() { grid.Clear(); Count = 0; }
    public static void Register(Vector3 pos, Vector3 dir, float phase) {
        var cell = new Vector2Int(Mathf.FloorToInt(pos.x / Cell), Mathf.FloorToInt(pos.z / Cell));
        if (!grid.TryGetValue(cell, out var list)) grid[cell] = list = new List<Sig>();
        var d = new Vector2(dir.x, dir.z);
        list.Add(new Sig { pos = pos, dir = d.sqrMagnitude > 1e-6f ? d.normalized : Vector2.up, phase = phase });
        Count++;
    }

    // Nearest stop line ahead of a traffic car: gap in metres from the
    // car's nose to the stop line (1.5 m before the pole line), and the
    // lamp state there. Returns false on green / no signal in range.
    // The pole stands beside the carriageway (arm over the road), so the
    // lateral window is the road width plus the kerb offset; direction
    // must match the signal's approach direction (lamps face -along, so
    // traffic travels +along toward the pole).
    public static bool StopAhead(Vector3 pos, Vector2 fwd, float halfLen, float look,
                                 float time, out float gap, out int state) {
        gap = float.MaxValue; state = 0;
        int cx = Mathf.FloorToInt(pos.x / Cell), cz = Mathf.FloorToInt(pos.z / Cell);
        int span = Mathf.CeilToInt(look / Cell);
        for (int ix = cx - span; ix <= cx + span; ix++)
        for (int iz = cz - span; iz <= cz + span; iz++) {
            if (!grid.TryGetValue(new Vector2Int(ix, iz), out var list)) continue;
            foreach (var s in list) {
                if (Mathf.Abs(s.pos.y - pos.y) > 3.5f) continue;
                if (Vector2.Dot(s.dir, fwd) < 0.7f) continue;   // other approach / cross road
                var rel = new Vector2(s.pos.x - pos.x, s.pos.z - pos.z);
                float along = Vector2.Dot(rel, fwd);
                if (along < halfLen + 0.5f || along > look + halfLen) continue;   // passed it / too far
                float side = Mathf.Abs(rel.x * fwd.y - rel.y * fwd.x);
                if (side > 11f) continue;   // pole beside this carriageway, not a parallel road
                int st = State(s.phase, time);
                if (st == 0) continue;
                float g = along - halfLen - 1.5f;
                if (g < gap) { gap = g; state = st; }
            }
        }
        return gap < float.MaxValue;
    }
}
