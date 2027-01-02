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
    // supports and tunnel tubes (road_signs.py SUPPORT_TOL .. TUBE_TOP, signscan.py): every leg's
    // foot within 0.3 m of its ground (the nearest ground carriageway's surface within 5 m of its
    // edge, else Ground; gantry: ground in [foot - 0.3, reference + 1]) or of its own bridge deck
    // (SGN1 support byte 1: posts and cantilever poles in the deck's barrier, counted by their
    // axis in the road rule); no leg or panel within half + 1.5 m of a tunnel carriageway over
    // [surface - 0.5, surface + 6.1]
    const float SupportTol = 0.3f, SupportNear = 5f, GantryUp = 1f, DeckReach = 0.5f;
    const float TubeSide = 1.5f, TubeTop = 6.1f;
    const float PanelHalfThick = 0.03f;   // panels are 0.06 m thick
    const int DiscSides = 24;

    // draw distances (plan budgets): direction structures and panels 1500 m, the rest 450 m,
    // both x Urp.DetailScale
    const float FarRadius = 1500f, NearRadius = 450f;
    // panel cells: one mesh per cell and atlas page (backs and edges use the page's steel block),
    // so a cell costs one draw call; near cells 512 m (about 8 within the 450 m radius + a cell)
    const float InstCell = 256f, NearPanelCell = 512f, FarPanelCell = 1024f;

    public static readonly string[] Rules = { "road", "building", "deck", "support", "tunnel", "water", "photo", "pier", "bounds", "barrier" };
    enum Rule { Road, Building, Deck, Support, Tunnel, Water, Photo, Pier, Bounds, Barrier }
    public static readonly string[] Kinds = { "direction", "street", "speed" };

    class Model {
        public string name; public byte mount; public float span, height;
        public float mountY0, mountY1, mountX;   // panel mount band / lateral mount point (local)
        public float frontDepth;   // support extent toward approaching traffic at the panel (local +z half-depth)
        public Vector3[] legs;        // x, z, radius
        public Mesh mesh;
    }
    struct Inst { public byte model; public bool deck; public Vector3 p; public float yaw; }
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
    int instances, modelsUsed, panelCount, gantryConverted;

    // instances per draw class (0 near, 1 far) and 256 m cell: one matrix list per model
    readonly Dictionary<Vector2Int, List<Matrix4x4>[]>[] instCells = { new Dictionary<Vector2Int, List<Matrix4x4>[]>(), new Dictionary<Vector2Int, List<Matrix4x4>[]>() };
    Matrix4x4[][] buf = new Matrix4x4[0][];
    int[] bufN = new int[0];
    // panel meshes: (draw class, cell centre, object)
    readonly List<(int cls, Vector2 c, GameObject go, Mesh mesh, int tris)> panelCells = new List<(int, Vector2, GameObject, Mesh, int)>();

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
        $"structures {instances} instances of {modelsUsed} models ({gantryConverted} direction signs on gantries), panels {panelCount} in {panelCells.Count} cells; " +
        $"dropped road {dropped[0]} building {dropped[1]} deck {dropped[2]} support {dropped[3]} tunnel {dropped[4]} water {dropped[5]} photo {dropped[6]} pier {dropped[7]} bounds {dropped[8]} barrier {dropped[9]}; " +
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

        int n = BitConverter.ToInt32(b, 4), nPages = BitConverter.ToUInt16(b, 8), flags = BitConverter.ToUInt16(b, 10), o = 12;
        pages = new Texture2D[nPages]; faceMats = new Material[nPages];
        var steelUv = (flags & 1) != 0 ? new Vector2[nPages] : null;   // flags bit 0: the page's steel block uv
        for (int k = 0; k < nPages; k++) {
            int len = b[o]; string path = System.Text.Encoding.UTF8.GetString(b, o + 1, len); o += 1 + len;
            if (steelUv != null) { steelUv[k] = new Vector2(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4)); o += 8; }
            pages[k] = Resources.Load<Texture2D>(path);
            if (pages[k] == null) Debug.LogWarning("RoadSigns: atlas missing: " + path);
            // panels are drawn 2x, so the same atlas texels cover 4x the area
            // and read blurry: bias one mip finer and filter 16x anisotropic
            // (bandwidth only, no extra resident texture memory)
            else { pages[k].mipMapBias = -1f; pages[k].anisoLevel = 16; }
            faceMats[k] = Urp.Lit(Color.white, 0f, 0.35f);
            faceMats[k].mainTexture = pages[k] != null ? pages[k] : Texture2D.whiteTexture;
        }
        // galvanised steel (LampPole.mat) for the structures and the panels' backs and edges,
        // with GPU instancing so the instanced variants are in the build
        steel = new Material(Resources.Load<Material>("PeakRoad/materials/LampPole")) { enableInstancing = true };

        float msTex = (float)sw.Elapsed.TotalMilliseconds;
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
                structs.Add(new Inst { model = b[o], deck = b[o + 1] == 1, p = new Vector3(BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8), BitConverter.ToSingle(b, o + 12)), yaw = BitConverter.ToSingle(b, o + 16) });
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
            // user request: signs 2x bigger, and direction signs mounted on
            // gantry frames (路牌要放在龙门架上). Panels double in width/height
            // about their bottom edge (clearance underneath unchanged). The
            // old fixed structure stretch (1.4, 1.9, 1.4) left every panel
            // hanging metres below its mount band - an empty gantry truss
            // with the sign floating under it - so each structure is now
            // scaled per sign to put its mount band centre on the panel
            // centre (legs stay planted: post/cantilever legs sit at local
            // x = 0, gantry legs only move out if the panel is wider than
            // the span).
            for (int k = 0; k < panels.Count; k++) {
                var p = panels[k];
                p.c.y += p.h * 0.5f; p.w *= 2f; p.h *= 2f;
                if (kind == 1) p.twoSided = 1;   // street plates read from both sides
                panels[k] = p;
            }
            if (kind == 0 && panels.Count > 0 &&
                TryGantry(w, szCity, anchor, travelYaw, structs, panels, out var gStructs, out var gPanels)) {
                structs = gStructs; panels = gPanels; gantryConverted++;
            }
            // Support always BEHIND the face: from approaching traffic nothing
            // may cross the panel. The baked centre offset (post 0.09 m,
            // cantilever 0.15 m, gantry 0.57 m) is less than the scaled
            // support half-depth (post radius, arm 0.17 m, truss 0.60 m, all
            // x the 1.2 structure z scale), and a converted gantry panel sat
            // at the truss centre with only a fixed 0.45 m push - so posts
            // and truss chords showed through the face. Push each panel
            // along its front normal until its back clears the deepest
            // support by 5 cm: centre distance from the structure plane =
            // frontDepth * 1.2 + half panel thickness + 0.05.
            for (int k = 0; k < panels.Count; k++) {
                var p = panels[k];
                var nrm = new Vector3(Mathf.Sin(p.yaw), 0f, Mathf.Cos(p.yaw));
                if (kind == 1 && structs.Count > 0) {
                    // street plate: centre the panel on the post plane; the post
                    // top ends at the panel bottom (StructScale), so it blocks
                    // neither face of the double-sided plate
                    p.c -= nrm * Vector3.Dot(p.c - structs[0].p, nrm);
                    panels[k] = p;
                    continue;
                }
                float push = 0f;
                foreach (var s in structs) {
                    if (s.model >= models.Count) continue;
                    float need = models[s.model].frontDepth * 1.2f + PanelHalfThick + 0.05f;
                    float have = Vector3.Dot(p.c - s.p, nrm);
                    push = Mathf.Max(push, need - have);
                }
                if (push > 0f) { p.c += nrm * push; panels[k] = p; }
            }
            int cls = kind == 0 ? 1 : 0;           // direction signs: far class
            foreach (var s in structs) {
                if (s.model >= models.Count) continue;
                var cell = new Vector2Int(Mathf.FloorToInt(s.p.x / InstCell), Mathf.FloorToInt(s.p.z / InstCell));
                if (!instCells[cls].TryGetValue(cell, out var lists)) instCells[cls][cell] = lists = new List<Matrix4x4>[models.Count];
                if (lists[s.model] == null) lists[s.model] = new List<Matrix4x4>();
                lists[s.model].Add(Matrix4x4.TRS(s.p, Quaternion.Euler(0f, s.yaw * Mathf.Rad2Deg, 0f),
                                                 StructScale(s, panels, kind)));
                used[s.model] = true; instances++;
            }
            float pc = cls == 1 ? FarPanelCell : NearPanelCell;
            foreach (var p in panels) {
                if (p.page >= nPages) continue;
                var key = (cls, new Vector2Int(Mathf.FloorToInt(p.c.x / pc), Mathf.FloorToInt(p.c.z / pc)));
                if (!kits.TryGetValue(key, out var kit)) kits[key] = kit = new PanelKit(steelUv);
                kit.Add(p); panelCount++;
            }
            var view = new SignView { id = id, kind = kind, region = region, anchor = anchor, travelYaw = travelYaw };
            if (panels.Count > 0) { view.panelCentre = panels[0].c; view.panelSize = new Vector2(panels[0].w, panels[0].h); view.panelYaw = panels[0].yaw; }
            kept.Add(view);
        }
        foreach (var u in used) if (u) modelsUsed++;
        float msCheck = (float)sw.Elapsed.TotalMilliseconds;

        foreach (var kv in kits) {
            float pc = kv.Key.cls == 1 ? FarPanelCell : NearPanelCell;
            var mesh = kv.Value.Build("sign panels", nPages, out var subPages, out int tris);
            var mats = new Material[subPages.Count];
            for (int k = 0; k < mats.Length; k++) mats[k] = subPages[k] < 0 ? steel : faceMats[subPages[k]];
            var go = new GameObject($"Signs {kv.Key.cls} {kv.Key.cell.x},{kv.Key.cell.y}");
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterials = mats;
            r.shadowCastingMode = ShadowCastingMode.Off;
            go.layer = Urp.NoReflectLayer;
            mesh.UploadMeshData(true);             // static: drop the CPU copy
            panelCells.Add((kv.Key.cls, new Vector2((kv.Key.cell.x + 0.5f) * pc, (kv.Key.cell.y + 0.5f) * pc), go, mesh, tris));
        }

        buf = new Matrix4x4[models.Count][]; bufN = new int[models.Count];
        for (int k = 0; k < models.Count; k++) buf[k] = used[k] ? new Matrix4x4[1023] : null;
        // no instanced draws on the Null graphics device (smoke runs -nographics), as the lamps
        drawOn = SystemInfo.supportsInstancing && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;
        loaded = true;
        loadMs = (float)sw.Elapsed.TotalMilliseconds;
        Debug.Log("RoadSigns: " + Report + $" (models + atlases {msTex:0} ms, read + check {msCheck - msTex:0} ms, panel meshes {loadMs - msCheck:0} ms)");
    }

    void ReadModels(byte[] b) {
        if (b.Length < 8 || b[0] != 'S' || b[1] != 'G' || b[2] != 'M' || b[3] != '1') { Debug.LogWarning("RoadSigns: sign_models is not SGM1"); return; }
        int n = BitConverter.ToInt32(b, 4), o = 8;
        for (int i = 0; i < n; i++) {
            var m = new Model();
            int len = b[o]; m.name = System.Text.Encoding.UTF8.GetString(b, o + 1, len); o += 1 + len;
            m.mount = b[o]; int nLegs = b[o + 1]; o += 4;
            m.span = BitConverter.ToSingle(b, o); m.height = BitConverter.ToSingle(b, o + 4);
            m.mountY0 = BitConverter.ToSingle(b, o + 8); m.mountY1 = BitConverter.ToSingle(b, o + 12);
            m.mountX = BitConverter.ToSingle(b, o + 16); o += 20;
            m.legs = new Vector3[nLegs];
            for (int k = 0; k < nLegs; k++, o += 12) m.legs[k] = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
            int nv = BitConverter.ToInt32(b, o), ni = BitConverter.ToInt32(b, o + 4); o += 8;
            var pos = new Vector3[nv]; var nrm = new Vector3[nv]; var idx = new int[ni];
            for (int k = 0; k < nv; k++, o += 12) pos[k] = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
            for (int k = 0; k < nv; k++, o += 12) nrm[k] = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
            Buffer.BlockCopy(b, o, idx, 0, ni * 4); o += ni * 4;
            // support half-depth at the panel: a post's shaft radius, else the
            // arm/truss extent inside the mount band (measured from the mesh:
            // cantilever arm 0.17 m, gantry truss 0.60 m)
            if (m.mount == 0) {
                m.frontDepth = 0f;
                foreach (var leg in m.legs) m.frontDepth = Mathf.Max(m.frontDepth, leg.z);
            } else {
                m.frontDepth = 0f;
                foreach (var v in pos)
                    if (v.y >= m.mountY0 - 0.3f && v.y <= m.mountY1 + 0.3f)
                        m.frontDepth = Mathf.Max(m.frontDepth, Mathf.Abs(v.z));
            }
            m.mesh = new Mesh { name = m.name };
            if (nv > 65535) m.mesh.indexFormat = IndexFormat.UInt32;
            m.mesh.vertices = pos; m.mesh.normals = nrm; m.mesh.triangles = idx;   // clockwise from outside (sign_models.py)
            m.mesh.RecalculateBounds();
            m.mesh.UploadMeshData(true);
            models.Add(m);
            Array.Resize(ref modelTris, models.Count); modelTris[models.Count - 1] = ni / 3;
        }
    }

    // Direction signs on gantry frames: replace the post/cantilever with the
    // narrowest gantry model that spans the (doubled) panel, centred on the
    // road anchor, panel centred on the truss at its existing clearance.
    // The converted sign must pass the same validity rules; where the legs
    // would land in a carriageway/building/water (or off a bridge deck) the
    // original mount stays. Already-gantry signs keep their structure and
    // just get the aligned scale below.
    bool TryGantry(CorridorWorld w, OpenRoads szCity, Vector3 anchor, float travelYaw,
                   List<Inst> structs, List<Panel> panels,
                   out List<Inst> gStructs, out List<Panel> gPanels) {
        gStructs = null; gPanels = null;
        foreach (var s in structs)
            if (s.model < models.Count && models[s.model].mount == 2) return false;
        bool deck = structs.Count > 0 && structs[0].deck;
        // panels centred over the road, side by side if there are several
        float totalW = 0f;
        foreach (var p in panels) totalW += p.w + 0.4f;
        totalW -= 0.4f;
        var right = new Vector3(Mathf.Cos(travelYaw), 0f, -Mathf.Sin(travelYaw));
        for (int mi = 0; mi < models.Count; mi++) {
            var m = models[mi];
            if (m.mount != 2 || m.span < totalW + 4f) continue;
            var gs = new List<Inst> { new Inst {
                model = (byte)mi, deck = deck,
                p = new Vector3(anchor.x, anchor.y, anchor.z), yaw = travelYaw } };
            var gp = new List<Panel>();
            float xOff = -totalW * 0.5f;
            foreach (var p0 in panels) {
                var p = p0;
                var c = new Vector3(anchor.x, p.c.y, anchor.z) + right * (xOff + p.w * 0.5f);
                // keep the panel's clearance: bottom at least 5.5 m over the road
                c.y = Mathf.Max(c.y, anchor.y + 5.5f + p.h * 0.5f);
                p.c = c; p.overhead = 1;
                gp.Add(p);
                xOff += p.w + 0.4f;
            }
            if (Validate(w, szCity, anchor, gs, gp) < 0) {
                gStructs = gs; gPanels = gp; return true;
            }
        }
        return false;
    }

    // Per-sign structure scale aligning the mount band centre with the first
    // panel's centre, so the doubled panel sits on its post/arm/truss instead
    // of floating below it. X: cantilever arm end reaches the panel centre;
    // gantry span only widens past the panel; posts just thicken a little.
    Vector3 StructScale(Inst s, List<Panel> panels, int kind) {
        var m = models[s.model];
        if (panels.Count == 0) return Vector3.one;
        var p = panels[0];
        float mountC = (m.mountY0 + m.mountY1) * 0.5f;
        float sy = mountC > 0.1f ? Mathf.Clamp((p.c.y - s.p.y) / mountC, 0.7f, 2.2f) : 1f;
        // street plates: the post top ends exactly at the panel bottom, so
        // the pole blocks neither face of the double-sided plate (panel
        // bottom is typically 2.2 m over the foot, sy ~0.58 on post_76).
        // Other post signs: the post top must not rise above the panel top.
        if (m.mount == 0 && m.height > 0.1f) {
            float top = kind == 1 ? p.c.y - p.h * 0.5f : p.c.y + p.h * 0.5f;
            sy = Mathf.Min(sy, Mathf.Max(0.35f, (top - s.p.y) / m.height));
        }
        float sx = 1.2f;
        if (m.mount == 1 && Mathf.Abs(m.mountX) > 0.1f) {
            // panel centre in the structure's local frame (x lateral)
            var d = p.c - s.p;
            float lx = d.x * Mathf.Cos(s.yaw) - d.z * Mathf.Sin(s.yaw);
            sx = Mathf.Clamp(Mathf.Abs(lx / m.mountX), 0.8f, 2.2f);
        } else if (m.mount == 2) {
            sx = Mathf.Max(1f, (p.w + 2f) / Mathf.Max(m.span, 1f));
        }
        return new Vector3(sx, sy, 1.2f);
    }

    // ------------------------------------------------------------ validity rules (plan: Shared spec)
    // Samples: every leg/post disc with its radius, over [foot, top]; for roadside panels 5 points
    // along the panel's ground projection over [bottom, top]. Returns the first failed rule, or -1.
    int Validate(CorridorWorld w, OpenRoads szCity, Vector3 anchor, List<Inst> structs, List<Panel> panels) {
        float span = 0f;
        foreach (var s in structs) {
            if (s.model >= models.Count) continue;
            var m = models[s.model];
            if (m.mount == 2) span = m.span;
            var f = new Vector2(s.p.x, s.p.z);
            if (!w.InBounds(f)) return (int)Rule.Bounds;
            if (w.IsPhoto(f)) return (int)Rule.Photo;
            if (!s.deck && w.IsWater(f)) return (int)Rule.Water;     // a deck-mounted foot stands on the deck
        }
        // support: every leg on its ground or its own deck
        foreach (var s in structs) {
            if (s.model >= models.Count) continue;
            var m = models[s.model];
            var rot = Quaternion.Euler(0f, s.yaw * Mathf.Rad2Deg, 0f);
            bool gantry = m.mount == 2;
            float foot = s.p.y - (gantry ? GantryBelow : 0f);
            foreach (var leg in m.legs) {
                var x = Leg(s, rot, leg);
                if (s.deck) {
                    if (!w.DeckAt(x, DeckReach, foot, SupportTol)) return (int)Rule.Support;
                    // road-fix-2 removed this leg's parapet sample (merge/diverge gore): drop the
                    // sign rather than leave its pole alone where cars cross (sign_rf2_check.py)
                    if (!w.DeckBarrierDrawn(x, foot)) return (int)Rule.Barrier;
                    continue;
                }
                float g = w.SignGround(x, s.p.y, SupportNear);
                if (gantry ? g < foot - SupportTol || g > s.p.y + GantryUp : Mathf.Abs(g - foot) > SupportTol) return (int)Rule.Support;
            }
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
        // road and deck: legs (a deck-mounted leg stands in the barrier: its axis counts, and it is
        // on a deck by design); road: roadside panel samples; clearance under overhead panels
        foreach (var s in structs) {
            if (s.model >= models.Count) continue;
            var m = models[s.model];
            var rot = Quaternion.Euler(0f, s.yaw * Mathf.Rad2Deg, 0f);
            float foot = s.p.y - (m.mount == 2 ? GantryBelow : 0f), top = s.p.y + m.height;
            foreach (var leg in m.legs) {
                var x = Leg(s, rot, leg);
                if (w.SurfaceHit(x, RoadMargin + (s.deck ? 0f : leg.z), foot - RoadBelow, top + RoadAbove, -1, out _, out _, out _)) return (int)Rule.Road;
                if (!s.deck && w.SurfaceHit(x, DeckMargin + leg.z, foot - DeckBelow, top + DeckAbove, -1, out _, out bool deck, out _) && deck) return (int)Rule.Deck;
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
        // tunnel tubes: legs over [foot, top], panel samples over [bottom, top]
        foreach (var s in structs) {
            if (s.model >= models.Count) continue;
            var m = models[s.model];
            var rot = Quaternion.Euler(0f, s.yaw * Mathf.Rad2Deg, 0f);
            float foot = s.p.y - (m.mount == 2 ? GantryBelow : 0f), top = s.p.y + m.height;
            foreach (var leg in m.legs)
                if (w.InTunnelTube(Leg(s, rot, leg), TubeSide + leg.z, TubeTop, foot, top)) return (int)Rule.Tunnel;
        }
        foreach (var p in panels) {
            PanelSamples(p, q);
            foreach (var x in q)
                if (w.InTunnelTube(x, TubeSide, TubeTop, p.c.y - p.h * 0.5f, p.c.y + p.h * 0.5f)) return (int)Rule.Tunnel;
        }
        // piers are placed at run time (CorridorWorld.LoadRoads): reported, not part of smoke's ok;
        // a deck-mounted leg stands on the deck above them
        foreach (var s in structs) {
            if (s.model >= models.Count || s.deck) continue;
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
            if (c.go.activeSelf) r += 90f;   // night21 hysteresis, same as buildings/trees: guard DetailScale steps shrank the near radius 112 m and panels toggled every 0.25 s
            bool on = (c.c - p).sqrMagnitude < r * r;
            if (c.go.activeSelf != on) c.go.SetActive(on);
        }
    }

    void LateUpdate() {
        lastDraws = 0; lastTris = 0; frameDraws = 0; frameTris = 0;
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
        lastDraws = frameDraws; lastTris = frameTris;
    }

    void Draw(int k) {
        Graphics.DrawMeshInstanced(models[k].mesh, 0, steel, buf[k], bufN[k], null, ShadowCastingMode.Off, false, Urp.NoReflectLayer);
        frameDraws++; frameTris += (long)bufN[k] * modelTris[k];
        bufN[k] = 0;
    }

    // what the signs themselves submitted in the last frame (before camera culling of the panel
    // cells): instanced batches + one draw per submesh of every active panel cell, and triangles.
    // AutoShot logs it next to the full-view A/B, which also moves with streaming and traffic.
    int frameDraws, lastDraws; long frameTris, lastTris;
    int[] modelTris = new int[0];
    public string FrameStats {
        get {
            int cells = 0, subs = 0; long tris = 0;
            foreach (var p in panelCells) if (p.go != null && p.go.activeInHierarchy) { cells++; subs += p.mesh.subMeshCount; tris += p.tris; }
            return $"{lastDraws + subs} draw calls ({lastDraws} instanced, {subs} in {cells} panel cells), {(lastTris + tris) / 1e3f:0.0}k triangles";
        }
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
        buf = new Matrix4x4[0][]; bufN = new int[0]; modelTris = new int[0];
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
        readonly Vector2[] steelUv;          // per page: the steel block (null: a separate steel submesh)
        public PanelKit(Vector2[] steelUv) { this.steelUv = steelUv; }
        int page;                            // the page of the panel being added
        // backs and edges: the page's steel block (one material per cell), else the steel submesh
        int SteelSub => steelUv != null ? page : -1;
        Vector2 SteelUv => steelUv != null ? steelUv[page] : Vector2.zero;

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
            page = p.page;
            int back = p.twoSided != 0 ? p.page : SteelSub;
            if (p.shape == 1) { Disc(p, n, right, F, B, back, p.twoSided != 0); return; }
            float hw = p.w * 0.5f, hh = p.h * 0.5f;
            var r = right * hw; var h = up * hh;
            Quad(p.page, F - r - h, F - r + h, F + r + h, F + r - h, n,
                 new Vector2(u0, v0), new Vector2(u0, v1), new Vector2(u1, v1), new Vector2(u1, v0));
            // from behind the viewer's left is +right: u0 there, so the text reads correctly
            var z = SteelUv;
            if (p.twoSided != 0)
                Quad(back, B + r - h, B + r + h, B - r + h, B - r - h, -n,
                     new Vector2(u0, v0), new Vector2(u0, v1), new Vector2(u1, v1), new Vector2(u1, v0));
            else Quad(back, B + r - h, B + r + h, B - r + h, B - r - h, -n, z, z, z, z);
            int e = SteelSub;
            Quad(e, F - r + h, B - r + h, B + r + h, F + r + h, up, z, z, z, z);
            Quad(e, F - r - h, B - r - h, B + r - h, F + r - h, -up, z, z, z, z);
            Quad(e, F - r - h, B - r - h, B - r + h, F - r + h, -right, z, z, z, z);
            Quad(e, F + r - h, B + r - h, B + r + h, F + r + h, right, z, z, z, z);
        }

        void Disc(Panel p, Vector3 n, Vector3 right, Vector3 F, Vector3 B, int back, bool twoSided) {
            float rad = p.w * 0.5f, du = p.uv.z - p.uv.x, dv = p.uv.w - p.uv.y;
            var uc = new Vector2(p.uv.x + du * 0.5f, p.uv.y + dv * 0.5f);
            var tf = Sub(p.page); var tb = Sub(back);
            var su = SteelUv;
            int cf = V(F, n, uc), cb = V(B, -n, twoSided ? uc : su);
            int f0 = v.Count;
            for (int k = 0; k < DiscSides; k++) {
                float a = k * (2f * Mathf.PI / DiscSides), ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                var d = right * ca + Vector3.up * sa;
                V(F + d * rad, n, new Vector2(p.uv.x + du * (0.5f + 0.5f * ca), p.uv.y + dv * (0.5f + 0.5f * sa)));
                V(B + d * rad, -n, twoSided ? new Vector2(p.uv.x + du * (0.5f - 0.5f * ca), p.uv.y + dv * (0.5f + 0.5f * sa)) : su);
            }
            for (int k = 0; k < DiscSides; k++) {
                int a = f0 + 2 * k, b = f0 + 2 * ((k + 1) % DiscSides);
                Tri(tf, cf, a, b, n);
                Tri(tb, cb, a + 1, b + 1, -n);
                float m0 = (k + 0.5f) * (2f * Mathf.PI / DiscSides);
                var rn = right * Mathf.Cos(m0) + Vector3.up * Mathf.Sin(m0);
                Quad(SteelSub, v[a], v[b], v[b + 1], v[a + 1], rn, su, su, su, su);
            }
        }

        // one submesh per page used, then steel; subPages[i] = page of submesh i (-1 steel)
        public Mesh Build(string name, int nPages, out List<int> subPages, out int tris) {
            var m = new Mesh { name = name };
            if (v.Count > 65535) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(v); m.SetNormals(nr); m.SetUVs(0, uv);
            subPages = new List<int>();
            for (int k = 0; k < nPages; k++) if (sub.ContainsKey(k)) subPages.Add(k);
            if (sub.ContainsKey(-1)) subPages.Add(-1);
            m.subMeshCount = subPages.Count;
            tris = 0;
            for (int i = 0; i < subPages.Count; i++) { m.SetTriangles(sub[subPages[i]], i); tris += sub[subPages[i]].Count / 3; }
            m.RecalculateBounds();
            return m;
        }
    }
}
