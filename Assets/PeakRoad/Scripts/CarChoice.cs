using UnityEngine;

// Which of BaySpeed's own cars the player drives, picked on the welcome screen and saved
// in PlayerPrefs. Both are original Hunyuan3D multi-view 50k models converted to FBX at
// real size with the 4K base-colour map beside them in Resources (FBX-embedded textures
// are unreliable on import); wheels are fused into the body. 车色 recolours the paint
// through a per-car paint mask (PeakRoad/CarPaintMask): swatch 0 keeps the baked paint,
// the other swatches paint any colour inside the mask only.
public static class CarChoice {
    public static readonly string[] Names = { "极光绿跑", "skyGT", "水上SUV", "GT100k", "Roadster", "仰望U9X", "RR摩托", "U9X赛车", "911 Carrera 4S", "Huracán STO", "911 GT3 RS", "女武神", "深海蓝GT 500k", "白色棱角", "天蓝描块", "天蓝拆件", "UX500e", "湾速MPV" };
    public static readonly string[] Models = { "bayspeed_car", "deepblue_gt_low_car", "u8_car", "gt100k_car", "roadster_car", "u9x", "knight_moto_car", "u9xrace_car", "carrera4s_car", "huracan_car", "gt3rs_car", "", "deepblue_gt_car", "white_angular_car", "skyblue_car", "skyblue_comp_car", "ux500e_car", "mpv_car" };   // 女武神: bundled GLB, no FBX (lan: 不转)
    public static readonly string[] Textures = { "bayspeed_car_tex", "deepblue_gt_low_tex", "u8_car_tex", "gt100k_car_tex", "roadster_car_tex", "", "knight_moto_tex", "", "", "huracan_ext_tex", "", "", "", "white_angular_tex", "skyblue_tex", "", "ux500e_tex", "mpv_car_tex" };
    public static readonly string[] PaintMasks = { "bayspeed_car_paintmask", "deepblue_gt_low_paintmask", "u8_car_paintmask", "gt100k_car_paintmask", "roadster_car_paintmask", "", "", "", "", "huracan_paintmask", "", "valkyrie_paintmask", "", "white_angular_paintmask", "skyblue_paintmask", "", "", "mpv_car_paintmask" };
    // mean luminance of each car's baked paint in its texture (mask-weighted, measured
    // offline): the shader scales the chosen colour by texel luminance over this, so
    // the baked shading survives the recolour
    public static readonly float[] PaintLum = { 0.40f, 0.150f, 0.745f, 0.135f, 0.784f, 0.22f, 0.683f, 0.90f, 0f, 0.428f, 0f, 0.137f, 0f, 0.823f, 0.60f, 0f, 0.09f, 0.146f };
    // index 2 (amphibious SUV, fix184 28k low model): original proportions
    // 5.28 long / 2.449 wide / 2.040 high, uniformly scaled to 2.20 m wide
    // (x0.8983) instead of fix189b's X-only squeeze to 2.02 - so 4.743 long,
    // 1.833 high; the FBX vertices carry the same scale
    public static readonly float[] Lengths = { 4.68f, 4.85f, 4.743f, 4.85f, 4.52f, 4.97f, 1.75f, 4.97f, 4.52f, 4.54f, 4.55f, 4.79f, 4.70f, 4.85f, 4.85f, 4.85f, 4.90f, 4.763f };   // metres
    // swatch shown next to each name in the menu (the baked-in paint colour)
    public static readonly Color[] Swatches = {
        new Color(0.62f, 0.85f, 0.08f),   // acid green
        new Color(0.03f, 0.16f, 0.36f),   // skyGT deep-sea blue (traced island-fill atlas, dark semi-transparent glass)
        new Color(0.92f, 0.92f, 0.90f),   // pearl white amphibious SUV
        new Color(0.20f, 0.32f, 0.48f),   // steel blue GT100k (100k-face, glass separated)
        new Color(0.93f, 0.94f, 0.95f),   // pearl white flying Roadster (200k-face)
        new Color(0.22f, 0.20f, 0.25f),   // U9X purple-grey (Ddiaz Design, CC BY-NC-SA)
        new Color(0.75f, 0.78f, 0.80f),   // RR motorcycle, Hunyuan original 28.5k low as-is (lan fix161: no tyre rescue, 1.75m long / 1.56m high like old RR+rider)
        new Color(0.93f, 0.94f, 0.95f),   // white U9X race car (2M Hunyuan rebuilt to 100k, glass separated)
        new Color(1.0f, 0.84f, 0.09f),    // Carrera 4S yellow (007, CC BY)
        new Color(0.35f, 0.75f, 0.95f),   // Huracán STO light blue (Galaxy Car Showroom, CC BY)
        new Color(0.09f, 0.42f, 0.74f),   // 911 GT3 RS blue (Racing Carz U3D, CC BY; driver kept)
        new Color(0.16f, 0.16f, 0.17f),   // 女武神 dark grey (OUTPISTON, CC BY-NC-SA, personal only)
        new Color(0.05f, 0.16f, 0.38f),   // deep blue GT 500k material car
        new Color(0.93f, 0.94f, 0.95f),   // white angular Hunyuan textured
        new Color(0.64f, 0.80f, 0.91f),   // skyblue traced-UV solid-colour atlas, semi-transparent glass
        new Color(0.64f, 0.80f, 0.92f),   // skyblue components version (Hunyuan component split, material colour)
        new Color(0.03f, 0.03f, 0.035f),  // UX500e black GT (Hunyuan 25k quad + semantic UV, original texture, dark glass)
        new Color(0.02f, 0.20f, 0.48f),   // 湾速MPV deep blue (Hunyuan 2M low 28k, B badge, front side glass panes added offline - both front windows were holes)
    };
    // the SUV floats: in water it drives at up to 100 km/h instead of stopping at the shore
    public static readonly bool[] Amphibious = { false, false, true, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false };
    public static bool AmphibiousSelected => !UseImported && Amphibious[Index];   // imported cars never float
    // the Roadster flies: past 100 km/h it gradually lifts, up to 100 m (PeakRoadGame)
    public static readonly bool[] Flying = { false, false, false, false, true, false, false, false, false, false, false, false, false, false, false, false, false, false };
    public static bool FlyingSelected => !UseImported && Flying[Index];   // only the Roadster flies, imported cars never do

