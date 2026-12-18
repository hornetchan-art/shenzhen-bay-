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
    void OnGUI() {
        if (launched || AutoShot.NoGui) return;
        UiFont.Apply();
        Hud.Begin();
        Menu();
    }

    // the poster cover-filling the screen (centre-cropped, never stretched) under a light
    // dark wash so the white text stays readable; false when the texture is missing
    static bool Background() {
        if (!bgTried) { bgTried = true; bg = Resources.Load<Texture2D>("welcome_bg"); }
        if (bg == null) { Hud.Dim(new Color(0.035f, 0.04f, 0.055f, 1f)); return false; }
        if (Event.current.type == EventType.Repaint) {
            float scale = Mathf.Max(Screen.width / (float)bg.width, Screen.height / (float)bg.height);
            float w = bg.width * scale, h = bg.height * scale;
            var keep = GUI.color; GUI.color = Color.white;
            GUI.DrawTexture(new Rect((Screen.width - w) / 2f, (Screen.height - h) / 2f, w, h), bg);
            GUI.color = keep;
        }
        Hud.Dim(new Color(0.02f, 0.03f, 0.05f, 0.16f));
        return true;
    }

    void Menu() {
        float W = Hud.W, H = Hud.H;
        bool poster = Background();
        Hud.TextShadow = 0.55f;                                    // white text over a bright poster
        const float cw = 320f, ch = 60f, gap = 10f;
        float x0 = W - Hud.SafeR - cw - 8f;
        float top = Mathf.Max(Hud.SafeT + 6f, (H - (poster ? 348f : 380f)) / 2f);   // heading + 3 cards + car row + colour row
        if (!poster) Hud.Text(x0 + 4f, top + 16f, "港深实景驾驶", Hud.Cjk, 28f, Hud.Label);
        Hud.Text(x0 + 4f, top + (poster ? 16f : 40f), "选择地图", Hud.Cjk, 16f, Hud.Label);
        float cy = top + (poster ? 30f : 54f);
        if (Card(x0, cy, cw, ch, "香港 · 山顶道", "照片级实景 · 3.8 km 计时赛", Hud.Blue)) Launch("peak");
        if (Card(x0, cy + ch + gap, cw, ch, "深圳湾 · 滨海大道", "开放地图 · 7.4 km 计时赛", Hud.Cyan)) Launch("binhai");
        if (Card(x0, cy + 2f * (ch + gap), cw, ch, "深港全程 · 深圳湾→山顶", "54 km · 跨海大桥 · 隧道", Hud.Green)) Launch("corridor");
        // car choice: two pills (acid hypercar / blue GT), saved for both modes
        float ry = cy + 3f * ch + 2f * gap + 14f;
        Hud.Text(x0 + 4f, ry + 5f, "选车", Hud.Cjk, 13f, Hud.Secondary);
        float pw = (cw - 52f - (CarChoice.Names.Length - 1) * 8f) / CarChoice.Names.Length;
        for (int i = 0; i < CarChoice.Names.Length; i++) {
            float px = x0 + 44f + i * (pw + 8f);
            bool on = i == CarChoice.Index;
            Hud.Capsule(px, ry - 8f, pw, 28f, on ? Hud.Alpha(Color.white, 0.92f) : Hud.Alpha(new Color(0.04f, 0.05f, 0.07f), 0.55f));
            Hud.Disc(px + 16f, ry + 6f, 14f, CarChoice.Swatches[i]);
            Hud.Text(px + pw / 2f + 8f, ry + 11f, CarChoice.Names[i], Hud.Cjk, 13f,
                     on ? new Color(0.08f, 0.09f, 0.11f) : Hud.Label, 0);
            if (Hud.Clicked(px, ry - 10f, pw, 32f)) CarChoice.Index = i;
        }
        // body colour: tap a swatch
        float py = ry + 42f;
        float lw = Hud.Width("车身颜色", Hud.Cjk, 13f), nw = Hud.Width(CarPaint.Name, Hud.Cjk, 13f);
        float pcx = x0 + cw / 2f;
        Hud.Text(pcx - (lw + 6f + nw) / 2f, py, "车身颜色", Hud.Cjk, 13f, Hud.Secondary);
        Hud.Text(pcx - (lw + 6f + nw) / 2f + lw + 6f, py, CarPaint.Name, Hud.Cjk, 13f, Hud.Label);
        int n = CarPaint.Colors.Length;
        const float sd = 26f, sg = 12f;
        float sx0 = pcx - (n * sd + (n - 1) * sg) / 2f, sy = py + 10f;
        for (int i = 0; i < n; i++) {
            float cx = sx0 + i * (sd + sg) + sd / 2f, cyy = sy + sd / 2f;
            bool on = i == CarPaint.Index;
            if (on) { Hud.Disc(cx, cyy, sd + 6f, Hud.Label); Hud.Disc(cx, cyy, sd + 1f, new Color(0.035f, 0.04f, 0.055f)); }
            else Hud.Disc(cx, cyy, sd, Hud.Alpha(Color.white, 0.25f));
            Hud.Disc(cx, cyy, sd - 3f, CarPaint.Colors[i]);
            if (Hud.Clicked(cx - sd / 2f - sg / 2f, sy - 4f, sd + sg, sd + 8f)) CarPaint.Index = i;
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
