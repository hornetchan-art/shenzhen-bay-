using UnityEngine;
using UnityEngine.SceneManagement;

// Start screen: pick a map. Command line: -peakroad / -shenzhen / -corridor skip the menu,
// -autoshot <dir> runs the automated screenshot pass (see AutoShot).
public class GameMenu : MonoBehaviour {
    static string pending; // map to start after a scene reload

    void Start() {
        var args = LaunchArgs.Get();
        string choice = pending; pending = null;
        foreach (var a in args) {
            if (a == "-peakroad" || a == "-autoshot") choice = choice ?? "peak";
            if (a == "-shenzhen" || a == "-binhai") choice = choice ?? "binhai";
            if (a == "-corridor") choice = choice ?? "corridor";
        }
        if (choice != null) Launch(choice);
    }

    public void Launch(string map) {
        PeakRoadGame.SpawnSeaCircuit = map == "seacircuit";
        if (map == "seacircuit") map = "binhai";   // same merged world, spawn on the circuit
        ExitGarage();   // take the 3D showroom (camera/lights) down before the game builds its own
        // All maps run the same track game; Shenzhen adds lan's OSM city as scenery, the
        // corridor puts both into one world joined by the real road network.
        var go = new GameObject("TrackGame");
        go.SetActive(false);                       // set the map before Start runs
        var game = go.AddComponent<PeakRoadGame>();
        game.map = MapConfig.ById(map);
        if (LaunchArgs.Has("-autoshot"))
            go.AddComponent<AutoShot>();
        go.SetActive(true);
        launched = true;
        Destroy(this);
    }

