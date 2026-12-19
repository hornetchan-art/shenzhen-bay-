using UnityEngine;

// Cockpit interior for view 2: dashboard, instrument screen, steering wheel
// (turns with steer), centre console, A-pillars and rear-view mirror, built
// from primitives in car space (x right, y up, z forward, origin at ground
// centre) and shown only in cockpit view. The fused Hunyuan cars have no
// real interior, so this prop sits over the body; camera at the driver head.
public class CockpitFx : MonoBehaviour {
    Transform wheel;
    bool built, builtMoto;

    static Material Mat(Color c, float rough = 0.7f, float metal = 0f) =>
        Urp.Lit(c, metal, 1f - rough);

    GameObject Box(string name, Vector3 pos, Vector3 size, Material m, Vector3 rot = default) {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(transform, false);
        go.transform.localPosition = pos;
        go.transform.localScale = size;
        go.transform.localRotation = Quaternion.Euler(rot);
        go.GetComponent<MeshRenderer>().sharedMaterial = m;
        return go;
    }

    public void Ensure(bool moto) {
        if (built && builtMoto == moto) return;
        if (built)   // vehicle kind changed (import loaded/failed): rebuild
            for (int i = transform.childCount - 1; i >= 0; i--)
                Destroy(transform.GetChild(i).gameObject);
        built = true; builtMoto = moto; wheel = null;
        var dark = Mat(new Color(0.025f, 0.027f, 0.033f), 0.55f);
        var trim = Mat(new Color(0.07f, 0.075f, 0.085f), 0.35f, 0.4f);
        var screen = Mat(new Color(0.01f, 0.05f, 0.09f), 0.15f, 0.2f);
        var accent = Mat(new Color(0.85f, 0.68f, 0.38f), 0.3f, 0.6f);
        if (moto) {
            // clip-on bars + TFT dash only: the bike's own tank/fairing is
            // already in view, a fake tank box just overlapped it
            Box("dash", new Vector3(0, 1.00f, 0.60f), new Vector3(0.30f, 0.15f, 0.04f), screen, new Vector3(-24, 0, 0));
            Box("barL", new Vector3(-0.30f, 0.92f, 0.42f), new Vector3(0.34f, 0.035f, 0.035f), trim, new Vector3(0, 18, 0));
            Box("barR", new Vector3(0.30f, 0.92f, 0.42f), new Vector3(0.34f, 0.035f, 0.035f), trim, new Vector3(0, -18, 0));
            return;
        }
        // dashboard slab + top pad, sloping down to the windscreen
        Box("dash", new Vector3(0, 0.86f, 0.78f), new Vector3(1.72f, 0.30f, 0.55f), dark, new Vector3(10, 0, 0));
        Box("dashTop", new Vector3(0, 1.00f, 0.92f), new Vector3(1.72f, 0.06f, 0.42f), trim, new Vector3(16, 0, 0));
        Box("dashStrip", new Vector3(0, 0.94f, 0.55f), new Vector3(1.66f, 0.025f, 0.03f), accent);
        // instrument cluster behind wheel + centre screen
        Box("cluster", new Vector3(-0.40f, 0.98f, 0.62f), new Vector3(0.44f, 0.20f, 0.04f), screen, new Vector3(-14, 0, 0));
        Box("screen", new Vector3(0.18f, 0.99f, 0.60f), new Vector3(0.52f, 0.30f, 0.04f), screen, new Vector3(-10, -8, 0));
        // centre console + tunnel
        Box("console", new Vector3(0, 0.62f, 0.05f), new Vector3(0.34f, 0.34f, 1.15f), dark);
        Box("consoleTop", new Vector3(0, 0.80f, 0.10f), new Vector3(0.30f, 0.04f, 0.95f), trim);
        // door cards
        Box("doorL", new Vector3(-0.88f, 0.72f, 0.05f), new Vector3(0.08f, 0.55f, 1.5f), dark);
        Box("doorR", new Vector3(0.88f, 0.72f, 0.05f), new Vector3(0.08f, 0.55f, 1.5f), dark);
        // A-pillars + header + mirror
        Box("pillarL", new Vector3(-0.80f, 1.22f, 0.88f), new Vector3(0.07f, 0.75f, 0.07f), dark, new Vector3(28, 0, -10));
        Box("pillarR", new Vector3(0.80f, 1.22f, 0.88f), new Vector3(0.07f, 0.75f, 0.07f), dark, new Vector3(28, 0, 10));
        Box("header", new Vector3(0, 1.52f, 0.68f), new Vector3(1.62f, 0.09f, 0.10f), dark);
        Box("mirror", new Vector3(0, 1.42f, 0.74f), new Vector3(0.30f, 0.10f, 0.03f), trim);
        // steering wheel: torus rim + spokes + hub, tilted, turns with steer
        var wg = new GameObject("wheel");
        wg.transform.SetParent(transform, false);
        wg.transform.localPosition = new Vector3(-0.40f, 0.92f, 0.42f);
        wg.transform.localRotation = Quaternion.Euler(68, 0, 0);
        wheel = wg.transform;
        var rim = new GameObject("rim");
        rim.transform.SetParent(wheel, false);
        var mf = rim.AddComponent<MeshFilter>();
        mf.sharedMesh = Torus(0.185f, 0.022f, 36, 10);
        rim.AddComponent<MeshRenderer>().sharedMaterial = dark;
        var hub = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Destroy(hub.GetComponent<Collider>());
        hub.transform.SetParent(wheel, false);
        hub.transform.localScale = new Vector3(0.16f, 0.035f, 0.16f);
        hub.GetComponent<MeshRenderer>().sharedMaterial = trim;
        foreach (float a in new[] { 90f, 210f, 330f }) {
            var spoke = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(spoke.GetComponent<Collider>());
            spoke.transform.SetParent(wheel, false);
            spoke.transform.localPosition = new Vector3(Mathf.Cos(a * Mathf.Deg2Rad) * 0.10f, 0,
                                                        Mathf.Sin(a * Mathf.Deg2Rad) * 0.10f);
            spoke.transform.localScale = new Vector3(0.20f, 0.025f, 0.045f);
            spoke.transform.localRotation = Quaternion.Euler(0, -a, 0);
            spoke.GetComponent<MeshRenderer>().sharedMaterial = trim;
        }
    }

