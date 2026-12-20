using System.Collections.Generic;
using System.IO;
using UnityEngine;

// City editor v1 (lan, 2026-12-20: "我可以自己建造城市吗" + "加地面贴图
// 我加路是在空地加赛道 不和路网冲突").
//
// A top-down building overlay entered from the pause sheet. The player places
// glass/residential towers, trees, lamps, ground-texture tiles (grass / stone
// paving / asphalt) and independent track pieces (straight / 90-degree curve /
// start gantry) on empty land. Track pieces are NOT part of the OSM road
// network: no traffic, no navigation, no route progress - they only give the
// car a flat full-speed surface where they stand, so a hand-built circuit on
// open ground drives like a road without touching the real network.
//
// Items are saved as JSON in persistentDataPath (same place as imported cars),
// one file for the merged Shenzhen+Hong Kong world (Binhai and Journey share
// world coordinates) and one for Peak Road. Buildings/trees/lamps are solid
// (same push-out + SolidHit as real buildings); ground tiles and track pieces
// are drivable surfaces. Real buildings cannot be deleted (merged meshes).
public partial class PeakRoadGame {
    // item types (saved in JSON: never renumber)
    const int EdGlass = 0, EdHome = 1, EdTree = 2, EdLamp = 3, EdGround = 4,
              EdTrackStraight = 5, EdTrackCurve = 6, EdTrackStart = 7;
    const int EdLimit = 300;

    [System.Serializable]
    class EdItem {
        public int t;          // type
        public float x, z;     // game coordinates (world frame on the merged map)
        public float y;        // ground height where it stands
        public float r;        // rotation, degrees (yaw)
        public int h;          // height档 0/1/2, or ground-tile style 0 grass 1 stone 2 asphalt
    }
    [System.Serializable]
    class EdSave { public List<EdItem> items = new List<EdItem>(); }

    class EdPlaced { public EdItem item; public GameObject go; }

    readonly List<EdPlaced> edPlaced = new List<EdPlaced>();
    readonly List<string> edUndo = new List<string>();
    Transform edRoot;
    bool building;                 // editor overlay open (driving paused)
    bool edLoaded;
    bool edNoSave;                 // autoshot sample scene: never write the player's save
    int edTool = -1;               // palette index, -1 = pan/select
    int edToolType, edToolH;       // what the palette selection places
    EdItem edGhostItem;            // preview item following the finger
    GameObject edGhostGo;
    int edGhostBuiltType = -1, edGhostBuiltH = -1;
    EdPlaced edSelected;
    GameObject edRing;             // selection / ghost footprint ring
    Vector2 edCentre;              // camera centre, game coordinates
    float edDist = 170f;           // camera distance
    string edMsg = "";
    float edMsgT;

    // palette: label, type, h/style preset
    static readonly string[] EdPaletteNames =
        { "视角", "玻璃楼", "住宅楼", "树", "路灯", "草坪", "石道", "沥青", "赛道直道", "赛道弯道", "起点" };
    static readonly int[] EdPaletteType =
        { -1, EdGlass, EdHome, EdTree, EdLamp, EdGround, EdGround, EdGround, EdTrackStraight, EdTrackCurve, EdTrackStart };
    static readonly int[] EdPaletteH = { 0, 1, 1, 1, 0, 0, 1, 2, 0, 0, 0 };

    // footprint half extents (x, z) in metres, before rotation
    static Vector2 EdHalf(int t) {
        switch (t) {
            case EdGlass: return new Vector2(12f, 12f);
            case EdHome: return new Vector2(13f, 9f);
            case EdTree: return new Vector2(2.2f, 2.2f);
            case EdLamp: return new Vector2(0.6f, 0.6f);
            case EdGround: return new Vector2(10f, 10f);
            case EdTrackCurve: return new Vector2(14f, 14f);
            default: return new Vector2(7f, 14f);   // track straight / start: 14 wide, 28 long (curve grid)
        }
    }
    static float EdHeight(EdItem it) {
        switch (it.t) {
            case EdGlass: return new[] { 30f, 60f, 110f }[Mathf.Clamp(it.h, 0, 2)];
            case EdHome: return new[] { 18f, 36f, 72f }[Mathf.Clamp(it.h, 0, 2)];
            case EdTree: return new[] { 7f, 10f, 14f }[Mathf.Clamp(it.h, 0, 2)];
            case EdLamp: return 8f;
            case EdTrackStart: return 7f;
            default: return 0.15f;
        }
    }
    static bool EdSolid(int t) => t == EdGlass || t == EdHome || t == EdTree || t == EdLamp;
    static bool EdIsTrack(int t) => t >= EdTrackStraight;

    string EdSavePath => Path.Combine(Application.persistentDataPath,
        "city-editor-" + (world != null ? "world" : map.Id) + ".json");

    // ------------------------------------------------------------ load / save
    void LoadEditor() {
        BuildSeaCircuit();
        edRoot = new GameObject("CityEditor").transform;
        edRoot.SetParent(worldRoot != null ? worldRoot : transform, false);
        edLoaded = true;
        try {
            if (!File.Exists(EdSavePath)) return;
            var save = JsonUtility.FromJson<EdSave>(File.ReadAllText(EdSavePath));
            if (save == null || save.items == null) return;
            foreach (var it in save.items) {
                if (it == null || it.t < 0 || it.t > EdTrackStart) continue;
                edPlaced.Add(new EdPlaced { item = it, go = BuildEdItem(it, false) });
                if (edPlaced.Count >= EdLimit) break;
            }
            FlattenEditorHeights();
            Debug.Log($"CityEditor: loaded {edPlaced.Count} items from {EdSavePath}");
        } catch (System.Exception e) { Debug.LogException(e); }
    }

