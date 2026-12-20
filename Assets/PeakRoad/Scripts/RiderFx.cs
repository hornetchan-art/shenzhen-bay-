using UnityEngine;

// Procedural rider for the RR motorcycle (the Hunyuan bike has nobody on it):
// full-face helmet (shell, wrap visor, chin vent, spoiler, stripe) and a
// racing suit (back hump, chest/back panels, shoulder/elbow/knee armour,
// forearm and shin plates, gauntlet gloves, race boots), torso tucked over
// the tank, arms to the clip-ons, bent legs to the pegs. Detail pass
// 2026-12-20 (lan: rider needs a proper helmet and racing suit). Built from capsules/spheres in bike space (x right,
// y up, z forward, origin at ground centre, bike 2.10 m long, bars at
// y 0.92 / z 0.42 to match CockpitFx). The bike itself rolls into corners
// (PeakRoadGame rollT, up to 42°); the rider hangs off a little further -
// SetLean adds up to ~14° more body roll and shifts the hips to the inside.
// Hidden in cockpit view (the camera is inside the helmet there).
public class RiderFx : MonoBehaviour {
    Transform body;         // everything, pivots at the seat for hang-off
    float lean;             // smoothed extra roll, degrees

    static Material Mat(Color c, float rough = 0.6f, float metal = 0f) =>
        Urp.Lit(c, metal, 1f - rough);

    public static RiderFx Attach(Transform parent) {
        var go = new GameObject("Rider");
        go.transform.SetParent(parent, false);
        var fx = go.AddComponent<RiderFx>();
        fx.Build();
        return fx;
    }

