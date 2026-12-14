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

    bool launched;
    void OnGUI() {
        if (launched || AutoShot.NoGui) return;
        UiFont.Apply();
        float w = Screen.width, h = Screen.height, u = h / 720f;
        GUI.color = Color.white;
        var title = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(48 * u), alignment = TextAnchor.MiddleCenter };
        var sub = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(20 * u), alignment = TextAnchor.MiddleCenter };
        var btn = new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(30 * u) };
        GUI.Box(new Rect(0, 0, w, h), GUIContent.none);
        GUI.Label(new Rect(0, h * 0.12f, w, 70 * u), "港深实景驾驶", title);
        GUI.Label(new Rect(0, h * 0.12f + 70 * u, w, 30 * u), "选择地图", sub);
        float bw = Mathf.Min(w * 0.4f, 520 * u), bh = 120 * u, gap = 30 * u, y = h * 0.34f;
        if (GUI.Button(new Rect(w / 2 - bw - gap / 2, y, bw, bh), "香港 · 山顶道\n照片级实景 · 3.8 km 计时赛", btn)) Launch("peak");
        if (GUI.Button(new Rect(w / 2 + gap / 2, y, bw, bh), "深圳湾 · 滨海大道\n开放地图 · 7.4 km 计时赛", btn)) Launch("binhai");
        if (GUI.Button(new Rect(w / 2 - bw - gap / 2, y + bh + gap, 2 * bw + gap, bh), "深港全程 · 深圳湾→山顶\n开放地图 · 54 km · 跨海大桥 · 隧道 · 山顶道", btn)) Launch("corridor");
        // body colour (also changeable while driving, button 车色)
        float py = y + 2 * (bh + gap), ph = bh * 0.55f, sw = ph * 0.8f;
        var keep = GUI.color;
        GUI.color = CarPaint.Color;
        GUI.DrawTexture(new Rect(w / 2 - bw * 0.6f - sw - 12 * u, py + (ph - sw) / 2, sw, sw), Texture2D.whiteTexture);
        GUI.color = keep;
        var small = new GUIStyle(btn) { fontSize = Mathf.RoundToInt(24 * u) };
        if (GUI.Button(new Rect(w / 2 - bw * 0.6f, py, bw * 1.2f, ph), "车身颜色：" + CarPaint.Name + "（点按切换）", small)) CarPaint.Next();
    }
}