    string EdSnapshot() {
        var save = new EdSave();
        foreach (var p in edPlaced) save.items.Add(p.item);
        return JsonUtility.ToJson(save);
    }
    void EdSaveNow() {
        if (edNoSave) return;
        try { File.WriteAllText(EdSavePath, EdSnapshot()); }
        catch (System.Exception e) { Debug.LogException(e); }
    }
    void EdPushUndo() {
        edUndo.Add(EdSnapshot());
        if (edUndo.Count > 50) edUndo.RemoveAt(0);
    }
    void EdRestore(string json) {
        foreach (var p in edPlaced) if (p.go != null) Destroy(p.go);
        edPlaced.Clear(); edSelected = null;
        var save = JsonUtility.FromJson<EdSave>(json);
        if (save != null && save.items != null)
            foreach (var it in save.items)
                edPlaced.Add(new EdPlaced { item = it, go = BuildEdItem(it, false) });
        FlattenEditorHeights();
        EdSaveNow();
    }

    // ground height where a new item would stand (terrain, or the road surface
    // if the player drops it on a road - empty land is the intended use)
    float EdGroundY(Vector2 p) {
        if (world != null) {
            float g = world.Ground(p);
            var hit = world.Query(p, g + 3f, false, 4f);
            return hit.ok ? Mathf.Max(g, hit.h) : g;
        }
        if (open != null) return open.Height(p.x, p.y);
        return track.Find(p.x, p.y, idx).y + PeakTrack.RoadLift;
    }

    // ------------------------------------------------------------ enter / exit
    void EnterEditor() {
        if (!edLoaded) LoadEditor();
        building = true;
        edCentre = new Vector2(x, z);
        edDist = 170f;
        edTool = -1; edSelected = null;
        ClearEdGhost();
        SetPaused(true);
        inGas = inBrake = inLeft = inRight = false;
        EdSay("拖动视角，点选物件栏开始建造");
    }
    void ExitEditor() {
        building = false;
        ClearEdGhost();
        edSelected = null;
        if (edRing != null) edRing.SetActive(false);
        EdSaveNow();
        SetPaused(false);
        PlaceCar(0, true);
    }
    void EdSay(string s) { edMsg = s; edMsgT = 3f; }

    // ------------------------------------------------------------ materials
    static readonly Dictionary<string, Material> edMats = new Dictionary<string, Material>();
    static Material EdMat(string key, System.Func<Material> make) {
        if (!edMats.TryGetValue(key, out var m) || m == null) { m = make(); edMats[key] = m; }
        return m;
    }
    static Material EdGhostMat() => EdMat("ghost", () => {
        var m = Urp.Lit(new Color(0.35f, 0.85f, 1f, 0.5f), 0f, 0.4f);
        m.SetFloat("_Surface", 1f);
        m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetInt("_ZWrite", 0);
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        return m;
    });
    static Material EdFacadeMat(bool glass, int h) => EdMat((glass ? "glass" : "home") + h, () => {
        var m = Urp.Lit(Color.white, glass ? 0.35f : 0.05f, glass ? 0.75f : 0.35f);
        m.mainTexture = Resources.Load<Texture2D>(glass ? "facade" : "residential");
        float height = glass ? new[] { 30f, 60f, 110f }[h] : new[] { 18f, 36f, 72f }[h];
        m.mainTextureScale = new Vector2(2f, Mathf.Max(1f, height / 36f));
        return m;
    });