    // Assign materials by the FBX material names: the body ("Material_0") gets the
    // paint-mask material, the separated glass ("GlassTint") the tinted car-glass
    // shader, and the GT100k's cockpit parts ("CockpitDark/Seat/Trim/Screen") their
    // own dark trim materials - none of them flattened into paint, so a recolour
    // never touches glass or interior. Returns the paint material.
    public const int U9xIndex = 5;
    public const int MotoIndex = 6;
    // An imported car overrides the own-car choice only once it actually
    // loads; while it is missing/failed the fallback own car is what drives,
    // so the bike keeps its lean/rider/cockpit (a failed .7z import used to
    // put the car dashboard over the motorcycle).
    public static bool MotorcycleSelected =>
        Index == MotoIndex && !(UseImported && ImportedCar.LoadedPath == ImportedPath);
    // Cockpit-view prop (dash/wheel) only for the fused Hunyuan cars with no
    // interior of their own (acid/GT/U8). GT100k and Roadster carry built-in
    // Cockpit* parts, the U9X has SM_Interior, an imported car brings its
    // own, and the motorcycle gets none - the prop only overlapped those.
    public static bool CockpitPropNeeded =>
        !(UseImported && ImportedCar.LoadedPath == ImportedPath) &&
        (Index == 0 || Index == 2);

