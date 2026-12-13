using System.Collections.Generic;
using UnityEngine;

// Binhai Ave checkpoint time trial + ambient traffic on real OSM roads.
// Checkpoints sit on/near the wide eastbound carriageway east of spawn
// (verified against game_data.json road points, none inside a building).
public class RaceManager : MonoBehaviour {
    static readonly Vector2[] Checkpoints = {
        new Vector2(600, -74), new Vector2(1150, -80),
        new Vector2(1770, -170), new Vector2(2300, -210),
        new Vector2(2920, -260),
    };
    const float CheckpointRadius = 70f;
    static readonly Vector3 SpawnPos = new Vector3(200, 1.2f, -68);
    static readonly Quaternion SpawnRot = Quaternion.Euler(0, 91, 0);

    Transform car;
    Rigidbody carRb;
    readonly List<GameObject> markers = new List<GameObject>();
    int next;                 // next checkpoint index
    float raceTime;
    bool started, finished;
    float best = -1f;

    void Start() {
        var go = GameObject.Find("PlayerCar");
        if (go == null) { enabled = false; return; }
        car = go.transform;
        carRb = go.GetComponent<Rigidbody>();
        best = PlayerPrefs.GetFloat("BinhaiBestTime", -1f);
        BuildMarkers();
        BuildTraffic();
        RefreshMarkers();
        Debug.Log($"Race: {Checkpoints.Length} checkpoints, best={(best > 0 ? best.ToString("F1") : "none")}");
    }

    void BuildMarkers() {
        for (int i = 0; i < Checkpoints.Length; i++) {
            var cp = Checkpoints[i];
            var cyl = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cyl.name = $"Checkpoint_{i + 1}";
            Destroy(cyl.GetComponent<Collider>());
            cyl.transform.position = new Vector3(cp.x, 25f, cp.y);
            cyl.transform.localScale = new Vector3(CheckpointRadius * 0.55f, 25f, CheckpointRadius * 0.55f);
            var m = new Material(Shader.Find("Standard"));
            m.SetFloat("_Mode", 3f); // transparent
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite", 0);
            m.DisableKeyword("_ALPHATEST_ON");
            m.EnableKeyword("_ALPHABLEND_ON");
            m.renderQueue = 3000;
            cyl.GetComponent<Renderer>().material = m;
            markers.Add(cyl);
        }
    }

    void RefreshMarkers() {
        for (int i = 0; i < markers.Count; i++) {
            var mat = markers[i].GetComponent<Renderer>().material;
            bool isNext = i == next && !finished;
            bool done = i < next || finished;
            mat.color = done ? new Color(0.2f, 1f, 0.4f, 0.05f)
                      : isNext ? new Color(0.1f, 0.9f, 1f, 0.28f)
                               : new Color(1f, 0.85f, 0.2f, 0.10f);
            markers[i].SetActive(!done);
        }
    }

    void Update() {
        if (car == null || finished) return;
        if (!started) {
            if (carRb != null && carRb.linearVelocity.magnitude > 2f) started = true;
            else return;
        }
        raceTime += Time.deltaTime;
        if (next >= Checkpoints.Length) return;
        var cp = Checkpoints[next];
        float dx = car.position.x - cp.x, dz = car.position.z - cp.y;
        if (dx * dx + dz * dz <= CheckpointRadius * CheckpointRadius) {
            next++;
            Debug.Log($"Race: checkpoint {next}/{Checkpoints.Length} at {raceTime:F1}s");
            if (next >= Checkpoints.Length) {
                finished = true;
                if (best < 0 || raceTime < best) {
                    best = raceTime;
                    PlayerPrefs.SetFloat("BinhaiBestTime", best);
                    PlayerPrefs.Save();
                }
                Debug.Log($"Race: FINISH {raceTime:F1}s best {best:F1}s");
            }
            RefreshMarkers();
        }
    }

    void Restart() {
        next = 0; raceTime = 0; started = false; finished = false;
        if (carRb != null) { carRb.linearVelocity = Vector3.zero; carRb.angularVelocity = Vector3.zero; }
        car.position = SpawnPos;
        car.rotation = SpawnRot;
        RefreshMarkers();
    }

    static string Fmt(float t) => $"{(int)t / 60:00}:{t % 60:00.0}";

    void OnGUI() {
        UiFont.Apply();
        float w = Screen.width;
        var big = new GUIStyle(GUI.skin.label) { fontSize = 34, alignment = TextAnchor.MiddleCenter };
        var mid = new GUIStyle(GUI.skin.label) { fontSize = 24, alignment = TextAnchor.MiddleCenter };
        string title = finished ? $"完赛 {Fmt(raceTime)}"
                     : !started ? "滨海大道计时赛 · 踩油门开始"
                                : $"⏱ {Fmt(raceTime)}   检查点 {next}/{Checkpoints.Length}";
        GUI.Label(new Rect(w / 2 - 320, 14, 640, 48), title, big);
        if (best > 0)
            GUI.Label(new Rect(w / 2 - 320, 62, 640, 36), $"最佳 {Fmt(best)}", mid);

        if (!finished && next < Checkpoints.Length && car != null) {
            var cp = Checkpoints[next];
            Vector3 to = new Vector3(cp.x, 0, cp.y) - car.position; to.y = 0;
            float dist = to.magnitude;
            float ang = Vector3.SignedAngle(car.forward, to.normalized, Vector3.up);
            GUI.Label(new Rect(w / 2 - 320, 100, 640, 36),
                      $"下一个检查点 {dist:F0} m", mid);
            // direction arrow, rotated around screen centre-top
            var arrow = new GUIStyle(GUI.skin.label) { fontSize = 54, alignment = TextAnchor.MiddleCenter };
            arrow.normal.textColor = new Color(0.1f, 0.9f, 1f);
            var pivot = new Vector2(w / 2, 168);
            Matrix4x4 old = GUI.matrix;
            GUIUtility.RotateAroundPivot(ang, pivot);
            GUI.Label(new Rect(pivot.x - 40, pivot.y - 40, 80, 80), "▲", arrow);
            GUI.matrix = old;
        }

        var btn = new GUIStyle(GUI.skin.button) { fontSize = 26 };
        if (GUI.Button(new Rect(w / 2 - 110, 216, 220, 56),
                       finished ? "再来一局" : "重新开始", btn))
            Restart();
    }