    // ------------------------------------------------------------ building items
    // One GameObject per item, built from boxes/cylinders/spheres with the
    // game's own materials. Local space: origin at ground centre, +z forward.
    GameObject BuildEdItem(EdItem it, bool ghost) {
        var root = new GameObject("EdItem" + it.t);
        root.transform.SetParent(edRoot, false);
        root.transform.localPosition = new Vector3(it.x, it.y, it.z);
        root.transform.localRotation = Quaternion.Euler(0f, it.r, 0f);
        Material M(Material real) => ghost ? EdGhostMat() : real;

        GameObject Box(Vector3 centre, Vector3 size, Material mat, float yawDeg = 0f) {
            var mk = new MeshKit();
            mk.Box(centre, size, Quaternion.Euler(0f, yawDeg, 0f));
            return MeshKit.Object("box", mk.Build("edbox"), M(mat), root.transform);
        }
        GameObject Cyl(Vector3 centre, float radius, float len, Material mat, Quaternion rot) {
            var mk = new MeshKit();
            mk.Cylinder(centre, radius, len, rot, 10);
            return MeshKit.Object("cyl", mk.Build("edcyl"), M(mat), root.transform);
        }
        GameObject Ball(Vector3 centre, Vector3 scale, Material mat) {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "ball";
            var col = go.GetComponent<Collider>(); if (col != null) Destroy(col);
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = centre;
            go.transform.localScale = scale;
            go.GetComponent<MeshRenderer>().sharedMaterial = M(mat);
            return go;
        }

        float height = EdHeight(it);
        switch (it.t) {
            case EdGlass:
            case EdHome: {
                var half = EdHalf(it.t);
                Box(new Vector3(0f, height / 2f - 1f, 0f),
                    new Vector3(half.x * 2f, height + 2f, half.y * 2f),
                    EdFacadeMat(it.t == EdGlass, Mathf.Clamp(it.h, 0, 2)));
                // roof slab + podium so it does not read as a plain box from above
                Box(new Vector3(0f, height + 0.4f, 0f),
                    new Vector3(half.x * 2f + 0.8f, 0.8f, half.y * 2f + 0.8f),
                    EdMat("roof", () => Urp.Lit(new Color(0.32f, 0.34f, 0.37f), 0.1f, 0.4f)));
                Box(new Vector3(0f, 0.25f, 0f),
                    new Vector3(half.x * 2f + 3f, 0.5f, half.y * 2f + 3f),
                    EdMat("podium", () => Urp.PbrSurface("paving", Color.white, 6f, 0.25f, 0.5f)));
                break;
            }
            case EdTree: {
                float s = height / 10f;
                Cyl(new Vector3(0f, 1.6f * s, 0f), 0.22f * s, 3.2f * s,
                    EdMat("trunk", () => Urp.Lit(new Color(0.36f, 0.27f, 0.19f), 0f, 0.2f)),
                    Quaternion.Euler(0f, 0f, 90f));
                var leaf = EdMat("leaf", () => Urp.Lit(new Color(0.22f, 0.48f, 0.20f), 0f, 0.15f));
                Ball(new Vector3(0f, height * 0.78f, 0f), new Vector3(4.6f, 4.2f, 4.6f) * s, leaf);
                Ball(new Vector3(1.3f * s, height * 0.62f, 0.6f * s), new Vector3(3.2f, 2.8f, 3.2f) * s, leaf);
                Ball(new Vector3(-1.2f * s, height * 0.66f, -0.7f * s), new Vector3(3.0f, 2.7f, 3.0f) * s, leaf);
                break;
            }
            case EdLamp: {
                var pole = EdMat("pole", () => Urp.Lit(new Color(0.45f, 0.47f, 0.5f), 0.6f, 0.5f));
                Cyl(new Vector3(0f, 4f, 0f), 0.09f, 8f, pole, Quaternion.Euler(0f, 0f, 90f));
                Cyl(new Vector3(0f, 7.9f, 1.1f), 0.07f, 2.4f, pole, Quaternion.Euler(0f, 90f, 0f));
                Box(new Vector3(0f, 7.85f, 2.2f), new Vector3(0.5f, 0.16f, 1.1f),
                    EdMat("lamphead", () => Urp.Unlit(new Color(1f, 0.92f, 0.72f))));
                break;
            }
            case EdGround: {
                Material mat;
                if (it.h == 0) mat = EdMat("tilegrass", () => {
                    var m = Urp.Lit(Color.white, 0f, 0.1f);
                    m.mainTexture = Resources.Load<Texture2D>("PeakRoad/textures/ground_grass");
                    m.mainTextureScale = new Vector2(4f, 4f);
                    return m;
                });
                else if (it.h == 1) mat = EdMat("tilestone",
                    () => Urp.PbrSurface("paving", Color.white, 6f, 0.25f, 0.55f));
                else mat = EdMat("tileasphalt",
                    () => Urp.PbrSurface("asphalt", Color.white, 8f, 0.2f, 0.45f));
                Box(new Vector3(0f, -0.18f, 0f), new Vector3(20f, 0.72f, 20f), mat);
                break;
            }
            case EdTrackStraight:
            case EdTrackStart: {
                var asphalt = EdMat("trackasphalt",
                    () => Urp.PbrSurface("asphalt", new Color(0.92f, 0.92f, 0.95f), 8f, 0.25f, 0.5f));
                Box(new Vector3(0f, -0.16f, 0f), new Vector3(14f, 0.88f, 28f), asphalt);
                var white = EdMat("linewhite", () => Urp.Lit(new Color(0.93f, 0.93f, 0.9f), 0f, 0.3f));
                var red = EdMat("kerbred", () => Urp.Lit(new Color(0.78f, 0.16f, 0.13f), 0f, 0.3f));
                foreach (float side in new[] { -1f, 1f }) {
                    Box(new Vector3(side * 6.55f, 0.32f, 0f), new Vector3(0.28f, 0.05f, 28f), white);
                    for (int i = 0; i < 8; i++)
                        Box(new Vector3(side * 7.25f, 0.28f, -12.25f + i * 3.5f),
                            new Vector3(0.7f, 0.12f, 3.5f), i % 2 == 0 ? red : white);
                }
                for (int i = 0; i < 4; i++)   // centre dashes
                    Box(new Vector3(0f, 0.32f, -10.5f + i * 7f), new Vector3(0.28f, 0.05f, 3.5f), white);
                if (it.t == EdTrackStart) {
                    // chequered start band + gantry
                    var black = EdMat("cheqblack", () => Urp.Lit(new Color(0.08f, 0.08f, 0.09f), 0f, 0.3f));
                    for (int ix = 0; ix < 7; ix++) for (int iz = 0; iz < 2; iz++)
                        Box(new Vector3(-6f + ix * 2f, 0.33f, -0.9f + iz * 1.8f),
                            new Vector3(2f, 0.05f, 1.8f), (ix + iz) % 2 == 0 ? white : black);
                    var steel = EdMat("gantry", () => Urp.Lit(new Color(0.55f, 0.58f, 0.62f), 0.7f, 0.55f));
                    foreach (float side in new[] { -1f, 1f })
                        Cyl(new Vector3(side * 7.6f, 3.5f, 0f), 0.22f, 7f, steel, Quaternion.Euler(0f, 0f, 90f));
                    Box(new Vector3(0f, 7.1f, 0f), new Vector3(16.4f, 0.7f, 0.5f), steel);
                    Box(new Vector3(0f, 6.35f, 0f), new Vector3(10f, 0.9f, 0.18f),
                        EdMat("banner", () => Urp.Lit(new Color(0.10f, 0.55f, 0.30f), 0f, 0.4f)));
                }
                break;
            }
            case EdTrackCurve: {
                // quarter annulus: inner radius 14, outer 28, centre at local
                // (-14, -14) so the piece fills its 28x28 footprint and joins a
                // straight coming from the south to one leaving to the east
                var asphalt = EdMat("trackasphalt",
                    () => Urp.PbrSurface("asphalt", new Color(0.92f, 0.92f, 0.95f), 8f, 0.25f, 0.5f));
                var mk = new MeshKit();
                const int seg = 18;
                var c = new Vector2(-14f, -14f);
                Vector3 P(float r, float a, float y) =>
                    new Vector3(c.x + Mathf.Cos(a) * r, y, c.y + Mathf.Sin(a) * r);
                for (int i = 0; i < seg; i++) {
                    float a0 = i / (float)seg * Mathf.PI / 2f, a1 = (i + 1) / (float)seg * Mathf.PI / 2f;
                    int v0 = mk.Vertex(P(14f, a0, 0.30f), new Vector2(0f, a0 * 3f));
                    int v1 = mk.Vertex(P(28f, a0, 0.30f), new Vector2(1f, a0 * 3f));
                    int v2 = mk.Vertex(P(14f, a1, 0.30f), new Vector2(0f, a1 * 3f));
                    int v3 = mk.Vertex(P(28f, a1, 0.30f), new Vector2(1f, a1 * 3f));
                    mk.Quad(v0, v1, v2, v3);   // Cross(outward, tangent) = up
                }
                // skirts down both radii + end caps: a flattened corner over
                // sloping ground must not show a floating slab edge
                for (int i = 0; i < seg; i++) {
                    float a0 = i / (float)seg * Mathf.PI / 2f, a1 = (i + 1) / (float)seg * Mathf.PI / 2f;
                    foreach (float r in new[] { 14f, 28f }) {
                        int v0 = mk.Vertex(P(r, a0, 0.30f), Vector2.zero);
                        int v1 = mk.Vertex(P(r, a0, -0.90f), Vector2.zero);
                        int v2 = mk.Vertex(P(r, a1, 0.30f), Vector2.zero);
                        int v3 = mk.Vertex(P(r, a1, -0.90f), Vector2.zero);
                        if (r < 20f) mk.Quad(v2, v3, v0, v1); else mk.Quad(v0, v1, v2, v3);
                    }
                }
                foreach (float a in new[] { 0f, Mathf.PI / 2f }) {
                    int v0 = mk.Vertex(P(14f, a, 0.30f), Vector2.zero);
                    int v1 = mk.Vertex(P(28f, a, 0.30f), Vector2.zero);
                    int v2 = mk.Vertex(P(14f, a, -0.90f), Vector2.zero);
                    int v3 = mk.Vertex(P(28f, a, -0.90f), Vector2.zero);
                    if (a < 1f) mk.Quad(v1, v3, v0, v2); else mk.Quad(v0, v2, v1, v3);
                }
                MeshKit.Object("curve", mk.Build("edcurve"), M(asphalt), root.transform);
                var white = EdMat("linewhite", () => Urp.Lit(new Color(0.93f, 0.93f, 0.9f), 0f, 0.3f));
                var red = EdMat("kerbred", () => Urp.Lit(new Color(0.78f, 0.16f, 0.13f), 0f, 0.3f));
                for (int i = 0; i < 9; i++) {
                    float a = (i + 0.5f) / 9f * Mathf.PI / 2f;
                    float yawDeg = -a * Mathf.Rad2Deg;
                    foreach (float r in new[] { 13.65f, 28.35f })
                        Box(new Vector3(c.x + Mathf.Cos(a) * r, 0.28f, c.y + Mathf.Sin(a) * r),
                            new Vector3(0.7f, 0.12f, 3.4f), i % 2 == 0 ? red : white, yawDeg);
                    Box(new Vector3(c.x + Mathf.Cos(a) * 21f, 0.33f, c.y + Mathf.Sin(a) * 21f),
                        new Vector3(0.28f, 0.05f, 2.6f), white, yawDeg);
                }
                break;
            }
        }
        return root;
    }