    public const int U9RaceIndex = 7;
    public const int CarreraIndex = 8;
    public const int HuracanIndex = 9;
    public const int Gt3Index = 10;
    public const int ValkyrieIndex = 11;   // bundled original GLB (ImportedCar.LoadBundledValkyrie)
    public const int DeepBlueGt500kIndex = 12;
    public const int WhiteAngularIndex = 13;
    public const int SkyBlueIndex = 14;
    public const int SkyBlueCompIndex = 15;
    public const int Ux500eIndex = 16;   // black GT: solid PaintBody slot + original texture on trim + dark glass + fitted windshield panel
    public const int MpvIndex = 17;   // 湾速MPV: Hunyuan 2M low model, equal-proportion width 2.20m (4.763 long / 1.686 high), front side glass + liner added offline (read/tools/mpv_build.py)
    public const int SkyGtIndex = 1;   // skyGT: deep blue GT traced version (topology-UV island trace-fill atlas, glass faces split to GlassTint); replaces the original deep blue GT (lan 2026-12-24, render confirmed before packaging)
    // Rolling wheels (lan 2026-12-27): wheel faces split offline into
    // wheelspin_f_*/wheelspin_r_* submeshes (build_wheelspin.py); their
    // materials rotate in the CarPaintMask vertex shader about these
    // measured axles (front z, rear z, hub height; metres, front +z).
    // U9X (5) and Valkyrie (11) have no split yet: zero = no wheel mats.
    public static readonly (float f, float r, float hub)[] WheelAxles = {
        (1.248f, 1.453f, 0.338f),   // 0 acid green
        (1.401f, 1.500f, 0.345f),   // 1 skyGT
        (1.534f, 1.422f, 0.394f),   // 2 U8 new 28k low, axles/hub scaled x0.8983 with the 2.20 m width
        (1.401f, 1.446f, 0.368f),   // 3 GT100k (also the rival)
        (1.3212f, 1.3205f, 0.326f), // 4 Roadster wedge: geometry-frame axles (FBX metre geometry + node scale 100)
        (0f, 0f, 0.36f),            // 5 U9X: not split
        (0f, 0f, 0.35f),            // 6 RR motorcycle: rider+bike one mesh, no wheel split
        (1.394f, 1.512f, 0.380f),   // 7 U9X race
        (1.231f, 1.203f, 0.357f),   // 8 Carrera 4S
        (1.176f, 1.447f, 0.353f),   // 9 Huracan STO
        (1.203f, 1.237f, 0.338f),   // 10 GT3 RS
        (0f, 0f, 0.36f),            // 11 Valkyrie GLB: not split
        (1.377f, 1.395f, 0.316f),   // 12 deep blue GT 500k
        (1.303f, 1.545f, 0.380f),   // 13 white angular
        (1.379f, 1.474f, 0.349f),   // 14 skyblue traced
        (1.377f, 1.465f, 0.361f),   // 15 skyblue components
        (1.453f, 1.434f, 0.375f),   // 16 UX500e
        (1.495f, 1.339f, 0.319f),   // 17 湾速MPV (geometry baked to real cm, width 220)
    };
    // wheel-spin materials on an instance (player/rival update _WheelAngle)
    public static System.Collections.Generic.List<Material> WheelMaterials(GameObject inst) {
        var list = new System.Collections.Generic.List<Material>();
        if (inst == null) return list;
        foreach (var r in inst.GetComponentsInChildren<Renderer>())
            foreach (var m in r.sharedMaterials)
                if (m != null && m.name.StartsWith("wheelspin_") && !list.Contains(m)) list.Add(m);
        return list;
    }
    static Material MakeWheelMaterial(int ci, string slot, Material paintMat, Renderer rend) {
        bool front = slot.StartsWith("wheelspin_f_");
        string orig = slot.Substring(12);   // material the faces came from
        Material m;
        if (orig == "Tyre") {
            m = Urp.CarPaintMask(null, null, 0.8f);
            m.SetColor("_Tint", new Color(0.012f, 0.012f, 0.014f));
            m.SetFloat("_Metallic", 0f); m.SetFloat("_Smoothness", 0.08f); m.SetFloat("_ClearCoatMask", 0f);
        } else if (orig == "Wheel") {
            m = Urp.CarPaintMask(null, null, 0.8f);
            m.SetColor("_Tint", new Color(0.10f, 0.10f, 0.11f));
            m.SetFloat("_Metallic", 0.7f); m.SetFloat("_Smoothness", 0.55f); m.SetFloat("_ClearCoatMask", 0f);
        } else if (orig.StartsWith("alpha_")) {
            m = Urp.CarPaintMask(Resources.Load<Texture2D>(orig.Substring(6) + "_tex"), null, 0.8f);
            m.SetFloat("_AlphaClip", 1f); m.SetFloat("_Cutoff", 0.5f);
            m.SetFloat("_Metallic", 0.1f); m.SetFloat("_Smoothness", 0.5f); m.SetFloat("_ClearCoatMask", 0f);
        } else if (orig.StartsWith("tex_")) {
            m = Urp.CarPaintMask(Resources.Load<Texture2D>(orig.Substring(4) + "_tex"), null, 0.8f);
            m.SetFloat("_Metallic", 0.6f); m.SetFloat("_Smoothness", 0.55f); m.SetFloat("_ClearCoatMask", 0f);
        } else if (ci == Ux500eIndex) {
            m = Urp.CarPaintMask(Resources.Load<Texture2D>(Textures[Ux500eIndex]), null, 0.8f);
            m.SetFloat("_Metallic", 0.25f); m.SetFloat("_Smoothness", 0.55f); m.SetFloat("_ClearCoatMask", 0f);
        } else if (paintMat != null) {
            m = new Material(paintMat);   // same baked texture/mask as the body
            m.SetFloat("_PaintAmount", 0f);   // recolour is main paint only, never wheels
        } else m = Urp.CarPaintMask(null, null, 0.8f);
        m.name = slot;
        var ax = WheelAxles[ci];
        m.SetFloat("_WheelPart", front ? 1f : 2f);
        m.SetFloat("_AxleF", ax.f); m.SetFloat("_AxleR", ax.r); m.SetFloat("_HubY", ax.hub);
        // mesh-local units per metre from the imported bounds (cm geometry
        // behind a 0.01 file scale, or metres): snap to 100 or 1 like e6
        float unit = 100f;
        var mf = rend != null ? rend.GetComponent<MeshFilter>() : null;
        if (mf != null && mf.sharedMesh != null) {
            var size = mf.sharedMesh.bounds.size;
            bool zUp = size.y > size.z * 1.5f;   // length along local y
            m.SetFloat("_ZUp", zUp ? 1f : 0f);
            float ratio = (zUp ? size.y : size.z) / Lengths[ci];
            unit = ratio > 10f ? 100f : ratio < 0.1f ? 0.01f : 1f;   // Roadster: metre geometry + node scale 100 -> local cm/100
        }
        m.SetFloat("_UnitScale", unit);
        return m;
    }
    // night lamp zones in CarPaintMask work in car-frame metres, so the
    // body material needs the same unit/z-up the wheel materials get
    static void SetLampFrame(Material m, GameObject inst, int ci) {
        if (m == null || inst == null) return;
        var mf = inst.GetComponentInChildren<MeshFilter>();
        if (mf == null || mf.sharedMesh == null) return;
        var size = mf.sharedMesh.bounds.size;
        bool zUp = size.y > size.z * 1.5f;
        float ratio = (zUp ? size.y : size.z) / Lengths[ci];
        m.SetFloat("_UnitScale", ratio > 10f ? 100f : ratio < 0.1f ? 0.01f : 1f);
        m.SetFloat("_ZUp", zUp ? 1f : 0f);
    }
    public static Material ApplyMaterials(GameObject inst, int ci) {
        if (ci == Ux500eIndex) return ApplyUx500eMaterials(inst);
        if (ci == U9xIndex) return ApplyU9xMaterials(inst);
        if (ci == U9RaceIndex || ci == DeepBlueGt500kIndex || ci == SkyBlueCompIndex) return ApplyWhiteMaterials(inst, ci);
        if (ci >= CarreraIndex && ci <= Gt3Index) return ApplyBrandMaterials(inst, ci);
        var tex = Resources.Load<Texture2D>(Textures[ci]);
        var mask = Resources.Load<Texture2D>(PaintMasks[ci]);
        var mat = Urp.CarPaintMask(tex, mask, PaintLum[ci]);
        SetLampFrame(mat, inst, ci);
        var cache = new System.Collections.Generic.Dictionary<string, Material>();
        Material For(string name) {
            if (cache.TryGetValue(name, out var m)) return m;
            string n = name.ToLowerInvariant();
            if (n.Contains("glass") && (ci == SkyGtIndex || ci == SkyBlueIndex || ci == Ux500eIndex || ci == MpvIndex || ci == 2)) {
                // lan: 深色半透明玻璃, 后面一样的玻璃 - glass faces in
                // their own GlassTint slot, one material for front, side
                // and rear glass on both cars (skyGT traced glass split;
                // skyblue traced-UV glass split + dark cabin shell behind
                // it so the hollow body does not show through). CarGlass
                // shader (transparent premultiplied, fresnel reflection),
                // dark tint opacity 0.82 on both (lan 2026-12-24).
                m = Urp.CarGlass();
                // Only the rear-glass piece is 0.5 dark glass (lan
                // 2027-01-02: 后玻璃不是整块，是后玻璃那块); it has its
                // own RearGlass slot since night22. All other glass
                // (windscreen/side) stays 0.82 dark.
                bool rear = n == "rearglass";
                m.SetColor("_BaseColor", new Color(0.01f, 0.015f, 0.02f, rear ? 0.5f : 0.82f));
                m.name = rear ? "RearGlass" : "GlassTint";
            }
            else if (n.Contains("glass")) m = Urp.CarGlass();
            else if (n.Contains("cockpit")) m = CockpitMaterial(n);
            else if (n.Contains("driverskin")) m = Urp.Lit(new Color(0.72f, 0.50f, 0.38f), 0f, 0.35f);
            else if (n.Contains("driver")) m = Urp.Lit(new Color(0.03f, 0.03f, 0.05f), 0f, 0.2f);
            else m = mat;
            cache[name] = m;
            return m;
        }
        foreach (var r in inst.GetComponentsInChildren<Renderer>()) {
            var ms = r.sharedMaterials;
            for (int i = 0; i < ms.Length; i++) {
                string slot = ms[i] != null ? ms[i].name : "";
                ms[i] = slot.StartsWith("wheelspin_") ? MakeWheelMaterial(ci, slot, mat, r) : For(slot);
            }
            r.sharedMaterials = ms;
        }
        CarPaint.Apply(new System.Collections.Generic.List<Material> { mat });
        return mat;
    }


