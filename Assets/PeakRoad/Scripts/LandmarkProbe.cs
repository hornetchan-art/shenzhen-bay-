using UnityEngine;

// TEMPORARY diagnostic: one screen line per Hong Kong landmark. Remove after the fix.
public class LandmarkProbe : MonoBehaviour {
    static readonly string[] Names = { "BankOfChinaTower", "ICC", "TheHenderson", "TwoIFC", "OneIFC" };
    string text = "probe starting";
    float next;

    void Update() {
        if (Time.unscaledTime < next) return;
        next = Time.unscaledTime + 1f;
        var cam = Camera.main;
        var all = Resources.FindObjectsOfTypeAll<Transform>();   // also finds inactive ones
        var sb = new System.Text.StringBuilder();
        foreach (var name in Names) {
            Transform t = null;
            foreach (var x in all) if (x.name == name && x.gameObject.scene.IsValid()) { t = x; break; }
            if (t == null) { sb.AppendLine(name + ": NOT BUILT"); continue; }
            var rends = t.GetComponentsInChildren<Renderer>(true);
            int on = 0, seen = 0; Bounds b = default; bool has = false;
            foreach (var r in rends) {
                if (r.enabled && r.gameObject.activeInHierarchy) on++;
                if (r.isVisible) seen++;
                if (!has) { b = r.bounds; has = true; } else b.Encapsulate(r.bounds);
            }
            float dist = -1f, up = 0f;
            if (cam != null && has) {
                var d = b.center - cam.transform.position;
                dist = new Vector2(d.x, d.z).magnitude; up = b.min.y - cam.transform.position.y;
            }
            sb.AppendLine($"{name}: active {t.gameObject.activeInHierarchy} on {on}/{rends.Length} seen {seen} dist {dist:0}m base {up:0}m h {(has ? b.size.y : 0f):0}m");
        }
        if (cam != null) sb.AppendLine($"cam far {cam.farClipPlane:0} mask {cam.cullingMask}");
        text = sb.ToString();
        Debug.Log(text);
    }

    void OnGUI() {
        var style = new GUIStyle(GUI.skin.box) { fontSize = Mathf.Max(20, Screen.height / 36), alignment = TextAnchor.UpperLeft };
        style.normal.textColor = Color.yellow;
        GUI.Box(new Rect(Screen.width * 0.22f, Screen.height * 0.24f, Screen.width * 0.6f, Screen.height * 0.34f), text, style);
    }
}
