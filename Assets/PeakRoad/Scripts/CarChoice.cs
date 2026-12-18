using UnityEngine;

// Which of BaySpeed's own cars the player drives, picked on the welcome screen and saved
// in PlayerPrefs. Both are original Hunyuan3D multi-view 50k models converted to FBX at
// real size with the 4K base-colour map beside them in Resources (FBX-embedded textures
// are unreliable on import); wheels are fused into the body. 车色 recolours the paint
// through a per-car paint mask (PeakRoad/CarPaintMask): swatch 0 keeps the baked paint,
// the other swatches paint any colour inside the mask only.
public static class CarChoice {
    public static readonly string[] Names = { "极光绿跑", "深海蓝GT", "水上SUV", "GT100k" };
    public static readonly string[] Models = { "bayspeed_car", "gt_car", "u8_car", "gt100k_car" };
    public static readonly string[] Textures = { "bayspeed_car_tex", "gt_car_tex", "u8_car_tex", "gt100k_car_tex" };
    public static readonly string[] PaintMasks = { "bayspeed_car_paintmask", "gt_car_paintmask", "u8_car_paintmask", "gt100k_car_paintmask" };
    // mean luminance of each car's baked paint in its texture (mask-weighted, measured
    // offline): the shader scales the chosen colour by texel luminance over this, so
    // the baked shading survives the recolour
    public static readonly float[] PaintLum = { 0.40f, 0.157f, 0.614f, 0.135f };
    public static readonly float[] Lengths = { 4.68f, 4.85f, 5.28f, 4.85f };   // metres
    // swatch shown next to each name in the menu (the baked-in paint colour)
    public static readonly Color[] Swatches = {
        new Color(0.62f, 0.85f, 0.08f),   // acid green
        new Color(0.05f, 0.16f, 0.38f),   // deep-sea blue
        new Color(0.92f, 0.92f, 0.90f),   // pearl white amphibious SUV
        new Color(0.20f, 0.32f, 0.48f),   // steel blue GT100k (100k-face, glass separated)
    };
    // the SUV floats: in water it drives at up to 100 km/h instead of stopping at the shore
    public static readonly bool[] Amphibious = { false, false, true, false };
    public static bool AmphibiousSelected => Amphibious[Index];

    // Assign the paint-mask material to slot 0 of every renderer; extra slots are the
    // separated glass (GT100k slot 1 "GlassTint") and get the tinted car-glass shader
    // instead of being flattened into the paint material. Returns the paint material.
    public static Material ApplyMaterials(GameObject inst, int ci) {
        var tex = Resources.Load<Texture2D>(Textures[ci]);
        var mask = Resources.Load<Texture2D>(PaintMasks[ci]);
        var mat = Urp.CarPaintMask(tex, mask, PaintLum[ci]);
        Material glass = null;
        foreach (var r in inst.GetComponentsInChildren<Renderer>()) {
            var ms = r.sharedMaterials;
            if (ms.Length <= 1) { r.sharedMaterial = mat; continue; }
            ms[0] = mat;
            for (int i = 1; i < ms.Length; i++)
                ms[i] = glass != null ? glass : (glass = Urp.CarGlass());
            r.sharedMaterials = ms;
        }
        CarPaint.Apply(new System.Collections.Generic.List<Material> { mat });
        return mat;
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