    // footprint ring around the ghost / selection
    void UpdateEdRing() {
        EdItem it = edGhostItem != null ? edGhostItem : edSelected != null ? edSelected.item : null;
        if (it == null) { if (edRing != null) edRing.SetActive(false); return; }
        if (edRing == null) {
            edRing = new GameObject("EdRing");
            edRing.transform.SetParent(edRoot, false);
            var mat = Urp.Unlit(new Color(0.3f, 0.9f, 1f));
            for (int i = 0; i < 4; i++) {
                var mk = new MeshKit();
                mk.Box(Vector3.zero, Vector3.one, Quaternion.identity);
                MeshKit.Object("edge", mk.Build("edring"), mat, edRing.transform);
            }
        }
        edRing.SetActive(true);
        var half = EdHalf(it.t) + new Vector2(0.6f, 0.6f);
        edRing.transform.localPosition = new Vector3(it.x, it.y + 0.25f, it.z);
        edRing.transform.localRotation = Quaternion.Euler(0f, it.r, 0f);
        // edges: +z, -z, +x, -x (unit boxes scaled)
        var e = new[] {
            (new Vector3(0f, 0f, half.y), new Vector3(half.x * 2f, 0.18f, 0.35f)),
            (new Vector3(0f, 0f, -half.y), new Vector3(half.x * 2f, 0.18f, 0.35f)),
            (new Vector3(half.x, 0f, 0f), new Vector3(0.35f, 0.18f, half.y * 2f)),
            (new Vector3(-half.x, 0f, 0f), new Vector3(0.35f, 0.18f, half.y * 2f)),
        };
        for (int i = 0; i < 4; i++) {
            var child = edRing.transform.GetChild(i);
            child.localPosition = e[i].Item1;
            child.localScale = e[i].Item2;
        }
    }