    // UX500e black GT (lan 2026-12-26: windshield panel flying, recolour
    // mosaic). The paint-mask route cannot work on this car: paint, carbon,
    // glass and tyres are all near-black in the baked texture, so the mask
    // was camouflage patches (wheels recoloured, doors stayed black).
    // Instead the FBX carries a solid PaintBody slot (faces classified
    // offline, door panels rescued from the glass class, interior and wing
    // excluded) recoloured as one material - swatch 0 = factory black via
    // brandpaint16 - while carbon/tyres/wheels/accent keep the original
    // Hunyuan texture, glass stays dark semi-transparent, and the fitted
    // windshield panel (its own object, GlassTint) seals the opening.
    static Material ApplyUx500eMaterials(GameObject inst) {
        var paint = Urp.CarPaint(CarPaint.Color, "brandpaint16");
        var trim = Urp.Lit(Color.white, 0.25f, 0.55f);
        var tex = Resources.Load<Texture2D>(Textures[Ux500eIndex]);
        if (tex != null) { trim.SetTexture("_BaseMap", tex); trim.mainTexture = tex; }
        trim.name = "ux500e_trim";
        var glass = Urp.CarGlass();
        glass.SetColor("_BaseColor", new Color(0.01f, 0.015f, 0.02f, 0.82f));
        glass.name = "GlassTint";
        var cockpit = CockpitMaterial("cockpitdark");
        foreach (var r in inst.GetComponentsInChildren<Renderer>()) {
            var ms = r.sharedMaterials;
            for (int i = 0; i < ms.Length; i++) {
                string slot = ms[i] != null ? ms[i].name : "";
                if (slot.StartsWith("wheelspin_")) { ms[i] = MakeWheelMaterial(Ux500eIndex, slot, paint, r); continue; }
                string n = slot.ToLowerInvariant();
                ms[i] = n.Contains("paintbody") ? paint
                      : n.Contains("glass") ? glass
                      : n.Contains("cockpit") ? cockpit
                      : trim;
            }
            r.sharedMaterials = ms;
        }
        CarPaint.Apply(new System.Collections.Generic.List<Material> { paint });
        return paint;
    }


