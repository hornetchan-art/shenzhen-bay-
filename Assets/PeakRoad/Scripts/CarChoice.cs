using UnityEngine;

// Which of BaySpeed's own cars the player drives, picked on the welcome screen and saved
// in PlayerPrefs. Both are original Hunyuan3D multi-view 50k models converted to FBX at
// real size with the 4K base-colour map beside them in Resources (FBX-embedded textures
// are unreliable on import); wheels are fused into the body. 车色 recolours the paint
// through a per-car paint mask (PeakRoad/CarPaintMask): swatch 0 keeps the baked paint,
// the other swatches paint any colour inside the mask only.
public static class CarChoice {
    public static readonly string[] Names = { "极光绿跑", "深海蓝GT", "水上SUV", "GT100k", "Roadster", "仰望U9X", "RR摩托", "U9X赛车" };
    public static readonly string[] Models = { "bayspeed_car", "gt_car", "u8_car", "gt100k_car", "roadster_car", "u9x", "moto_car", "u9xrace_car" };
    public static readonly string[] Textures = { "bayspeed_car_tex", "gt_car_tex", "u8_car_tex", "gt100k_car_tex", "roadster_car_tex", "", "moto_car_tex", "" };
    public static readonly string[] PaintMasks = { "bayspeed_car_paintmask", "gt_car_paintmask", "u8_car_paintmask", "gt100k_car_paintmask", "roadster_car_paintmask", "", "moto_car_paintmask", "" };
    // mean luminance of each car's baked paint in its texture (mask-weighted, measured
    // offline): the shader scales the chosen colour by texel luminance over this, so
    // the baked shading survives the recolour
    public static readonly float[] PaintLum = { 0.40f, 0.157f, 0.614f, 0.135f, 0.761f, 0.22f, 0.683f, 0.90f };
    public static readonly float[] Lengths = { 4.68f, 4.85f, 5.28f, 4.85f, 4.72f, 4.97f, 2.10f, 4.97f };   // metres
    // swatch shown next to each name in the menu (the baked-in paint colour)
    public static readonly Color[] Swatches = {
        new Color(0.62f, 0.85f, 0.08f),   // acid green
        new Color(0.05f, 0.16f, 0.38f),   // deep-sea blue
        new Color(0.92f, 0.92f, 0.90f),   // pearl white amphibious SUV
        new Color(0.20f, 0.32f, 0.48f),   // steel blue GT100k (100k-face, glass separated)
        new Color(0.93f, 0.94f, 0.95f),   // pearl white flying Roadster (200k-face)
        new Color(0.22f, 0.20f, 0.25f),   // U9X purple-grey (Ddiaz Design, CC BY-NC-SA)
        new Color(0.93f, 0.94f, 0.95f),   // pearl white RR motorcycle (100k-face)
        new Color(0.93f, 0.94f, 0.95f),   // white U9X race car (2M Hunyuan rebuilt to 100k, glass separated)
    };
    // the SUV floats: in water it drives at up to 100 km/h instead of stopping at the shore
    public static readonly bool[] Amphibious = { false, false, true, false, false, false, false, false };
    public static bool AmphibiousSelected => !UseImported && Amphibious[Index];   // imported cars never float
    // the Roadster flies: past 100 km/h it gradually lifts, up to 100 m (PeakRoadGame)
    public static readonly bool[] Flying = { false, false, false, false, true, false, false, false };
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
        (Index == 0 || Index == 1 || Index == 2);

    public const int U9RaceIndex = 7;
    public static Material ApplyMaterials(GameObject inst, int ci) {
        if (ci == U9xIndex) return ApplyU9xMaterials(inst);
        if (ci == U9RaceIndex) return ApplyWhiteMaterials(inst);
        var tex = Resources.Load<Texture2D>(Textures[ci]);
        var mask = Resources.Load<Texture2D>(PaintMasks[ci]);
        var mat = Urp.CarPaintMask(tex, mask, PaintLum[ci]);
        var cache = new System.Collections.Generic.Dictionary<string, Material>();
        Material For(string name) {
            if (cache.TryGetValue(name, out var m)) return m;
            string n = name.ToLowerInvariant();
            if (n.Contains("glass")) m = Urp.CarGlass();
            else if (n.Contains("cockpit")) m = CockpitMaterial(n);
            else m = mat;
            cache[name] = m;
            return m;
        }
        foreach (var r in inst.GetComponentsInChildren<Renderer>()) {
            var ms = r.sharedMaterials;
            for (int i = 0; i < ms.Length; i++)
                ms[i] = For(ms[i] != null ? ms[i].name : "");
            r.sharedMaterials = ms;
        }
        CarPaint.Apply(new System.Collections.Generic.List<Material> { mat });
        return mat;
    }


    // U9X race car as a white model (lan, 2026-12-20: no texture, it was
    // blurry): faces are split offline into PaintBody / PaintAccent /
    // Carbon / CarbonTrim / Tyre / LightRed / LightFront / GlassTint /
    // Cockpit* material slots, so colour schemes are pure materials -
    // sharp at any distance, body+accent recolour as a pair (CarPaint).
    static Material ApplyWhiteMaterials(GameObject inst) {
        var body = Urp.CarPaint(Color.white, "paintbody");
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
            else if (n.Contains("carbontrim")) m = Urp.Lit(new Color(0.070f, 0.075f, 0.085f), 0.35f, 0.55f);
            else m = Urp.Lit(new Color(0.025f, 0.025f, 0.030f), 0.30f, 0.62f);   // carbon
            if (m.name.Length == 0) m.name = name;
            cache[name] = m;
            return m;
        }
        foreach (var r in inst.GetComponentsInChildren<Renderer>()) {
            var ms = r.sharedMaterials;
            for (int i = 0; i < ms.Length; i++)
                ms[i] = For(ms[i] != null ? ms[i].name : "");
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
                if (n.Contains("light")) { Urp.SetSurface(ms[i], 0f, 0.9f); changed = true; continue; }
                ms[i].color = new Color(0.03f, 0.03f, 0.035f);
                Urp.SetSurface(ms[i], 0.1f, n.Contains("carbon") ? 0.6f : 0.4f);
                changed = true;
            }
            if (changed) r.materials = ms;
        }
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
