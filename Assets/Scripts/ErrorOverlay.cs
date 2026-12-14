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
        GUI.Box(new Rect(8 * u, 90 * u, Screen.width * 0.6f, 120 * u), GUIContent.none);
        GUI.Label(new Rect(14 * u, 94 * u, Screen.width * 0.6f - 12 * u, 112 * u), text, st);
    }
}