    void Build() {
        body = new GameObject("body").transform;
        body.SetParent(transform, false);
        body.localPosition = new Vector3(0f, 0.88f, -0.24f);   // seat pivot
        var suit = Mat(new Color(0.055f, 0.058f, 0.070f), 0.55f);          // black leathers
        var suitRed = Mat(new Color(0.55f, 0.045f, 0.05f), 0.5f);          // red panels
        var white = Mat(new Color(0.92f, 0.93f, 0.95f), 0.35f);            // helmet / boots
        var visor = Mat(new Color(0.02f, 0.03f, 0.05f), 0.12f, 0.6f);
        var glove = Mat(new Color(0.03f, 0.03f, 0.035f), 0.7f);
        var armour = Mat(new Color(0.16f, 0.17f, 0.20f), 0.35f, 0.25f);  // hard shell plates
        var acid = Mat(new Color(0.55f, 0.80f, 0.08f), 0.45f);            // suit/helmet accent

        // torso: hips on the seat, shoulders tucked low over the tank
        Limb(new Vector3(0f, 0.02f, 0f), new Vector3(0f, 0.34f, 0.30f), 0.155f, suit);
        Limb(new Vector3(0f, 0.10f, 0.10f), new Vector3(0f, 0.36f, 0.34f), 0.10f, suitRed);   // chest stripe mass
        Ball(new Vector3(0f, 0.03f, -0.02f), new Vector3(0.30f, 0.24f, 0.30f), suit);         // hips
        // racing suit detail: aerodynamic back hump, back panel + accent
        // stripe, chest zipper strip, waist belt, hip armour
        var hump = Ball(new Vector3(0f, 0.34f, 0.10f), new Vector3(0.20f, 0.20f, 0.34f), suit);
        hump.transform.localRotation = Quaternion.Euler(38f, 0f, 0f);
        Limb(new Vector3(0f, 0.16f, -0.045f), new Vector3(0f, 0.40f, 0.20f), 0.085f, suitRed);
        Limb(new Vector3(0f, 0.18f, -0.075f), new Vector3(0f, 0.42f, 0.17f), 0.028f, acid);
        Limb(new Vector3(0f, 0.08f, 0.17f), new Vector3(0f, 0.36f, 0.40f), 0.022f, armour);
        Ball(new Vector3(0f, 0.075f, 0.045f), new Vector3(0.31f, 0.09f, 0.31f), armour);
        for (int s = -1; s <= 1; s += 2)
            Ball(new Vector3(0.15f * s, 0.03f, 0.0f), new Vector3(0.10f, 0.15f, 0.20f), armour);
        // full-face helmet: shell, wrap-around visor with frame, chin bar +
        // vent, top stripe, rear spoiler, neck roll
        Ball(new Vector3(0f, 0.52f, 0.44f), new Vector3(0.28f, 0.31f, 0.35f), white);
        Ball(new Vector3(0f, 0.565f, 0.50f), new Vector3(0.25f, 0.16f, 0.22f), armour);   // visor frame
        Ball(new Vector3(0f, 0.56f, 0.545f), new Vector3(0.235f, 0.125f, 0.17f), visor);
        Ball(new Vector3(0f, 0.435f, 0.545f), new Vector3(0.21f, 0.13f, 0.16f), suitRed); // chin bar
        Ball(new Vector3(0f, 0.45f, 0.615f), new Vector3(0.09f, 0.05f, 0.04f), armour);  // chin vent
        Limb(new Vector3(0f, 0.665f, 0.30f), new Vector3(0f, 0.645f, 0.56f), 0.035f, acid);
        var spoiler = Ball(new Vector3(0f, 0.56f, 0.255f), new Vector3(0.20f, 0.05f, 0.10f), suitRed);
        spoiler.transform.localRotation = Quaternion.Euler(-24f, 0f, 0f);
        Ball(new Vector3(0f, 0.405f, 0.42f), new Vector3(0.24f, 0.09f, 0.28f), suit);    // neck roll
        for (int s = -1; s <= 1; s += 2)
            Ball(new Vector3(0.135f * s, 0.56f, 0.50f), new Vector3(0.035f, 0.07f, 0.07f), armour);  // visor pivots
        for (int s = -1; s <= 1; s += 2) {
            var shoulder = new Vector3(0.20f * s, 0.34f, 0.30f);
            var elbow = new Vector3(0.35f * s, 0.14f, 0.42f);
            var hand = new Vector3(0.30f * s, 0.05f, 0.66f);          // clip-on grips
            Ball(shoulder, Vector3.one * 0.17f, suitRed);              // shoulder armour
            Ball(shoulder + new Vector3(0.03f * s, 0.045f, 0f), new Vector3(0.13f, 0.07f, 0.16f), armour);
            Limb(shoulder, elbow, 0.062f, suit);
            Limb(Vector3.Lerp(shoulder, elbow, 0.25f), Vector3.Lerp(shoulder, elbow, 0.8f), 0.066f, suitRed);
            Ball(elbow, Vector3.one * 0.105f, armour);                 // elbow slider
            Limb(elbow, hand, 0.052f, suit);
            Limb(Vector3.Lerp(elbow, hand, 0.15f), Vector3.Lerp(elbow, hand, 0.75f), 0.056f, armour);  // forearm plate
            Ball(Vector3.Lerp(elbow, hand, 0.82f), new Vector3(0.11f, 0.11f, 0.13f), suitRed);          // gauntlet cuff
            Ball(hand, Vector3.one * 0.10f, glove);
            var hip = new Vector3(0.14f * s, 0.0f, 0.02f);
            var knee = new Vector3(0.31f * s, -0.26f, 0.30f);
            var boot = new Vector3(0.28f * s, -0.50f, 0.04f);          // rearset pegs
            Limb(hip, knee, 0.085f, suit);
            Limb(Vector3.Lerp(hip, knee, 0.2f), Vector3.Lerp(hip, knee, 0.85f), 0.088f, suitRed);  // thigh panel
            Ball(knee, Vector3.one * 0.13f, white);                    // knee slider
            Ball(knee + new Vector3(0.035f * s, 0.01f, 0.03f), new Vector3(0.07f, 0.11f, 0.11f), acid);
            Limb(knee, boot, 0.062f, suit);
            Limb(Vector3.Lerp(knee, boot, 0.1f), Vector3.Lerp(knee, boot, 0.8f), 0.068f, armour);  // shin plate
            Ball(boot + new Vector3(0f, 0.055f, -0.01f), new Vector3(0.115f, 0.16f, 0.14f), white); // boot shaft
            var b = Ball(boot + new Vector3(0f, -0.02f, 0.06f), new Vector3(0.11f, 0.09f, 0.27f), white);
            b.transform.localRotation = Quaternion.Euler(-8f, 0f, 0f);
            Ball(boot + new Vector3(0.045f * s, -0.045f, 0.16f), new Vector3(0.045f, 0.05f, 0.10f), armour);  // toe slider
        }
        foreach (var c in GetComponentsInChildren<Collider>()) Destroy(c);
    }

    // capsule stretched between two points (local space)
    void Limb(Vector3 a, Vector3 b, float radius, Material m) {
        var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        go.transform.SetParent(body, false);
        var d = b - a;
        go.transform.localPosition = (a + b) * 0.5f;
        go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, d.normalized);
        go.transform.localScale = new Vector3(radius * 2f, d.magnitude * 0.5f, radius * 2f);
        go.GetComponent<MeshRenderer>().sharedMaterial = m;
    }

    GameObject Ball(Vector3 pos, Vector3 size, Material m) {
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.transform.SetParent(body, false);
        go.transform.localPosition = pos;
        go.transform.localScale = size;
        go.GetComponent<MeshRenderer>().sharedMaterial = m;
        return go;
    }

    // steer -1..1 (positive = right turn; lean is negative roll), speed01 = |v| / 30 clamped
    public void SetLean(float steer, float speed01, float dt) {
        float target = -steer * Mathf.Clamp01(speed01) * 14f;   // into the turn (see PeakRoadGame rollT)
        lean += (target - lean) * (1f - Mathf.Exp(-dt * 6f));
        if (body != null) {
            body.localRotation = Quaternion.Euler(0f, 0f, lean);
            // hips slide to the inside of the turn as the body hangs off
            body.localPosition = new Vector3(-Mathf.Sin(lean * Mathf.Deg2Rad) * 0.16f, 0.88f, -0.24f);
        }
    }

    public void SetVisible(bool on) { if (gameObject.activeSelf != on) gameObject.SetActive(on); }
}