    // U9X race car as a white model (lan, 2026-12-20: no texture, it was
    // blurry): faces are split offline into PaintBody / PaintAccent /
    // Carbon / CarbonTrim / Tyre / LightRed / LightFront / GlassTint /
    // Cockpit* material slots, so colour schemes are pure materials -
    // sharp at any distance, body+accent recolour as a pair (CarPaint).
    static Material ApplyWhiteMaterials(GameObject inst, int ci = U9RaceIndex) {
        var body = ci == DeepBlueGt500kIndex ? Urp.CarPaint(CarPaint.Color, "brandpaint12")
            : ci == SkyBlueCompIndex ? Urp.CarPaint(CarPaint.Color, "brandpaint15")
            : Urp.CarPaint(Color.white, "paintbody");
        var accent = Urp.CarPaint(CarPaint.Accent, "paintaccent");
        CarPaint.RegisterAccent(accent);
        var cache = new System.Collections.Generic.Dictionary<string, Material>();
        Material For(string name) {
            if (cache.TryGetValue(name, out var m)) return m;
            string n = name.ToLowerInvariant();
            if (n.Contains("paintaccent")) m = accent;
            else if (n.Contains("paintbody")) m = body;
            else if (n.Contains("glass")) m = Urp.CarGlass();
            else if (n.Contains("cockpit")) m = CockpitMaterial(n);
            else if (n.Contains("lightred")) m = LightMaterial(new Color(0.55f, 0.02f, 0.03f), new Color(1.4f, 0.05f, 0.06f));
            else if (n.Contains("lightfront")) m = LightMaterial(new Color(0.80f, 0.88f, 1.0f), new Color(0.9f, 1.1f, 1.4f));
            else if (n.Contains("tyre") || n.Contains("tire")) m = Urp.Lit(new Color(0.012f, 0.012f, 0.014f), 0f, 0.08f);
            else if (n.Contains("wheel")) m = Urp.Lit(new Color(0.10f, 0.10f, 0.11f), 0.7f, 0.55f);
            else if (n.Contains("carbontrim")) m = Urp.Lit(new Color(0.070f, 0.075f, 0.085f), 0.35f, 0.55f);
            else m = Urp.Lit(new Color(0.025f, 0.025f, 0.030f), 0.30f, 0.62f);   // carbon
            if (m.name.Length == 0) m.name = name;
            cache[name] = m;
            return m;
        }
        foreach (var r in inst.GetComponentsInChildren<Renderer>()) {
            var ms = r.sharedMaterials;
            for (int i = 0; i < ms.Length; i++) {
                string slot = ms[i] != null ? ms[i].name : "";
                ms[i] = slot.StartsWith("wheelspin_") ? MakeWheelMaterial(ci, slot, body, r) : For(slot);
            }
            r.sharedMaterials = ms;
        }
        CarPaint.Apply(new System.Collections.Generic.List<Material> { body });
        return body;
    }

