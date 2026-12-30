using System;
using System.Collections.Generic;
using UnityEngine;

// NOTE: p is a FLAT [x0,y0,x1,y1,...] list. Unity JsonUtility cannot
// deserialize nested containers like List<List<float>> (it silently
// leaves them empty), so the map data is stored flattened.
[Serializable] public class Building { public List<float> p; public float h; public List<float> c; }
[Serializable] public class Road { public List<float> p; public float w; }
[Serializable] public class Stadium { public float cx; public float cy; }
[Serializable] public class Dem { public int nx; public int ny; public List<float> h; }
[Serializable] public class MapData {
    public List<Building> buildings; public List<Road> roads;
    public List<float> chunsun; public Stadium stadium;
    public List<float> ferris; public List<float> bbox; public Dem dem;
}

public class CityBuilder : MonoBehaviour {
    public MapData data;
    GameObject kyrieReplaceSpring, kyrieReplaceStadium;   // hidden once the Kyrie trial models load
    public static CityBuilder Instance;
    // Set by the track game (PeakRoadGame + MapConfig.Binhai): build only the city scenery;
    // the track game brings its own ground, road, car, camera, light and race.
    public static bool SceneryOnly;
    // Set by the corridor map (PeakRoadGame + MapConfig.Journey) while the city is built: the
    // ground of the merged Shenzhen -> Hong Kong world, so buildings stand on its terrain.
    public static System.Func<float, float, float> HeightOverride;
    // Set by the corridor map: it draws the buildings itself (facade texture array, PeakRoad/Facade)
    // from data.buildings, so no building meshes or colliders are made here.
    public static bool SkipBuildingMeshes;
    // Real terrain height (AWS terrarium DEM baked into game_data).
    public float HeightAt(float x, float y) {
        if (HeightOverride != null) return HeightOverride(x, y);
        if (data?.dem?.h == null) return 0;
        float u = Mathf.Clamp01((x - data.bbox[0]) / (data.bbox[2] - data.bbox[0])) * (data.dem.nx - 1);
        float v = Mathf.Clamp01((y - data.bbox[1]) / (data.bbox[3] - data.bbox[1])) * (data.dem.ny - 1);
        int i = Mathf.Min((int)u, data.dem.nx - 2), j = Mathf.Min((int)v, data.dem.ny - 2);
        float fu = u - i, fv = v - j; int nx = data.dem.nx;
        float a = data.dem.h[j*nx+i], b = data.dem.h[j*nx+i+1];
        float c = data.dem.h[(j+1)*nx+i], d = data.dem.h[(j+1)*nx+i+1];
        return Mathf.Lerp(Mathf.Lerp(a,b,fu), Mathf.Lerp(c,d,fu), fv);
    }

    void Awake() {
        Instance = this;
        var json = Resources.Load<TextAsset>("game_data");
        data = JsonUtility.FromJson<MapData>(json.text);
        if (SceneryOnly) { if (!SkipBuildingMeshes) BuildBuildings(); BuildLandmarks(); return; }
        BuildGround();
        BuildBuildings();
        BuildLandmarks();
        BuildCar();
        BuildLight();
        gameObject.AddComponent<RaceManager>();
    }

    Material Mat(string tex, Color tint, float smooth = 0.35f) {
        var m = new Material(Shader.Find("Standard"));
        var t = Resources.Load<Texture2D>(tex);
        if (t != null) m.mainTexture = t;
        m.color = tint; m.SetFloat("_Glossiness", smooth);
        return m;
    }

    void BuildGround() {
        // procedural ground displaced by real DEM heights (hills up to 323m);
        // no satellite/aerial texture (lan, 2026-12-19)
        int nx = data.dem.nx, ny = data.dem.ny;
        var v = new List<Vector3>(); var t = new List<int>(); var uv = new List<Vector2>();
        var col = new List<Color32>();
        for (int j = 0; j < ny; j++) for (int i = 0; i < nx; i++) {
            float x = Mathf.Lerp(data.bbox[0], data.bbox[2], (float)i/(nx-1));
            float y = Mathf.Lerp(data.bbox[1], data.bbox[3], (float)j/(ny-1));
            float h = data.dem.h[j*nx+i];
            v.Add(new Vector3(x, h <= 0.05f ? -1.6f : h - 0.5f, -y));
            uv.Add(new Vector2((float)i/(nx-1), (float)j/(ny-1)));
            Color c = h <= 0.05f ? new Color(0.10f, 0.28f, 0.30f)
                    : h < 3f ? new Color(0.72f, 0.74f, 0.70f)
                    : h < 18f ? new Color(0.62f, 0.82f, 0.58f)
                    : h < 60f ? new Color(0.55f, 0.85f, 0.52f)
                    : new Color(0.48f, 0.72f, 0.48f);
            float n = 0.92f + 0.08f * Mathf.Sin(x * 0.011f + y * 0.017f) * Mathf.Sin(x * 0.0031f - y * 0.0053f);
            col.Add(new Color32((byte)(c.r * n * 255f), (byte)(c.g * n * 255f), (byte)(c.b * n * 255f), 0));
        }
        for (int j = 0; j < ny-1; j++) for (int i = 0; i < nx-1; i++) {
            int a = j*nx+i;
            t.AddRange(new[]{ a, a+1, a+nx, a+1, a+nx+1, a+nx });
        }
        var gm = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        gm.SetVertices(v); gm.SetTriangles(t, 0); gm.SetUVs(0, uv); gm.SetColors(col);
        gm.RecalculateNormals(); gm.RecalculateBounds();
        var go = new GameObject("Ground");
        go.AddComponent<MeshFilter>().mesh = gm;
        go.AddComponent<MeshRenderer>().material = Urp.Terrain();
        go.AddComponent<MeshCollider>().sharedMesh = gm;
        // sea surround
        var sea = GameObject.CreatePrimitive(PrimitiveType.Plane);
        sea.name = "Sea"; sea.transform.position = new Vector3(-1500, -3, 0);
        sea.transform.localScale = new Vector3(2200, 1, 1800);
        sea.GetComponent<Renderer>().material = Urp.Water(new Color(0.16f, 0.36f, 0.4f));
    }