    static Mesh Torus(float R, float r, int seg, int tube) {
        var verts = new Vector3[(seg + 1) * (tube + 1)];
        var norms = new Vector3[verts.Length];
        var tris = new int[seg * tube * 6];
        for (int i = 0; i <= seg; i++) {
            float u = i / (float)seg * Mathf.PI * 2f;
            for (int j = 0; j <= tube; j++) {
                float v = j / (float)tube * Mathf.PI * 2f;
                var c = new Vector3(Mathf.Cos(u) * R, 0, Mathf.Sin(u) * R);
                var n = new Vector3(Mathf.Cos(u) * Mathf.Cos(v), Mathf.Sin(v), Mathf.Sin(u) * Mathf.Cos(v));
                verts[i * (tube + 1) + j] = c + n * r;
                norms[i * (tube + 1) + j] = n;
            }
        }
        int t = 0;
        for (int i = 0; i < seg; i++)
        for (int j = 0; j < tube; j++) {
            int a = i * (tube + 1) + j, b = a + tube + 1;
            tris[t++] = a; tris[t++] = b; tris[t++] = a + 1;
            tris[t++] = b; tris[t++] = b + 1; tris[t++] = a + 1;
        }
        return new Mesh { vertices = verts, normals = norms, triangles = tris };
    }

    public void SetSteer(float steer) {
        if (wheel != null)
            wheel.localRotation = Quaternion.Euler(68, 0, 0) *
                                  Quaternion.Euler(0, -steer * 150f, 0);
    }
}