    // ------------------------------------------------------------ actions
    void ClearEdGhost() {
        edGhostItem = null;
        if (edGhostGo != null) { Destroy(edGhostGo); edGhostGo = null; }
        UpdateEdRing();
    }
    void SetEdGhost(Vector2 p) {
        if (edGhostItem == null)
            edGhostItem = new EdItem { t = edToolType, h = edToolH, r = 0f };
        edGhostItem.t = edToolType; edGhostItem.h = edToolH;
        // snap to 1 m so track pieces and tiles line up on empty land
        edGhostItem.x = Mathf.Round(p.x);
        edGhostItem.z = Mathf.Round(p.y);
        edGhostItem.y = EdGroundY(new Vector2(edGhostItem.x, edGhostItem.z));
        SnapEdGhost();   // join a placed circuit at its height, on its grid
        if (edGhostGo != null && edGhostBuiltType == edGhostItem.t && edGhostBuiltH == edGhostItem.h) {
            // drag: just move the preview, rebuilding meshes every frame would churn
            edGhostGo.transform.localPosition = new Vector3(edGhostItem.x, edGhostItem.y, edGhostItem.z);
            edGhostGo.transform.localRotation = Quaternion.Euler(0f, edGhostItem.r, 0f);
        } else {
            if (edGhostGo != null) Destroy(edGhostGo);
            edGhostGo = BuildEdItem(edGhostItem, true);
            edGhostBuiltType = edGhostItem.t; edGhostBuiltH = edGhostItem.h;
        }
        UpdateEdRing();
    }
    void PlaceEdGhost() {
        if (edGhostItem == null) return;
        if (edPlaced.Count >= EdLimit) { EdSay($"已放 {EdLimit} 件，已达上限"); return; }
        SnapEdGhost();
        EdPushUndo();
        var it = new EdItem {
            t = edGhostItem.t, x = edGhostItem.x, z = edGhostItem.z,
            y = edGhostItem.y, r = edGhostItem.r, h = edGhostItem.h,
        };
        edPlaced.Add(new EdPlaced { item = it, go = BuildEdItem(it, false) });
        EdSaveNow();
        EdSay($"已放 {EdPaletteNames[edTool]}（{edPlaced.Count} 件）");
    }
    void DeleteEdSelected() {
        if (edSelected == null) return;
        EdPushUndo();
        Destroy(edSelected.go);
        edPlaced.Remove(edSelected);
        edSelected = null;
        EdSaveNow();
        UpdateEdRing();
        EdSay("已删除");
    }
    void RotateEd(float deg) {
        if (edGhostItem != null) {
            edGhostItem.r = (edGhostItem.r + deg) % 360f;
            if (edGhostGo != null) Destroy(edGhostGo);
            edGhostGo = BuildEdItem(edGhostItem, true);
        } else if (edSelected != null) {
            EdPushUndo();
            edSelected.item.r = (edSelected.item.r + deg) % 360f;
            Destroy(edSelected.go);
            edSelected.go = BuildEdItem(edSelected.item, false);
            EdSaveNow();
        }
        UpdateEdRing();
    }
    void CycleEdH() {
        if (edGhostItem != null) {
            edToolH = (edToolH + 1) % 3;
            edGhostItem.h = edToolH;
            if (edGhostGo != null) Destroy(edGhostGo);
            edGhostGo = BuildEdItem(edGhostItem, true);
            edGhostBuiltType = edGhostItem.t; edGhostBuiltH = edGhostItem.h;
        } else if (edSelected != null && edSelected.item.t != EdLamp && !EdIsTrack(edSelected.item.t)) {
            EdPushUndo();
            edSelected.item.h = (edSelected.item.h + 1) % 3;
            Destroy(edSelected.go);
            edSelected.go = BuildEdItem(edSelected.item, false);
            EdSaveNow();
        }
        UpdateEdRing();
    }

    // ------------------------------------------------------------ height alignment
    // Track pieces are flat 28 m slabs. Taking each piece's height from the
    // terrain at its own centre made neighbouring pieces (above all the
    // corner curves, whose centres sit on different ground) meet at a step
    // and float/sink at the joints (lan, 2026-12-20). A connected circuit
    // must share ONE height: new pieces snap to a placed neighbour's height
    // (and to its 7 m grid, so straights and curve centres line up), and
    // saved circuits are flattened per connected component on load.
    static bool EdFlat(int t) => EdIsTrack(t) || t == EdGround;
    EdPlaced EdNeighbour(EdItem it, float maxDist = 46f) {
        EdPlaced best = null; float bestD = maxDist;
        foreach (var placed in edPlaced) {
            var o = placed.item;
            if (!EdFlat(o.t)) continue;
            float d = Vector2.Distance(new Vector2(it.x, it.z), new Vector2(o.x, o.z));
            if (d < bestD) { bestD = d; best = placed; }
        }
        return best;
    }
    void SnapEdGhost() {
        var it = edGhostItem;
        if (it == null || !EdFlat(it.t)) return;
        var near = EdNeighbour(it);
        if (near == null) return;
        it.y = near.item.y;   // same slab height as the circuit it joins
        // snap the centre onto the neighbour's 7 m grid (curve centres sit
        // 7 m off the straight grid) in the neighbour's rotated frame
        float rad = -near.item.r * Mathf.Deg2Rad;
        float dx = it.x - near.item.x, dz = it.z - near.item.z;
        var local = new Vector2(dx * Mathf.Cos(rad) - dz * Mathf.Sin(rad),
                                dx * Mathf.Sin(rad) + dz * Mathf.Cos(rad));
        local = new Vector2(Mathf.Round(local.x / 7f) * 7f, Mathf.Round(local.y / 7f) * 7f);
        float back = near.item.r * Mathf.Deg2Rad;
        it.x = near.item.x + local.x * Mathf.Cos(back) - local.y * Mathf.Sin(back);
        it.z = near.item.z + local.x * Mathf.Sin(back) + local.y * Mathf.Cos(back);
    }
    // one height per connected group of track/ground pieces; returns the
    // largest height step left between neighbours (0 = flat circuit)
    float FlattenEditorHeights() {
        var flat = edPlaced.FindAll(p => EdFlat(p.item.t));
        var seen = new HashSet<EdPlaced>();
        foreach (var start in flat) {
            if (!seen.Add(start)) continue;
            var group = new List<EdPlaced> { start };
            for (int i = 0; i < group.Count; i++)
                foreach (var o in flat)
                    if (!seen.Contains(o) &&
                        Vector2.Distance(new Vector2(group[i].item.x, group[i].item.z),
                                         new Vector2(o.item.x, o.item.z)) <= 46f) {
                        seen.Add(o); group.Add(o);
                    }
            if (group.Count < 2) continue;
            var ys = group.ConvertAll(p => p.item.y); ys.Sort();
            float y = ys[ys.Count / 2];   // median: least floating/sinking overall
            foreach (var p in group) {
                if (Mathf.Abs(p.item.y - y) < 0.001f) continue;
                p.item.y = y;
                if (p.go != null) { Destroy(p.go); p.go = BuildEdItem(p.item, false); }
            }
        }
        float worst = 0f;
        foreach (var a in flat) foreach (var b in flat)
            if (Vector2.Distance(new Vector2(a.item.x, a.item.z),
                                 new Vector2(b.item.x, b.item.z)) <= 46f)
                worst = Mathf.Max(worst, Mathf.Abs(a.item.y - b.item.y));
        return worst;
    }