    // Buildings merged into 1km chunks for frustum culling.
    // Walls: photo facade texture. Roofs: vertex-color darkening by height.
    void BuildBuildings() {
        var chunks = new Dictionary<Vector3Int, Chunk>();
        foreach (var b in data.buildings) {
            if (b.p == null || b.p.Count < 6) continue;
            if (SeaCircuitArea.BuildingSuppressed(b.p)) continue;   // 1:1 circuit (lan)
            float cx = 0, cy = 0; int np = b.p.Count / 2;
            for (int i = 0; i < np; i++) { cx += b.p[2 * i]; cy += b.p[2 * i + 1]; }
            cx /= np; cy /= np;
            // low/mid buildings = Chinese residential facade, tall = office glass
            var key = new Vector3Int(Mathf.FloorToInt(cx / 1000), Mathf.FloorToInt(cy / 1000), b.h < 60 ? 0 : 1);
            if (!chunks.TryGetValue(key, out var ch)) { ch = new Chunk(); chunks[key] = ch; }
            ch.Add(b);
        }
        var facade = new Material(Shader.Find("ShenzhenBay/FacadeVertexColor"));
        facade.mainTexture = Resources.Load<Texture2D>("facade");
        var residential = new Material(Shader.Find("ShenzhenBay/FacadeVertexColor"));
        residential.mainTexture = Resources.Load<Texture2D>("residential");
        foreach (var kv in chunks) {
            var mesh = kv.Value.ToMesh();
            var go = new GameObject($"Buildings_{kv.Key.x}_{kv.Key.y}");
            go.AddComponent<MeshFilter>().mesh = mesh;
            go.AddComponent<MeshRenderer>().material = kv.Key.z == 0 ? residential : facade;
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
        }
        Debug.Log($"Buildings: {data.buildings.Count} in {chunks.Count} chunks");
    }

    class Chunk {
        readonly List<Vector3> v = new(); readonly List<int> t = new();
        readonly List<Vector2> uv = new(); readonly List<Color> col = new();
        public void Add(Building b) {
            // flat [x0,y0,x1,y1,...] -> point list
            var pts = new List<Vector2>();
            for (int i = 0; i + 1 < b.p.Count; i += 2)
                pts.Add(new Vector2(b.p[i], b.p[i + 1]));
            if (pts.Count > 1 && pts[0] == pts[^1])
                pts.RemoveAt(pts.Count - 1);
            for (int i = pts.Count - 1; i > 0; i--)
                if (pts[i] == pts[i - 1]) pts.RemoveAt(i);
            int n = pts.Count; if (n < 3) return;
            // OSM rings come in both windings (about 69% of these buildings
            // are clockwise in x-east/y-north). Normalize to positive signed
            // area, otherwise walls/roofs of the majority face inward and
            // get backface-culled (invisible buildings).
            float area2 = 0;
            for (int i = 0; i < n; i++) {
                var a = pts[i]; var c = pts[(i + 1) % n];
                area2 += a.x * c.y - c.x * a.y;
            }
            if (area2 < 0) pts.Reverse();
            float h = b.h;
            float ccx = 0, ccy = 0; foreach (var q in pts) { ccx += q.x; ccy += q.y; }
            float baseY = CityBuilder.Instance != null
                ? CityBuilder.Instance.HeightAt(ccx / pts.Count, ccy / pts.Count) - 2f : 0;
            // roof color sampled from the real satellite image at this
            // building's centroid (precomputed into game_data.json "c")
            Color roof = (b.c != null && b.c.Count >= 3)
                ? new Color(b.c[0], b.c[1], b.c[2])
                : new Color(0.55f, 0.55f, 0.55f);
            // real ambientCG CC0 facade (Facade025A), tile = 36m (12 floors);
            // per-building tint variation by position hash
            float cx0 = 0, cy0 = 0;
            foreach (var q in pts) { cx0 += q.x; cy0 += q.y; }
            int pick = Mathf.Abs(Mathf.FloorToInt(cx0 * 0.37f + cy0 * 0.73f)) % 4;
            Color tint = pick == 0 ? Color.white
                       : pick == 1 ? new Color(0.82f, 0.9f, 1f)
                       : pick == 2 ? new Color(1f, 0.94f, 0.84f)
                                   : new Color(0.9f, 0.92f, 0.9f);
            int s = v.Count;
            for (int i = 0; i < n; i++) {
                v.Add(new Vector3(pts[i].x, baseY, pts[i].y));
                uv.Add(new Vector2((pts[i].x + pts[i].y) / 36f, 0)); col.Add(tint);
            }
            for (int i = 0; i < n; i++) {
                v.Add(new Vector3(pts[i].x, baseY + h, pts[i].y));
                uv.Add(new Vector2((pts[i].x + pts[i].y) / 36f, h / 36f)); col.Add(tint);
            }
            for (int i = 0; i < n; i++) {
                int j = (i + 1) % n;
                t.AddRange(new[]{ s+i, s+n+i, s+j,  s+j, s+n+i, s+n+j });
            }
            // Roof: ear-clipped (a plain fan spills outside concave
            // footprints), dark vertex color by height.
            int rs = v.Count;
            for (int i = 0; i < n; i++) {
                v.Add(new Vector3(pts[i].x, baseY + h, pts[i].y));
                uv.Add(new Vector2(0.02f, 0.02f)); col.Add(roof);
            }
            var roofTris = EarClip(pts);
            if (roofTris != null) {
                // reversed order -> normal points up in Unity (x east, z north)
                foreach (var tri in roofTris)
                    t.AddRange(new[]{ rs + tri.x, rs + tri.z, rs + tri.y });
            } else {
                for (int i = 1; i < n - 1; i++)
                    t.AddRange(new[]{ rs, rs+i+1, rs+i });
            }
        }

