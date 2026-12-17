using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;

// Road signs on the merged world (direction signs, street-name plates, speed limits), placed
// offline by hk-race/tools/unity_bake/road_signs.py from OSM and checked by read/tools/signscan.py:
//   Corridor/sign_models   SGM1: the sign structures (posts, cantilevers, gantries) modelled in
//                          Blender (sign_models.py); local frame: origin at the foot, +z = travel
//   Corridor/signs         SGN1: per sign its structures (model, position, yaw) and panels (centre,
//                          face normal yaw, size, atlas page and UV rect)
//   PeakRoad/signs/sign_atlas_0, _1   the faces (page 0 direction signs, page 1 plates and discs)
// Load re-checks every sign against the game's own road, building, pier and water queries (the
// bake ran on the same data, so a failure means stale data) and drops failures, counted per rule.
// Structures are drawn GPU-instanced near the car (the street-lamp pattern); panels are merged into
// one mesh per cell (fronts with the atlas, backs and edges galvanised steel), shown by distance.
public class RoadSigns : MonoBehaviour {
    public Transform follow;                       // the car: structures and panels are drawn around it

    // validity rules: the same constants as road_signs.py (validate, hit_road, hit_deck,
    // clearance_ok) and signscan.py (road_hit, deck_hit, bld_hit, overhead_block)
    const float RoadMargin = 0.3f;        // half(t) + 0.3 + r of a non-tunnel carriageway
    const float RoadBelow = 0.5f, RoadAbove = 0.5f;   // surface in [foot - 0.5, top + 0.5]
    const float DeckMargin = 0.8f;        // half(t) + 0.8 + r of a bridge deck
    const float DeckBelow = 1.0f, DeckAbove = 0.5f;   // deck in [foot - 1.0, top + 0.5]
    const float BuildingMargin = 0.3f;    // inside or within 0.3 m of a footprint
    const float PierMargin = 0.2f;        // NearPier(foot, r + 0.2), runtime only
    const float GantryBelow = 3f;         // gantry legs extend 3 m below the reference height
    const float PanelHalfThick = 0.03f;   // panels are 0.06 m thick
    const int DiscSides = 24;

    // draw distances (plan budgets): direction structures and panels 1500 m, the rest 450 m,
    // both x Urp.DetailScale
    const float FarRadius = 1500f, NearRadius = 450f;
    const float InstCell = 256f, NearPanelCell = 256f, FarPanelCell = 1024f;

    public static readonly string[] Rules = { "road", "building", "deck", "water", "photo", "pier", "bounds" };
    enum Rule { Road, Building, Deck, Water, Photo, Pier, Bounds }
    public static readonly string[] Kinds = { "direction", "street", "speed" };

    class Model {
        public string name; public byte mount; public float span, height;
        public Vector3[] legs;        // x, z, radius
        public Mesh mesh;
    }
    struct Inst { public byte model; public Vector3 p; public float yaw; }
    struct Panel { public byte page, shape, twoSided, overhead; public Vector3 c; public float yaw, w, h; public Vector4 uv; }

    // what AutoShot needs to frame a sign
    public struct SignView {
        public int id, kind, region;
        public Vector3 anchor;                    // the sign's road centreline at its station (surface height)
        public float travelYaw;                   // radians, the travel direction served
        public Vector3 panelCentre; public Vector2 panelSize; public float panelYaw;   // first panel; yaw = face normal
    }

    readonly List<Model> models = new List<Model>();
    readonly List<SignView> kept = new List<SignView>();
    readonly int[,] counts = new int[3, 2];
    readonly int[] dropped = new int[Rules.Length];
    Texture2D[] pages = new Texture2D[0];
    Material[] faceMats = new Material[0];
    Material steel;
    bool drawOn, loaded;
    float loadMs;
    int instances, modelsUsed, panelCount;

    // instances per draw class (0 near, 1 far) and 256 m cell: one matrix list per model
    readonly Dictionary<Vector2Int, List<Matrix4x4>[]>[] instCells = { new Dictionary<Vector2Int, List<Matrix4x4>[]>(), new Dictionary<Vector2Int, List<Matrix4x4>[]>() };
    Matrix4x4[][] buf = new Matrix4x4[0][];
    int[] bufN = new int[0];
    // panel meshes: (draw class, cell centre, object)
    readonly List<(int cls, Vector2 c, GameObject go, Mesh mesh)> panelCells = new List<(int, Vector2, GameObject, Mesh)>();