    static Material LightMaterial(Color c, Color emission) {
        var m = Urp.Lit(c, 0.1f, 0.9f);
        m.SetColor("_EmissionColor", emission);
        m.EnableKeyword("_EMISSION");
        return m;
    }

    // GT100k cockpit trim (colours from the model's Cockpit* materials, lifted a
    // touch so the interior reads through the tinted glass); the centre screen
    // glows faintly blue
    static Material CockpitMaterial(string n) {
        Material m;
        if (n.Contains("screen")) {
            m = Urp.Lit(new Color(0.010f, 0.030f, 0.060f), 0.2f, 0.75f);
            m.SetColor("_EmissionColor", new Color(0.05f, 0.22f, 0.42f));
            m.EnableKeyword("_EMISSION");
        } else if (n.Contains("seat")) m = Urp.Lit(new Color(0.026f, 0.028f, 0.036f), 0f, 0.12f);
        else if (n.Contains("trim")) m = Urp.Lit(new Color(0.055f, 0.060f, 0.070f), 0.35f, 0.45f);
        else m = Urp.Lit(new Color(0.020f, 0.022f, 0.028f), 0f, 0.25f);
        m.name = "cockpit";
        return m;
    }


    // The U9X (Ddiaz Design U9, CC BY-NC-SA) keeps its own multi-material look:
    // paint gets the clear-coat swatch colour, glass the car-glass shader, and
    // everything else (carbon/details, textures lost on import) gloss black.
    static Material ApplyU9xMaterials(GameObject inst) {
        Material glassMat = null, paintMat = null;
        foreach (var r in inst.GetComponentsInChildren<Renderer>()) {
            var ms = r.sharedMaterials; bool changed = false;
            for (int i = 0; i < ms.Length; i++) {
                if (ms[i] == null) continue;
                string n = ms[i].name.ToLowerInvariant();
                if (n.Contains("glass")) { ms[i] = glassMat = glassMat != null ? glassMat : Urp.CarGlass(); changed = true; }
                else if (n.Contains("carpaint") || n.Contains("paint")) {
                    ms[i] = paintMat = paintMat != null ? paintMat : Urp.CarPaint(CarPaint.Color, ms[i].name);
                    changed = true;
                } else if (Urp.IsStandard(ms[i])) { ms[i] = Urp.FromStandard(ms[i]); changed = true; }
            }
            if (changed) r.sharedMaterials = ms;
        }
        foreach (var r in inst.GetComponentsInChildren<Renderer>()) {
            var ms = r.materials; bool changed = false;
            for (int i = 0; i < ms.Length; i++) {
                if (ms[i] == null) continue;
                string n = ms[i].name.ToLowerInvariant();
                if (n.Contains("paint") || n.Contains("glass")) continue;
                if (n.Contains("light")) {   // lamp slot: lit at night (lan 2027-01-02)
                    Urp.SetSurface(ms[i], 0f, 0.9f);
                    var lc = ms[i].color; float lm = Mathf.Max(lc.r, Mathf.Max(lc.g, lc.b));
                    if (lm > 0.01f) ms[i].SetColor("_EmissionColor", new Color(lc.r / lm, lc.g / lm, lc.b / lm) * 1.6f);
                    ms[i].EnableKeyword("_EMISSION");
                    changed = true; continue;
                }
                ms[i].color = new Color(0.03f, 0.03f, 0.035f);
                Urp.SetSurface(ms[i], 0.1f, n.Contains("carbon") ? 0.6f : 0.4f);
                changed = true;
            }
            if (changed) r.materials = ms;
        }
        if (paintMat != null) CarPaint.Apply(new System.Collections.Generic.List<Material> { paintMat });
        return paintMat;
    }