        // Ear clipping for simple polygons (positive signed area).
        // Returns index triples, or null if it cannot clip (degenerate
        // ring) so the caller can fall back to a fan.
        static List<Vector3Int> EarClip(List<Vector2> pts) {
            float Cross(Vector2 a, Vector2 b, Vector2 c) =>
                (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
            var idx = new List<int>();
            for (int i = 0; i < pts.Count; i++) idx.Add(i);
            var tris = new List<Vector3Int>();
            int guard = 0;
            while (idx.Count > 3) {
                if (++guard > 10000) return null;
                bool clipped = false;
                for (int k = 0; k < idx.Count; k++) {
                    int i0 = idx[(k + idx.Count - 1) % idx.Count];
                    int i1 = idx[k];
                    int i2 = idx[(k + 1) % idx.Count];
                    var a = pts[i0]; var b = pts[i1]; var c = pts[i2];
                    if (Cross(a, b, c) <= 1e-9f) continue;
                    bool ear = true;
                    foreach (int j in idx) {
                        if (j == i0 || j == i1 || j == i2) continue;
                        var p = pts[j];
                        if (Cross(a, b, p) > 1e-9f && Cross(b, c, p) > 1e-9f
                            && Cross(c, a, p) > 1e-9f) { ear = false; break; }
                    }
                    if (!ear) continue;
                    tris.Add(new Vector3Int(i0, i1, i2));
                    idx.RemoveAt(k); clipped = true; break;
                }
                if (!clipped) return null;
            }
            tris.Add(new Vector3Int(idx[0], idx[1], idx[2]));
            return tris;
        }
        public Mesh ToMesh() {
            var m = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.SetVertices(v); m.SetTriangles(t, 0); m.SetUVs(0, uv); m.SetColors(col);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }
    }