    // ------------------------------------------------------------ driving hooks
    // local coordinates of p in an item's frame
    static Vector2 EdLocal(EdItem it, Vector2 p) {
        float rad = -it.r * Mathf.Deg2Rad;
        float dx = p.x - it.x, dz = p.y - it.z;
        return new Vector2(dx * Mathf.Cos(rad) - dz * Mathf.Sin(rad),
                           dx * Mathf.Sin(rad) + dz * Mathf.Cos(rad));
    }
    // drivable editor surface under p: track pieces (full speed) and ground
    // tiles (flat). Returns false when the car is not on one.
    bool EditorSurface(Vector2 p, float ys, out float h, out bool fast) {
        h = 0f; fast = false;
        if (SeaCircuitSurface(p, ys, out h)) { fast = true; return true; }
        bool found = false;
        foreach (var placed in edPlaced) {
            var it = placed.item;
            if (EdSolid(it.t)) continue;
            if (Mathf.Abs(p.x - it.x) > 34f || Mathf.Abs(p.y - it.z) > 34f) continue;
            if (ys < it.y - 3f || ys > it.y + 6f) continue;   // not under a bridge / far above
            var l = EdLocal(it, p);
            bool on;
            if (it.t == EdTrackCurve) {
                float rr = Vector2.Distance(l, new Vector2(-14f, -14f));
                on = rr >= 13.4f && rr <= 28.6f && l.x >= -14.6f && l.y >= -14.6f;
            } else {
                var half = EdHalf(it.t);
                on = Mathf.Abs(l.x) <= half.x + 0.4f && Mathf.Abs(l.y) <= half.y + 0.4f;
            }
            if (!on) continue;
            // overlapping pieces: take the surface nearest the car, not the
            // first in the list, so a joint never steps under the wheels
            float candH = it.y + (EdIsTrack(it.t) ? 0.32f : 0.20f);
            if (found && Mathf.Abs(candH - ys) >= Mathf.Abs(h - ys)) continue;
            h = candH;
            fast = EdIsTrack(it.t) || (it.t == EdGround && it.h == 2);
            found = true;
        }
        return found;
    }
    // solid editor items push the car out like real buildings; returns the
    // outward normal of the deepest push, or zero
    Vector2 EditorCollide(ref Vector2 p, float ys, float radius) {
        Vector2 best = Vector2.zero; float bestPush = 0f;
        foreach (var placed in edPlaced) {
            var it = placed.item;
            if (!EdSolid(it.t)) continue;
            if (ys > it.y + EdHeight(it) - 0.5f) continue;    // flying over it
            if (Mathf.Abs(p.x - it.x) > 40f || Mathf.Abs(p.y - it.z) > 40f) continue;
            var half = EdHalf(it.t);
            var l = EdLocal(it, p);
            var cl = new Vector2(Mathf.Clamp(l.x, -half.x, half.x), Mathf.Clamp(l.y, -half.y, half.y));
            var d = l - cl;
            float dist = d.magnitude;
            Vector2 pushLocal;
            if (dist > 1e-4f) {
                if (dist >= radius) continue;
                pushLocal = d / dist * (radius - dist);
            } else {
                // centre inside the footprint: push out through the nearest side
                float px = half.x - Mathf.Abs(l.x), pz = half.y - Mathf.Abs(l.y);
                pushLocal = px < pz
                    ? new Vector2(Mathf.Sign(l.x == 0 ? 1f : l.x) * (px + radius), 0f)
                    : new Vector2(0f, Mathf.Sign(l.y == 0 ? 1f : l.y) * (pz + radius));
            }
            float rad = it.r * Mathf.Deg2Rad;
            var push = new Vector2(pushLocal.x * Mathf.Cos(rad) - pushLocal.y * Mathf.Sin(rad),
                                   pushLocal.x * Mathf.Sin(rad) + pushLocal.y * Mathf.Cos(rad));
            p += push;
            if (push.sqrMagnitude >= bestPush) {
                bestPush = push.sqrMagnitude;
                best = push.normalized;
            }
        }
        return best;
    }

    // ------------------------------------------------------------ input + camera
    Rect[] edPaletteRects = new Rect[EdPaletteNames.Length];
    Rect edBtnDone, edBtnUndo, edBtnClear, edBtnRotate, edBtnH, edBtnDelete, edBtnPlace;
    Vector2 edLastTouch; bool edTouching; float edPinchDist;
    bool edClearArmed;

    // screen point (pixels, top-left origin) -> game coordinates on the ground
    bool EdScreenToGround(Vector2 px, out Vector2 p) {
        p = Vector2.zero;
        if (cam == null) return false;
        var ray = cam.ScreenPointToRay(new Vector3(px.x, Screen.height - px.y, 0f));
        float groundY = EdGroundY(edCentre);
        // ray is in render coordinates; the world is shifted by -origin
        var originRender = new Vector3(edCentre.x, groundY, edCentre.y) - origin;
        var plane = new Plane(Vector3.up, originRender);
        if (!plane.Raycast(ray, out float enter)) return false;
        var hit = ray.GetPoint(enter) + origin;
        p = new Vector2(hit.x, hit.z);
        return true;
    }

