using System;
using System.Collections.Generic;
using UnityEngine;

// Traffic (open world: every OSM way of the corridor; Peak Road map: Peak Road). Cars follow their
// road in a lane at a speed for its class - on the right in Shenzhen, on the left in Hong Kong -,
// turn at junctions (along the road now and then, at its end always), keep their distance to the car ahead (traffic or the
// player), stop for a while after being hit, and are moved ahead of the player again once they
// are far away. Kinematic on the road polylines, no physics. Each vehicle is one mesh with its
// colours and surfaces per vertex (PeakRoad/Vehicle): the detailed model (VehicleModels: rounded
// body, glasshouse with true transparent glass alpha 0.5 (lan 2026-12-29:
// 的士 程序车的玻璃透明度是0.5 - glass triangles split into a second
// mesh per vehicle wearing the E6Glass fresnel material, dark interior
// backing in VehicleModels), wheels
// with rims, lights, plates, Hong Kong liveries) within ~80 m of the
// player, a simple box model beyond; two draw calls per procedural
// vehicle (body + glass). The meshes are shared by every
// vehicle of the same kind and livery.
public class Traffic : MonoBehaviour {
    public class Net {
        public List<CorridorWorld.RoadInfo> Roads;
        public Func<int, int, float> Lift;          // drawn road surface above the polyline point
        public Func<int, int, Vector3> Right;       // horizontal right vector at the point
        public Func<Vector3, int> Region;           // 0 Shenzhen (keep right), 1 HK urban, 2 New Territories
        public Func<Vector3, Vector2> ToShenzhen;   // corridor world -> Shenzhen-local (circuit exclusion), null off-world
    }

    enum Kind { Sedan, Suv, Taxi, Van, Minibus, DoubleDecker, Bus, Truck, E6Taxi, Mpv, GtRival }   // E6Taxi: BYD e6 (Shenzhen); Mpv: 湾速MPV private MPV (lan 2027-01-01); GtRival: the GT100k opponent
    // vertex parts: 0 paint, 1 accent, 2 window opening/interior, 3 tyres, 4 head lights, 5 tail lights, 6 trim
    class Template { public Vector3[] v, n; public int[] t; public byte[] part; public float halfLen, halfW; }

    class Car {
        public GameObject go; public MeshFilter near, far, nearGlass, farGlass;
        public MeshRenderer nearR, farR, nearGlassR, farGlassR, linerR; public bool detailed;
        public Kind kind;
        public int road, seg, dir;
        public float u;                     // metres along the current segment from its first point
        public float lat, latWant;          // lateral offset, + = right of the direction of travel
        public float v, vWant, stopT, halfLen, halfW;
        public float sigT, sigGap = float.MaxValue; public int sigState;   // cached signal query (fix188: 5 Hz, not per frame)
        public float turnCool;              // metres before the car may turn again
        public Vector3 pos; public Vector2 fwd;
        public bool live;
        public float wheelAngle;            // e6 near model wheel rotation (shader)
        public Material[] e6Mats;           // per-car clones: angle set directly, no property block
        public Material[] hkMats;           // Hong Kong red taxi near model clones (3 parts)
        public Material[] mpvMats;          // 湾速MPV near model clones (wheel angle + paint per car)
        public MeshRenderer hkDecalR; public Material[] hkDecalMats;   // door/roof/plate decals (2 submeshes)
        public bool hkModel;                // this spawn wears the HK taxi model (HK taxi, any livery)
        public bool rival, flee;            // GT100k opponent: flees + swerves when approached
        public float swerveT, baseLat, cruiseV;
        public bool darting; public float holdT; public int lastDart;   // intermittent weave: dart, hold straight, dart
        public System.Collections.Generic.List<Material> wheelMats;   // rival rolling wheels
        public GameObject model;            // rival GT100k instance (near model)
    }

    public static bool On {
        get => PlayerPrefs.GetInt("traffic.on", 1) == 1;
        set { PlayerPrefs.SetInt("traffic.on", value ? 1 : 0); PlayerPrefs.Save(); }
    }
    // traffic density, picked in the pause sheet: 0 low, 1 medium (the counts the
    // game passes in), 2 high - Shenzhen rush hour: twice the cars, spawned
    // closer together, shorter gaps and slower speeds (WantSpeed, Update)
    public static readonly string[] DensityNames = { "低", "中", "高" };
    public static int Density {
        get => Mathf.Clamp(PlayerPrefs.GetInt("traffic.density", 1), 0, 2);
        set { PlayerPrefs.SetInt("traffic.density", Mathf.Clamp(value, 0, 2)); PlayerPrefs.Save(); }
    }
    static readonly float[] DensityScale = { 0.5f, 1f, 2f };
    int Cap => Mathf.Min(cars.Count, Mathf.RoundToInt(count * DensityScale[Density] * Urp.DetailScale));
    public int Live { get; private set; }
    public int Crashes { get; private set; }
    public Vector2 PlayerVel;                // set by the game every frame
    public Vector3 PlayerPos;                // the player's car in world coordinates (the transform is
    public Vector2 PlayerFwd = Vector2.up;   // relative to the floating origin), set every frame

    Net net;
    Transform player;
    int count;
    readonly List<Car> cars = new List<Car>();
    readonly Dictionary<Kind, Template> templates = new Dictionary<Kind, Template>();
    readonly Dictionary<long, List<long>> junctions = new Dictionary<long, List<long>>();
    readonly List<long> spawnPts = new List<long>();
    readonly Dictionary<long, List<int>> spawnGrid = new Dictionary<long, List<int>>();
    readonly List<(int road, int idx, int dir, float w)> options = new List<(int, int, int, float)>();
    readonly System.Random rnd = new System.Random(11);
    readonly Dictionary<long, (Mesh near, Mesh far, Mesh nearGlass, Mesh farGlass)> models =
        new Dictionary<long, (Mesh, Mesh, Mesh, Mesh)>();
    Material mat, glassMat;   // procedural glass: E6Glass fresnel, alpha 0.5 face-on
    Mesh e6Mesh, e6LinerMesh; Material e6LinerMat; Material[] e6Mats, normalMats; Texture2D[] e6Plates;   // Hunyuan taxi low model, near only; 5 part submeshes (body/wheelF/wheelR/rear glass/plates)
    Vector3 e6Pos, e6Scale = Vector3.one; Quaternion e6Rot = Quaternion.identity;
    Mesh hkMesh; Material[] hkMats; Texture2D hkPaintMask; Mesh hkGlassMesh;   // Hong Kong taxi near model; 3 submeshes by first face use (body/wheelR/wheelF, no roof sign), solid paint + mask; window openings get separate alpha-0.5 panes
    Mesh hkDecalMesh; Material[] hkDecalMats; Texture2D hkDecalTex;   // 的士 TAXI door text, roof sign, random plates (one atlas)
    Vector3 hkPos, hkScale = Vector3.one; Quaternion hkRot = Quaternion.identity;
    Mesh mpvMesh; Material[] mpvMats; int mpvWheelR = -1, mpvWheelF = -1, mpvBody = -1;   // 湾速MPV near model (same FBX as player car); materials mapped by FBX slot name, never by guessed submesh order
    Vector3 mpvPos, mpvScale = Vector3.one; Quaternion mpvRot = Quaternion.identity;
    const float SpawnCell = 128f;
    // night headlight pools (lan 2027-01-02: 车流车灯光也打路面): one
    // instanced additive ellipse ahead of every live car, same fake-light
    // trick as the street-lamp pools - no per-car Unity lights (URP allows
    // 2 additional lights per object and those are the player's spots).
    Mesh beamMesh; Material beamMat; Matrix4x4[] beamBuf; int beamDrawn;

    static long Pack(int road, int idx) => ((long)road << 32) | (uint)idx;
    static long PointKey(Vector3 p) => ((long)Mathf.RoundToInt(p.x * 20f) << 32) ^ (uint)Mathf.RoundToInt(p.z * 20f);
    static long CellKey(Vector2 p) => ((long)Mathf.FloorToInt(p.x / SpawnCell) << 32) ^ (uint)Mathf.FloorToInt(p.y / SpawnCell);
    static Vector2 Flat(Vector3 v) { var f = new Vector2(v.x, v.z); return f.sqrMagnitude > 1e-8f ? f.normalized : Vector2.up; }
    static float SegLen(CorridorWorld.RoadInfo r, int i) {
        float dx = r.pts[i + 1].x - r.pts[i].x, dz = r.pts[i + 1].z - r.pts[i].z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }
    static bool Eligible(CorridorWorld.RoadInfo r) => r.pts != null && r.pts.Length >= 2 && r.cls <= 5 && r.width >= 5f;

    // ------------------------------------------------------------ setup
    public static Traffic ForWorld(CorridorWorld world, Transform player, int count) {
        var net = new Net {
            Roads = world.Roads, Lift = world.LiftAt, Right = world.RightAt,
            Region = p => CorridorWorld.InShenzhen(p) ? 0 : (p.z < -8500f || (p.x > 8500f && p.z < -3000f) || (p.x < 11000f && p.z < 2500f) ? 1 : 2),   // 1 = urban HK (Island + Kowloon + Tuen Mun/Tsuen Wan coast, red taxis), 2 = NT corridor
            ToShenzhen = p => {
                var l = world.WorldToShenzhen.MultiplyPoint3x4(p);
                return new Vector2(l.x, l.z);
            },
        };
        var t = new GameObject("Traffic").AddComponent<Traffic>();
        t.Init(net, player, count);
        return t;
    }

    public static Traffic ForTrack(PeakTrack track, Transform player, int count) {
        var pts = (Vector3[])track.P.Clone();
        var roads = new List<CorridorWorld.RoadInfo> {
            new CorridorWorld.RoadInfo { cls = 3, lanes = 2, flags = 0, width = 2 * track.RoadHalf, pts = pts } };
        var net = new Net { Roads = roads, Lift = (r, i) => PeakTrack.RoadLift + 0.03f, Right = (r, i) => track.Right[i], Region = p => 1 };
        var t = new GameObject("Traffic").AddComponent<Traffic>();
        t.Init(net, player, count);
        return t;
    }