    void BuildLandmarks() {
        // Chunsun: tapered lathe 392.5m at real OSM position
        float cx = data.chunsun[0], cy = data.chunsun[1];
        int seg = 48, rings = 40; float H = 392.5f;
        var v = new List<Vector3>(); var t = new List<int>(); var uv = new List<Vector2>();
        for (int j = 0; j <= rings; j++) {
            float tt = (float)j / rings;
            float r = 40f * Mathf.Pow(1 - Mathf.Pow(tt, 1.65f), 0.62f) + 1.2f;
            for (int i = 0; i < seg; i++) {
                float a = 2 * Mathf.PI * i / seg;
                v.Add(new Vector3(cx + r * Mathf.Cos(a), tt * H, cy + r * Mathf.Sin(a) * 0.92f));
                uv.Add(new Vector2((float)i / seg * 3, tt * 2));
            }
        }
        for (int j = 0; j < rings; j++) for (int i = 0; i < seg; i++) {
            int a = j * seg + i, b = j * seg + (i + 1) % seg;
            t.AddRange(new[]{ a, (j+1)*seg+i, b, b, (j+1)*seg+i, (j+1)*seg+(i+1)%seg });
        }
        var mesh = new Mesh(); mesh.SetVertices(v); mesh.SetTriangles(t, 0);
        mesh.SetUVs(0, uv); mesh.RecalculateNormals();
        var chun = new GameObject("Chunsun");
        chun.AddComponent<MeshFilter>().mesh = mesh;
        chun.AddComponent<MeshRenderer>().material = Mat("chunsun_silver", new Color(0.86f, 0.88f, 0.90f), 0.7f);  // silver-grey-white (lan 2026-12-26)
        var chunFbx = Resources.Load<GameObject>("chunsun");
        if (chunFbx != null) { chun.SetActive(false);
            var inst = Instantiate(chunFbx);
            var rs = inst.GetComponentsInChildren<Renderer>();
            Bounds Measure() { var bb = rs[0].bounds; for (int i = 1; i < rs.Length; i++) bb.Encapsulate(rs[i].bounds); return bb; }
            if (rs.Length == 0) { Destroy(inst); chun.SetActive(true); }
            else {
                // The tower is tall and thin: try the three "up" axes and keep the one where the
                // model is tallest (the FBX may be Y-up or Z-up). Then scale to 392.5 m from its
                // own height and stand it on the ground at the OSM position (z = +cy, north).
                inst.transform.position = Vector3.zero; inst.transform.localScale = Vector3.one;
                Quaternion bestRot = Quaternion.identity; float bestRatio = 0;
                foreach (var r in new[] { Quaternion.identity, Quaternion.Euler(-90, 0, 0), Quaternion.Euler(0, 0, 90) }) {
                    inst.transform.rotation = r;
                    var bb = Measure();
                    float ratio = bb.size.y / Mathf.Max(1e-6f, Mathf.Max(bb.size.x, bb.size.z));
                    if (ratio > bestRatio) { bestRatio = ratio; bestRot = r; }
                }
                inst.transform.rotation = bestRot;
                var b0 = Measure();
                float sc = b0.size.y > 1e-6f ? H / b0.size.y : 0;
                if (bestRatio < 2f || sc <= 0 || float.IsInfinity(sc)) { // not tower-shaped: keep the procedural lathe
                    Debug.LogWarning($"Chunsun model rejected (size {b0.size}), using procedural tower");
                    Destroy(inst); chun.SetActive(true);
                } else {
                    // silver-grey-white (lan 2026-12-26): the FBX's embedded
                    // texture is blue-grey; chunsun_silver is that same map
                    // desaturated and lifted (avg 136,158,170 -> 203,207,209),
                    // assigned explicitly so the embedded map cannot win.
                    var silver = Mat("chunsun_silver", new Color(0.95f, 0.97f, 1.0f), 0.75f);
                    silver.SetFloat("_Metallic", 0.3f);
                    foreach (var r in rs) {
                        var ms = r.sharedMaterials;
                        for (int i = 0; i < ms.Length; i++) ms[i] = silver;
                        r.sharedMaterials = ms;
                    }
                    inst.transform.localScale = Vector3.one * sc;
                    var b1 = Measure();
                    float baseY = HeightAt(cx, cy);
                    inst.transform.position = new Vector3(cx - b1.center.x, baseY - b1.min.y, cy - b1.center.z);
                    kyrieReplaceSpring = inst;
                    Debug.Log($"Chunsun model: up={bestRot.eulerAngles} raw {b0.size} scale {sc:0.##}");
                }
            }
        }

        // Stadium dome (Shenzhen Bay Sports Center)
        var dome = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        dome.name = "Stadium";
        dome.transform.position = new Vector3(data.stadium.cx + 30, 0, data.stadium.cy - 10);
        dome.transform.localScale = new Vector3(530, 116, 270);
        dome.transform.rotation = Quaternion.Euler(0, 12, 0);
        var dm = Mat("stadium", Color.white, 0.4f);
        dm.mainTextureScale = new Vector2(6, 3);
        dome.GetComponent<Renderer>().material = dm;
        kyrieReplaceStadium = dome;

        // Bay Glory Ferris wheel, 128m, rotating
        var wheel = new GameObject("FerrisWheel");
        wheel.transform.position = new Vector3(data.ferris[0], 82, data.ferris[1]);
        var white = new Material(Shader.Find("Standard")) { color = Color.white };
        for (int i = 0; i < 28; i++) {
            float a = 2 * Mathf.PI * i / 28;
            var cab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cab.transform.SetParent(wheel.transform, false);
            cab.transform.localPosition = new Vector3(64 * Mathf.Cos(a), 64 * Mathf.Sin(a), 0);
            cab.transform.localScale = Vector3.one * 7;
            cab.GetComponent<Renderer>().material = white;
        }
        wheel.AddComponent<WheelSpin>();
        BuildKyrieTrial();
        BuildRoads();
        BuildProps();
    }

