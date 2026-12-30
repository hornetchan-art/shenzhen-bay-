using UnityEngine;

// Amphibious wake: expanding foam patches spawned at the stern and along the
// V-wake arms while floating, fading over ~2.5 s. Positions are kept in world
// (absolute) coordinates and rendered at abs - origin, like the car, so the
// floating-origin recentre does not make the wake jump.
public class WakeFx : MonoBehaviour {
    const int Pool = 56;
    Transform[] patches;
    Vector3[] absPos;
    float[] age, life, size0, grow;
    Material mat;
    int next;
    float spawnT;
    static Texture2D foamTex;

    void Ensure() {
        if (patches != null) return;
        if (foamTex == null) {
            foamTex = new Texture2D(128, 128);
            for (int yy = 0; yy < 128; yy++)
            for (int xx = 0; xx < 128; xx++) {
                float dx = (xx - 63.5f) / 63.5f, dy = (yy - 63.5f) / 63.5f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float ring = Mathf.Exp(-Mathf.Pow((r - 0.72f) / 0.16f, 2f));
                float fill = Mathf.Clamp01(1f - r) * 0.35f;
                float noise = 0.75f + 0.25f * Mathf.PerlinNoise(xx * 0.11f, yy * 0.11f);
                foamTex.SetPixel(xx, yy, new Color(1, 1, 1, Mathf.Clamp01((ring + fill) * noise)));
            }
            foamTex.Apply();
        }
        var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Transparent");
        mat = new Material(shader) { name = "wake-foam" };
        mat.mainTexture = foamTex;
        mat.SetFloat("_Surface", 1f);                       // transparent
        mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        mat.SetInt("_ZWrite", 0);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = 3100;   // after the opaque water + transparent glass (fix184: wake was invisible)
        patches = new Transform[Pool]; absPos = new Vector3[Pool];
        age = new float[Pool]; life = new float[Pool]; size0 = new float[Pool]; grow = new float[Pool];
        var quad = new Mesh();
        quad.vertices = new[] { new Vector3(-0.5f, 0, -0.5f), new Vector3(0.5f, 0, -0.5f),
                                new Vector3(-0.5f, 0, 0.5f), new Vector3(0.5f, 0, 0.5f) };
        quad.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
        quad.triangles = new[] { 0, 2, 1, 1, 2, 3 };
        quad.RecalculateBounds();
        for (int i = 0; i < Pool; i++) {
            var go = new GameObject("foam" + i);
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = quad;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            go.SetActive(false);
            patches[i] = go.transform;
            age[i] = 99f; life[i] = 1f;
        }
    }

    void Spawn(Vector3 abs, float size, float growRate, float lifeT) {
        int i = next; next = (next + 1) % Pool;
        absPos[i] = abs; age[i] = 0; life[i] = lifeT; size0[i] = size; grow[i] = growRate;
        patches[i].gameObject.SetActive(true);
        patches[i].rotation = Quaternion.Euler(0, Random.Range(0f, 360f), 0);
    }

    // called every frame from PlaceCar; abs = car world position, waterY its surface
    public void Tick(float dt, bool floating, Vector3 abs, Vector3 fwd, float speed,
                     float waterY, Vector3 origin) {
        Ensure();
        if (floating && speed > 1.5f) {
            spawnT -= dt;
            float interval = Mathf.Lerp(0.16f, 0.05f, Mathf.Clamp01(speed / 27f));
            if (spawnT <= 0f) {
                spawnT = interval;
                var right = new Vector3(fwd.z, 0, -fwd.x);
                float sp = Mathf.Clamp01(speed / 27.8f);
                // stern churn
                Spawn(new Vector3(abs.x, waterY, abs.z) - fwd * 2.34f,   // stern, scaled with the 4.743 m hull
                      1.6f + 2.2f * sp, 2.6f + 3f * sp, 2.2f);
                // V-wake arms
                Spawn(new Vector3(abs.x, waterY, abs.z) - fwd * 1.08f + right * 0.99f,
                      1.0f + 1.4f * sp, 2.0f + 2.4f * sp, 2.6f);
                Spawn(new Vector3(abs.x, waterY, abs.z) - fwd * 1.08f - right * 0.99f,
                      1.0f + 1.4f * sp, 2.0f + 2.4f * sp, 2.6f);
                // bow spray at speed
                if (speed > 8f)
                    Spawn(new Vector3(abs.x, waterY, abs.z) + fwd * 2.16f,
                          1.2f + 1.6f * sp, 3.2f, 1.4f);
            }
        }
        for (int i = 0; i < Pool; i++) {
            if (age[i] > life[i]) { if (patches[i].gameObject.activeSelf) patches[i].gameObject.SetActive(false); continue; }
            age[i] += dt;
            float t = Mathf.Clamp01(age[i] / life[i]);
            float s = size0[i] + grow[i] * age[i];
            patches[i].position = absPos[i] - origin + Vector3.up * 0.15f;   // at the half-wheel waterline, clear of the water surface (fix184)
            patches[i].localScale = new Vector3(s, 1f, s * 1.35f);
            // per-patch fade via scale is not enough; use material property block
            var mpb = new MaterialPropertyBlock();
            float a = (1f - t) * 0.85f;   // was 0.55: foam vanished against bright water (fix184)
            mpb.SetColor("_BaseColor", new Color(1.25f, 1.25f, 1.25f, a));
            mpb.SetColor("_Color", new Color(1.25f, 1.25f, 1.25f, a));
            patches[i].GetComponent<MeshRenderer>().SetPropertyBlock(mpb);
        }
    }
}
