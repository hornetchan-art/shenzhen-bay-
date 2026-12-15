using UnityEngine;
using UnityEngine.SceneManagement;

// Start screen: pick a map. Command line: -peakroad / -shenzhen / -corridor skip the menu,
// -autoshot <dir> runs the automated screenshot pass (see AutoShot).
public class GameMenu : MonoBehaviour {
    static string pending; // map to start after a scene reload

    void Start() {
        var args = System.Environment.GetCommandLineArgs();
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
        if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-autoshot") >= 0)
            go.AddComponent<AutoShot>();
        go.SetActive(true);
        launched = true;
        Destroy(this);
    }

    public static void BackToMenu() {
        pending = null;
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    // Apple-style start screen (Hud.cs; iOS views on the phone): a title, the maps as glass cards,
    // the body colour as a row of swatches (also in the pause sheet while driving). The taps are
    // IMGUI buttons over the cards (the iOS views take no touches).
    bool launched;
    void OnGUI() {
        if (launched || AutoShot.NoGui) return;
        UiFont.Apply();
        bool repaint = Event.current.type == EventType.Repaint;
        if (repaint) Hud.BeginFrame(); else Hud.Begin();
        Menu();
        if (repaint && !launched) Hud.EndFrame();
    }

    void Menu() {
        float W = Hud.W, H = Hud.H;
        Hud.Dim(new Color(0.035f, 0.04f, 0.055f, 1f));
        float cw = Mathf.Min(W - Hud.SafeL - Hud.SafeR - 80f, 660f), x0 = W / 2f - cw / 2f, gap = 16f, colW = (cw - gap) / 2f;
        float ty = Mathf.Max(Hud.SafeT + 52f, H * 0.16f);
        Hud.Text(W / 2f, ty, "港深实景驾驶", Hud.Cjk, 32f, Hud.Label, 0);
        Hud.Text(W / 2f, ty + 26f, "选择地图", Hud.Cjk, 15f, Hud.Secondary, 0);
        float cy = ty + 46f, ch = 84f;
        if (Card(x0, cy, colW, ch, "香港 · 山顶道", "照片级实景 · 3.8 km 计时赛", Hud.Blue)) Launch("peak");
        if (Card(x0 + colW + gap, cy, colW, ch, "深圳湾 · 滨海大道", "开放地图 · 7.4 km 计时赛", Hud.Cyan)) Launch("binhai");
        if (Card(x0, cy + ch + gap, cw, ch, "深港全程 · 深圳湾→山顶", "开放地图 · 54 km · 跨海大桥 · 隧道 · 山顶道", Hud.Green)) Launch("corridor");
        // body colour: tap a swatch
        float py = cy + 2f * (ch + gap) + 12f;
        float lw = Hud.Width("车身颜色", Hud.Cjk, 13f), nw = Hud.Width(CarPaint.Name, Hud.Cjk, 13f);
        Hud.Text(W / 2f - (lw + 6f + nw) / 2f, py, "车身颜色", Hud.Cjk, 13f, Hud.Secondary);
        Hud.Text(W / 2f - (lw + 6f + nw) / 2f + lw + 6f, py, CarPaint.Name, Hud.Cjk, 13f, Hud.Label);
        int n = CarPaint.Colors.Length;
        const float sd = 26f, sg = 12f;
        float sx0 = W / 2f - (n * sd + (n - 1) * sg) / 2f, sy = py + 10f;
        for (int i = 0; i < n; i++) {
            float cx = sx0 + i * (sd + sg) + sd / 2f, cyy = sy + sd / 2f;
            bool on = i == CarPaint.Index;
            if (on) { Hud.Disc(cx, cyy, sd + 6f, Hud.Label); Hud.Disc(cx, cyy, sd + 1f, new Color(0.035f, 0.04f, 0.055f)); }
            else Hud.Disc(cx, cyy, sd, Hud.Alpha(Color.white, 0.25f));
            Hud.Disc(cx, cyy, sd - 3f, CarPaint.Colors[i]);
            if (Hud.Clicked(cx - sd / 2f - sg / 2f, sy - 4f, sd + sg, sd + 8f)) CarPaint.Index = i;
        }
    }

    // a map as a glass card: accent dot, name, description, chevron; true when tapped
    static bool Card(float x, float y, float w, float h, string title, string sub, Color accent) {
        Hud.Glass(x, y, w, h, 20f);
        Hud.Disc(x + 32f, y + h / 2f, 34f, Hud.Alpha(accent, 0.22f));
        Hud.Disc(x + 32f, y + h / 2f, 12f, accent);
        Hud.Text(x + 62f, y + h / 2f - 3f, title, Hud.Cjk, 19f, Hud.Label);
        Hud.Text(x + 62f, y + h / 2f + 19f, sub, Hud.Cjk, 12.5f, Hud.Secondary);
        Hud.Text(x + w - 20f, y + h / 2f + 8f, "›", Hud.Num, 26f, Hud.Tertiary, 1);
        return Hud.Clicked(x, y, w, h);
    }
}