    // Kyrie Shenzhen landmarks, TRIAL ONLY (lan 2026-12-30: 先放游戏里试试).
    // Source KyrieAI-Lab/interactive-3d-city-sandbox, AGPL-3.0-only - see
    // Resources/kyrie_credits.txt. Must be removed (or separately licensed)
    // before any App Store release. GLBs ship as Resources/kyrie_*.bytes and
    // load through glTFast like the bundled Valkyrie car; spring/tencent were
    // decimated in Blender (270740 -> ~70k, 72562 -> ~45k tris), the rest are
    // as downloaded. Models are real metres, Y-up, centred, base at y=0.
    // Positions are this frame's metres (x east, z north): spring/stadium at
    // the existing OSM spots, the rest from published lat/lon against the
    // frame origin (~22.52504 N, 113.93495 E) - approximate, yaw unverified.
    // The old Chunsun FBX / stadium dome stay as fallback until their Kyrie
    // replacement has actually loaded, then hide.
    static readonly List<GLTFast.GltfImport> kyrieKeepAlive = new List<GLTFast.GltfImport>();
    void BuildKyrieTrial() {
        LoadKyrie("kyrie_spring", "KyrieSpring", data.chunsun[0], data.chunsun[1], 0f, kyrieReplaceSpring);
        LoadKyrie("kyrie_stadium", "KyrieStadium", data.stadium.cx + 30, data.stadium.cy - 10, 12f, kyrieReplaceStadium);
        LoadKyrie("kyrie_plaza", "KyriePlaza", 1085f, -1167f, 0f, null);        // 深圳湾文化广场 ~22.5145,113.9455
        LoadKyrie("kyrie_tencent", "KyrieTencent", -427f, 970f, 0f, null);     // 腾讯滨海大厦 ~22.5338,113.9308
        LoadKyrie("kyrie_qianhai", "KyrieQianhai", -3440f, -27f, 0f, null);    // 前海国际会议中心 ~22.5248,113.9015
        LoadKyrie("kyrie_seaarts", "KyrieSeaArts", -2000f, -4633f, 0f, null);  // 海上世界文化艺术中心 ~22.4832,113.9155
    }

    async void LoadKyrie(string resource, string holderName, float x, float z, float yaw, GameObject replaces) {
        try {
            var asset = Resources.Load<TextAsset>(resource);
            if (asset == null) { Debug.LogWarning($"Kyrie trial: {resource}.bytes missing"); return; }
            var holder = new GameObject(holderName);
            holder.transform.position = new Vector3(x, HeightAt(x, z), z);
            holder.transform.rotation = Quaternion.Euler(0, yaw, 0);
            var gltf = new GLTFast.GltfImport();
            if (!await gltf.Load(asset.bytes)) { Debug.LogWarning($"Kyrie trial: {resource} GLB parse failed"); Destroy(holder); return; }
            kyrieKeepAlive.Add(gltf);
            if (!await gltf.InstantiateMainSceneAsync(holder.transform)) {
                Debug.LogWarning($"Kyrie trial: {resource} scene failed"); Destroy(holder); return;
            }
            if (holder == null) return;
            int tris = 0, textured = 0;
            var pending = new List<(Material src, Material dst)>();
            foreach (var r in holder.GetComponentsInChildren<Renderer>(true)) {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;   // trial: keep GPU cost down
                var mf = r.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null) tris += (int)(mf.sharedMesh.GetIndexCount(0) / 3);
                var ms = r.sharedMaterials;
                for (int i = 0; i < ms.Length; i++) {
                    if (ms[i] == null) continue;
                    var src = ms[i];
                    Color col = src.HasProperty("baseColorFactor") ? src.GetColor("baseColorFactor")
                        : src.HasProperty("_BaseColor") ? src.GetColor("_BaseColor") : src.color;
                    col.a = 1f;
                    float metallic = src.HasProperty("_Metallic") ? Mathf.Clamp(src.GetFloat("_Metallic"), 0f, 0.85f) : 0.1f;
                    var m = Urp.Lit(col, metallic, 0.55f);
                    m.name = src.name;
                    if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
                    Texture tex = KyrieTex(src);
                    if (tex != null) { m.SetTexture("_BaseMap", tex); m.mainTexture = tex; textured++; }
                    else pending.Add((src, m));
                    ms[i] = m;
                }
                r.sharedMaterials = ms;
            }
            if (replaces != null) replaces.SetActive(false);
            Debug.Log($"Kyrie trial: {holderName} loaded, {tris} tris, {textured} textured slots, {pending.Count} pending tex");
            // glTFast may assign base textures after instantiation (car path
            // hit this): re-check the untextured slots a few times.
            for (int k = 0; k < 4 && pending.Count > 0; k++) {
                await System.Threading.Tasks.Task.Delay(700);
                if (holder == null) return;
                for (int i = pending.Count - 1; i >= 0; i--) {
                    Texture tex = KyrieTex(pending[i].src);
                    if (tex == null) continue;
                    pending[i].dst.SetTexture("_BaseMap", tex);
                    pending[i].dst.mainTexture = tex;
                    pending.RemoveAt(i);
                }
            }
            if (pending.Count > 0) Debug.LogWarning($"Kyrie trial: {holderName} {pending.Count} slots never got a texture");
        } catch (Exception ex) { Debug.LogWarning($"Kyrie trial {resource}: {ex}"); }
    }