    public static void BackToMenu() {
        pending = null;
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    // Welcome screen over lan's BaySpeed poster (Assets/Resources/welcome_bg.jpg, landscape
    // 2048x945): the poster's own 湾区极速 BaySpeed title fills the left half, so the map cards
    // stack down the right side instead of covering it, with the body colour swatches under
    // them (also in the pause sheet while driving); the taps are IMGUI buttons over them.
    // Without the poster it falls back to the plain dark background with the game title.
    bool launched;
    static Texture2D bg; static bool bgTried;
    static Texture2D garageBg; static bool garageBgTried;
    void OnGUI() {
        if (launched || AutoShot.NoGui) return;
        UiFont.Apply();
        Hud.Begin();
        if (garage) Garage(); else Menu();
    }
    bool garage;

    // the poster cover-filling the screen (centre-cropped, never stretched) under a light
    // dark wash so the white text stays readable; false when the texture is missing
    static bool Background() => Background(ref bg, ref bgTried, "welcome_bg", 0.16f);

    static bool Background(ref Texture2D tex, ref bool tried, string name, float wash) {
        if (!tried) { tried = true; tex = Resources.Load<Texture2D>(name); }
        if (tex == null) { Hud.Dim(new Color(0.035f, 0.04f, 0.055f, 1f)); return false; }
        if (Event.current.type == EventType.Repaint) {
            float scale = Mathf.Max(Screen.width / (float)tex.width, Screen.height / (float)tex.height);
            float w = tex.width * scale, h = tex.height * scale;
            var keep = GUI.color; GUI.color = Color.white;
            GUI.DrawTexture(new Rect((Screen.width - w) / 2f, (Screen.height - h) / 2f, w, h), tex);
            GUI.color = keep;
        }
        Hud.Dim(new Color(0.02f, 0.03f, 0.05f, wash));
        return true;
    }

    void Menu() {
        float W = Hud.W, H = Hud.H;
        bool poster = Background();
        Hud.TextShadow = 0.55f;                                    // white text over a bright poster
        const float cw = 320f, ch = 60f, gap = 10f;
        float x0 = W - Hud.SafeR - cw - 8f;
        float top = Mathf.Max(Hud.SafeT + 6f, (H - (poster ? 370f : 402f)) / 2f);   // heading + 4 map cards + garage card
        if (!poster) Hud.Text(x0 + 4f, top + 16f, "港深实景驾驶", Hud.Cjk, 28f, Hud.Label);
        Hud.Text(x0 + 4f, top + (poster ? 16f : 40f), "选择地图", Hud.Cjk, 16f, Hud.Label);
        float cy = top + (poster ? 30f : 54f);
        if (Card(x0, cy, cw, ch, "香港 · 山顶道", "照片级实景 · 3.8 km 计时赛", Hud.Blue)) Launch("peak");
        if (Card(x0, cy + ch + gap, cw, ch, "深圳湾 · 滨海大道", "开放地图 · 7.4 km 计时赛", Hud.Cyan)) Launch("binhai");
        if (Card(x0, cy + 2f * (ch + gap), cw, ch, "深港全程 · 深圳湾→山顶", "54 km · 跨海大桥 · 隧道", Hud.Green)) Launch("corridor");
        if (Card(x0, cy + 3f * (ch + gap), cw, ch, "海上春笋赛道", "海岛赛道 · 一圈 4.3 km · 引道在春笋", new Color(0.95f, 0.55f, 0.25f))) Launch("seacircuit");
        // car + colour live inside the garage now (the welcome pills were
        // too small for seven cars and had no room for imported ones):
        // one big direct-to-garage card showing the current vehicle
        float gy = cy + 4f * ch + 3f * gap + 14f;
        string vehicle = CarChoice.UseImported
            ? System.IO.Path.GetFileNameWithoutExtension(CarChoice.ImportedPath)
            : CarChoice.Name;
        if (vehicle.Length > 18) vehicle = vehicle.Substring(0, 17) + "…";
        if (Card(x0, gy, cw, ch, "车库", vehicle + " · 选车 · 换色 · 导入",
                 new Color(0.85f, 0.68f, 0.38f))) EnterGarage();
        Hud.TextShadow = 0f;
    }

    // Garage: the selected car on the centre bay of the true-3D showroom
    // (GarageShowroom, drag to orbit), the four own cars as cards along the
    // bottom, body-colour swatches above them, and the GLB/KN5 import panel
    // (files dropped into the app folder from the iOS Files app; FBX listed,
    // needs GLB conversion) top-right. Without the showroom model it falls
    // back to the garage_bg.jpg photo backdrop under the same overlay.
    System.Collections.Generic.List<string> imported;
    // one entry per CarChoice.Names car (17 since UX500e joined; 16 since skyGT replaced the original deep blue GT;
    // a short array here threw IndexOutOfRange in Garage() and hid the last car)
    internal static readonly string[] carInfo = {
        "电动超跑 · 4.68m", "描块GT · 4.85m", "硬派SUV · 4.74m", "GT跑车 · 4.85m", "飞行敞篷 · 4.72m", "电动超跑 · 4.97m", "RR摩托 · 1.75m", "赛车 · 4.97m",
        "跑车 · 4.52m", "超跑 · 4.54m", "赛车 · 4.55m", "超跑 · 4.79m", "GT跑车 · 4.70m", "超跑 · 4.85m", "描块超跑 · 4.85m", "拆件超跑 · 4.85m", "GT赛车 · 4.90m", "MPV · 4.76m" };
    GarageShowroom showroom;

    int seenPickVersion;
    string importMenuFor;   // imported card tapped: its menu is open
    bool importOpen;        // import panel: hidden until 导入车辆 (next to 返回) is tapped

    void EnterGarage() {
        garage = true;
        importOpen = false;
        ImportedCar.CheckPending();   // share-sheet "Open in" file, if any
        imported = ImportedCar.Scan();
        if (showroom == null) {
            var go = new GameObject("GarageShowroom");
            var sr = go.AddComponent<GarageShowroom>();
            if (sr.Build()) showroom = sr;
            else Destroy(go);   // no model: photo backdrop fallback in Garage()
        }
    }

    void ExitGarage() {
        garage = false;
        if (showroom != null) { showroom.Shutdown(); Destroy(showroom.gameObject); showroom = null; }
    }

    void Garage() {
        float W = Hud.W, H = Hud.H;
        if (showroom == null)
            Background(ref garageBg, ref garageBgTried, "garage_bg", 0.45f);
        Hud.TextShadow = 0.55f;
        float x0 = Hud.SafeL + 24f, y0 = Hud.SafeT + 14f;
        Hud.Text(x0, y0 + 24f, "车库", Hud.Cjk, 26f, Hud.Label);
        Hud.Capsule(x0 + 2f, y0 + 32f, 44f, 2.5f, new Color(0.85f, 0.68f, 0.38f, 0.95f));   // showroom gold accent
        Hud.Text(x0 + 64f, y0 + 22f, showroom != null ? "拖动旋转 · 双指缩放 · 选一台车" : "选一台车 · 导入 GLB/FBX/KN5/ZIP/7Z",
                 Hud.Cjk, 12f, Hud.Secondary);
        Hud.Capsule(W - Hud.SafeR - 96f, y0, 72f, 30f, Hud.Alpha(Color.white, 0.9f));
        Hud.Text(W - Hud.SafeR - 60f, y0 + 20f, "返回", Hud.Cjk, 14f, new Color(0.08f, 0.09f, 0.11f), 0);
        if (Hud.Clicked(W - Hud.SafeR - 96f, y0, 72f, 30f)) { ExitGarage(); Hud.TextShadow = 0f; return; }
        // 导入车辆 button right next to 返回; the import panel only opens on tap
        float ibx = W - Hud.SafeR - 96f - 104f;
        Hud.Capsule(ibx, y0, 96f, 30f, importOpen
            ? new Color(0.85f, 0.68f, 0.38f, 0.95f) : Hud.Alpha(new Color(0.04f, 0.05f, 0.07f), 0.55f));
        Hud.Text(ibx + 48f, y0 + 20f, "导入车辆", Hud.Cjk, 14f,
                 importOpen ? new Color(0.08f, 0.09f, 0.11f) : Hud.Label, 0);
        if (Hud.Clicked(ibx, y0, 96f, 30f)) importOpen = !importOpen;

        // a file just arrived via document picker / share sheet: select it
        if (ImportedCar.PickVersion != seenPickVersion) {
            seenPickVersion = ImportedCar.PickVersion;
            imported = ImportedCar.Scan();
            if (ImportedCar.LastPicked.Length > 0 && ImportedCar.Supported(ImportedCar.LastPicked)) {
                CarChoice.ImportedPath = ImportedCar.LastPicked;
                CarChoice.UseImported = true;
                if (showroom != null) showroom.ShowImported();
            }
        }

        // import panel, top-right under the buttons: only after tapping 导入车辆
        if (importOpen) {
            // import panel, top-right under the back button
            float iw = 312f, ix = W - Hud.SafeR - iw - 24f, iy = y0 + 42f;
            if (imported == null) imported = ImportedCar.Scan();
            int rows = Mathf.Max(1, Mathf.Min(imported.Count, 4));
            float ih = 34f + rows * 32f + (CarChoice.UseImported ? 34f : 6f);
            Hud.Glass(ix, iy, iw, ih, 16f, Hud.Kind.Card);
            Hud.Text(ix + 14f, iy + 22f, "导入车辆", Hud.Cjk, 14f, Hud.Label);
            Hud.Capsule(ix + iw - 132f, iy + 6f, 62f, 24f, new Color(0.85f, 0.68f, 0.38f, 0.95f));
            Hud.Text(ix + iw - 101f, iy + 22f, "选择文件", Hud.Cjk, 12f, new Color(0.08f, 0.09f, 0.11f), 0);
            if (Hud.Clicked(ix + iw - 132f, iy + 6f, 62f, 24f)) ImportedCar.PickFile();
            Hud.Capsule(ix + iw - 66f, iy + 6f, 52f, 24f, Hud.Alpha(new Color(0.04f, 0.05f, 0.07f), 0.55f));
            Hud.Text(ix + iw - 40f, iy + 22f, "刷新", Hud.Cjk, 12f, Hud.Label, 0);
            if (Hud.Clicked(ix + iw - 66f, iy + 6f, 52f, 24f)) imported = ImportedCar.Scan();
            float ly = iy + 34f;
            if (imported.Count == 0)
                Hud.Text(ix + 14f, ly + 20f, "暂无导入文件 · 点选择文件导入 GLB/FBX/KN5/ZIP/7Z", Hud.Cjk, 11f, Hud.Tertiary);
            for (int i = 0; i < imported.Count && i < 4; i++) {
                string f = imported[i];
                bool sup = ImportedCar.Supported(f);
                bool on = CarChoice.UseImported && CarChoice.ImportedPath == f;
                if (on) Hud.Round(ix + 6f, ly + i * 32f, iw - 12f, 28f, 10f, Hud.Alpha(new Color(0.85f, 0.68f, 0.38f), 0.35f));
                string fn = System.IO.Path.GetFileName(f);
                if (fn.Length > 26) fn = fn.Substring(0, 25) + "…";
                Hud.Text(ix + 14f, ly + i * 32f + 19f,
                    fn + (ImportedCar.IsArchive(f) ? "  (解压导入)" : ""),
                    Hud.Cjk, 12.5f, sup ? Hud.Label : Hud.Tertiary);
                if (on) Hud.Text(ix + iw - 14f, ly + i * 32f + 19f, "使用中", Hud.Cjk, 11.5f, Hud.Green, 1);
                if (sup && Hud.Clicked(ix + 6f, ly + i * 32f, iw - 12f, 28f)) {
                    CarChoice.ImportedPath = f; CarChoice.UseImported = true;
                    if (showroom != null) showroom.ShowImported();
                }
            }
            if (CarChoice.UseImported) {
                float fy = ly + rows * 32f + 2f;
                bool flip = PlayerPrefs.GetInt("car.importedFlip", 0) == 1;
                Hud.Capsule(ix + 10f, fy, 150f, 26f, Hud.Alpha(new Color(0.04f, 0.05f, 0.07f), 0.55f));
                Hud.Text(ix + 85f, fy + 18f, flip ? "车头方向: 已翻转" : "车头反了? 点此翻转", Hud.Cjk, 11.5f, Hud.Label, 0);
                if (Hud.Clicked(ix + 10f, fy, 150f, 26f)) {
                    PlayerPrefs.SetInt("car.importedFlip", flip ? 0 : 1); PlayerPrefs.Save();
                    if (showroom != null) showroom.ShowImported();
                }
            }

            if (ImportedCar.Status.Length > 0)
                Hud.Text(ix + 4f, iy + ih + 16f, ImportedCar.Status, Hud.Cjk, 11f, Hud.Secondary);
        }

        // imported cars as extra cards (an import is a new car option, not
        // just a panel row), counted before layout: 14 own cars squeezed into
        // one row overlapped, so the strip wraps to rows of seven
        var extra = new System.Collections.Generic.List<string>();
        if (imported != null) foreach (var f in imported) {
            // an archive and the model extracted from it are one car
            string stem = System.IO.Path.GetFileNameWithoutExtension(f);
            bool dup = false;
            foreach (var e in extra)
                if (System.IO.Path.GetFileNameWithoutExtension(e) == stem) { dup = true; break; }
            if (!dup && extra.Count < 4) extra.Add(f);
        }
        int own = CarChoice.Names.Length;
        int total = own + extra.Count;
        const int perRow = 7;
        int cardRows = (total + perRow - 1) / perRow;
        float cardH = 50f, rowGap = 8f;
        float stripH = cardRows * cardH + (cardRows - 1) * rowGap;
        float cardY = H - Hud.SafeB - stripH - 12f;   // text-only cards: the 3D model above is the picture

        // body colour swatches, bottom-right above the cards (same choice as the menu)
        int n = CarPaint.Colors.Length;
        const float sd = 24f, sg = 10f;
        float sw = n * sd + (n - 1) * sg;
        float sx0 = W - Hud.SafeR - 24f - sw, sy = cardY - 44f;
        Hud.Text(sx0 - 8f, sy + 17f, "车身颜色 · " + CarPaint.DisplayName, Hud.Cjk, 12f, Hud.Secondary, 1);
        for (int i = 0; i < n; i++) {
            float cx = sx0 + i * (sd + sg) + sd / 2f, cyy = sy + sd / 2f;
            bool on = i == CarPaint.Index;
            if (on) { Hud.Disc(cx, cyy, sd + 6f, Hud.Label); Hud.Disc(cx, cyy, sd + 1f, new Color(0.035f, 0.04f, 0.055f)); }
            else Hud.Disc(cx, cyy, sd, Hud.Alpha(Color.white, 0.25f));
            Hud.Disc(cx, cyy, sd - 3f, CarPaint.Colors[i]);
            if (Hud.Clicked(cx - sd / 2f - sg / 2f, sy - 4f, sd + sg, sd + 8f)) {
                CarPaint.Index = i;
                if (showroom != null) showroom.RefreshColour();
            }
        }

        // the own vehicles along the bottom in rows of seven, then every
        // imported car as its own card; tapping one puts it on the plinth
        float gap = 8f;
        float cw = (W - Hud.SafeL - Hud.SafeR - 48f - gap * (perRow - 1)) / perRow;
        for (int i = 0; i < total; i++) {
            float cx = x0 + (i % perRow) * (cw + gap);
            float cy = cardY + (i / perRow) * (cardH + rowGap);
            bool imp = i >= own;
            string f = imp ? extra[i - own] : null;
            bool on = imp ? CarChoice.UseImported && CarChoice.ImportedPath == f
                          : !CarChoice.UseImported && CarChoice.Index == i;
            if (on) Hud.Round(cx - 2f, cy - 2f, cw + 4f, cardH + 4f, 20f, new Color(0.85f, 0.68f, 0.38f, 0.9f));
            Hud.Glass(cx, cy, cw, cardH, 18f, Hud.Kind.Card);
            Hud.Disc(cx + 17f, cy + 20f, 13f, imp ? new Color(0.85f, 0.68f, 0.38f) : CarChoice.Swatches[i]);
            string name = imp ? System.IO.Path.GetFileNameWithoutExtension(f) : CarChoice.Names[i];
            if (name.Length > 10) name = name.Substring(0, 9) + "…";
            Hud.Text(cx + 29f, cy + 25f, name, Hud.Cjk, 12.5f, Hud.Label);
            Hud.Text(cx + 10f, cy + 43f,
                     imp ? "导入 · " + System.IO.Path.GetExtension(f).TrimStart('.').ToUpperInvariant()
                         : i < carInfo.Length ? carInfo[i] : "",
                     Hud.Cjk, 10f, Hud.Secondary);
            if (on) Hud.Text(cx + cw - 10f, cy + 25f, "使用中", Hud.Cjk, 11f, Hud.Green, 1);
            if (Hud.Clicked(cx, cy, cw, cardH)) {
                if (imp) {
                    CarChoice.ImportedPath = f; CarChoice.UseImported = true;
                    importMenuFor = f;   // tapping an imported vehicle opens its menu
                    if (showroom != null) showroom.ShowImported();
                } else {
                    CarChoice.Index = i; CarChoice.UseImported = false;
                    importMenuFor = null;
                    if (showroom != null) showroom.SetCar(i);
                }
            }
        }
        // imported vehicle menu: flip the nose if the model faces backwards
        if (importMenuFor != null) {
            float mw = 300f, mh = 92f, mx = (W - mw) / 2f, my = cardY - mh - 58f;
            Hud.Glass(mx, my, mw, mh, 16f, Hud.Kind.Card);
            string mn = System.IO.Path.GetFileName(importMenuFor);
            if (mn.Length > 30) mn = mn.Substring(0, 29) + "…";
            Hud.Text(mx + 14f, my + 24f, mn, Hud.Cjk, 13f, Hud.Label);
            Hud.Text(mx + mw - 14f, my + 24f, "使用中", Hud.Cjk, 11f, Hud.Green, 1);
            bool flip = PlayerPrefs.GetInt("car.importedFlip", 0) == 1;
            Hud.Capsule(mx + 14f, my + 40f, 170f, 30f, Hud.Alpha(new Color(0.04f, 0.05f, 0.07f), 0.55f));
            Hud.Text(mx + 99f, my + 60f, flip ? "车头方向: 已翻转" : "车头反了? 点此翻转", Hud.Cjk, 12f, Hud.Label, 0);
            if (Hud.Clicked(mx + 14f, my + 40f, 170f, 30f)) {
                PlayerPrefs.SetInt("car.importedFlip", flip ? 0 : 1); PlayerPrefs.Save();
                if (showroom != null) showroom.ShowImported();
            }
            Hud.Capsule(mx + mw - 86f, my + 40f, 72f, 30f, Hud.Alpha(Color.white, 0.9f));
            Hud.Text(mx + mw - 50f, my + 60f, "返回", Hud.Cjk, 12f, new Color(0.08f, 0.09f, 0.11f), 0);
            if (Hud.Clicked(mx + mw - 86f, my + 40f, 72f, 30f)) importMenuFor = null;
        }
        Hud.TextShadow = 0f;
    }

    // a map as a glass card: accent dot, name, description, chevron; true when tapped
    static bool Card(float x, float y, float w, float h, string title, string sub, Color accent) {
        Hud.Glass(x, y, w, h, 18f, Hud.Kind.Card);                // dense glass, readable over the poster
        Hud.Disc(x + 28f, y + h / 2f, 30f, Hud.Alpha(accent, 0.22f));
        Hud.Disc(x + 28f, y + h / 2f, 12f, accent);
        Hud.Text(x + 54f, y + h / 2f - 2f, title, Hud.Cjk, 18f, Hud.Label);
        Hud.Text(x + 54f, y + h / 2f + 17f, sub, Hud.Cjk, 11.5f, Hud.Secondary);
        Hud.Text(x + w - 20f, y + h / 2f + 8f, "›", Hud.Num, 26f, Hud.Tertiary, 1);
        return Hud.Clicked(x, y, w, h);
    }
}