    void Init(Net n, Transform p, int c) {
        net = n; player = p; count = c;
        mat = Urp.Vehicle();
        glassMat = Urp.E6Glass();
        glassMat.name = "traffic glass alpha0.5";
        glassMat.SetColor("_BaseColor", new Color(0.05f, 0.09f, 0.13f, 0.50f));   // upper glass layer reads blue-grey over the black underlayer, not whole black (lan 2026-12-29)
        glassMat.SetFloat("_Smoothness", 0.96f);
        // Shenzhen taxi near model: Hunyuan 500k high model -> low topology
        // (28,127 faces, TAXI lettering in its 2K texture; dark fake glass
        // on the rear window + rear side windows only, lan 2026-12-27
        // evening, windscreen/front windows keep the texture; restored
        // 2026-12-28 after fix128 cut the glass faces out - lan: don't
        // touch my Shenzhen taxi, it was fake black glass before; added
        // front/rear NEV plate quads, 4 plate textures) drawn only
        // within the detailed radius; far model stays procedural. Geometry
        // is baked in Unity frame (x width, y up, z length, front +z) so the
        // wheel-spin axis cannot be guessed wrong from bounds again.
        var e6Go = Resources.Load<GameObject>("e6_taxi_car");
        var e6Tex = Resources.Load<Texture2D>("e6_taxi_tex");
        if (e6Go != null) {
            var mf = e6Go.GetComponentInChildren<MeshFilter>();
            if (mf != null) {
                e6Mesh = mf.sharedMesh;
                // keep the WHOLE FBX transform incl. the root file scale:
                // baked-geometry FBX has node scale 1 and centimetre verts,
                // so the 0.01 lives on the root - dropping it (old code took
                // only the mesh node's local scale, 100 on the old export)
                // would make the taxi 100x too big
                e6Pos = e6Go.transform.InverseTransformPoint(mf.transform.position);
                e6Rot = Quaternion.Inverse(e6Go.transform.rotation) * mf.transform.rotation;
                e6Scale = mf.transform.lossyScale;
            }
        }
        // vertex-shader spinning wheels, 3 submesh draws (body/wheelF/wheelR).
        // Shader pivot units from the imported bounds length (z, front +z):
        // 100 if Unity keeps the FBX centimetres, 1 if it bakes metres.
        // snap like the player cars (CarChoice.MakeWheelMaterial): cm
        // geometry behind a 0.01 file scale, or metres - never a raw ratio
        float e6Unit = 1f;
        if (e6Mesh != null) e6Unit = e6Mesh.bounds.size.z / 4.56f > 10f ? 100f : 1f;
        e6Mats = new Material[5];
        // Unity orders submeshes by first use in the FBX, not by material number:
        // e6 = body, rear glass, rear wheels, front wheels, plates (checked in the fix123 IPA)
        int[] e6Part = { 0, 3, 2, 1, 4 };
        for (int i = 0; i < 5; i++) e6Mats[i] = Urp.E6Taxi(e6Tex, e6Part[i], e6Unit);
        e6Mats[1] = Urp.E6Glass();   // submesh 1 = part 3 rear glass: dark true glass
        e6Mats[1].SetColor("_BaseColor", new Color(0.012f, 0.018f, 0.024f, 0.50f));   // alpha 0.5 (lan 2026-12-29, was 0.70)
        e6LinerMesh = BuildE6Liner();
        e6LinerMat = Urp.Lit(new Color(0.030f, 0.035f, 0.045f), 0f, 0.1f);
        e6LinerMat.name = "e6 interior liner";
        e6Plates = new Texture2D[4];
        for (int i = 0; i < 4; i++) e6Plates[i] = Resources.Load<Texture2D>("e6_plate_" + i);
        normalMats = new[] { mat };
        // Hong Kong red taxi near model (lan 2026-12-28, B-badge three-views
        // -> Hunyuan low topology/UV/texture, 15,155 faces, 4.50 x 1.84 x
        // 1.62 m baked in Unity frame front +z, wheels separate shells
        // split body/wheelF/wheelR): every Hong Kong taxi wears it within
        // the detailed radius (lan 2026-12-28: other-colour HK taxis use
        // this model too). Solid-colour paint texture (lan 2026-12-29):
        // paint texels are one flat red (190,25,25) and the texture alpha
        // is the paint mask (hk_taxi_paintmask), so a livery is just _PaintColor in the
        // shader - urban region 1 amount 0 (texture red), New Territories
        // region 2 green; the far model stays procedural in livery colours.
        // Same loading pattern as the e6.
        var hkGo = Resources.Load<GameObject>("hk_taxi_car");
        var hkTex = Resources.Load<Texture2D>("hk_taxi_tex");
        hkPaintMask = Resources.Load<Texture2D>("hk_taxi_paintmask");
        if (hkGo != null) {
            var mf = hkGo.GetComponentInChildren<MeshFilter>();
            if (mf != null) {
                hkMesh = mf.sharedMesh;
                hkPos = hkGo.transform.InverseTransformPoint(mf.transform.position);
                hkRot = Quaternion.Inverse(hkGo.transform.rotation) * mf.transform.rotation;
                hkScale = mf.transform.lossyScale;
            }
        }
        float hkUnit = 1f;
        if (hkMesh != null) hkUnit = hkMesh.bounds.size.z / 4.50f > 10f ? 100f : 1f;
        // Hong Kong taxi glass (lan 2026-12-29: 窗应该都是空的 直接加玻璃
        // 就行了): the downloaded model's window openings are empty, so
        // do not split/recolour its faces and do not add a liner box.
        // The FBX is back to its original 3 material parts (body/rear
        // wheels/front wheels by first face use; roof sign still removed
        // at lan's earlier word), wearing only the solid-colour texture,
        // paint-mask recolour and door/plate decals. Separate fitted
        // alpha-0.5 panes (BuildHkGlassMesh) sit in the empty openings.
        // Roof sign: the ORIGINAL model's own sign geometry is back
        // (fix159, lan: 去掉你弄的那个顶灯 保留原来的) - the assistant-added
        // decal sign quads stay removed, only the model sign shows.
        hkMats = new Material[3];
        int[] hkPart = { 0, 2, 1 };   // body, rear wheels, front wheels
        for (int i = 0; i < 3; i++) hkMats[i] = Urp.HkTaxi(hkTex, hkPaintMask, hkPart[i], hkUnit);
        hkGlassMesh = BuildHkGlassMesh(hkUnit);
        // Decals (lan 2026-12-29, preview approved then "直接加游戏吧"): the
        // solid three-views carried no lettering on the paint, so door
        // 的士 TAXI and front/rear plates (roof sign removed fix150)
        // (4 random numbers, front white rear yellow, same number) are
        // quads over the body from one atlas (hk_taxi_decal, layout in
        // BuildHkDecalMesh). Two submeshes: door+roof, plates (per-taxi
        // _BaseMap u offset picks the plate variant). Alpha-clipped Lit,
        // opaque queue, no sorting; +2 draw calls per detailed HK taxi.
        hkDecalTex = Resources.Load<Texture2D>("hk_taxi_decal");
        if (hkMesh != null && hkDecalTex != null) {
            hkDecalMesh = BuildHkDecalMesh(hkUnit);
            hkDecalMats = new Material[2];
            for (int i = 0; i < 2; i++) {
                // NOT URP Lit + _ALPHATEST_ON: no template material uses
                // that variant, so the player build strips it and the
                // transparent (black RGB) atlas background rendered as a
                // black box behind 的士 TAXI on device (fix159). The
                // CarPaintMask shader clips on _AlphaClip as a plain
                // uniform - no keyword variant to strip.
                var dm = Urp.CarPaintMask(hkDecalTex, null, 0.8f);
                dm.name = "hk taxi decal " + i;
                dm.mainTexture = hkDecalTex;
                dm.SetFloat("_AlphaClip", 1f); dm.SetFloat("_Cutoff", 0.5f);
                dm.SetFloat("_PaintAmount", 0f); dm.SetFloat("_Metallic", 0f);
                dm.SetFloat("_Smoothness", 0.45f); dm.SetFloat("_ClearCoatMask", 0f);
                hkDecalMats[i] = dm;
            }
        }
        Debug.Log($"Traffic: hk taxi FBX mesh {(hkMesh != null ? hkMesh.subMeshCount + " submeshes bounds " + hkMesh.bounds.size + " unit " + hkUnit.ToString("0.###") : "MISSING")}, tex {(hkTex != null ? "ok" : "MISSING")}, paintmask {(hkPaintMask != null ? "ok" : "MISSING")}, decal {(hkDecalMesh != null ? "ok" : "MISSING")}");
        // 湾速MPV traffic car (lan 2027-01-01: MPV加入车流车): the player
        // car's own Hunyuan model as the near model in every region, random
        // private paint through its paint mask, procedural MpvShape far.
        var mpvGo = Resources.Load<GameObject>("mpv_car");
        if (mpvGo != null) {
            var mf = mpvGo.GetComponentInChildren<MeshFilter>();
            if (mf != null) {
                mpvMesh = mf.sharedMesh;
                mpvPos = mpvGo.transform.InverseTransformPoint(mf.transform.position);
                mpvRot = Quaternion.Inverse(mpvGo.transform.rotation) * mf.transform.rotation;
                mpvScale = mf.transform.lossyScale;
            }
        }
        float mpvUnit = 1f;
        if (mpvMesh != null) mpvUnit = mpvMesh.bounds.size.z / 4.763f > 10f ? 100f : 1f;
        var mpvTex = Resources.Load<Texture2D>("mpv_car_tex");
        var mpvMask = Resources.Load<Texture2D>("mpv_car_paintmask");
        // Map materials by the FBX slot names on the imported renderer.
        // Unity orders submeshes by first face use, NOT material number:
        // night17 guessed body/wheelR/wheelF/glass/cockpit, but the real
        // order is body/RearGlass/wheelR/wheelF/GlassTint/CockpitDark, so
        // the rear wheels got the front-axle material and orbited up in
        // the air (lan device photo 2027-01-02), and the glass rotated.
        var mpvBodyMat = Urp.CarPaintMask(mpvTex, mpvMask, CarChoice.PaintLum[CarChoice.MpvIndex]);
        mpvBodyMat.name = "mpv traffic body";
        mpvBodyMat.SetFloat("_UnitScale", mpvUnit); mpvBodyMat.SetFloat("_ZUp", 0f);   // night lamp zones in metres
        Material MpvWheel(bool front) {
            var wm = new Material(mpvBodyMat);
            wm.name = front ? "wheelspin_f_Material_0" : "wheelspin_r_Material_0";
            wm.SetFloat("_PaintAmount", 0f);
            wm.SetFloat("_WheelPart", front ? 1f : 2f);
            wm.SetFloat("_AxleF", 1.495f); wm.SetFloat("_AxleR", 1.339f); wm.SetFloat("_HubY", 0.319f);
            wm.SetFloat("_ZUp", 0f); wm.SetFloat("_UnitScale", mpvUnit);
            return wm;
        }
        Material MpvGlass(float alpha, string name) {
            var gm = Urp.CarGlass();
            gm.SetColor("_BaseColor", new Color(0.01f, 0.015f, 0.02f, alpha));
            gm.name = name;
            return gm;
        }
        var mpvSlots = mpvGo != null ? mpvGo.GetComponentInChildren<MeshRenderer>()?.sharedMaterials : null;
        int mpvCount = mpvMesh != null ? mpvMesh.subMeshCount : 0;
        mpvMats = new Material[mpvCount];
        for (int i = 0; i < mpvCount; i++) {
            string slot = mpvSlots != null && i < mpvSlots.Length && mpvSlots[i] != null ? mpvSlots[i].name : "";
            if (slot.StartsWith("wheelspin_f")) { mpvMats[i] = MpvWheel(true); mpvWheelF = i; }
            else if (slot.StartsWith("wheelspin_r")) { mpvMats[i] = MpvWheel(false); mpvWheelR = i; }
            else if (slot.Contains("RearGlass")) mpvMats[i] = MpvGlass(0.5f, "RearGlass");       // only that piece 0.5
            else if (slot.Contains("Glass")) mpvMats[i] = MpvGlass(0.82f, "GlassTint");
            else if (slot.Contains("Cockpit")) { mpvMats[i] = Urp.Lit(new Color(0.030f, 0.035f, 0.045f), 0f, 0.1f); mpvMats[i].name = "CockpitDark"; }
            else { mpvMats[i] = mpvBodyMat; mpvBody = i; }
        }
        Debug.Log($"Traffic: mpv FBX mesh {(mpvMesh != null ? mpvMesh.subMeshCount + " submeshes bounds " + mpvMesh.bounds.size + " unit " + mpvUnit.ToString("0.###") : "MISSING")} slots {(mpvSlots != null ? string.Join("/", System.Array.ConvertAll(mpvSlots, m => m != null ? m.name : "?")) : "?")} wheelR {mpvWheelR} wheelF {mpvWheelF}");
        Debug.Log($"Traffic: e6 FBX mesh {(e6Mesh != null ? E6Tris() + " tris " + e6Mesh.subMeshCount + " submeshes bounds " + e6Mesh.bounds.size + " unit " + e6Unit.ToString("0.###") : "MISSING")}, tex {(e6Tex != null ? "ok" : "MISSING")}");
        foreach (Kind k in Enum.GetValues(typeof(Kind))) templates[k] = BuildTemplate(k);
        // shared polyline points (OSM nodes where ways meet) and spawn points every ~25 m
        var seen = new Dictionary<long, long>();
        for (int r = 0; r < net.Roads.Count; r++) {
            var road = net.Roads[r];
            if (!Eligible(road)) continue;
            float run = 0, next = 0;
            for (int i = 0; i < road.pts.Length; i++) {
                long key = PointKey(road.pts[i]);
                if (seen.TryGetValue(key, out long first)) {
                    if (!junctions.TryGetValue(key, out var l)) { junctions[key] = l = new List<long>(); if (first != long.MinValue) l.Add(first); }
                    l.Add(Pack(r, i));
                } else seen[key] = Pack(r, i);
                if (i > 0) run += SegLen(road, i - 1);
                if (run >= next && i < road.pts.Length - 1) {
                    next = run + 25f;
                    var ck = CellKey(new Vector2(road.pts[i].x, road.pts[i].z));
                    if (!spawnGrid.TryGetValue(ck, out var sl)) spawnGrid[ck] = sl = new List<int>();
                    sl.Add(spawnPts.Count); spawnPts.Add(Pack(r, i));
                }
            }
        }
        for (int i = 0; i < count * 2 + 1; i++) {   // high-density pool + the GT100k rival; Cap limits normal cars
            var car = new Car { go = new GameObject("car") };
            car.go.transform.SetParent(transform, false);
            car.go.layer = Urp.NoReflectLayer;          // not in the player's reflections
            (MeshFilter, MeshRenderer) Child(string name) {
                var g = new GameObject(name) { layer = Urp.NoReflectLayer };
                g.transform.SetParent(car.go.transform, false);
                var r = g.AddComponent<MeshRenderer>(); r.sharedMaterial = mat;
                return (g.AddComponent<MeshFilter>(), r);
            }
            (car.near, car.nearR) = Child("detailed");
            (car.far, car.farR) = Child("simple");
            (car.nearGlass, car.nearGlassR) = Child("detailedGlass");
            (car.farGlass, car.farGlassR) = Child("simpleGlass");
            foreach (var gr in new[] { car.nearGlassR, car.farGlassR }) {
                gr.sharedMaterial = glassMat;
                gr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                gr.enabled = false;
            }
            var (linerF, linerR) = Child("e6liner");
            linerF.sharedMesh = e6LinerMesh; linerR.sharedMaterial = e6LinerMat;
            linerR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            linerR.enabled = false; car.linerR = linerR;
            var (decalF, decalR) = Child("hkDecal");
            decalF.sharedMesh = hkDecalMesh;
            decalR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            decalR.enabled = false; car.hkDecalR = decalR;
            car.nearR.enabled = false;
            car.go.SetActive(false);
            cars.Add(car);
        }
        // GT100k opponent car (lan 2026-12-27): one rival in the traffic pool,
        // real GT100k model up close (100k faces, only within the detailed
        // radius), procedural sedan far away. It cruises ahead of the player,
        // flees and darts left/right when approached, and the escape stops
        // working at 200 km/h (player faster than that: no flee, normal speed;
        // its own flee top speed is 187 km/h so 200 always catches it).
        var rival = cars[cars.Count - 1];
        rival.rival = true; rival.go.name = "gt100k rival";
        var gtPrefab = Resources.Load<GameObject>("gt100k_car");
        if (gtPrefab != null) {
            rival.model = Instantiate(gtPrefab);
            CityBuilder.NormalizeCarModel(rival.model, CarChoice.Lengths[3]);
            rival.model.transform.SetParent(rival.go.transform, false);
            foreach (var col in rival.model.GetComponentsInChildren<Collider>()) Destroy(col);
            foreach (var tr in rival.model.GetComponentsInChildren<Transform>()) tr.gameObject.layer = Urp.NoReflectLayer;
            var paint = CarChoice.ApplyMaterials(rival.model, 3);
            // rival glass stays the original CarGlass black glass
            // (lan 2026-12-28: 对手车用回原来的玻璃, no Sculta thin-shell
            // transparent version, do not change this car's glass)
            rival.wheelMats = CarChoice.WheelMaterials(rival.model);
            if (paint != null && paint.HasProperty("_PaintAmount")) {   // race red, distinct from the player
                paint.SetFloat("_PaintAmount", 1f);
                paint.SetColor("_PaintColor", new Color(0.68f, 0.04f, 0.05f));
            }
            rival.model.SetActive(false);
        }
        Debug.Log($"Traffic: GT100k rival model {(rival.model != null ? "ok" : "MISSING")}");
        // headlight pool mesh: unit ellipse centred at z=0.5 (scaled per
        // car to width x beam length, placed ahead of the nose), radial uv
        // falloff in the LampPool shader, cooler and stronger than a
        // street lamp's pool
        if (SystemInfo.supportsInstancing) {
            var pool = new MeshKit();
            int pc = pool.Vertex(new Vector3(0, 0.07f, 0.5f), new Vector2(0.5f, 0.5f));
            for (int i = 0; i <= 24; i++) {
                float a = Mathf.PI * 2 * i / 24;
                pool.Vertex(new Vector3(Mathf.Cos(a) * 0.5f, 0.07f, 0.5f + Mathf.Sin(a) * 0.5f),
                            new Vector2(0.5f + Mathf.Cos(a) * 0.5f, 0.5f + Mathf.Sin(a) * 0.5f));
                if (i > 0) pool.Tri(pc, pc + i, pc + i + 1);
            }
            beamMesh = pool.Build("traffic headlight pool", false);
            var tpl = Resources.Load<Material>("PeakRoad/materials/LampPool");
            if (tpl != null) {
                beamMat = new Material(tpl) { enableInstancing = true, name = "traffic headlight pool" };
                beamMat.SetColor("_PoolColor", new Color(1f, 0.90f, 0.72f));
                beamMat.SetFloat("_PoolStrength", 0.42f);
            }
            beamBuf = new Matrix4x4[512];
        }
        Debug.Log($"Traffic: {count} cars (pool {cars.Count}, density {DensityNames[Density]}), {spawnPts.Count} spawn points, {junctions.Count} junction points");
    }

    // fill the roads around the player (start of a race, teleport)
    public void Populate() {
        if (player == null) return;
        var p2 = new Vector2(PlayerPos.x, PlayerPos.z);
        var f = PlayerFwd;
        foreach (var c in cars) { c.live = false; c.flee = false; c.go.SetActive(false); }
        Live = 0;
        for (int i = 0; i < Cap; i++) if (Spawn(cars[i], p2, f, 150f, 1500f)) Live++;   // 120 m exclusion: no pop-in in view
        var rival = cars[cars.Count - 1];
        if (SpawnRival(rival, p2, f, true)) Live++;   // opponent starts VISIBLE ahead of the player
        SetVisible(On);
    }

    public void SetVisible(bool on) { foreach (var c in cars) c.go.SetActive(on && c.live); }

    // No traffic on/around the sea circuit deck (lan 2026-12-22: other cars
    // kept appearing while driving the circuit). Traffic follows OSM roads,
    // and roads pass under/beside the raised deck, pit lane and parking;
    // spawning there (Populate only excluded 48 m around the player and
    // biased spawns ahead) put cars in view on the deck edge, and cars
    // driving under the deck read as phantom cars on the track. Spawn
    // margin covers deck + pit lane + pit building; the live-recycle
    // margin is the deck itself so a car that turns in under it leaves.
    bool InCircuitZone(Vector3 worldPos, float margin) {
        if (net == null || net.ToShenzhen == null) return false;
        var l = net.ToShenzhen(worldPos);
        if (l.x < 380f || l.x > 1400f || l.y < -1950f || l.y > -330f) return false;
        return SeaCircuitArea.Dist(l) < margin || SeaCircuitArea.InParking(l);
    }

    int E6Tris() { int t = 0; for (int i = 0; i < e6Mesh.subMeshCount; i++) t += (int)(e6Mesh.GetIndexCount(i) / 3); return t; }

    // smoke probe: e6 near model loaded (body/wheelF/wheelR/glass/plate submeshes)
    public string ProbeE6(out bool ok) {
        ok = e6Mesh != null && e6Mats != null && e6Mesh.subMeshCount == 5;
        return $"e6 taxi near mesh {(e6Mesh != null ? E6Tris() + " tris " + e6Mesh.subMeshCount + " submeshes" : "MISSING")} shader {(e6Mats != null ? e6Mats[0].shader.name : "MISSING")} ok={ok}";
    }

    // smoke probe: Hong Kong taxi near model loaded (body/wheelF/wheelR + paintmask)
    public string ProbeHkTaxi(out bool ok) {
        ok = hkMesh != null && hkMats != null && hkMesh.subMeshCount == 3 && hkPaintMask != null && hkGlassMesh != null && hkDecalMesh != null && hkDecalMesh.subMeshCount == 2;
        int tris = 0; if (hkMesh != null) for (int i = 0; i < hkMesh.subMeshCount; i++) tris += (int)(hkMesh.GetIndexCount(i) / 3);
        return $"hk taxi near mesh {(hkMesh != null ? tris + " tris " + hkMesh.subMeshCount + " submeshes" : "MISSING")} paintmask {(hkPaintMask != null ? "ok" : "MISSING")} glassPanes {(hkGlassMesh != null ? hkGlassMesh.triangles.Length / 3 + " tris" : "MISSING")} decal {(hkDecalMesh != null ? hkDecalMesh.subMeshCount + " submeshes" : "MISSING")} shader {(hkMats != null ? hkMats[0].shader.name : "MISSING")} ok={ok}";
    }

    // smoke probe: 湾速MPV traffic near model loaded (6 submeshes, wheels mapped)
    public string ProbeMpv(out bool ok) {
        ok = mpvMesh != null && mpvMats != null && mpvMesh.subMeshCount == 6 && mpvWheelR >= 0 && mpvWheelF >= 0 && mpvWheelR != mpvWheelF;
        int tris = 0; if (mpvMesh != null) for (int i = 0; i < mpvMesh.subMeshCount; i++) tris += (int)(mpvMesh.GetIndexCount(i) / 3);
        return $"mpv traffic near mesh {(mpvMesh != null ? tris + " tris " + mpvMesh.subMeshCount + " submeshes" : "MISSING")} ok={ok}";
    }

    // smoke probe: GT100k rival present with its model
    public string ProbeRival(out bool ok) {
        var r = cars.Count > 0 ? cars[cars.Count - 1] : null;
        ok = r != null && r.rival && r.model != null;
        return $"gt100k rival live={(r != null && r.live)} flee={(r != null && r.flee)} v={(r != null ? r.v * 3.6f : 0):0}km/h model={(r != null && r.model != null ? "ok" : "MISSING")} wheelMats={(r != null && r.wheelMats != null ? r.wheelMats.Count : 0)} ok={ok}";
    }

    // smoke probe: no live car inside the player exclusion or the circuit zone
    public string ProbeSpawnExclusion(out bool ok) {
        int nearPlayer = 0, inCircuit = 0;
        var p2 = new Vector2(PlayerPos.x, PlayerPos.z);
        foreach (var c in cars) {
            if (!c.live) continue;
            if (Vector2.Distance(new Vector2(c.pos.x, c.pos.z), p2) < 80f &&
                Mathf.Abs(c.pos.y - PlayerPos.y) < 3f) nearPlayer++;
            if (InCircuitZone(c.pos, 18f)) inCircuit++;
        }
        ok = inCircuit == 0;
        return $"traffic exclusion live={Live} nearPlayer80m={nearPlayer} inCircuitZone={inCircuit} ok={ok}";
    }

    // ------------------------------------------------------------ vehicles
    Template BuildTemplate(Kind k) {
        var kits = new MeshKit[7];
        for (int i = 0; i < kits.Length; i++) kits[i] = new MeshKit();
        var id = Quaternion.identity;
        void B(int part, float x, float y, float z, float sx, float sy, float sz) => kits[part].Box(new Vector3(x, y, z), new Vector3(sx, sy, sz), id);
        void Wheels(float x, float r, params float[] zs) { foreach (var z in zs) foreach (var sd in new[] { -1f, 1f }) B(3, sd * x, r, z, 0.26f, 2 * r, 2 * r); }
        void Lights(float x, float y, float hl) {
            foreach (var sd in new[] { -1f, 1f }) { B(4, sd * x, y, hl - 0.01f, 0.36f, 0.12f, 0.05f); B(5, sd * x, y + 0.02f, -hl + 0.01f, 0.34f, 0.12f, 0.05f); }
        }
        float L, W;
        switch (k) {
            default:   // sedan, taxi
                L = 4.7f; W = 1.8f;
                B(0, 0, 0.58f, 0, W, 0.56f, L);
                B(k == Kind.Taxi ? 1 : 0, 0, 1.39f, -0.25f, 1.50f, 0.06f, 1.90f);
                B(6, 0, 1.10f, -0.25f, 1.46f, 0.46f, 2.20f);   // dark cabin core behind the 0.5 glass
                B(2, 0, 1.10f, -0.25f, 1.56f, 0.52f, 2.30f);
                B(6, 0, 0.40f, L / 2 - 0.02f, W - 0.04f, 0.2f, 0.06f); B(6, 0, 0.40f, -L / 2 + 0.02f, W - 0.04f, 0.2f, 0.06f);
                if (k == Kind.Taxi) B(1, 0, 1.50f, -0.1f, 0.55f, 0.16f, 0.25f);   // roof sign (original model's, fix159)
                Wheels(0.80f, 0.33f, 1.42f, -1.42f); Lights(0.62f, 0.70f, L / 2);
                break;
            case Kind.GtRival:   // far model only; near is the real GT100k
                L = 4.85f; W = 2.03f;
                B(0, 0, 0.52f, 0, W, 0.50f, L);
                B(6, 0, 0.98f, -0.30f, 1.60f, 0.38f, 2.10f);
                B(2, 0, 0.98f, -0.30f, 1.70f, 0.44f, 2.20f);
                B(6, 0, 0.38f, L / 2 - 0.02f, W - 0.04f, 0.2f, 0.06f); B(6, 0, 0.38f, -L / 2 + 0.02f, W - 0.04f, 0.2f, 0.06f);
                Wheels(0.88f, 0.35f, 1.55f, -1.55f); Lights(0.70f, 0.62f, L / 2);
                break;
            case Kind.E6Taxi:   // BYD e6 MPV taxi: tall wagon, long roof to the hatch
                L = 4.56f; W = 1.82f;
                B(0, 0, 0.62f, 0, W, 0.72f, L);
                B(1, 0, 1.60f, -0.35f, 1.62f, 0.06f, 3.30f);          // white roof
                B(6, 0, 1.28f, -0.35f, 1.64f, 0.48f, 3.35f);          // dark cabin core
                B(2, 0, 1.28f, -0.35f, 1.74f, 0.54f, 3.45f);          // window band, alpha-0.5 glass
                B(1, 0, 0.66f, 0, W + 0.02f, 0.09f, L - 0.5f);        // livery stripe
                B(6, 0, 0.42f, L / 2 - 0.02f, W - 0.04f, 0.2f, 0.06f); B(6, 0, 0.42f, -L / 2 + 0.02f, W - 0.04f, 0.2f, 0.06f);
                B(1, 0, 1.70f, -0.2f, 0.55f, 0.16f, 0.25f);           // roof sign
                Wheels(0.80f, 0.34f, 1.42f, -1.42f); Lights(0.62f, 0.75f, L / 2);
                break;
            case Kind.Mpv:   // 湾速MPV far box (near is the real model)
                L = 4.763f; W = 2.20f;
                B(0, 0, 0.62f, 0, W, 0.72f, L);
                B(0, 0, 1.66f, -0.35f, 1.96f, 0.06f, 3.55f);
                B(6, 0, 1.32f, -0.35f, 1.98f, 0.50f, 3.60f);
                B(2, 0, 1.32f, -0.35f, 2.08f, 0.56f, 3.70f);
                B(6, 0, 0.42f, L / 2 - 0.02f, W - 0.04f, 0.2f, 0.06f); B(6, 0, 0.42f, -L / 2 + 0.02f, W - 0.04f, 0.2f, 0.06f);
                Wheels(0.98f, 0.319f, 1.495f, -1.339f); Lights(0.78f, 0.77f, L / 2);
                break;
            case Kind.Suv:
                L = 4.8f; W = 1.9f;
                B(0, 0, 0.68f, 0, W, 0.76f, L);
                B(0, 0, 1.69f, -0.15f, 1.72f, 0.06f, 3.0f);
                B(6, 0, 1.36f, -0.15f, 1.66f, 0.54f, 3.00f);
                B(2, 0, 1.36f, -0.15f, 1.76f, 0.60f, 3.10f);
                B(6, 0, 0.45f, L / 2 - 0.02f, W - 0.04f, 0.24f, 0.06f); B(6, 0, 0.45f, -L / 2 + 0.02f, W - 0.04f, 0.24f, 0.06f);
                Wheels(0.84f, 0.36f, 1.36f, -1.38f); Lights(0.64f, 0.86f, L / 2);
                break;
            case Kind.Van:
                L = 5.0f; W = 1.9f;
                B(0, 0, 1.12f, 0, W, 1.64f, L);
                B(6, 0, 1.55f, 0.3f, W - 0.08f, 0.49f, 3.9f);
                B(2, 0, 1.55f, 0.3f, W + 0.02f, 0.55f, 4.0f);
                Wheels(0.84f, 0.34f, 1.65f, -1.65f); Lights(0.66f, 0.80f, L / 2);
                break;
            case Kind.Minibus:   // Hong Kong public light bus: cream body, green or red roof
                L = 7.0f; W = 2.1f;
                B(1, 0, 1.20f, 0, W, 1.80f, L);
                B(6, 0, 1.80f, 0.2f, W - 0.08f, 0.56f, 6.1f);
                B(2, 0, 1.80f, 0.2f, W + 0.02f, 0.62f, 6.2f);
                B(0, 0, 2.38f, 0, W - 0.05f, 0.36f, L - 0.2f);
                Wheels(0.92f, 0.38f, 2.4f, -2.3f); Lights(0.78f, 0.80f, L / 2);
                break;
            case Kind.DoubleDecker:
                L = 12.0f; W = 2.55f;
                B(0, 0, 2.35f, 0, W, 4.10f, L);
                B(6, 0, 1.75f, 0.3f, W - 0.08f, 0.89f, 10.7f);
                B(2, 0, 1.75f, 0.3f, W + 0.02f, 0.95f, 10.8f);
                B(6, 0, 3.55f, 0.0f, W - 0.08f, 0.89f, 11.1f);
                B(2, 0, 3.55f, 0.0f, W + 0.02f, 0.95f, 11.2f);
                B(1, 0, 2.65f, 0, W + 0.03f, 0.28f, L - 0.1f);
                Wheels(1.12f, 0.5f, 3.6f, -2.6f); Lights(0.95f, 0.85f, L / 2);
                break;
            case Kind.Bus:
                L = 12.0f; W = 2.5f;
                B(0, 0, 1.75f, 0, W, 2.90f, L);
                B(6, 0, 2.15f, 0.2f, W - 0.08f, 1.04f, 11.1f);
                B(2, 0, 2.15f, 0.2f, W + 0.02f, 1.10f, 11.2f);
                B(1, 0, 0.95f, 0, W + 0.03f, 0.30f, L - 0.1f);
                Wheels(1.1f, 0.5f, 3.8f, -2.8f); Lights(0.95f, 0.85f, L / 2);
                break;
            case Kind.Truck:
                L = 8.5f; W = 2.45f;
                B(0, 0, 1.55f, 3.25f, W, 2.30f, 2.0f);
                B(6, 0, 2.05f, 3.95f, W - 0.25f, 0.74f, 0.45f);
                B(2, 0, 2.05f, 4.0f, W - 0.15f, 0.80f, 0.55f);
                B(1, 0, 1.95f, -1.0f, W, 2.90f, 6.3f);
                B(6, 0, 0.55f, -0.5f, 1.2f, 0.3f, L - 0.4f);
                Wheels(1.05f, 0.5f, 3.3f, -2.0f, -3.3f); Lights(0.9f, 0.8f, L / 2);
                break;
        }
        var t = new Template { halfLen = L / 2, halfW = W / 2 };
        var v = new List<Vector3>(); var nrm = new List<Vector3>(); var tri = new List<int>(); var part = new List<byte>();
        for (int i = 0; i < kits.Length; i++) {
            if (kits[i].VertexCount == 0) continue;
            var m = kits[i].Build("part");
            int b0 = v.Count;
            v.AddRange(m.vertices); nrm.AddRange(m.normals);
            foreach (var ix in m.triangles) tri.Add(b0 + ix);
            for (int j = 0; j < m.vertexCount; j++) part.Add((byte)i);
            Destroy(m);
        }
        t.v = v.ToArray(); t.n = nrm.ToArray(); t.t = tri.ToArray(); t.part = part.ToArray();
        return t;
    }

    static Color32 C(int r, int g, int b) => new Color32((byte)r, (byte)g, (byte)b, 255);
    static readonly Color32[] PrivatePaint = {
        C(236, 236, 232), C(236, 236, 232), C(236, 236, 232), C(236, 236, 232), C(236, 236, 232), C(236, 236, 232),
        C(176, 180, 184), C(176, 180, 184), C(176, 180, 184), C(176, 180, 184),
        C(22, 22, 24), C(22, 22, 24), C(22, 22, 24), C(22, 22, 24),
        C(100, 104, 108), C(100, 104, 108), C(100, 104, 108),
        C(30, 45, 85), C(150, 20, 22), C(196, 180, 150), C(40, 90, 170), C(30, 70, 45) };

    Kind PickKind(int region, int cls) {
        double x = rnd.NextDouble();
        if (region == 0)
            return x < 0.44 ? Kind.Sedan : x < 0.64 ? Kind.Suv : x < 0.78 ? Kind.E6Taxi : x < 0.84 ? Kind.Mpv : x < 0.90 ? Kind.Van : x < 0.95 ? Kind.Bus : Kind.Truck;   // MPV 6% private   // Shenzhen taxis are all BYD e6 (14%: the old 10% e6 + 4% sedan taxi, sedan taxi removed)
        if (cls <= 1)
            return x < 0.34 ? Kind.Sedan : x < 0.46 ? Kind.Suv : x < 0.58 ? Kind.Taxi : x < 0.64 ? Kind.Mpv : x < 0.72 ? Kind.Van : x < 0.76 ? Kind.Minibus : x < 0.84 ? Kind.DoubleDecker : Kind.Truck;
        return x < 0.36 ? Kind.Sedan : x < 0.48 ? Kind.Suv : x < 0.68 ? Kind.Taxi : x < 0.74 ? Kind.Mpv : x < 0.80 ? Kind.Van : x < 0.88 ? Kind.Minibus : x < 0.96 ? Kind.DoubleDecker : Kind.Truck;
    }

    void Dress(Car c, int region, int cls) {
        if (c.rival) {
            c.kind = Kind.GtRival;
            var rm = Models(Kind.Sedan, C(190, 25, 30), C(236, 236, 232), region != 0, region == 0, 0);
            c.far.sharedMesh = rm.far; c.farGlass.sharedMesh = rm.farGlass;
            c.near.sharedMesh = null; c.nearGlass.sharedMesh = null;
            c.nearR.sharedMaterials = normalMats; c.nearR.SetPropertyBlock(null);
            c.halfLen = 2.43f; c.halfW = 1.02f;
            c.hkModel = false; if (c.hkDecalR != null) c.hkDecalR.enabled = false;
            return;
        }
        c.kind = PickKind(region, cls);
        var t = templates[c.kind];
        Color32 paint = PrivatePaint[rnd.Next(PrivatePaint.Length)], accent = C(236, 236, 232);
        switch (c.kind) {
            case Kind.E6Taxi: paint = C(25, 110, 190); accent = C(236, 236, 232); break;   // Shenzhen blue e6 taxi, white roof/stripe
            case Kind.Taxi:
                if (region == 0) { paint = C(25, 110, 190); accent = C(236, 236, 232); }
                else if (region == 1) { paint = C(190, 25, 25); accent = C(190, 192, 196); }
                else { paint = C(30, 140, 70); accent = C(236, 236, 232); }
                break;
            case Kind.Minibus: paint = rnd.NextDouble() < 0.6 ? C(20, 120, 60) : C(180, 25, 25); accent = C(236, 228, 200); break;
            case Kind.DoubleDecker:
                switch (rnd.Next(3)) {
                    case 0: paint = C(196, 30, 34); accent = C(236, 228, 200); break;   // red and cream
                    case 1: paint = C(242, 190, 30); accent = C(240, 240, 236); break;  // yellow
                    default: paint = C(236, 236, 232); accent = C(230, 110, 20); break; // white, orange band
                }
                break;
            case Kind.Bus: paint = rnd.NextDouble() < 0.6 ? C(30, 140, 80) : C(30, 90, 170); accent = C(236, 236, 232); break;
            case Kind.Truck:
                paint = new[] { C(236, 236, 232), C(30, 70, 150), C(170, 30, 30), C(40, 110, 60) }[rnd.Next(4)];
                accent = new[] { C(220, 220, 216), C(170, 172, 176), C(220, 120, 40) }[rnd.Next(3)];
                break;
        }
        bool nev = region == 0 && c.kind != Kind.Truck && rnd.NextDouble() < 0.9;   // Shenzhen: 90% green NEV plates
        var m = Models(c.kind, paint, accent, region != 0, nev, rnd.Next(4));   // 4 random plate variants per livery
        c.near.sharedMesh = m.near; c.far.sharedMesh = m.far;
        c.nearGlass.sharedMesh = m.nearGlass; c.farGlass.sharedMesh = m.farGlass;
        bool e6 = c.kind == Kind.E6Taxi && e6Mesh != null;
        bool mpv = c.kind == Kind.Mpv && mpvMesh != null;
        if (mpv) {
            c.near.sharedMesh = mpvMesh;
            c.nearGlass.sharedMesh = null;   // glass is a submesh of the model
            if (c.mpvMats == null || c.mpvMats.Length != mpvMats.Length) {
                c.mpvMats = new Material[mpvMats.Length];
                for (int i = 0; i < mpvMats.Length; i++) c.mpvMats[i] = new Material(mpvMats[i]);
            }
            // random private paint per spawn through the paint mask; the
            // baked deep blue stays when the drawn colour is that blue
            bool factory = paint.r == 30 && paint.g == 45 && paint.b == 85;
            if (mpvBody >= 0) c.mpvMats[mpvBody].SetFloat("_PaintAmount", factory ? 0f : 1f);
            if (!factory && mpvBody >= 0) c.mpvMats[mpvBody].SetColor("_PaintColor", new Color(paint.r / 255f, paint.g / 255f, paint.b / 255f).linear);
        }
        bool hk = c.kind == Kind.Taxi && region != 0 && hkMesh != null;   // every HK taxi wears the Hunyuan model
        c.hkModel = hk;
        if (hk) {
            c.near.sharedMesh = hkMesh;
            c.nearGlass.sharedMesh = hkGlassMesh;   // fitted panes in the model's empty window openings
            if (c.hkMats == null) {
                c.hkMats = new Material[3];
                for (int i = 0; i < 3; i++) c.hkMats[i] = new Material(hkMats[i]);
            }
            // livery per spawn (clones are reused across respawns, so set
            // it every Dress): region 1 urban amount 0 = the texture's
            // solid red (190,25,25); region 2 New Territories amount 1
            // with _PaintColor = linear of the procedural far model's
            // C(30,140,70), applied flat over the paint mask so near/far
            // match (silver roof/interior/plate/sign stay). A future
            // Lantau blue is the same one colour value.
            if (hkDecalMats != null) {
                if (c.hkDecalMats == null) {
                    c.hkDecalMats = new Material[2];
                    for (int i = 0; i < 2; i++) c.hkDecalMats[i] = new Material(hkDecalMats[i]);
                }
                // random plate per spawn: offset shifts front+rear together
                var off = new Vector2(rnd.Next(4) * 0.125f, 0f);
                c.hkDecalMats[1].SetTextureOffset("_BaseMap", off);
                c.hkDecalMats[1].mainTextureOffset = off;
                c.hkDecalR.sharedMaterials = c.hkDecalMats;
            }
            float paintAmt = region == 2 ? 1f : 0f;
            foreach (var hm in c.hkMats) {
                hm.SetFloat("_PaintAmount", paintAmt);
                if (paintAmt > 0f) hm.SetColor("_PaintColor", new Color(0.013f, 0.283f, 0.061f));
            }
        }
        if (e6 && c.e6Mats == null) {
            // per-car material clones, angle set on the materials like the
            // player cars. The old shared materials + MaterialPropertyBlock
            // angle left _Part/_UnitScale to the block's defaults on device
            // and the wheels orbited the wrong pivot (lan 2026-12-27
            // "的士的还是一直乱飞") while player wheels (no block) rolled.
            c.e6Mats = new Material[5];
            for (int i = 0; i < 5; i++) c.e6Mats[i] = new Material(e6Mats[i]);
        }
        if (e6 && e6Plates != null) {   // random Shenzhen NEV plate per taxi
            var plate = e6Plates[rnd.Next(4)];
            if (plate != null) c.e6Mats[4].SetTexture("_PlateMap", plate);
        }
        c.nearR.sharedMaterials = e6 ? c.e6Mats : hk ? c.hkMats : mpv ? c.mpvMats : normalMats;
        if (c.linerR != null) {
            c.linerR.enabled = false;
            var lf = c.linerR.GetComponent<MeshFilter>();
            if (lf != null) lf.sharedMesh = e6LinerMesh;   // HK taxi: no liner box (lan 2026-12-29)
        }
        c.wheelAngle = (float)(rnd.NextDouble() * Math.PI * 2);
        c.nearR.SetPropertyBlock(null);
        c.near.transform.localPosition = e6 ? e6Pos : hk ? hkPos : mpv ? mpvPos : Vector3.zero;
        c.near.transform.localRotation = e6 ? e6Rot : hk ? hkRot : mpv ? mpvRot : Quaternion.identity;
        c.near.transform.localScale = e6 ? e6Scale : hk ? hkScale : mpv ? mpvScale : Vector3.one;
        c.nearGlass.transform.localPosition = hk ? hkPos : Vector3.zero;
        c.nearGlass.transform.localRotation = hk ? hkRot : Quaternion.identity;
        c.nearGlass.transform.localScale = hk ? hkScale : Vector3.one;
        if (c.hkDecalR != null) {
            var dt = c.hkDecalR.transform;
            dt.localPosition = hkPos; dt.localRotation = hkRot; dt.localScale = hkScale;
            c.hkDecalR.enabled = hk && c.detailed && hkDecalMesh != null;
        }
        c.halfLen = t.halfLen; c.halfW = t.halfW;
    }

    // the detailed and the simple mesh of a kind in a livery, made on first use,
    // each split into body + alpha-0.5 glass (lan 2026-12-29)
    (Mesh near, Mesh far, Mesh nearGlass, Mesh farGlass) Models(Kind k, Color32 paint, Color32 accent, bool hk, bool nev, int plateVariant) {
        long key = ((long)k << 50) | ((long)paint.r << 42) | ((long)paint.g << 34) | ((long)paint.b << 26)
                 | ((long)accent.r << 18) | ((long)accent.g << 10) | ((long)accent.b << 2) | (hk ? 2L : 0L) | (nev ? 1L : 0L) | ((long)plateVariant << 54);
        if (models.TryGetValue(key, out var m)) return m;
        Mesh near, nearGlass = null;
        if (k == Kind.E6Taxi && e6Mesh != null) near = e6Mesh;   // its rear glass is its own submesh/material
        else if (k == Kind.Mpv && mpvMesh != null) near = mpvMesh;   // real model; Dress re-sets it with per-car mats
        else (near, nearGlass) = SplitGlass(VehicleModels.Detailed((int)k, paint, accent, hk, nev, plateVariant * 131 + (int)k * 17 + paint.r));
        var (far, farGlass) = SplitGlass(SimpleModel(templates[k], (int)k, paint, accent, hk, nev));
        if (near != e6Mesh && near != mpvMesh) near.UploadMeshData(true);
        if (nearGlass != null) nearGlass.UploadMeshData(true);
        far.UploadMeshData(true);   // shared and static: no CPU copies
        if (farGlass != null) farGlass.UploadMeshData(true);
        models[key] = m = (near, far, nearGlass, farGlass);
        return m;
    }

    // split a procedural vehicle mesh by the glass marker (uv0.z = -1,
    // VehicleModels P.Glass): body tris stay on the opaque Vehicle
    // material, glass tris go to a second mesh on the transparent
    // alpha-0.5 E6Glass material. Same vertex arrays, subset triangles.
    static (Mesh body, Mesh glass) SplitGlass(Mesh src) {
        var uv = new List<Vector4>(); src.GetUVs(0, uv);
        var tris = src.triangles;
        var body = new List<int>(tris.Length); var glass = new List<int>();
        for (int i = 0; i + 2 < tris.Length; i += 3) {
            bool g = uv[tris[i]].z < -0.5f && uv[tris[i + 1]].z < -0.5f && uv[tris[i + 2]].z < -0.5f;
            (g ? glass : body).Add(tris[i]); (g ? glass : body).Add(tris[i + 1]); (g ? glass : body).Add(tris[i + 2]);
        }
        Mesh Part(List<int> t, string name) {
            if (t.Count == 0) return null;
            var mm = new Mesh { name = src.name + name };
            if (src.vertexCount > 65000) mm.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mm.vertices = src.vertices; mm.normals = src.normals; mm.colors32 = src.colors32;
            mm.SetUVs(0, uv); mm.triangles = t.ToArray(); mm.bounds = src.bounds;
            return mm;
        }
        var b = Part(body, " body"); var gl = Part(glass, " glass0.5");
        Destroy(src);
        return (b, gl);
    }

    // the box model (BuildTemplate) in the same colours and surfaces as the detailed one
    static readonly VehicleModels.P[] SimpleParts = {
        VehicleModels.P.Paint, VehicleModels.P.Accent, VehicleModels.P.Glass, VehicleModels.P.Tyre,
        VehicleModels.P.Head, VehicleModels.P.Tail, VehicleModels.P.Trim };
    static Mesh SimpleModel(Template t, int kind, Color32 paint, Color32 accent, bool hk, bool nev) {
        VehicleModels.KindPalette(kind, paint, accent, hk, nev, out var col, out var surf);
        var cols = new Color32[t.v.Length]; var su = new List<Vector4>(t.v.Length);
        for (int i = 0; i < cols.Length; i++) { int p = (int)SimpleParts[t.part[i]]; cols[i] = col[p]; su.Add(surf[p]); }
        var m = new Mesh { name = "traffic simple " + kind };
        m.vertices = t.v; m.normals = t.n; m.colors32 = cols; m.SetUVs(0, su); m.triangles = t.t;
        m.RecalculateBounds();
        return m;
    }


    // HK taxi decal quads in the near model's local frame (x width, y up,
    // z length front +z; unit = hkUnit so cm geometry scales with the
    // mesh). Positions measured on the shipped FBX in the approved
    // Blender preview (workspace/hk-taxi/solid-preview, Blender y rear+
    // -> Unity z=-y): door text x +-0.794, z -0.28..0.72, y 0.51..0.73;
    // roof sign box x +-0.204, z -0.409..-0.196, y 1.494..1.627 (covers
    // the texture's garbled sign lettering); front plate z 2.248,
    // y 0.33..0.53; rear plate z -2.205, y 0.62..0.80; plates 0.46 wide.
    // Atlas hk_taxi_decal 2048x1024 layout (image px, y down):
    // door (0,0,1024,270), roof front (1024,0,1024,300),
    // roof side (0,280,640,360), white (660,280,64,64),
    // plate front i (i*256,896,256,128), rear i (1024+i*256,896,256,128).
    // Submesh 0 door+roof, submesh 1 plates on variant 0 (offset per taxi).
    static Mesh BuildHkDecalMesh(float unit) {
        var v = new List<Vector3>(); var n = new List<Vector3>();
        var uv = new List<Vector2>(); var t0 = new List<int>(); var t1 = new List<int>();
        Vector2 U(float px, float py) => new Vector2(px / 2048f, 1f - py / 1024f);
        // quad seen from outside: bl/br/tr/tl are texture bottom-left etc.
        // u is flipped within each atlas region (fix149): in Unity's
        // left-handed frame the bl->br direction reads right-to-left from
        // outside the car, so unflipped u mirrored every door/roof/plate
        // text on device (the atlas and the Blender preview were correct).
        void Quad(List<int> t, Vector3 bl, Vector3 br, Vector3 tr, Vector3 tl,
                  float rx, float ry, float rw, float rh) {
            int b = v.Count;
            var nor = Vector3.Cross(br - bl, tl - bl).normalized;
            foreach (var p in new[] { bl, br, tr, tl }) { v.Add(p * unit); n.Add(nor); }
            uv.Add(U(rx + rw, ry + rh)); uv.Add(U(rx, ry + rh));
            uv.Add(U(rx, ry)); uv.Add(U(rx + rw, ry));
            t.Add(b); t.Add(b + 1); t.Add(b + 2); t.Add(b); t.Add(b + 2); t.Add(b + 3);
        }
        Vector3 P(float x, float y, float z) => new Vector3(x, y, z);
        // door text both sides, reading front-to-rear on +x, rear-to-front on -x
        Quad(t0, P(0.794f, 0.51f, 0.72f), P(0.794f, 0.51f, -0.28f), P(0.794f, 0.73f, -0.28f), P(0.794f, 0.73f, 0.72f), 0, 0, 1024, 270);
        Quad(t0, P(-0.794f, 0.51f, -0.28f), P(-0.794f, 0.51f, 0.72f), P(-0.794f, 0.73f, 0.72f), P(-0.794f, 0.73f, -0.28f), 0, 0, 1024, 270);
        // plates variant 0; Dress offsets u by variant*0.125
        Quad(t1, P(-0.23f, 0.33f, 2.248f), P(0.23f, 0.33f, 2.248f), P(0.23f, 0.53f, 2.248f), P(-0.23f, 0.53f, 2.248f), 0, 896, 256, 128);
        Quad(t1, P(0.23f, 0.62f, -2.205f), P(-0.23f, 0.62f, -2.205f), P(-0.23f, 0.80f, -2.205f), P(0.23f, 0.80f, -2.205f), 1024, 896, 256, 128);
        var m = new Mesh { name = "hk taxi decals" };
        m.vertices = v.ToArray(); m.normals = n.ToArray(); m.uv = uv.ToArray();
        m.subMeshCount = 2; m.SetTriangles(t0, 0); m.SetTriangles(t1, 1);
        m.RecalculateBounds();
        return m;
    }

    // HK taxi glass panes (lan 2026-12-29): the downloaded model's
    // windows are empty openings with the interior behind them, so add
    // plain fitted panes only - no face splitting, no liner box. Six
    // quads (windscreen, rear window, front/rear side windows both
    // sides) measured against the shipped FBX and checked in a Blender
    // readback render; local frame x width, y up, z front+, unit scales
    // with the mesh (cm). Wears the shared alpha-0.5 glassMat (Cull Off).
    static Mesh BuildHkGlassMesh(float unit) {
        var v = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<int>();
        void Pane(Vector3 a, Vector3 b, Vector3 c, Vector3 d) {
            int b0 = v.Count;
            var nor = Vector3.Cross(b - a, d - a).normalized;
            foreach (var p in new[] { a, b, c, d }) { v.Add(p * unit); n.Add(nor); }
            t.Add(b0); t.Add(b0 + 1); t.Add(b0 + 2); t.Add(b0); t.Add(b0 + 2); t.Add(b0 + 3);
        }
        Vector3 P(float x, float y, float z) => new Vector3(x, y, z);
        foreach (float sd in new[] { -1f, 1f }) {
            // front side window: bottom edge down to the beltline
            // (y 0.94, was 0.98 - black gap strip on device), A-pillar
            // slope z 0.80 -> 0.42, top y 1.44 tucked under the roof rail
            Pane(P(sd * 0.69f, 0.94f, 0.80f), P(sd * 0.69f, 0.94f, -0.14f),
                 P(sd * 0.62f, 1.44f, -0.14f), P(sd * 0.62f, 1.44f, 0.42f));
            // rear side window: C-pillar slope z -1.08 -> -0.88
            // (was -0.88 -> -0.72, short of the opening on device)
            Pane(P(sd * 0.69f, 0.94f, -0.22f), P(sd * 0.69f, 0.94f, -1.08f),
                 P(sd * 0.62f, 1.44f, -0.88f), P(sd * 0.62f, 1.44f, -0.24f));
        }
        // windscreen and rear window, edges pushed into the pillars
        Pane(P(-0.65f, 0.94f, 0.94f), P(0.65f, 0.94f, 0.94f),
             P(0.52f, 1.42f, 0.44f), P(-0.52f, 1.42f, 0.44f));
        Pane(P(0.66f, 0.94f, -1.44f), P(-0.66f, 0.94f, -1.44f),
             P(-0.58f, 1.43f, -0.84f), P(0.58f, 1.43f, -0.84f));
        var m = new Mesh { name = "hk taxi glass panes" };
        m.vertices = v.ToArray(); m.normals = n.ToArray(); m.triangles = t.ToArray();
        m.RecalculateBounds();
        return m;
    }

    // e6 interior liner (dark true glass, alpha 0.5 since 2026-12-29): 17
    // dark boxes (tub, headliner, door/C-pillar linings, rear parcel,
    // rear bench + headrests, front seat backs + headrests) from the
    // Blender trial in workspace/e6-dark-glass, converted to Unity frame
    // (x width, y up, z front+; Blender y rear+ -> z=-y). One shared
    // 204-tri mesh, opaque, drawn only with the detailed e6 so the
    // transparent rear glass never shows a hollow shell.
    static Mesh BuildE6Liner() {
        var boxes = new List<(Vector3 c, Vector3 s, float rx)>();
        void B(float x, float y, float z, float sx, float sy, float sz, float rx = 0f) =>
            boxes.Add((new Vector3(x, z, -y), new Vector3(sx, sz, sy), -rx));
        B(0, 0.75f, 0.50f, 1.40f, 1.85f, 0.16f);
        B(0, 0.70f, 1.335f, 1.16f, 1.30f, 0.04f);
        foreach (float sg in new[] { -1f, 1f }) {
            B(sg * 0.71f, 0.75f, 0.79f, 0.05f, 1.70f, 0.46f);
            B(sg * 0.60f, 1.48f, 1.10f, 0.06f, 0.34f, 0.36f, 18f);
            B(sg * 0.34f, 0.58f, 0.64f, 0.64f, 0.52f, 0.14f);
            B(sg * 0.34f, 0.90f, 0.94f, 0.64f, 0.16f, 0.58f, 10f);
            B(sg * 0.34f, 0.99f, 1.29f, 0.30f, 0.11f, 0.17f);
            B(sg * 0.36f, 0.02f, 0.93f, 0.56f, 0.16f, 0.66f, 8f);
            B(sg * 0.36f, 0.10f, 1.32f, 0.28f, 0.11f, 0.16f);
        }
        B(0, 1.28f, 0.86f, 1.24f, 0.75f, 0.10f, -6f);
        var v = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<int>();
        var faces = new[] {
            (Vector3.right, Vector3.up), (Vector3.left, Vector3.up),
            (Vector3.up, Vector3.forward), (Vector3.down, Vector3.forward),
            (Vector3.forward, Vector3.up), (Vector3.back, Vector3.up) };
        foreach (var (c, s, rx) in boxes) {
            var rot = Quaternion.Euler(rx, 0, 0);
            foreach (var (fn, up) in faces) {
                var right = Vector3.Cross(up, fn);
                var fc = c + Vector3.Scale(fn, s * 0.5f);
                var hu = Vector3.Scale(up, s * 0.5f);
                var hr = Vector3.Scale(right, s * 0.5f);
                int b0 = v.Count;
                foreach (var (a, b) in new[] { (-1f, -1f), (1f, -1f), (1f, 1f), (-1f, 1f) }) {
                    v.Add(c + rot * (fc - c + hr * a + hu * b));
                    n.Add(rot * fn);
                }
                t.AddRange(new[] { b0, b0 + 1, b0 + 2, b0, b0 + 2, b0 + 3 });
            }
        }
        var m = new Mesh { name = "e6 interior liner" };
        m.vertices = v.ToArray(); m.normals = n.ToArray(); m.triangles = t.ToArray();
        m.RecalculateBounds();
        return m;
    }

    float WantSpeed(Car c) {
        var r = net.Roads[c.road];
        // class speed doubles as the road's speed limit (no per-road
        // maxspeed data): cls0 90, cls1 76, cls2 54, cls3 47, cls4 40 km/h
        float v = (r.flags & CorridorWorld.LinkFlag) != 0 ? 14f : r.cls switch { 0 => 25f, 1 => 21f, 2 => 15f, 3 => 13f, 4 => 11f, _ => 9f };
        if (c.kind == Kind.DoubleDecker || c.kind == Kind.Bus || c.kind == Kind.Truck || c.kind == Kind.Minibus) v *= 0.82f;
        // Taxis run at the limit (lan 2026-12-29: 的士都是压着限速跑的):
        // Shenzhen e6 and Hong Kong taxis take the top of the range and
        // do not crawl with rush-hour density; following-distance
        // braking still slows them behind slower traffic.
        if (c.kind == Kind.Taxi || c.kind == Kind.E6Taxi)
            return v * (1.0f + 0.08f * (float)rnd.NextDouble());
        if (Density == 2) v *= 0.72f;   // rush hour crawls
        return v * (0.88f + 0.24f * (float)rnd.NextDouble());
    }

    void SetLane(Car c) {
        var r = net.Roads[c.road];
        int lanes = Mathf.Max(1, (int)r.lanes);
        float half = r.width / 2f;
        if ((r.flags & CorridorWorld.OneWayFlag) != 0) {
            float w = (r.width - 0.8f) / lanes;
            int lane = rnd.Next(lanes);      // 0 = leftmost; dir is +1 on one-way roads
            // Hong Kong keeps left: the rightmost lane is for overtaking, mostly left empty
            if (lanes >= 2 && !c.rival && net.Region(r.pts[c.seg]) == 1 && lane == lanes - 1 && rnd.NextDouble() < 0.7)
                lane = rnd.Next(lanes - 1);
            c.latWant = -half + 0.4f + w * (lane + 0.5f);
        } else {
            int per = Mathf.Max(1, lanes / 2);
            float w = Mathf.Min(3.4f, (half - 0.4f) / per);
            float dist = w * (rnd.Next(per) + 0.5f);
            c.latWant = net.Region(r.pts[c.seg]) == 0 ? dist : -dist;       // Shenzhen keeps right, Hong Kong left
        }
    }

    bool Spawn(Car c, Vector2 around, Vector2 bias, float rMin, float rMax) {
        for (int attempt = 0; attempt < 40; attempt++) {
            float ang = (float)(rnd.NextDouble() * Math.PI * 2);
            var dir = new Vector2(Mathf.Sin(ang), Mathf.Cos(ang));
            if (bias.sqrMagnitude > 0.01f && rnd.NextDouble() < 0.65) dir = (bias.normalized * 1.5f + dir).normalized;
            var q = around + dir * (rMin + (float)rnd.NextDouble() * (rMax - rMin));
            if (!spawnGrid.TryGetValue(CellKey(q), out var l)) continue;
            long packed = spawnPts[l[rnd.Next(l.Count)]];
            int road = (int)(packed >> 32), idx = (int)(packed & 0xffffffff);
            var r = net.Roads[road];
            if (r.cls >= 5 && rnd.NextDouble() < 0.6) continue;              // fewer cars in small streets
            var at = r.pts[idx];
            if (Vector2.Distance(new Vector2(at.x, at.z), around) < Mathf.Max(rMin * 0.8f, 80f)) continue;
            if (InCircuitZone(at, 30f)) continue;   // never spawn on/under the circuit deck, pit or parking
            bool clash = false;
            float clashD = Density == 2 ? 169f : 900f;   // rush hour: cars queue ~13 m apart, not 30 m
            foreach (var o in cars) if (o.live && o != c && (o.pos - at).sqrMagnitude < clashD) { clash = true; break; }
            if (clash) continue;
            c.road = road;
            c.dir = (r.flags & CorridorWorld.OneWayFlag) != 0 || rnd.NextDouble() < 0.5 ? 1 : -1;
            c.seg = c.dir > 0 ? Mathf.Min(idx, r.pts.Length - 2) : Mathf.Max(0, idx - 1);
            c.u = c.dir > 0 ? 0 : SegLen(r, c.seg);
            Dress(c, net.Region(at), r.cls);
            SetLane(c); c.lat = c.latWant; c.baseLat = c.latWant;
            c.vWant = c.rival ? Mathf.Max(22f, WantSpeed(c)) : WantSpeed(c);
            c.cruiseV = c.vWant; c.v = c.vWant * 0.8f; c.stopT = 0; c.turnCool = 0; c.flee = false; c.swerveT = 0; c.darting = false; c.holdT = 0;
            c.live = true;
            c.go.SetActive(On);
            Place(c, 0, true);
            if (c.rival && bias.sqrMagnitude > 0.01f && Vector2.Dot(c.fwd, bias.normalized) < 0.2f) {
                c.live = false; c.go.SetActive(false); continue;   // opponent must travel the player's way
            }
            return true;
        }
        return false;
    }

    // ------------------------------------------------------------ driving
    // At a junction point `at` of the car's road (shared with other roads): pick a road to turn
    // onto, weighted towards straight on and main roads; no U-turns, one-way roads only forwards.
    // Inside a road, carrying straight on is one of the options (and the likely one); at its end
    // the car must turn or is recycled (false).
    bool Junction(Car c, int at, bool end) {
        var r = net.Roads[c.road];
        if (!junctions.TryGetValue(PointKey(r.pts[at]), out var list)) return false;
        var hin = Flat(r.pts[at] - r.pts[at - c.dir]);
        options.Clear(); float total = 0;
        if (!end) { float sw = c.rival ? 14f : 3.3f * 1.5f; options.Add((-1, 0, 0, sw)); total += sw; }   // straight on (rival: almost always)
        foreach (var packed in list) {
            int rb = (int)(packed >> 32), ib = (int)(packed & 0xffffffff);
            if (rb == c.road) continue;
            var b = net.Roads[rb];
            bool oneway = (b.flags & CorridorWorld.OneWayFlag) != 0;
            for (int d = -1; d <= 1; d += 2) {
                if (d > 0 && ib >= b.pts.Length - 1) continue;
                if (d < 0 && (ib <= 0 || oneway)) continue;
                float cos = Vector2.Dot(hin, Flat(b.pts[ib + d] - b.pts[ib]));
                if (cos < -0.5f) continue;                                   // no U-turns
                float w = (0.3f + Mathf.Max(0, cos) * 3f) * (b.cls >= 5 ? 0.3f : 1f);
                options.Add((rb, ib, d, w)); total += w;
            }
        }
        if (options.Count == 0 || (!end && options.Count == 1)) return false;
        float pick = (float)rnd.NextDouble() * total;
        var o = options[options.Count - 1];
        foreach (var opt in options) { if ((pick -= opt.w) <= 0) { o = opt; break; } }
        if (o.road < 0) return false;                                       // straight on
        var nb = net.Roads[o.road];
        c.road = o.road; c.dir = o.dir;
        if (o.dir > 0) { c.seg = o.idx; c.u = 0; } else { c.seg = o.idx - 1; c.u = SegLen(nb, c.seg); }
        SetLane(c);
        c.vWant = WantSpeed(c);
        if (c.rival) { c.baseLat = c.latWant; c.cruiseV = Mathf.Max(22f, c.vWant); c.vWant = c.cruiseV; }
        c.turnCool = 40f;
        return true;
    }

    // GT100k rival spawn, same direction as the player. At the START it is
    // VISIBLE ahead (45-120 m, within 28 m sideways) so lan can find the
    // opponent (2026-12-27 "对手车在哪里"). A RESPAWN after it was left
    // behind must NOT pop in in view (2026-12-27 rival avoidance): scan
    // for road points 250-450 m ahead instead, beyond sight of the pop,
    // and let the player catch up to it again. Best score wins; falls
    // back to the ring spawn (200 m+ exclusion) where no such point
    // exists (track, circuit).
    bool SpawnRival(Car c, Vector2 around, Vector2 bias, bool start) {
        if (bias.sqrMagnitude < 0.01f) return Spawn(c, around, bias, start ? 130f : 250f, start ? 380f : 450f);
        float aheadMin = start ? 45f : 250f, aheadMax = start ? 120f : 450f, sideMax = start ? 28f : 45f;
        int cellR = start ? 1 : 4;   // 128 m cells: 4 rings cover the 450 m respawn scan
        var f = bias.normalized;
        long bestPacked = 0; int bestDir = 1; float bestScore = float.MaxValue;
        int cx = Mathf.FloorToInt(around.x / SpawnCell), cy = Mathf.FloorToInt(around.y / SpawnCell);
        for (int gx = cx - cellR; gx <= cx + cellR; gx++)
        for (int gy = cy - cellR; gy <= cy + cellR; gy++) {
            if (!spawnGrid.TryGetValue(((long)gx << 32) ^ (uint)gy, out var l)) continue;
            foreach (int si in l) {
                long packed = spawnPts[si];
                int road = (int)(packed >> 32), idx = (int)(packed & 0xffffffff);
                var r = net.Roads[road];
                if (idx < 0 || idx >= r.pts.Length - 1) continue;
                var at = r.pts[idx];
                if (Mathf.Abs(at.y - PlayerPos.y) > 6f) continue;
                var rel = new Vector2(at.x, at.z) - around;
                float ahead = Vector2.Dot(rel, f);
                float side = Mathf.Abs(rel.x * f.y - rel.y * f.x);
                if (ahead < aheadMin || ahead > aheadMax || side > sideMax) continue;
                if (InCircuitZone(at, 30f)) continue;
                var seg = Flat(r.pts[idx + 1] - r.pts[idx]);
                int dir = Vector2.Dot(seg, f) >= 0 ? 1 : -1;
                if (Vector2.Dot(seg * dir, f) < 0.55f) continue;   // same way as the player
                if ((r.flags & CorridorWorld.OneWayFlag) != 0 && dir < 0) continue;
                bool clash = false;
                foreach (var o in cars) if (o.live && o != c && (o.pos - at).sqrMagnitude < 196f) { clash = true; break; }
                if (clash) continue;
                float score = Mathf.Abs(ahead - (start ? 75f : 300f)) + side * 1.5f;
                if (score < bestScore) { bestScore = score; bestPacked = packed; bestDir = dir; }
            }
        }
        if (bestScore == float.MaxValue) return Spawn(c, around, bias, start ? 130f : 250f, start ? 380f : 450f);
        int br = (int)(bestPacked >> 32), bi = (int)(bestPacked & 0xffffffff);
        var brd = net.Roads[br];
        c.road = br; c.dir = bestDir;
        c.seg = c.dir > 0 ? Mathf.Min(bi, brd.pts.Length - 2) : Mathf.Max(0, bi - 1);
        c.u = c.dir > 0 ? 0 : SegLen(brd, c.seg);
        Dress(c, net.Region(brd.pts[bi]), brd.cls);
        SetLane(c); c.lat = c.latWant; c.baseLat = c.latWant;
        c.vWant = Mathf.Max(22f, WantSpeed(c)); c.cruiseV = c.vWant;
        c.v = c.vWant * 0.8f; c.stopT = 0; c.turnCool = 40f; c.flee = false; c.swerveT = 0; c.darting = false; c.holdT = 0;
        c.live = true; c.detailed = false;
        c.farR.enabled = true; c.nearR.enabled = false;
        c.farGlassR.enabled = c.farGlass.sharedMesh != null; c.nearGlassR.enabled = false;
        if (c.hkDecalR != null) c.hkDecalR.enabled = false;
        if (c.model != null) c.model.SetActive(false);   // Update switches to the GT100k model inside 150 m
        c.go.SetActive(On);
        Place(c, 0, true);
        return true;
    }

    // move ds metres in the direction of travel, turning at junctions on the way; false when the
    // road ends with nowhere to go
    bool Advance(Car c, float ds) {
        var r = net.Roads[c.road];
        c.turnCool -= ds;
        for (int guard = 0; guard < 64; guard++) {
            float len = SegLen(r, c.seg);
            if (c.dir > 0) {
                if (c.u + ds <= len) { c.u += ds; return true; }
                ds -= len - c.u;
                if (c.seg + 1 < r.pts.Length - 1) {
                    c.seg++; c.u = 0;
                    if (c.turnCool <= 0 && Junction(c, c.seg, false)) r = net.Roads[c.road];
                    continue;
                }
                if (!Junction(c, r.pts.Length - 1, true)) return false;
            } else {
                if (c.u - ds >= 0) { c.u -= ds; return true; }
                ds -= c.u;
                if (c.seg > 0) {
                    c.seg--; c.u = SegLen(r, c.seg);
                    if (c.turnCool <= 0 && Junction(c, c.seg + 1, false)) r = net.Roads[c.road];
                    continue;
                }
                if (!Junction(c, 0, true)) return false;
            }
            r = net.Roads[c.road];
        }
        return true;
    }

    void Place(Car c, float dt, bool snap) {
        var r = net.Roads[c.road];
        int i = c.seg; float len = SegLen(r, i), f = len > 1e-4f ? Mathf.Clamp01(c.u / len) : 0;
        Vector3 a = r.pts[i], b = r.pts[i + 1];
        var right = Vector3.Lerp(net.Right(c.road, i), net.Right(c.road, i + 1), f); right.y = 0;
        right = right.sqrMagnitude > 1e-6f ? right.normalized : Vector3.right;
        float latWas = c.lat;
        c.lat = snap ? c.latWant : Mathf.MoveTowards(c.lat, c.latWant, dt * (c.flee ? 3.2f : 1.2f));   // fleeing rival darts across lanes
        float lift = Mathf.Lerp(net.Lift(c.road, i), net.Lift(c.road, i + 1), f);
        c.pos = Vector3.Lerp(a, b, f) + right * (c.lat * c.dir) + Vector3.up * lift;
        var fwd3 = new Vector3(-right.z, 0, right.x) * c.dir;
        c.fwd = new Vector2(fwd3.x, fwd3.z);
        float slope = (b.y - a.y) / Mathf.Max(0.1f, len) * c.dir;
        // nose follows the real path: lean the heading into a lane change instead of sliding sideways
        var head = fwd3 + right * (c.dir * (snap || dt <= 0f ? 0f : (c.lat - latWas) / dt) / Mathf.Max(6f, c.v));
        var target = Quaternion.LookRotation(new Vector3(head.x, slope * head.magnitude, head.z));
        var t = c.go.transform;                      // under the world root: local = world coordinates
        t.localPosition = c.pos;
        t.localRotation = snap ? target : Quaternion.Slerp(t.localRotation, target, 1 - Mathf.Exp(-dt * 10f));
    }

    // nearest vehicle ahead in the lane (within `range`, beside by < 1.9 m, about the same level)
    static void Ahead(Car c, Vector3 opos, Vector2 ovel, float oHalfLen, float range, ref float gap, ref float aheadV) {
        float dy = opos.y - c.pos.y; if (dy > 2.5f || dy < -2.5f) return;
        var rel = new Vector2(opos.x - c.pos.x, opos.z - c.pos.z);
        float along = Vector2.Dot(rel, c.fwd); if (along <= 0 || along > range) return;
        if (Mathf.Abs(rel.x * c.fwd.y - rel.y * c.fwd.x) > 1.9f) return;
        float g = along - c.halfLen - oHalfLen;
        if (g < gap) { gap = g; aheadV = Vector2.Dot(ovel, c.fwd); }
    }

    // Is the lane at lateral offset `targetLat` clear for car c: nothing
    // (traffic or the player) within 30 m ahead / 10 m behind of the
    // target spot, at about the same level? The fleeing rival checks
    // this before every dart - it used to change lanes on road width
    // alone and drove straight through whoever was beside it
    // (2026-12-27 rival avoidance).
    bool LaneClear(Car c, float targetLat) {
        var right = new Vector2(c.fwd.y, -c.fwd.x);   // +lat is right of travel
        var centre = new Vector2(c.pos.x, c.pos.z) + right * (targetLat - c.lat);
        bool Clear(Vector3 opos, float oHalfLen, float oHalfW) {
            if (Mathf.Abs(opos.y - c.pos.y) > 2.5f) return true;
            var rel = new Vector2(opos.x, opos.z) - centre;
            float along = Vector2.Dot(rel, c.fwd);
            float side = Mathf.Abs(rel.x * c.fwd.y - rel.y * c.fwd.x);
            return along < -10f - c.halfLen - oHalfLen || along > 30f + c.halfLen + oHalfLen
                || side > c.halfW + oHalfW + 0.35f;
        }
        foreach (var o in cars) if (o.live && o != c && !Clear(o.pos, o.halfLen, o.halfW)) return false;
        return Clear(PlayerPos, 2.5f, 1.05f);
    }

    // Hong Kong overtaking lane: a faster player coming up behind in the same
    // lane of a multi-lane one-way road makes the car move one lane left
    void YieldToPlayer(Car c, Vector2 player2) {
        var r = net.Roads[c.road];
        int lanes = (int)r.lanes;
        if (lanes < 2 || (r.flags & CorridorWorld.OneWayFlag) == 0 || net.Region(c.pos) != 1) return;
        var rel = player2 - new Vector2(c.pos.x, c.pos.z);
        float along = Vector2.Dot(rel, c.fwd);
        if (along > -6f || along < -80f || Mathf.Abs(rel.x * c.fwd.y - rel.y * c.fwd.x) > 2f) return;
        if (Mathf.Abs(PlayerPos.y - c.pos.y) > 2.5f || Vector2.Dot(PlayerVel, c.fwd) < c.v + 3f) return;
        float w = (r.width - 0.8f) / lanes, leftmost = -r.width / 2f + 0.4f + w * 0.5f;
        float target = c.latWant - w;
        if (Mathf.Abs(c.lat - c.latWant) > 0.3f || target < leftmost - 0.1f || !LaneClear(c, target)) return;
        c.latWant = target; c.baseLat = target;
    }

    // Rival corner speed (lan 2026-12-28: 对手车过弯减速 - it fled at
    // 100-187 km/h through bends and junctions without slowing). Walk the
    // road polyline ahead: at each node the heading change theta over the
    // mean segment length is a bend of radius R = arc/theta; the corner
    // speed is sqrt(aLat * R), and the speed allowed now is what still
    // brakes down to it at aBrake over the distance to the node. Sharp
    // junction turns the rival might take are not in this road's polyline,
    // so a near-90-degree turn onto another road is only slowed by the
    // bend the polyline itself makes there.
    float RivalCornerSpeed(Car c) {
        var r = net.Roads[c.road];
        const float aLat = 7.5f, aBrake = 5.5f;   // GT100k on sport tyres; brake under the 7 cap
        float look = Mathf.Clamp(c.v * c.v / (2f * aBrake) + 30f, 60f, 230f);
        float allowed = float.MaxValue;
        int seg = c.seg;
        float dist = c.dir > 0 ? SegLen(r, seg) - c.u : c.u;   // to the next node
        Vector2 DirOf(int i) {
            var d = new Vector2(r.pts[i + 1].x - r.pts[i].x, r.pts[i + 1].z - r.pts[i].z);
            return (d.sqrMagnitude > 1e-6f ? d.normalized : Vector2.up) * c.dir;
        }
        while (dist < look) {
            int next = seg + c.dir;
            if (next < 0 || next >= r.pts.Length - 1) break;   // road ends: junction choice unknown
            float theta = Vector2.Angle(DirOf(seg), DirOf(next)) * Mathf.Deg2Rad;
            if (theta > 0.02f) {
                float arc = (SegLen(r, seg) + SegLen(r, next)) * 0.5f;
                float radius = arc / theta;
                float cornerV = Mathf.Sqrt(aLat * radius);
                allowed = Mathf.Min(allowed, Mathf.Sqrt(cornerV * cornerV + 2f * aBrake * dist));
            }
            seg = next;
            dist += SegLen(r, seg);
        }
        return allowed;
    }

    void Update() {
        if (net == null || player == null || !On) return;
        float dt = Mathf.Min(0.1f, Time.deltaTime);
        var pp = PlayerPos; var p2 = new Vector2(pp.x, pp.z);
        var pf = PlayerFwd;
        for (int i = 0; i < cars.Count; i++) {
            var c = cars[i]; if (!c.live) continue;
            float gap = float.MaxValue, aheadV = 0;
            // lookahead grows with speed (2026-12-27 rival avoidance): the
            // old fixed 60 m gave the fleeing rival at 187 km/h about a
            // third of its ~190 m stopping distance. v^2/14+10 is the
            // 7 m/s^2 braking distance plus margin, floored at 60 m.
            float look = Mathf.Clamp(Mathf.Max(60f, c.v * c.v / 14f + 10f), 60f, 230f);
            for (int j = 0; j < cars.Count; j++) {
                var o = cars[j];
                if (j != i && o.live) Ahead(c, o.pos, o.fwd * o.v, o.halfLen, look, ref gap, ref aheadV);
            }
            Ahead(c, pp, PlayerVel, 2.5f, look, ref gap, ref aheadV);
            if (c.rival) {
                // approach -> flee + dart left/right; at player 200 km/h the
                // escape is disabled (normal cruise, own lane) and its flee
                // top speed 52 m/s = 187 km/h means 200 always catches it
                var relP = p2 - new Vector2(c.pos.x, c.pos.z);
                float dist = relP.magnitude, playerSpeed = PlayerVel.magnitude;
                bool playerBehind = dist > 1f && Vector2.Dot(relP / dist, c.fwd) < -0.35f;
                bool wasFlee = c.flee;
                c.flee = dist < 95f && playerBehind && playerSpeed < 55.6f && c.stopT <= 0;
                if (c.flee) {
                    c.vWant = Mathf.Clamp(playerSpeed * 1.08f + 6f, 28f, 52f);
                    // intermittent weave (lan 2026-12-27 "左右穿不是一直穿"):
                    // dart across once, then hold that lane straight for
                    // 1.6-3.2 s before the next dart - not continuous weaving
                    if (!wasFlee) { c.darting = false; c.holdT = 0.35f; }
                    if (c.darting) {
                        c.swerveT -= dt;
                        if (c.swerveT <= 0f || Mathf.Abs(c.lat - c.latWant) < 0.08f) {
                            c.darting = false;
                            c.holdT = 1.6f + 1.6f * (float)rnd.NextDouble();
                        }
                    } else {
                        c.holdT -= dt;
                        if (c.holdT <= 0f) {
                            int side = c.lastDart != 0 && rnd.NextDouble() < 0.75 ? -c.lastDart
                                     : (rnd.NextDouble() < 0.5 ? -1 : 1);
                            float maxLat = Mathf.Max(0.6f, net.Roads[c.road].width / 2f - 1.15f);
                            bool darted = false;
                            for (int attempt = 0; attempt < 2 && !darted; attempt++) {
                                float dart = side * (2.2f + 1.6f * (float)rnd.NextDouble());
                                float target = Mathf.Clamp(c.baseLat + dart, -maxLat, maxLat);
                                // never dart through a car: target lane must
                                // be clear 30 m ahead / 10 m behind
                                if (Mathf.Abs(target - c.lat) > 0.8f && LaneClear(c, target)) {
                                    c.latWant = target; c.lastDart = side; darted = true;
                                }
                                side = -side;   // blocked that way: try the other side
                            }
                            if (darted) { c.darting = true; c.swerveT = 1.2f; }
                            else c.holdT = 0.4f + 0.4f * (float)rnd.NextDouble();   // both sides blocked: hold straight, retry
                        }
                    }
                } else {
                    c.vWant = c.cruiseV; c.darting = false;
                    // back to its own lane only when that lane is clear too
                    c.latWant = Mathf.Abs(c.lat - c.baseLat) < 0.1f || LaneClear(c, c.baseLat) ? c.baseLat : c.lat;
                }
            }
            if (!c.rival && c.stopT <= 0) YieldToPlayer(c, p2);
            float vt = c.stopT > 0 ? 0 : c.vWant;
            if (c.rival && c.stopT <= 0) vt = Mathf.Min(vt, RivalCornerSpeed(c));
            if (gap < float.MaxValue) {
                // braking curve: speed from which 5 m/s^2 (under the 7 cap
                // below) still stops `margin` behind the vehicle ahead.
                // The old linear (gap-margin)*0.8 rule demanded ~0.8*v
                // deceleration - over 40 m/s^2 at rival flee speed - so
                // seeing further ahead alone would not have stopped it.
                float margin = Density == 2 ? 1.8f : 3f;
                float brake = Mathf.Max(0, aheadV) + Mathf.Sqrt(10f * Mathf.Max(0, gap - margin));
                vt = Mathf.Min(vt, brake);
            }
            // red lights (lan 2026-12-30: 黄灯闪烁5秒 红灯10秒 车会停):
            // brake to the stop line on red; on flashing yellow stop
            // only if it can do so comfortably, else carry through.
            // The GT100k rival ignores lights (it is fleeing).
            if (!c.rival && c.stopT <= 0) {
                // cached at 5 Hz (fix188): the grid query scans up to 9x9
                // cells; per car per frame it was pure CPU waste on the
                // 60 fps fix162 base, the stop line does not move
                // between queries
                c.sigT -= dt;
                if (c.sigT <= 0f) {
                    c.sigT = 0.2f;
                    if (!TrafficSignals.StopAhead(c.pos, c.fwd, c.halfLen, look, Time.time,
                                                  out c.sigGap, out c.sigState))
                        c.sigGap = float.MaxValue;
                } else if (c.sigGap < float.MaxValue) c.sigGap -= c.v * dt;
                if (c.sigGap < float.MaxValue && c.sigGap > -2f &&
                    (c.sigState == 2 || c.sigGap >= c.v * c.v / 10f + 4f))
                    vt = Mathf.Min(vt, Mathf.Sqrt(10f * Mathf.Max(0f, c.sigGap - 0.5f)));
            }
            c.v = Mathf.MoveTowards(c.v, vt, (vt < c.v ? 7f : c.flee ? 9f : 2.5f) * dt);
            c.stopT -= dt;
        }
        // fewer cars on the frame guard's lower rungs (the extra ones leave once out of sight);
        // at most 3 new cars a frame (each spawn tries up to 40 places)
        int live = 0, cap = Cap, spawns = 0, spawnMax = Density == 2 ? 6 : 3;
        float spawnRMin = Density == 2 ? 320f : 500f;
        for (int i = 0; i < cars.Count; i++) {
            var c = cars[i];
            if (!c.live) {
                if (c.rival) { if (SpawnRival(c, p2, pf, false)) live++; }
                else if (i < cap && spawns++ < spawnMax && Spawn(c, p2, pf, spawnRMin, 1500f)) live++;
                continue;
            }
            bool ok = Advance(c, c.v * dt);
            if (ok) Place(c, dt, false);
            if (ok && InCircuitZone(c.pos, 18f)) ok = false;   // turned in under the deck: recycle elsewhere
            float away = Vector2.Distance(new Vector2(c.pos.x, c.pos.z), p2);
            bool detail = c.rival ? away < (c.detailed ? 170f : 150f)   // GT100k visible while chasing it down
                                  : c.detailed ? away < 95f : away < 80f;
            if (detail != c.detailed) {
                c.detailed = detail; c.farR.enabled = !detail;
                c.farGlassR.enabled = !detail && c.farGlass.sharedMesh != null;
                c.nearR.enabled = detail && !c.rival;
                c.nearGlassR.enabled = detail && !c.rival && c.nearGlass.sharedMesh != null;
                if (c.linerR != null) c.linerR.enabled = detail && c.kind == Kind.E6Taxi && e6Mesh != null;
                if (c.hkDecalR != null) c.hkDecalR.enabled = detail && c.hkModel && hkDecalMesh != null;
                if (c.model != null) c.model.SetActive(detail);
            }
            if (c.rival && c.wheelMats != null && c.wheelMats.Count > 0) {
                c.wheelAngle += Mathf.Clamp(c.v / 0.36f * dt, -0.5f, 0.5f);   // GT100k hub radius 0.36 m
                if (c.wheelAngle > 6.283185f) c.wheelAngle -= 6.283185f;
                foreach (var m in c.wheelMats) if (m != null) m.SetFloat("_WheelAngle", c.wheelAngle);
            }
            if (detail && c.kind == Kind.E6Taxi && c.e6Mats != null) {
                // spinning wheels: angle on the car's own cloned materials
                // (no property block - see the clone note at spawn)
                c.wheelAngle += c.v / 0.34f * dt;   // measured taxi wheel radius 0.34 m; NO per-frame clamp: fix112's 0.5 rad cap made the wheels turn slower than the car travels (at 15 m/s true is 0.74 rad/frame at 60 fps, more at 30), so spokes strobed against the road - lan 2026-12-28 轮子又乱转. True rolling angle matches ground speed.
                if (c.wheelAngle > 6.283185f) c.wheelAngle -= 6.283185f;
                c.e6Mats[2].SetFloat("_WheelAngle", c.wheelAngle);   // rear wheels
                c.e6Mats[3].SetFloat("_WheelAngle", c.wheelAngle);   // front wheels
            }
            if (detail && c.hkModel && c.hkMats != null) {
                // Hong Kong taxi wheels: true rolling angle, no clamp (as e6);
                // measured tyre radius ~0.30 m
                c.wheelAngle += c.v / 0.30f * dt;
                if (c.wheelAngle > 6.283185f) c.wheelAngle -= 6.283185f;
                // Verified against both FBXs (external fix154 patch,
                // 2026-12-29): fix154 first-use order was body/glass/
                // rear/front, so its wheel indices were 2 and 3. The
                // restored original model has no glass submesh (panes
                // are a separate mesh), first-use body/rear/front, so
                // the same correction lands on indices 1 and 2 here.
                c.hkMats[1].SetFloat("_WheelAngle", c.wheelAngle);   // rear wheels (submesh 1)
                c.hkMats[2].SetFloat("_WheelAngle", c.wheelAngle);   // front wheels (submesh 2)
            }
            if (detail && c.kind == Kind.Mpv && c.mpvMats != null) {
                c.wheelAngle += c.v / 0.319f * dt;   // true rolling angle, no clamp (as e6)
                if (c.wheelAngle > 6.283185f) c.wheelAngle -= 6.283185f;
                if (mpvWheelR >= 0) c.mpvMats[mpvWheelR].SetFloat("_WheelAngle", c.wheelAngle);   // rear wheels, own axle
                if (mpvWheelF >= 0) c.mpvMats[mpvWheelF].SetFloat("_WheelAngle", c.wheelAngle);   // front wheels, own axle
            }
            float behind = -Vector2.Dot(new Vector2(c.pos.x, c.pos.z) - p2, pf);
            if (!ok || away > 1700f || (c.rival && behind > 220f) || (!c.rival && i >= cap && away > 400f)) {
                c.live = false; c.flee = false; c.go.SetActive(false);
                if (c.rival) { if (SpawnRival(c, p2, pf, false)) live++; }
                else if (i < cap && spawns++ < spawnMax && Spawn(c, p2, pf, spawnRMin, 1500f)) live++;
                continue;
            }
            live++;
        }
        Live = live;
    }

    // night: every live car's headlights throw a pool on the road ahead
    // (lan 2027-01-02: 车流车灯光也打路面). One instanced draw for the
    // whole traffic, pools within 450 m of the player only; the ellipse
    // starts under the nose (no gap) and stretches ~15 m (19 m for
    // buses/trucks), following the car's road slope via its rotation.
    void LateUpdate() {
        beamDrawn = 0;
        if (beamMesh == null || beamMat == null || !On || PeakRoadGame.LightMode != 2) return;
        var toWorld = transform.localToWorldMatrix;
        var p2 = new Vector2(PlayerPos.x, PlayerPos.z);
        int n = 0;
        foreach (var c in cars) {
            if (!c.live || !c.go.activeSelf) continue;
            if ((new Vector2(c.pos.x, c.pos.z) - p2).sqrMagnitude > 450f * 450f) continue;
            float len = c.halfLen > 3.5f ? 19f : 15f;
            float wid = Mathf.Max(2.7f, c.halfW * 2f + 0.9f);
            var fwd3 = new Vector3(c.fwd.x, 0, c.fwd.y);
            var centre = c.pos + fwd3 * (c.halfLen - 2.5f);   // ellipse z 0..1 scaled by len from here
            var m = Matrix4x4.TRS(centre, c.go.transform.localRotation, new Vector3(wid, 1f, len));
            beamBuf[n++] = toWorld * m;
            if (n == beamBuf.Length) break;
        }
        if (n == 0) return;
        beamDrawn = n;
        Graphics.DrawMeshInstanced(beamMesh, 0, beamMat, beamBuf, n, null,
            UnityEngine.Rendering.ShadowCastingMode.Off, false, Urp.NoReflectLayer);
    }

    // smoke probe: night headlight pools built (mesh + material + buffer)
    public string ProbeNightLights(out bool ok) {
        ok = beamMesh != null && beamMat != null && beamBuf != null;
        return $"traffic night headlight pools mesh {(beamMesh != null ? beamMesh.vertexCount + " verts" : "MISSING")} mat {(beamMat != null ? beamMat.shader.name : "MISSING")} drawnLastFrame {beamDrawn} ok={ok}";
    }

    // ------------------------------------------------------------ the player
    // Push the player's car (three circles along it, at height y) out of the traffic cars;
    // returns the outward normal of the deepest contact (zero if none) and the closing speed.
    static readonly float[] BodyCircles = { -1.5f, 0f, 1.5f };
    public Vector2 CollidePlayer(ref Vector2 p, float y, Vector2 fwd, float v, out float impact) {
        impact = 0;
        if (!On) return Vector2.zero;
        Vector2 hitN = Vector2.zero; float bestPen = 0; Car hitCar = null;
        const float R = 1.05f;
        foreach (var c in cars) {
            if (!c.live) continue;
            var cp = new Vector2(c.pos.x, c.pos.z);
            if ((cp - p).sqrMagnitude > 14f * 14f || Mathf.Abs(c.pos.y - y) > 2.2f) continue;
            var cf = c.fwd; var cr = new Vector2(cf.y, -cf.x);
            foreach (var off in BodyCircles) {
                var q = p + fwd * off; var d = q - cp;
                float lx = Vector2.Dot(d, cr), lz = Vector2.Dot(d, cf);
                float cx = Mathf.Clamp(lx, -c.halfW, c.halfW), cz = Mathf.Clamp(lz, -c.halfLen, c.halfLen);
                Vector2 nLocal; float pen;
                if (cx == lx && cz == lz) {   // circle centre inside the box: out along the shallow axis
                    float px = c.halfW - Mathf.Abs(lx), pz = c.halfLen - Mathf.Abs(lz);
                    if (px < pz) { nLocal = new Vector2(Mathf.Sign(lx), 0); pen = px + R; }
                    else { nLocal = new Vector2(0, Mathf.Sign(lz)); pen = pz + R; }
                } else {
                    var diff = new Vector2(lx - cx, lz - cz); float dist = diff.magnitude;
                    if (dist >= R) continue;
                    nLocal = diff / dist; pen = R - dist;
                }
                if (pen > bestPen) { bestPen = pen; hitN = cr * nLocal.x + cf * nLocal.y; hitCar = c; }
            }
        }
        if (hitCar == null) return Vector2.zero;
        p += hitN * (bestPen + 0.01f);
        var rel = fwd * v - hitCar.fwd * hitCar.v;
        impact = Mathf.Max(0, -Vector2.Dot(rel, hitN));
        if (hitCar.stopT <= 0 && impact > 2f) Crashes++;
        hitCar.v = Mathf.Min(hitCar.v, 2f); hitCar.stopT = 3f;
        return hitN;
    }
}