    static Texture KyrieTex(Material src) {
        foreach (var p in new[] { "baseColorTexture", "_BaseMap", "_MainTex" })
            if (src.HasProperty(p) && src.GetTexture(p) != null) return src.GetTexture(p);
        return null;
    }

    // Road ribbons over the satellite ground: real ambientCG CC0 road
    // texture with lane markings, following real OSM road centerlines.
    void BuildRoads() {
        var v = new List<Vector3>(); var t = new List<int>(); var uv = new List<Vector2>();
        foreach (var road in data.roads) {
            if (road.p == null || road.p.Count < 4) continue;
            float half = Mathf.Max(road.w, 6f) / 2f;
            float dist = 0;
            for (int i = 0; i + 3 < road.p.Count; i += 2) {
                float x0 = road.p[i], y0 = road.p[i+1], x1 = road.p[i+2], y1 = road.p[i+3];
                float dx = x1-x0, dy = y1-y0;
                float len = Mathf.Sqrt(dx*dx+dy*dy); if (len < 1) continue;
                float nx = -dy/len*half, ny = dx/len*half;
                int s0 = v.Count;
                float h0 = HeightAt(x0, y0) + 0.15f, h1 = HeightAt(x1, y1) + 0.15f;
                v.Add(new Vector3(x0-nx, h0, y0-ny));
                v.Add(new Vector3(x0+nx, h0, y0+ny));
                v.Add(new Vector3(x1-nx, h1, y1-ny));
                v.Add(new Vector3(x1+nx, h1, y1+ny));
                uv.Add(new Vector2(0, dist/14f));
                uv.Add(new Vector2(1, dist/14f));
                uv.Add(new Vector2(0, (dist+len)/14f));
                uv.Add(new Vector2(1, (dist+len)/14f));
                t.AddRange(new[]{ s0, s0+2, s0+1, s0+1, s0+2, s0+3 });
                dist += len;
            }
        }
        var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(v); mesh.SetTriangles(t, 0); mesh.SetUVs(0, uv);
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        var go = new GameObject("Roads");
        go.AddComponent<MeshFilter>().mesh = mesh;
        go.AddComponent<MeshRenderer>().material = Mat("road", Color.white, 0.15f);
        Debug.Log($"Roads: {data.roads.Count} ribbons, {v.Count} verts");
    }

    // Small props: trees and street lamps along major roads near the
    // playable core (instanced as merged simple geometry via primitives,
    // capped count for phone performance).
    void BuildProps() {
        var trunkM = new Material(Shader.Find("Standard")) { color = new Color(0.35f,0.25f,0.18f) };
        var leafM = new Material(Shader.Find("Standard")) { color = new Color(0.16f,0.42f,0.2f) };
        var poleM = new Material(Shader.Find("Standard")) { color = new Color(0.55f,0.57f,0.6f) };
        var lampM = new Material(Shader.Find("Standard")) { color = new Color(1f,0.95f,0.8f) };
        var root = new GameObject("Props");
        int trees = 0, lamps = 0;
        var rng = new System.Random(42);
        foreach (var road in data.roads) {
            if (road.w < 14 || road.p == null || road.p.Count < 4) continue;
            for (int i = 0; i + 3 < road.p.Count; i += 2) {
                float x = road.p[i], y = road.p[i+1];
                if (Mathf.Abs(x) > 2600 || Mathf.Abs(y) > 1600) continue;
                float dx = road.p[i+2]-x, dy = road.p[i+3]-y;
                float len = Mathf.Sqrt(dx*dx+dy*dy); if (len < 30) continue;
                float nx = -dy/len, ny = dx/len;
                for (float d = 15; d < len; d += 45) {
                    float px = x + dx*d/len, py = y + dy*d/len;
                    // the track game plants realistic street trees instead (TreeImpostors)
                    if (!SceneryOnly && trees < 900 && rng.NextDouble() < 0.75) {
                        float side = (trees % 2 == 0 ? 1 : -1) * (road.w/2 + 4);
                        var tr = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                        tr.transform.SetParent(root.transform, false);
                        tr.transform.position = new Vector3(px+nx*side, 2, py+ny*side);
                        tr.transform.localScale = new Vector3(0.5f, 2, 0.5f);
                        tr.GetComponent<Renderer>().material = trunkM;
                        Destroy(tr.GetComponent<Collider>());
                        var lf = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                        lf.transform.SetParent(root.transform, false);
                        lf.transform.position = new Vector3(px+nx*side, 6.5f, py+ny*side);
                        float sc = 5 + (float)rng.NextDouble()*3;
                        lf.transform.localScale = new Vector3(sc, sc*0.85f, sc);
                        lf.GetComponent<Renderer>().material = leafM;
                        Destroy(lf.GetComponent<Collider>());
                        trees++;
                    }
                    if (lamps < 500 && ((int)d % 90) < 45) {
                        float side = (lamps % 2 == 0 ? 1 : -1) * (road.w/2 + 1.5f);
                        var po = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                        po.transform.SetParent(root.transform, false);
                        po.transform.position = new Vector3(px+nx*side, 5, py+ny*side);
                        po.transform.localScale = new Vector3(0.25f, 5, 0.25f);
                        po.GetComponent<Renderer>().material = poleM;
                        Destroy(po.GetComponent<Collider>());
                        var hd = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                        hd.transform.SetParent(root.transform, false);
                        hd.transform.position = new Vector3(px+nx*side, 10.2f, py+ny*side);
                        hd.transform.localScale = Vector3.one * 0.9f;
                        hd.GetComponent<Renderer>().material = lampM;
                        Destroy(hd.GetComponent<Collider>());
                        lamps++;
                    }
                }
            }
            if (trees >= 900 && lamps >= 500) break;
        }
        Debug.Log($"Props: {trees} trees, {lamps} lamps");
    }