    // Brand cars (Sketchfab CC BY, converted offline to FBX merged by material;
    // see Resources/brandcars_credits.txt): each model keeps its own multi-
    // material look. Only the main paint recolours (lan: 主漆改色, never the
    // whole car) - Carrera/GT3 paint is a solid material (brandpaint8/10,
    // swatch 0 = factory colour in CarPaint), Huracán paint is baked blue in
    // the ext texture so it recolours through a hue-segmented paint mask
    // (orange accents/black/carbon/decals untouched; the rear-deck panel was
    // split into the glass material offline - lan: sto的背板是玻璃材质的).
    // Glass/tyres/wheels/carbon/lights/interior/badges/driver never recolour.
    static Material ApplyBrandMaterials(GameObject inst, int ci) {
        Material paintMat = null;
        var cache = new System.Collections.Generic.Dictionary<string, Material>();
        Material Tex(string res, float metal, float smooth, Color tint) {
            var m = Urp.Lit(tint, metal, smooth);
            var t = Resources.Load<Texture2D>(res);
            if (t != null) { m.SetTexture("_BaseMap", t); m.mainTexture = t; }
            return m;
        }
        Material AlphaTex(string res) {
            var m = Tex(res, 0.1f, 0.5f, Color.white);
            m.SetFloat("_AlphaClip", 1f); m.SetFloat("_Cutoff", 0.5f);
            m.EnableKeyword("_ALPHATEST_ON");
            return m;
        }
        Material For(string name) {
            if (cache.TryGetValue(name, out var m)) return m;
            string n = name.ToLowerInvariant();
            if (n.StartsWith("brandpaint")) m = paintMat = Urp.CarPaint(CarPaint.Color, name);
            else if (n == "paintmask_ext") {
                m = paintMat = Urp.CarPaintMask(Resources.Load<Texture2D>(Textures[ci]),
                    Resources.Load<Texture2D>(PaintMasks[ci]), PaintLum[ci]);
                m.name = "paintmask_ext";
            }
            else if (n == "glass") m = Urp.CarGlass();
            else if (n == "solid_black" || n == "solid_glossblack") m = Urp.Lit(new Color(0.015f, 0.015f, 0.017f), 0.2f, 0.6f);
            else if (n == "solid_caliper") m = Urp.Lit(new Color(0.41f, 0.35f, 0.0f), 0.3f, 0.5f);
            else if (n == "solid_chrome") m = Urp.Lit(new Color(0.9f, 0.92f, 0.95f), 1f, 0.95f);
            else if (n == "solid_trims") m = Urp.Lit(new Color(0.127f, 0.127f, 0.127f), 0.2f, 0.5f);
            else if (n == "solid_mirror") m = Urp.Lit(new Color(0.85f, 0.88f, 0.92f), 1f, 0.95f);
            else if (n == "solid_cage") m = Urp.Lit(new Color(0.0072f, 0.1483f, 0.5094f), 0.3f, 0.6f);
            else if (n.StartsWith("alpha_")) m = AlphaTex(n.Substring(6) + "_tex");
            else if (n == "tex_carrera_lights") {
                m = Tex("carrera_lights_tex", 0.47f, 0.34f, Color.white);
                var e = Resources.Load<Texture2D>("carrera_lights_emissive");
                if (e != null) {
                    m.SetTexture("_EmissionMap", e);
                    m.SetColor("_EmissionColor", Color.white);
                    m.EnableKeyword("_EMISSION");
                }
            }
            else if (n.StartsWith("tex_")) {
                // tex_carrera_detail -> carrera_detail_tex (tint = glTF baseColorFactor)
                string res = n.Substring(4) + "_tex";
                float metal = 0.25f, smooth = 0.55f; var tint = Color.white;
                if (n.Contains("detail")) { metal = 0.63f; smooth = 0.36f; tint = new Color(0.846f, 0.846f, 0.846f); }
                else if (n.Contains("interior") || n.Contains("cab")) { metal = 0.1f; smooth = 0.4f; }
                else if (n.Contains("engine") || n.Contains("chassis")) { metal = 0.4f; smooth = 0.45f; }
                else if (n.Contains("wheel") || n.Contains("rims")) { metal = 0.6f; smooth = 0.55f; }
                else if (n.Contains("lights")) { metal = 0.2f; smooth = 0.85f; }
                else if (n.Contains("carbon")) { metal = 0.3f; smooth = 0.6f; tint = new Color(0.882f, 0.882f, 0.882f); }
                else if (n.Contains("reflective") || n.Contains("brakelights")) { metal = 0.5f; smooth = 0.8f; tint = new Color(0.882f, 0.882f, 0.882f); }
                else if (n.Contains("driver")) { metal = 0f; smooth = 0.35f; }
                m = Tex(res, metal, smooth, tint);
            }
            else m = Urp.Lit(new Color(0.03f, 0.03f, 0.035f), 0.2f, 0.5f);
            if (m.name.Length == 0) m.name = name;
            cache[name] = m;
            return m;
        }
        foreach (var r in inst.GetComponentsInChildren<Renderer>()) {
            var ms = r.sharedMaterials;
            for (int i = 0; i < ms.Length; i++) {
                string slot = ms[i] != null ? ms[i].name : "";
                ms[i] = slot.StartsWith("wheelspin_") ? MakeWheelMaterial(ci, slot, paintMat, r) : For(slot);
            }
            r.sharedMaterials = ms;
        }
        SetLampFrame(paintMat, inst, ci);   // Huracán paintmask_ext night lamps
        if (paintMat != null) CarPaint.Apply(new System.Collections.Generic.List<Material> { paintMat });
        return paintMat;
    }

    public static int Index {
        get => Mathf.Clamp(PlayerPrefs.GetInt("car.choice", 0), 0, Names.Length - 1);
        set { PlayerPrefs.SetInt("car.choice", Mathf.Clamp(value, 0, Names.Length - 1)); PlayerPrefs.Save(); }
    }
    public static string Name => Names[Index];

    // A car imported in the garage (GLB/KN5 from the Files app) overrides the
    // own-car choice until an own car is picked again.
    public static bool UseImported {
        get => PlayerPrefs.GetInt("car.useImported", 0) == 1 && ImportedPath.Length > 0;
        set { PlayerPrefs.SetInt("car.useImported", value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static string ImportedPath {
        get => PlayerPrefs.GetString("car.importedPath", "");
        set { PlayerPrefs.SetString("car.importedPath", value ?? ""); PlayerPrefs.Save(); }
    }
}
