using System.Collections.Generic;
using UnityEngine;

// Shows the last few errors/exceptions on screen (red, top-left), so a problem on the
// phone can be reported with a screenshot instead of a silent black screen.
public class ErrorOverlay : MonoBehaviour {
    static readonly List<string> lines = new List<string>();
    static ErrorOverlay instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Install() {
        Application.logMessageReceived += (msg, stack, type) => {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            string first = stack != null ? stack.Split('\n')[0] : "";
            lock (lines) {
                lines.Add($"{type}: {msg} {first}");
                if (lines.Count > 4) lines.RemoveAt(0);
            }
        };
        var go = new GameObject("ErrorOverlay");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<ErrorOverlay>();
    }

    void OnGUI() {
        if (AutoShot.NoGui) return;
        GUI.depth = -1000;
        string text;
        lock (lines) { if (lines.Count == 0) return; text = string.Join("\n", lines); }
        float u = Screen.height / 720f;
        var st = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(13 * u), wordWrap = true };
        st.normal.textColor = new Color(1f, 0.3f, 0.3f);
        GUI.color = Color.white;
        // in the middle of the screen: the HUD's iOS views (NativeHud) cover the corners and edges
        float bw = Screen.width * 0.5f, bx = (Screen.width - bw) / 2f, by = Screen.height * 0.36f;
        GUI.Box(new Rect(bx, by, bw, 120 * u), GUIContent.none);
        GUI.Label(new Rect(bx + 6 * u, by + 4 * u, bw - 12 * u, 112 * u), text, st);
    }
}