    void BuildCar() {
        var car = new GameObject("PlayerCar");
        // Spawn eastbound on Binhai Ave (real OSM road segment
        // [79,-66]->[366,-71]), Chunsun/stadium ahead on the right.
        // The previous offset from Chunsun landed inside a building.
        car.transform.position = new Vector3(200, 1.2f, -68);
        car.transform.rotation = Quaternion.Euler(0, 91, 0);
        // The BaySpeed car picked in the menu first (acid hypercar / blue GT, fused
        // wheels), the other own car next, U9X as fallback.
        int ci = CarChoice.Index;
        bool valk = ci == CarChoice.ValkyrieIndex && !CarChoice.UseImported;
        if (valk) ImportedCar.LoadBundledValkyrie(car, null);   // bundled GLB, async
        var bsCar = valk ? null : Resources.Load<GameObject>(CarChoice.Models[ci]);
        for (int k = 1; !valk && bsCar == null && k < CarChoice.Models.Length; k++) {
            ci = (CarChoice.Index + k) % CarChoice.Models.Length;
            bsCar = Resources.Load<GameObject>(CarChoice.Models[ci]);
        }
        var u9x = bsCar != null ? null : Resources.Load<GameObject>("u9x");
        if (bsCar != null) {
            var inst = Instantiate(bsCar);
            NormalizeCarModel(inst, CarChoice.Lengths[ci]);
            inst.transform.SetParent(car.transform, false);
            foreach (var carCol in inst.GetComponentsInChildren<Collider>()) Destroy(carCol);
            CarChoice.ApplyMaterials(inst, ci);   // paint mask + glass, as in PeakRoadGame
            // RR moto carries its rider (fix159)
        } else if (u9x != null) {
            var inst = Instantiate(u9x);
            NormalizeCarModel(inst, 4.97f); // real U9X length, metres
            inst.transform.SetParent(car.transform, false);
        }
        if (!valk && bsCar == null && u9x == null) { // fallback box car only when no model
        var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
        body.transform.SetParent(car.transform, false);
        body.transform.localScale = new Vector3(1.9f, 0.55f, 4.6f);
        body.transform.localPosition = new Vector3(0, 0.45f, 0);
        var red = new Material(Shader.Find("Standard"));
        red.color = new Color(0.75f, 0.08f, 0.1f); red.SetFloat("_Glossiness", 0.9f);
        body.GetComponent<Renderer>().material = red;
        var cabin = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cabin.transform.SetParent(car.transform, false);
        cabin.transform.localScale = new Vector3(1.7f, 0.5f, 2.2f);
        cabin.transform.localPosition = new Vector3(0, 0.95f, -0.2f);
        var glass = new Material(Shader.Find("Standard"));
        glass.color = new Color(0.08f, 0.12f, 0.18f); glass.SetFloat("_Glossiness", 0.95f);
        cabin.GetComponent<Renderer>().material = glass;
        // U9X-ish details: yellow centre stripe, rear wing, wheels
        var stripe = GameObject.CreatePrimitive(PrimitiveType.Cube);
        stripe.transform.SetParent(car.transform, false);
        stripe.transform.localScale = new Vector3(0.42f, 0.06f, 4.62f);
        stripe.transform.localPosition = new Vector3(0, 0.76f, 0);
        var yellow = new Material(Shader.Find("Standard"));
        yellow.color = new Color(1f, 0.8f, 0.1f); yellow.SetFloat("_Glossiness", 0.9f);
        stripe.GetComponent<Renderer>().material = yellow;
        Destroy(stripe.GetComponent<Collider>());
        var wing = GameObject.CreatePrimitive(PrimitiveType.Cube);
        wing.transform.SetParent(car.transform, false);
        wing.transform.localScale = new Vector3(1.9f, 0.08f, 0.55f);
        wing.transform.localPosition = new Vector3(0, 1.25f, -2.15f);
        var carbon = new Material(Shader.Find("Standard"));
        carbon.color = new Color(0.05f, 0.05f, 0.07f); carbon.SetFloat("_Glossiness", 0.95f);
        wing.GetComponent<Renderer>().material = carbon;
        Destroy(wing.GetComponent<Collider>());
        foreach (var wx in new[] { -0.92f, 0.92f })
        foreach (var wz in new[] { -1.55f, 1.55f }) {
            var wheel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            wheel.transform.SetParent(car.transform, false);
            wheel.transform.localScale = new Vector3(0.72f, 0.16f, 0.72f);
            wheel.transform.localPosition = new Vector3(wx, 0.36f, wz);
            wheel.transform.localRotation = Quaternion.Euler(0, 0, 90);
            wheel.GetComponent<Renderer>().material = carbon;
            Destroy(wheel.GetComponent<Collider>());
        }
        } // end fallback box car
        var rb = car.AddComponent<Rigidbody>();
        rb.mass = 1800; rb.linearDamping = 0.4f; rb.angularDamping = 2.5f;
        rb.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
        var col = car.AddComponent<BoxCollider>();
        col.size = new Vector3(1.9f, 1.1f, 4.6f); col.center = new Vector3(0, 0.55f, 0);
        car.AddComponent<CarController>();
        var cam = Camera.main;
        if (cam == null) {
            var camGo = new GameObject("Main Camera"); camGo.tag = "MainCamera";
            cam = camGo.AddComponent<Camera>();
        }
        cam.farClipPlane = 12000;
        cam.gameObject.AddComponent<CameraFollow>().target = car.transform;
    }