    public int Count(int kind, int region) => counts[kind, region];
    public int Dropped(string rule) { int k = Array.IndexOf(Rules, rule); return k < 0 ? 0 : dropped[k]; }
    public int Total => kept.Count;
    public int PanelCells => panelCells.Count;

    bool visible = true;
    // false: no structures or panels drawn (autoshot's with/without A/B)
    public bool Visible {
        get => visible;
        set {
            visible = value;
            if (!value) foreach (var p in panelCells) p.go.SetActive(false);
            next = 0f;                                   // Update re-toggles the cells by distance
            if (value && follow == null) foreach (var p in panelCells) p.go.SetActive(true);
        }
    }

    public string Report =>
        $"{kept.Count} signs (direction {counts[0, 0] + counts[0, 1]}, street {counts[1, 0] + counts[1, 1]}, speed {counts[2, 0] + counts[2, 1]}; " +
        $"Shenzhen {counts[0, 0] + counts[1, 0] + counts[2, 0]}, Hong Kong {counts[0, 1] + counts[1, 1] + counts[2, 1]}), " +
        $"structures {instances} instances of {modelsUsed} models, panels {panelCount} in {panelCells.Count} cells; " +
        $"dropped road {dropped[0]} building {dropped[1]} deck {dropped[2]} water {dropped[3]} photo {dropped[4]} pier {dropped[5]} bounds {dropped[6]}; " +
        $"own {OwnBytes / (1024f * 1024f):0.0} MB; {loadMs:0} ms";

    // the signs' own memory: atlases, structure and panel meshes, instance matrices
    public long OwnBytes {
        get {
            long n = 0;
            foreach (var t in pages) if (t != null) n += Profiler.GetRuntimeMemorySizeLong(t);
            foreach (var m in models) if (m.mesh != null) n += Profiler.GetRuntimeMemorySizeLong(m.mesh);
            foreach (var p in panelCells) if (p.mesh != null) n += Profiler.GetRuntimeMemorySizeLong(p.mesh);
            n += (long)instances * 64 + kept.Count * 64;
            return n;
        }
    }

    // ------------------------------------------------------------ load
    public void Load(CorridorWorld w, OpenRoads szCity) {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var ma = Resources.Load<TextAsset>("Corridor/sign_models");
        var sa = Resources.Load<TextAsset>("Corridor/signs");
        if (ma == null || sa == null) { Debug.LogWarning("RoadSigns: no sign data"); return; }
        ReadModels(CorridorWorld.Gunzip(ma.bytes)); Resources.UnloadAsset(ma);
        var b = CorridorWorld.Gunzip(sa.bytes); Resources.UnloadAsset(sa);
        if (b.Length < 12 || b[0] != 'S' || b[1] != 'G' || b[2] != 'N' || b[3] != '1') { Debug.LogWarning("RoadSigns: signs is not SGN1"); return; }

        int n = BitConverter.ToInt32(b, 4), nPages = BitConverter.ToUInt16(b, 8), o = 12;
        pages = new Texture2D[nPages]; faceMats = new Material[nPages];
        for (int k = 0; k < nPages; k++) {
            int len = b[o]; string path = System.Text.Encoding.UTF8.GetString(b, o + 1, len); o += 1 + len;
            pages[k] = Resources.Load<Texture2D>(path);
            if (pages[k] == null) Debug.LogWarning("RoadSigns: atlas missing: " + path);
            faceMats[k] = Urp.Lit(Color.white, 0f, 0.35f);
            faceMats[k].mainTexture = pages[k] != null ? pages[k] : Texture2D.whiteTexture;
        }
        // galvanised steel (LampPole.mat) for the structures and the panels' backs and edges,
        // with GPU instancing so the instanced variants are in the build
        steel = new Material(Resources.Load<Material>("PeakRoad/materials/LampPole")) { enableInstancing = true };

        var structs = new List<Inst>(); var panels = new List<Panel>();
        var kits = new Dictionary<(int cls, Vector2Int cell), PanelKit>();
        var used = new bool[models.Count];
        for (int si = 0; si < n; si++) {
            int kind = b[o], region = b[o + 1], ns = b[o + 2], np = b[o + 3];
            int id = BitConverter.ToInt32(b, o + 4);
            var anchor = new Vector3(BitConverter.ToSingle(b, o + 8), BitConverter.ToSingle(b, o + 12), BitConverter.ToSingle(b, o + 16));
            float travelYaw = BitConverter.ToSingle(b, o + 20);
            o += 24;
            structs.Clear(); panels.Clear();
            for (int k = 0; k < ns; k++, o += 20)
                structs.Add(new Inst { model = b[o], p = new Vector3(BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8), BitConverter.ToSingle(b, o + 12)), yaw = BitConverter.ToSingle(b, o + 16) });
            for (int k = 0; k < np; k++, o += 44)
                panels.Add(new Panel {
                    page = b[o], shape = b[o + 1], twoSided = b[o + 2], overhead = b[o + 3],
                    c = new Vector3(BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8), BitConverter.ToSingle(b, o + 12)),
                    yaw = BitConverter.ToSingle(b, o + 16), w = BitConverter.ToSingle(b, o + 20), h = BitConverter.ToSingle(b, o + 24),
                    uv = new Vector4(BitConverter.ToSingle(b, o + 28), BitConverter.ToSingle(b, o + 32), BitConverter.ToSingle(b, o + 36), BitConverter.ToSingle(b, o + 40)) });
            if (kind > 2 || region > 1) continue;
            int bad = Validate(w, szCity, anchor, structs, panels);
            if (bad >= 0) { dropped[bad]++; continue; }