    void EditorInput() {
        if (Input.GetKeyDown(KeyCode.Escape)) { ExitEditor(); return; }
        var points = new List<Vector2>();
        bool began = false;
        for (int i = 0; i < Input.touchCount; i++) {
            var t = Input.GetTouch(i);
            if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled) continue;
            points.Add(new Vector2(t.position.x, Screen.height - t.position.y));
            if (t.phase == TouchPhase.Began) began = true;
        }
        if (Input.touchCount == 0 && Input.GetMouseButton(0)) {
            points.Add(new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y));
            began = Input.GetMouseButtonDown(0);
        }
        // mouse wheel zoom (desktop / autoshot)
        float wheel = Input.GetAxis("Mouse ScrollWheel");
        if (Mathf.Abs(wheel) > 0.001f)
            edDist = Mathf.Clamp(edDist * (1f - wheel * 0.8f), 45f, 520f);

        if (points.Count == 2) {
            float d = Vector2.Distance(points[0], points[1]);
            var mid = (points[0] + points[1]) / 2f;
            if (edPinchDist > 0f && d > 0f) {
                edDist = Mathf.Clamp(edDist * edPinchDist / d, 45f, 520f);
                EdPan(mid - edLastTouch);
            }
            edPinchDist = d; edLastTouch = mid; edTouching = true;
            return;
        }
        edPinchDist = 0f;
        if (points.Count == 0) { edTouching = false; return; }
        var p = points[0];
        if (began) {
            edLastTouch = p; edTouching = true;
            if (EditorTap(p)) return;
            // tap on the ground: move the ghost there, or select an item
            if (EdScreenToGround(p, out var g)) {
                if (edTool > 0) SetEdGhost(g);
                else EdSelectAt(g);
            }
            return;
        }
        if (!edTouching) { edLastTouch = p; edTouching = true; return; }
        var delta = p - edLastTouch;
        edLastTouch = p;
        if (delta.sqrMagnitude < 0.01f) return;
        if (edTool > 0 && edGhostItem != null) {
            if (EdScreenToGround(p, out var g)) SetEdGhost(g);
        } else EdPan(delta);
    }
    // drag delta in pixels -> move the camera centre the other way
    void EdPan(Vector2 deltaPx) {
        float metresPerPx = edDist * 1.15f / Mathf.Max(1f, Screen.height);
        edCentre += new Vector2(-deltaPx.x, -deltaPx.y) * metresPerPx;
    }
    void EdSelectAt(Vector2 g) {
        EdPlaced best = null; float bestD = 1e9f;
        foreach (var placed in edPlaced) {
            var it = placed.item;
            var half = EdHalf(it.t);
            var l = EdLocal(it, g);
            if (Mathf.Abs(l.x) > half.x + 2f || Mathf.Abs(l.y) > half.y + 2f) continue;
            float d = Vector2.Distance(g, new Vector2(it.x, it.z));
            if (d < bestD) { bestD = d; best = placed; }
        }
        edSelected = best;
        UpdateEdRing();
        if (best != null) EdSay("已选物件：旋转 / 高度 / 删除");
    }

    bool EditorTap(Vector2 p) {
        for (int i = 0; i < edPaletteRects.Length; i++) {
            if (!Hud.Contains(edPaletteRects[i], p)) continue;
            edTool = i; edClearArmed = false;
            if (i == 0) { ClearEdGhost(); EdSay("拖动视角，点物件选中"); }
            else {
                edToolType = EdPaletteType[i]; edToolH = EdPaletteH[i];
                edSelected = null;
                SetEdGhost(edCentre);
                EdSay($"拖动地面放下「{EdPaletteNames[i]}」，点放置确认");
            }
            return true;
        }
        if (Hud.Contains(edBtnDone, p)) { ExitEditor(); return true; }
        if (Hud.Contains(edBtnUndo, p)) {
            if (edUndo.Count > 0) {
                string json = edUndo[edUndo.Count - 1];
                edUndo.RemoveAt(edUndo.Count - 1);
                EdRestore(json);
                EdSay("已撤销");
            } else EdSay("没有可撤销的");
            return true;
        }
        if (Hud.Contains(edBtnClear, p)) {
            if (!edClearArmed) { edClearArmed = true; EdSay("再点一次清空我的建造"); }
            else {
                edClearArmed = false;
                EdPushUndo();
                foreach (var placed in edPlaced) Destroy(placed.go);
                edPlaced.Clear(); edSelected = null;
                EdSaveNow(); UpdateEdRing();
                EdSay("已清空（可撤销）");
            }
            return true;
        }
        if (Hud.Contains(edBtnRotate, p)) { RotateEd(45f); return true; }
        if (Hud.Contains(edBtnH, p)) { CycleEdH(); return true; }
        if (Hud.Contains(edBtnDelete, p)) { DeleteEdSelected(); return true; }
        if (Hud.Contains(edBtnPlace, p)) { PlaceEdGhost(); return true; }
        return false;
    }

    // top-down oblique camera, north up; called after PlaceCar so it wins
    void EditorCamera() {
        if (cam == null) return;
        float gy = EdGroundY(edCentre);
        var centre = new Vector3(edCentre.x, gy, edCentre.y);
        var pos = centre + new Vector3(0f, edDist * 0.82f, -edDist * 0.57f);
        cam.transform.position = pos - origin;
        cam.transform.LookAt(centre - origin);
        cam.fieldOfView = 55f;
    }

    // ------------------------------------------------------------ drawing
    void DrawEditor() {
        float eL = Hud.SafeL + 10f, eR = Hud.W - Hud.SafeR - 10f;
        float top = Hud.SafeT + 8f, bottom = Hud.H - Hud.SafeB - 8f;
        Hud.TextShadow = TextShadow;
        // title + count
        Hud.Glass(eL, top, 210f, 40f, 14f);
        Hud.Text(eL + 14f, top + 26f, "建造城市", Hud.Cjk, 16f, Hud.Label);
        Hud.Text(eL + 196f, top + 26f, $"{edPlaced.Count}/{EdLimit} 件", Hud.Cjk, 12f, Sec, 1);
        // top right: undo / clear / done
        edBtnDone = EdButton(eR - 76f, top, 76f, 40f, "完成", Hud.Blue, true);
        edBtnClear = EdButton(eR - 76f - 84f, top, 76f, 40f, edClearArmed ? "确认清空" : "清空",
                              edClearArmed ? Hud.Red : Hud.Alpha(Color.white, 0.14f), edClearArmed);
        edBtnUndo = EdButton(eR - 76f - 168f, top, 76f, 40f, "撤销",
                             Hud.Alpha(Color.white, 0.14f), false);
        // right side actions for the ghost / selection
        float ay = top + 56f;
        bool hasGhost = edGhostItem != null, hasSel = edSelected != null;
        edBtnRotate = EdButton(eR - 76f, ay, 76f, 40f, "旋转", Hud.Alpha(Color.white, 0.14f), false);
        string hLabel = hasGhost || hasSel ? EdHLabel() : "高度";
        edBtnH = EdButton(eR - 76f, ay + 48f, 76f, 40f, hLabel, Hud.Alpha(Color.white, 0.14f), false);
        edBtnDelete = EdButton(eR - 76f, ay + 96f, 76f, 40f, "删除",
                               hasSel ? Hud.Red : Hud.Alpha(Color.white, 0.08f), hasSel);
        edBtnPlace = EdButton(eR - 92f, ay + 144f, 92f, 48f, "放置",
                              hasGhost ? Hud.Green : Hud.Alpha(Color.white, 0.08f), hasGhost);
        // hint / message
        if (edMsgT > 0f) {
            edMsgT -= Time.unscaledDeltaTime;
            float w = Hud.Width(edMsg, Hud.Cjk, 13f, false) + 28f;
            Hud.Glass(Hud.W / 2f - w / 2f, top + 4f, w, 34f, 17f);
            Hud.Text(Hud.W / 2f, top + 26f, edMsg, Hud.Cjk, 13f, Hud.Label, 0);
        }
        // palette along the bottom
        int n = EdPaletteNames.Length;
        float gap = 6f;
        float bw = (eR - eL - gap * (n - 1)) / n;
        float by = bottom - 52f;
        for (int i = 0; i < n; i++) {
            float bx = eL + i * (bw + gap);
            bool sel = edTool == i;
            Hud.Glass(bx, by, bw, 52f, 14f, sel ? Hud.Kind.ButtonOn : Hud.Kind.Panel);
            Hud.Text(bx + bw / 2f, by + 33f, EdPaletteNames[i], Hud.Cjk,
                     EdPaletteNames[i].Length > 3 ? 13f : 15f, Hud.Label, 0);
            edPaletteRects[i] = Hud.Px(bx, by, bw, 52f);
        }
        Hud.TextShadow = 0f;
    }
    string EdHLabel() {
        var it = edGhostItem != null ? edGhostItem : edSelected.item;
        if (it.t == EdGround) return new[] { "草坪", "石道", "沥青" }[Mathf.Clamp(it.h, 0, 2)];
        if (EdIsTrack(it.t) || it.t == EdLamp) return "高度";
        return "高度 " + new[] { "低", "中", "高" }[Mathf.Clamp(it.h, 0, 2)];
    }
    Rect EdButton(float x, float y, float w, float h, string label, Color fill, bool strong) {
        Hud.Round(x, y, w, h, 14f, fill);
        Hud.Text(x + w / 2f, y + h / 2f + 6f, label, Hud.Cjk, 15f, Hud.Label, 0);
        return Hud.Px(x, y, w, h);
    }

    // ------------------------------------------------------------ autoshot sample
    // A hand-built circuit + buildings on the open grass in front of Chunsun
    // (Shenzhen frame), for the CI editor screenshot. Never saved.
    public string EditorTestScene() {
        if (world == null) return "editor: no world";
        if (!edLoaded) LoadEditor();
        edNoSave = true;
        // ShenzhenToWorld was captured at load, before the floating origin
        // shifted ShenzhenRoot: TransformPoint would give render coordinates
        var fwd = world.ShenzhenToWorld.MultiplyVector(Vector3.forward);
        float frameYaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
        void Add(int t, float sx, float sz, float rot, int h) {
            var w = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(sx, 0f, sz));
            var it = new EdItem {
                t = t, x = w.x, z = w.z, r = rot + frameYaw, h = h,
                y = EdGroundY(new Vector2(w.x, w.z)),
            };
            edPlaced.Add(new EdPlaced { item = it, go = BuildEdItem(it, false) });
        }
        // a small loop on the 28 m grid: west/east straights x=600/698,
        // north/south straights z=-1120/-1218, curves filling the corners
        Add(EdTrackStart, 600f, -1155f, 0f, 0);
        Add(EdTrackStraight, 600f, -1183f, 0f, 0);
        Add(EdTrackCurve, 607f, -1127f, 270f, 0);    // NW: arms south + east
        Add(EdTrackStraight, 635f, -1120f, 90f, 0);
        Add(EdTrackStraight, 663f, -1120f, 90f, 0);
        Add(EdTrackCurve, 691f, -1127f, 0f, 0);      // NE: arms south + west
        Add(EdTrackStraight, 698f, -1155f, 0f, 0);
        Add(EdTrackStraight, 698f, -1183f, 0f, 0);
        Add(EdTrackCurve, 691f, -1211f, 90f, 0);     // SE: arms north + west
        Add(EdTrackStraight, 663f, -1218f, 90f, 0);
        Add(EdTrackStraight, 635f, -1218f, 90f, 0);
        Add(EdTrackCurve, 607f, -1211f, 180f, 0);    // SW: arms north + east
        Add(EdGlass, 649f, -1169f, 0f, 1);
        Add(EdHome, 552f, -1169f, 0f, 1);
        Add(EdGround, 628f, -1252f, 0f, 0);
        Add(EdGround, 652f, -1252f, 0f, 1);
        Add(EdGround, 676f, -1252f, 0f, 2);
        Add(EdTree, 584f, -1100f, 0f, 1);
        Add(EdTree, 722f, -1240f, 0f, 2);
        Add(EdLamp, 586f, -1155f, 90f, 0);
        var c = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(649f, 0f, -1169f));
        x = c.x; z = c.z;
        EnterEditor();
        edCentre = new Vector2(c.x, c.z);
        edDist = 260f;
        edTool = 8; edToolType = EdTrackStraight; edToolH = 0;
        SetEdGhost(edCentre + new Vector2(-85f, -55f));
        // save round-trip check (in memory only)
        string json = EdSnapshot();
        var back = JsonUtility.FromJson<EdSave>(json);
        int roundTrip = back != null && back.items != null ? back.items.Count : -1;
        float flatStep = FlattenEditorHeights();
        var startW = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(600f, 0f, -1155f));
        bool onTrack = EditorSurface(new Vector2(startW.x, startW.z), EdGroundY(new Vector2(startW.x, startW.z)) + 1f,
                                     out float surfH, out bool fast);
        return $"editor: {edPlaced.Count} items, save round-trip {roundTrip}, " +
               $"surface on start straight ok={onTrack} fast={fast} h={surfH:0.0} flat={flatStep:0.00}";
    }
    public void EditorTestDrive() {
        var w = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(600f, 0f, -1183f));
        x = w.x; z = w.z;
        var fwd = world.ShenzhenToWorld.MultiplyVector(Vector3.forward);
        yaw = Mathf.Atan2(fwd.x, fwd.z);
        v = 0f; state = State.Free; msg = null;
        Recentre(true);
        PlaceCar(0, true);
    }
    public void EditorTestExit() {
        // leave the sample standing for the driving shot, but stop saving
        ExitEditor();
        edNoSave = true;
    }
}