    // Scale/centre/ground a car model to a real length and point its nose
    // along +Z, whatever units/axis the source file used. The Sketchfab
    // U9X FBX imports ~4.5cm long in Unity (cm units), so a fixed scale
    // of 1 left it invisible inside the fallback box. Nose direction is
    // read from the front/rear brake part names when present.
    public static void NormalizeCarModel(GameObject inst, float targetLength) {
        inst.transform.position = Vector3.zero;
        inst.transform.rotation = Quaternion.identity;
        inst.transform.localScale = Vector3.one;
        Bounds Measure() {
            var rends = inst.GetComponentsInChildren<Renderer>();
            var b = rends.Length > 0 ? rends[0].bounds : new Bounds();
            for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
            return b;
        }
        var b1 = Measure();
        // An FBX whose space transform was not baked imports nose-down in Unity
        // (length along Y, as the GT/U8 first did on device): stand it up, nose
        // from -Y to +Z. Correctly exported cars have height along Y, untouched.
        if (b1.size.y > Mathf.Max(b1.size.x, b1.size.z) * 1.3f) {
            inst.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            b1 = Measure();
        }
        float len = Mathf.Max(b1.size.x, b1.size.z);
        if (len > 0.0001f) inst.transform.localScale = Vector3.one * (targetLength / len);
        Vector3 front = Vector3.zero, rear = Vector3.zero; bool haveF = false, haveR = false;
        foreach (var t in inst.GetComponentsInChildren<Transform>()) {
            if (!haveF && (t.name.Contains("Brake_FL") || t.name.Contains("FrontKit"))) { front = t.position; haveF = true; }
            if (!haveR && (t.name.Contains("Brake_RL") || t.name.Contains("RearKit"))) { rear = t.position; haveR = true; }
        }
        if (haveF && haveR) {
            Vector3 nose = front - rear; nose.y = 0;
            if (nose.sqrMagnitude > 0.0001f) {
                float yaw = Mathf.Atan2(nose.x, nose.z) * Mathf.Rad2Deg;
                inst.transform.localRotation = Quaternion.Euler(0, -yaw, 0) * inst.transform.localRotation;
            }
        }
        // The U9X imports upside down with its nose the right way round (seen on
        // device): roll 180 degrees about the forward axis, nose stays forward.
        // Exact name only: "u9xrace_car" also starts with u9x and was rolled
        // roof-to-ground by this (lan, 2026-12-19).
        if (inst.name == "u9x" || inst.name.StartsWith("u9x("))
            inst.transform.localRotation = Quaternion.Euler(0f, 0f, 180f) * inst.transform.localRotation;
        var b2 = Measure();
        inst.transform.localPosition = new Vector3(-b2.center.x, -b2.min.y, -b2.center.z);
        Debug.Log($"Car model normalized: rawSize={b1.size} scale={inst.transform.localScale.x:F1} finalSize={b2.size}");
    }

    void BuildLight() {
        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional; sun.intensity = 1.25f;
        sun.color = new Color(1, 0.96f, 0.9f);
        sun.transform.rotation = Quaternion.Euler(52, -38, 0);
        RenderSettings.ambientLight = new Color(0.55f, 0.62f, 0.72f);
        RenderSettings.fog = true; RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogStartDistance = 2500; RenderSettings.fogEndDistance = 11000;
        RenderSettings.fogColor = new Color(0.72f, 0.82f, 0.92f);
        if (Camera.main != null) Camera.main.backgroundColor = new Color(0.55f, 0.72f, 0.9f);
    }
}

public class WheelSpin : MonoBehaviour {
    void Update() => transform.Rotate(0, 0, 4f * Time.deltaTime);
}
