using System.Collections.Generic;
using UnityEngine;

// Body colours for the player's car (menu and in-game "车色" button), saved in PlayerPrefs.
// Applied to the car-paint materials of the U9X model ("...Carpaint...") or the stand-in car.
public static class CarPaint {
    public static readonly string[] Names = { "原厂色", "珍珠白", "曜石黑", "赛道红", "天际蓝", "竞速黄", "极光绿", "熔岩橙", "钛银" };
    public static readonly Color[] Colors = {
        new Color(0.2195f, 0.1989f, 0.2483f),   // the model's own paint
        new Color(0.90f, 0.90f, 0.88f),
        new Color(0.025f, 0.025f, 0.03f),
        new Color(0.68f, 0.04f, 0.05f),
        new Color(0.08f, 0.28f, 0.68f),
        new Color(0.95f, 0.70f, 0.04f),
        new Color(0.06f, 0.50f, 0.32f),
        new Color(0.95f, 0.36f, 0.04f),
        new Color(0.60f, 0.62f, 0.65f),
    };

    public static int Index {
        get => Mathf.Clamp(PlayerPrefs.GetInt("car.paint", 0), 0, Names.Length - 1);
        set { PlayerPrefs.SetInt("car.paint", ((value % Names.Length) + Names.Length) % Names.Length); PlayerPrefs.Save(); }
    }
    public static string Name => Names[Index];
    // swatch 0 keeps each car's baked paint, so its label is that car's factory colour
    static readonly string[] Factory = { "极光绿", "深海蓝", "珍珠白", "钢蓝", "珍珠白", "原厂紫灰", "珍珠白", "珍珠白", "原厂黄", "原厂蓝", "原厂蓝", "原厂黑", "深海蓝", "原厂白", "天蓝", "天蓝", "原厂黑", "深海蓝" };   // 17 湾速MPV (night14 added the car, this label was missing -> DisplayName IndexOutOfRange in the pause menu)
    public static string DisplayName => Index == 0
        ? (CarChoice.UseImported || CarChoice.Index >= Factory.Length ? "原厂色" : Factory[CarChoice.Index]) : Name;
    public static Color Color => Colors[Index];
    // livery schemes: each swatch pairs a body colour with an accent colour
    // (mask G channel; only the U9X race car has an accent mask, other cars
    // ignore it). Swatch 0 keeps the factory white/acid livery.
    public static readonly Color[] Accents = {
        new Color(0.62f, 0.85f, 0.08f),   // factory acid
        new Color(0.62f, 0.85f, 0.08f),   // pearl white + acid
        new Color(0.62f, 0.85f, 0.08f),   // obsidian black + acid
        new Color(0.93f, 0.94f, 0.95f),   // race red + white
        new Color(0.95f, 0.70f, 0.04f),   // sky blue + racing yellow
        new Color(0.03f, 0.03f, 0.035f),  // racing yellow + black
        new Color(0.93f, 0.94f, 0.95f),   // aurora green + white
        new Color(0.03f, 0.03f, 0.035f),  // lava orange + black
        new Color(0.68f, 0.04f, 0.05f),   // titanium silver + red
    };
    public static Color Accent => Accents[Index];
    // factory paint (linear) for the solid-paint brand cars, by CarChoice index:
    // Carrera 4S yellow-orange (glTF baseColorFactor), GT3 RS blue (FBX bodycolor)
    static readonly Color[] FactoryColors = {
        Color.black, Color.black, Color.black, Color.black, Color.black, Color.black,
        Color.black, Color.black,
        new Color(1.0f, 0.669f, 0.007f), Color.black,
        new Color(0.0072f, 0.1483f, 0.5094f), Color.black, new Color(0.02f, 0.10f, 0.35f), Color.black, Color.black, new Color(0.17f, 0.42f, 0.75f), Color.black, Color.black };
    public static void Next() => Index = Index + 1;

    // the paint materials of a car: instances, so recolouring one car leaves the model asset alone
    public static List<Material> Find(GameObject car) {
        var list = new List<Material>();
        foreach (var r in car.GetComponentsInChildren<Renderer>()) {
            var shared = r.sharedMaterials;
            bool any = false;
            foreach (var m in shared) if (m != null && m.name.IndexOf("paint", System.StringComparison.OrdinalIgnoreCase) >= 0) any = true;
            if (!any) continue;
            var inst = r.materials;
            for (int i = 0; i < inst.Length; i++)
                if (shared[i] != null && shared[i].name.IndexOf("paint", System.StringComparison.OrdinalIgnoreCase) >= 0) list.Add(inst[i]);
        }
        return list;
    }

    // white-model accent material (U9X race car): recoloured as a pair
    // with the body whenever the body paint is applied
    static Material accentMat;
    public static void RegisterAccent(Material m) => accentMat = m;

    public static void Apply(List<Material> mats) {
        if (mats == null) return;
        foreach (var m in mats) {
            if (m == null) continue;
            if (m.name.StartsWith("brandpaint")) {
                // solid-paint brand cars (Carrera 4S / GT3 RS): swatch 0 is the
                // model's own paint colour, named by car index (brandpaint8/10)
                int ci = int.TryParse(m.name.Substring(10), out var v) ? v : -1;
                m.color = Index == 0 && ci >= 0 && ci < FactoryColors.Length ? FactoryColors[ci] : Color;
            } else if (m.name == "paintbody") {
                // swatch 0 = factory white/acid, others pair body+accent
                m.color = Index == 0 ? new Color(0.93f, 0.94f, 0.95f) : Color;
                if (accentMat != null) accentMat.color = Accent;
            } else if (m.HasProperty("_PaintAmount")) {
                // BaySpeed own cars (CarPaintMask): swatch 0 = original baked paint,
                // any other swatch recolours inside the paint mask only
                m.SetFloat("_PaintAmount", Index == 0 ? 0f : 1f);
                m.SetColor("_PaintColor", Color);
                if (m.HasProperty("_AccentColor")) m.SetColor("_AccentColor", Accent);
            } else m.color = Color;
        }
    }
}