            counts[kind, region]++;
            int cls = kind == 0 ? 1 : 0;           // direction signs: far class
            foreach (var s in structs) {
                if (s.model >= models.Count) continue;
                var cell = new Vector2Int(Mathf.FloorToInt(s.p.x / InstCell), Mathf.FloorToInt(s.p.z / InstCell));
                if (!instCells[cls].TryGetValue(cell, out var lists)) instCells[cls][cell] = lists = new List<Matrix4x4>[models.Count];
                if (lists[s.model] == null) lists[s.model] = new List<Matrix4x4>();
                lists[s.model].Add(Matrix4x4.TRS(s.p, Quaternion.Euler(0f, s.yaw * Mathf.Rad2Deg, 0f), Vector3.one));
                used[s.model] = true; instances++;
            }
            float pc = cls == 1 ? FarPanelCell : NearPanelCell;
            foreach (var p in panels) {
                if (p.page >= nPages) continue;
                var key = (cls, new Vector2Int(Mathf.FloorToInt(p.c.x / pc), Mathf.FloorToInt(p.c.z / pc)));
                if (!kits.TryGetValue(key, out var kit)) kits[key] = kit = new PanelKit();
                kit.Add(p); panelCount++;
            }
            var view = new SignView { id = id, kind = kind, region = region, anchor = anchor, travelYaw = travelYaw };
            if (panels.Count > 0) { view.panelCentre = panels[0].c; view.panelSize = new Vector2(panels[0].w, panels[0].h); view.panelYaw = panels[0].yaw; }
            kept.Add(view);
        }
        foreach (var u in used) if (u) modelsUsed++;

        foreach (var kv in kits) {
            float pc = kv.Key.cls == 1 ? FarPanelCell : NearPanelCell;
            var mesh = kv.Value.Build("sign panels", nPages, out var subPages);
            var mats = new Material[subPages.Count];
            for (int k = 0; k < mats.Length; k++) mats[k] = subPages[k] < 0 ? steel : faceMats[subPages[k]];
            var go = new GameObject($"Signs {kv.Key.cls} {kv.Key.cell.x},{kv.Key.cell.y}");
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterials = mats;
            r.shadowCastingMode = ShadowCastingMode.Off;
            go.layer = Urp.NoReflectLayer;
            mesh.UploadMeshData(true);             // static: drop the CPU copy
            panelCells.Add((kv.Key.cls, new Vector2((kv.Key.cell.x + 0.5f) * pc, (kv.Key.cell.y + 0.5f) * pc), go, mesh));
        }

        buf = new Matrix4x4[models.Count][]; bufN = new int[models.Count];
        for (int k = 0; k < models.Count; k++) buf[k] = used[k] ? new Matrix4x4[1023] : null;
        // no instanced draws on the Null graphics device (smoke runs -nographics), as the lamps
        drawOn = SystemInfo.supportsInstancing && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;
        loaded = true;
        loadMs = (float)sw.Elapsed.TotalMilliseconds;
        Debug.Log("RoadSigns: " + Report);
    }

    void ReadModels(byte[] b) {
        if (b.Length < 8 || b[0] != 'S' || b[1] != 'G' || b[2] != 'M' || b[3] != '1') { Debug.LogWarning("RoadSigns: sign_models is not SGM1"); return; }
        int n = BitConverter.ToInt32(b, 4), o = 8;
        for (int i = 0; i < n; i++) {
            var m = new Model();
            int len = b[o]; m.name = System.Text.Encoding.UTF8.GetString(b, o + 1, len); o += 1 + len;
            m.mount = b[o]; int nLegs = b[o + 1]; o += 4;
            m.span = BitConverter.ToSingle(b, o); m.height = BitConverter.ToSingle(b, o + 4); o += 20;   // + mountY0, mountY1, mountX
            m.legs = new Vector3[nLegs];
            for (int k = 0; k < nLegs; k++, o += 12) m.legs[k] = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
            int nv = BitConverter.ToInt32(b, o), ni = BitConverter.ToInt32(b, o + 4); o += 8;
            var pos = new Vector3[nv]; var nrm = new Vector3[nv]; var idx = new int[ni];
            for (int k = 0; k < nv; k++, o += 12) pos[k] = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
            for (int k = 0; k < nv; k++, o += 12) nrm[k] = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
            Buffer.BlockCopy(b, o, idx, 0, ni * 4); o += ni * 4;
            m.mesh = new Mesh { name = m.name };
            if (nv > 65535) m.mesh.indexFormat = IndexFormat.UInt32;
            m.mesh.vertices = pos; m.mesh.normals = nrm; m.mesh.triangles = idx;   // clockwise from outside (sign_models.py)
            m.mesh.RecalculateBounds();
            m.mesh.UploadMeshData(true);
            models.Add(m);
        }
    }

    // ------------------------------------------------------------ validity rules (plan: Shared spec)
    // Samples: every leg/post disc with its radius, over [foot, top]; for roadside panels 5 points
    // along the panel's ground projection over [bottom, top]. Returns the first failed rule, or -1.
    int Validate(CorridorWorld w, OpenRoads szCity, Vector3 anchor, List<Inst> structs, List<Panel> panels) {
        // the deck rule applies when the sign's own road at the station is a ground road
        bool ownGround = !w.SurfaceHit(new Vector2(anchor.x, anchor.z), 0f, anchor.y - 1f, anchor.y + 1f, -1, out int own, out _, out _) || w.RoadIsGround(own);
        float span = 0f;
        foreach (var s in structs) {
            if (s.model >= models.Count) continue;
            var m = models[s.model];
            if (m.mount == 2) span = m.span;
            var f = new Vector2(s.p.x, s.p.z);
            if (!w.InBounds(f)) return (int)Rule.Bounds;
            if (w.IsPhoto(f)) return (int)Rule.Photo;
            if (w.IsWater(f)) return (int)Rule.Water;
        }
        // building: legs and roadside panel samples
        foreach (var s in structs) {
            if (s.model >= models.Count) continue;
            var rot = Quaternion.Euler(0f, s.yaw * Mathf.Rad2Deg, 0f);
            foreach (var leg in models[s.model].legs)
                if (InBuilding(w, szCity, Leg(s, rot, leg))) return (int)Rule.Building;
        }
        var q = new Vector2[5];
        foreach (var p in panels) {
            if (p.overhead != 0) continue;
            PanelSamples(p, q);
            foreach (var x in q) if (InBuilding(w, szCity, x)) return (int)Rule.Building;
        }
        // road and deck: legs; road: roadside panel samples; clearance under overhead panels
        foreach (var s in structs) {
            if (s.model >= models.Count) continue;
            var m = models[s.model];
            var rot = Quaternion.Euler(0f, s.yaw * Mathf.Rad2Deg, 0f);
            float foot = s.p.y - (m.mount == 2 ? GantryBelow : 0f), top = s.p.y + m.height;
            foreach (var leg in m.legs) {
                var x = Leg(s, rot, leg);
                if (w.SurfaceHit(x, RoadMargin + leg.z, foot - RoadBelow, top + RoadAbove, -1, out _, out _, out _)) return (int)Rule.Road;
                if (ownGround && w.SurfaceHit(x, DeckMargin + leg.z, foot - DeckBelow, top + DeckAbove, -1, out _, out bool deck, out _) && deck) return (int)Rule.Deck;
            }
        }
        foreach (var p in panels) {
            float bottom = p.c.y - p.h * 0.5f, top = p.c.y + p.h * 0.5f;
            PanelSamples(p, q);
            foreach (var x in q) {
                if (p.overhead != 0) { if (!w.OverheadClear(x, bottom, top, span)) return (int)Rule.Road; }
                else if (w.SurfaceHit(x, RoadMargin, bottom - RoadBelow, top + RoadAbove, -1, out _, out _, out _)) return (int)Rule.Road;
            }
        }
        // piers are placed at run time (CorridorWorld.LoadRoads): reported, not part of smoke's ok
        foreach (var s in structs) {
            if (s.model >= models.Count) continue;
            var rot = Quaternion.Euler(0f, s.yaw * Mathf.Rad2Deg, 0f);
            foreach (var leg in models[s.model].legs)
                if (w.NearPier(Leg(s, rot, leg), leg.z + PierMargin)) return (int)Rule.Pier;
        }
        return -1;
    }

    static Vector2 Leg(Inst s, Quaternion rot, Vector3 leg) {
        var d = rot * new Vector3(leg.x, 0f, leg.y);
        return new Vector2(s.p.x + d.x, s.p.z + d.z);
    }

    // ends, quarters and centre along the panel's width (perpendicular to its face normal)
    static void PanelSamples(Panel p, Vector2[] q) {
        var along = new Vector2(Mathf.Cos(p.yaw), -Mathf.Sin(p.yaw));
        var c = new Vector2(p.c.x, p.c.z);
        for (int k = 0; k < 5; k++) q[k] = c + along * (p.w * 0.5f * (k * 0.5f - 1f));
    }

    // Hong Kong footprints (buildings.bytes) and lan's Shenzhen footprints, the latter tested on a
    // copy in lan's frame (WorldToShenzhen = ShenzhenRoot.InverseTransformPoint at load, fixed
    // under the floating origin)
    static bool InBuilding(CorridorWorld w, OpenRoads szCity, Vector2 p) {
        if (w.NearBuilding(p, BuildingMargin)) return true;
        if (szCity == null) return false;
        var l3 = w.WorldToShenzhen.MultiplyPoint3x4(new Vector3(p.x, 0f, p.y));
        var lp = new Vector2(l3.x, l3.z);
        return szCity.Collide(ref lp, BuildingMargin) != Vector2.zero;
    }

    // ------------------------------------------------------------ queries
    // The kept sign of `kind` (-1: any) nearest to `near` (world x, z) within maxDist of its anchor
    // that serves traffic heading within 60 degrees of fwd (fwd = zero: any direction).
    public bool Find(Vector2 near, Vector2 fwd, int kind, float maxDist, out SignView v) {
        v = default; float best = maxDist * maxDist; bool found = false;
        bool dir = fwd.sqrMagnitude > 1e-8f; if (dir) fwd.Normalize();
        foreach (var s in kept) {
            if (kind >= 0 && s.kind != kind) continue;
            float dd = (new Vector2(s.anchor.x, s.anchor.z) - near).sqrMagnitude;
            if (dd > best) continue;
            if (dir && Vector2.Dot(new Vector2(Mathf.Sin(s.travelYaw), Mathf.Cos(s.travelYaw)), fwd) < 0.5f) continue;
            best = dd; v = s; found = true;
        }
        return found;
    }

    // ------------------------------------------------------------ drawing
    float next;
    void Update() {
        if (!loaded || !visible || follow == null || Time.time < next) return;
        next = Time.time + 0.25f;
        var lp = transform.InverseTransformPoint(follow.position);
        var p = new Vector2(lp.x, lp.z);
        float rn = NearRadius * Urp.DetailScale + NearPanelCell * 0.71f, rf = FarRadius * Urp.DetailScale + FarPanelCell * 0.71f;
        foreach (var c in panelCells) {
            float r = c.cls == 1 ? rf : rn;
            bool on = (c.c - p).sqrMagnitude < r * r;
            if (c.go.activeSelf != on) c.go.SetActive(on);
        }
    }

    void LateUpdate() {
        if (!drawOn || !visible || follow == null) return;
        var c = transform.InverseTransformPoint(follow.position);
        var p = new Vector2(c.x, c.z);
        var toRender = transform.localToWorldMatrix;
        for (int cls = 0; cls < 2; cls++) {
            float radius = (cls == 1 ? FarRadius : NearRadius) * Urp.DetailScale, reach = radius + InstCell * 0.71f;
            int R = Mathf.CeilToInt(radius / InstCell), cx = Mathf.FloorToInt(p.x / InstCell), cz = Mathf.FloorToInt(p.y / InstCell);
            for (int dz = -R; dz <= R; dz++)
                for (int dx = -R; dx <= R; dx++) {
                    if (!instCells[cls].TryGetValue(new Vector2Int(cx + dx, cz + dz), out var lists)) continue;
                    var cc = new Vector2((cx + dx + 0.5f) * InstCell, (cz + dz + 0.5f) * InstCell);
                    if ((cc - p).sqrMagnitude > reach * reach) continue;
                    for (int k = 0; k < lists.Length; k++) {
                        var l = lists[k]; if (l == null) continue;
                        var bk = buf[k];
                        foreach (var m in l) {
                            bk[bufN[k]++] = toRender * m;
                            if (bufN[k] == bk.Length) Draw(k);
                        }
                    }
                }
        }
        for (int k = 0; k < bufN.Length; k++) if (bufN[k] > 0) Draw(k);
    }

    void Draw(int k) {
        Graphics.DrawMeshInstanced(models[k].mesh, 0, steel, buf[k], bufN[k], null, ShadowCastingMode.Off, false, Urp.NoReflectLayer);
        bufN[k] = 0;
    }

    // ------------------------------------------------------------ unload
    // destroys the meshes, materials and panel objects and releases the atlases (call
    // Resources.UnloadUnusedAssets after it to free them); the counts stay for Report
    public void Unload() {
        drawOn = false; loaded = false;
        foreach (var p in panelCells) { if (p.go != null) Destroy(p.go); if (p.mesh != null) Destroy(p.mesh); }
        panelCells.Clear();
        foreach (var m in models) if (m.mesh != null) Destroy(m.mesh);
        models.Clear();
        foreach (var m in faceMats) if (m != null) Destroy(m);
        faceMats = new Material[0];
        if (steel != null) Destroy(steel);
        steel = null;
        foreach (var t in pages) if (t != null) Resources.UnloadAsset(t);
        pages = new Texture2D[0];
        foreach (var d in instCells) d.Clear();
        buf = new Matrix4x4[0][]; bufN = new int[0];
        instances = 0;
    }

    void OnDestroy() => Unload();

    // ------------------------------------------------------------ panel meshes
    // Fronts face the panel's yaw (towards oncoming traffic) with the atlas rect; backs are steel,
    // or the face again (read the right way round) on two-sided plates; edges steel.
    class PanelKit {
        readonly List<Vector3> v = new List<Vector3>(), nr = new List<Vector3>();
        readonly List<Vector2> uv = new List<Vector2>();
        readonly Dictionary<int, List<int>> sub = new Dictionary<int, List<int>>();   // page, -1 steel

        List<int> Sub(int k) { if (!sub.TryGetValue(k, out var l)) sub[k] = l = new List<int>(); return l; }

        int V(Vector3 p, Vector3 n, Vector2 u) { v.Add(p); nr.Add(n); uv.Add(u); return v.Count - 1; }

        // triangle a, b, c turned so its front (clockwise, Unity) faces n
        void Tri(List<int> t, int a, int b, int c, Vector3 n) {
            if (Vector3.Dot(Vector3.Cross(v[b] - v[a], v[c] - v[a]), n) < 0f) { int x = b; b = c; c = x; }
            t.Add(a); t.Add(b); t.Add(c);
        }

        void Quad(int k, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud) {
            var t = Sub(k);
            int ia = V(a, n, ua), ib = V(b, n, ub), ic = V(c, n, uc), id = V(d, n, ud);
            Tri(t, ia, ib, ic, n); Tri(t, ia, ic, id, n);
        }

        public void Add(Panel p) {
            var n = new Vector3(Mathf.Sin(p.yaw), 0f, Mathf.Cos(p.yaw));
            var right = Vector3.Cross(Vector3.up, -n);   // the viewer's right, looking at the front
            var up = Vector3.up;
            var F = p.c + n * PanelHalfThick; var B = p.c - n * PanelHalfThick;
            float u0 = p.uv.x, v0 = p.uv.y, u1 = p.uv.z, v1 = p.uv.w;
            int back = p.twoSided != 0 ? p.page : -1;
            if (p.shape == 1) { Disc(p, n, right, F, B, back); return; }
            float hw = p.w * 0.5f, hh = p.h * 0.5f;
            var r = right * hw; var h = up * hh;
            Quad(p.page, F - r - h, F - r + h, F + r + h, F + r - h, n,
                 new Vector2(u0, v0), new Vector2(u0, v1), new Vector2(u1, v1), new Vector2(u1, v0));
            // from behind the viewer's left is +right: u0 there, so the text reads correctly
            Quad(back, B + r - h, B + r + h, B - r + h, B - r - h, -n,
                 new Vector2(u0, v0), new Vector2(u0, v1), new Vector2(u1, v1), new Vector2(u1, v0));
            var z = Vector2.zero;
            Quad(-1, F - r + h, B - r + h, B + r + h, F + r + h, up, z, z, z, z);
            Quad(-1, F - r - h, B - r - h, B + r - h, F + r - h, -up, z, z, z, z);
            Quad(-1, F - r - h, B - r - h, B - r + h, F - r + h, -right, z, z, z, z);
            Quad(-1, F + r - h, B + r - h, B + r + h, F + r + h, right, z, z, z, z);
        }

        void Disc(Panel p, Vector3 n, Vector3 right, Vector3 F, Vector3 B, int back) {
            float rad = p.w * 0.5f, du = p.uv.z - p.uv.x, dv = p.uv.w - p.uv.y;
            var uc = new Vector2(p.uv.x + du * 0.5f, p.uv.y + dv * 0.5f);
            var tf = Sub(p.page); var tb = Sub(back);
            int cf = V(F, n, uc), cb = V(B, -n, back >= 0 ? uc : Vector2.zero);
            int f0 = v.Count;
            for (int k = 0; k < DiscSides; k++) {
                float a = k * (2f * Mathf.PI / DiscSides), ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                var d = right * ca + Vector3.up * sa;
                V(F + d * rad, n, new Vector2(p.uv.x + du * (0.5f + 0.5f * ca), p.uv.y + dv * (0.5f + 0.5f * sa)));
                V(B + d * rad, -n, back >= 0 ? new Vector2(p.uv.x + du * (0.5f - 0.5f * ca), p.uv.y + dv * (0.5f + 0.5f * sa)) : Vector2.zero);
            }
            for (int k = 0; k < DiscSides; k++) {
                int a = f0 + 2 * k, b = f0 + 2 * ((k + 1) % DiscSides);
                Tri(tf, cf, a, b, n);
                Tri(tb, cb, a + 1, b + 1, -n);
                float m0 = (k + 0.5f) * (2f * Mathf.PI / DiscSides);
                var rn = right * Mathf.Cos(m0) + Vector3.up * Mathf.Sin(m0);
                Quad(-1, v[a], v[b], v[b + 1], v[a + 1], rn, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            }
        }

        // one submesh per page used, then steel; subPages[i] = page of submesh i (-1 steel)
        public Mesh Build(string name, int nPages, out List<int> subPages) {
            var m = new Mesh { name = name };
            if (v.Count > 65535) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(v); m.SetNormals(nr); m.SetUVs(0, uv);
            subPages = new List<int>();
            for (int k = 0; k < nPages; k++) if (sub.ContainsKey(k)) subPages.Add(k);
            if (sub.ContainsKey(-1)) subPages.Add(-1);
            m.subMeshCount = subPages.Count;
            for (int i = 0; i < subPages.Count; i++) m.SetTriangles(sub[subPages[i]], i);
            m.RecalculateBounds();
            return m;
        }
    }
}