    // ---- ambient traffic on real major roads near spawn ----
    void BuildTraffic() {
        var city = GetComponent<CityBuilder>();
        if (city == null || city.data == null || city.data.roads == null) return;
        var rng = new System.Random(42);
        var routes = new List<List<Vector2>>();
        foreach (var r in city.data.roads) {
            if (r.w < 16 || r.p == null || r.p.Count < 8) continue;
            var pts = new List<Vector2>();
            float len = 0;
            for (int i = 0; i + 1 < r.p.Count; i += 2) {
                var p = new Vector2(r.p[i], r.p[i + 1]);
                if (pts.Count > 0) len += Vector2.Distance(pts[pts.Count - 1], p);
                pts.Add(p);
            }
            if (len < 350) continue;
            var c = pts[pts.Count / 2];
            if (c.x < -1200 || c.x > 3200 || c.y < -900 || c.y > 700) continue;
            routes.Add(pts);
        }
        if (routes.Count == 0) return;
        var palette = new[] {
            new Color(0.9f,0.9f,0.92f), new Color(0.15f,0.15f,0.18f),
            new Color(0.2f,0.4f,0.85f), new Color(0.85f,0.6f,0.1f),
            new Color(0.55f,0.58f,0.62f), new Color(0.1f,0.55f,0.4f),
        };
        int spawned = 0;
        for (int i = 0; i < 26; i++) {
            var route = routes[rng.Next(routes.Count)];
            var carGo = new GameObject($"Traffic_{i}");
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.transform.SetParent(carGo.transform, false);
            body.transform.localScale = new Vector3(1.85f, 0.6f, 4.5f);
            body.transform.localPosition = new Vector3(0, 0.5f, 0);
            var bm = new Material(Shader.Find("Standard"));
            bm.color = palette[rng.Next(palette.Length)];
            bm.SetFloat("_Glossiness", 0.8f);
            body.GetComponent<Renderer>().material = bm;
            Destroy(body.GetComponent<Collider>());
            var cabin = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cabin.transform.SetParent(carGo.transform, false);
            cabin.transform.localScale = new Vector3(1.65f, 0.55f, 2.1f);
            cabin.transform.localPosition = new Vector3(0, 1.05f, -0.15f);
            var gm = new Material(Shader.Find("Standard"));
            gm.color = new Color(0.08f, 0.12f, 0.18f);
            cabin.GetComponent<Renderer>().material = gm;
            Destroy(cabin.GetComponent<Collider>());
            var col = carGo.AddComponent<BoxCollider>();
            col.size = new Vector3(1.85f, 1.2f, 4.5f);
            col.center = new Vector3(0, 0.6f, 0);
            var rb = carGo.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            var tc = carGo.AddComponent<TrafficCar>();
            tc.Init(route, (float)rng.NextDouble(), 11f + (float)rng.NextDouble() * 8f,
                    rng.Next(2) == 0 ? 1 : -1);
            spawned++;
        }
        Debug.Log($"Traffic: {spawned} cars on {routes.Count} major-road routes");
    }
}

// Drives back and forth along an OSM road polyline, offset to the right
// side of travel (right-hand traffic), kinematic so it can be bumped.
public class TrafficCar : MonoBehaviour {
    List<Vector2> pts;
    float[] segLen;
    float total, dist, speed;
    int dir = 1;

    public void Init(List<Vector2> route, float startFrac, float spd, int direction) {
        pts = route; speed = spd; dir = direction;
        segLen = new float[pts.Count - 1];
        total = 0;
        for (int i = 0; i < segLen.Length; i++) {
            segLen[i] = Vector2.Distance(pts[i], pts[i + 1]);
            total += segLen[i];
        }
        dist = startFrac * total;
        Place();
    }

    void Update() {
        if (pts == null || total <= 0) return;
        dist += dir * speed * Time.deltaTime;
        if (dist > total) { dist = total; dir = -1; }
        if (dist < 0) { dist = 0; dir = 1; }
        Place();
    }

    void Place() {
        float d = dist;
        int i = 0;
        while (i < segLen.Length - 1 && d > segLen[i]) { d -= segLen[i]; i++; }
        float t = segLen[i] > 0 ? d / segLen[i] : 0;
        Vector2 pos = Vector2.Lerp(pts[i], pts[i + 1], t);
        Vector2 fwd2 = (pts[i + 1] - pts[i]).normalized * dir;
        if (fwd2 == Vector2.zero) fwd2 = Vector2.right;
        Vector2 right = new Vector2(fwd2.y, -fwd2.x); // right of travel, x-east/y-north
        pos += right * 4f;
        transform.position = new Vector3(pos.x, 0.15f, pos.y);
        transform.rotation = Quaternion.LookRotation(new Vector3(fwd2.x, 0, fwd2.y));
    }
}
