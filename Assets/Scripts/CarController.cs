using UnityEngine;

// Arcade car: keyboard WASD/arrows + on-screen touch buttons (IMGUI).
public class CarController : MonoBehaviour {
    Rigidbody rb;
    public float speedKmh;
    float touchThrottle, touchSteer;
    bool touchBrake;
    CarAudio engine;   // synthesised generic V12 (CarAudio), pitch follows speed/gear
    string rpmText = ""; int rpmTextKey = -1;   // cached V12 HUD line, as in PeakRoadHud
    // cached: OnGUI runs several times a frame. static, as in Hud.cs: an instance
    // GUIStyle field is Unity-serializable and the audit build with one failed CI
    static GUIStyle btnStyle, speedStyle, rpmStyle;

    void Awake() {
        rb = GetComponent<Rigidbody>();
        engine = gameObject.AddComponent<CarAudio>();
    }

    void FixedUpdate() {
        // Direct keys instead of GetAxis: no InputManager axis config needed.
        float throttle = touchThrottle
            + (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow) ? 1 : 0)
            - (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow) ? 1 : 0);
        float steer = touchSteer
            + (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow) ? 1 : 0)
            - (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow) ? 1 : 0);
        bool brake = Input.GetKey(KeyCode.Space) || touchBrake;
        throttle = Mathf.Clamp(throttle, -1, 1);
        steer = Mathf.Clamp(steer, -1, 1);

        Vector3 fwd = transform.forward;
        float forwardSpeed = Vector3.Dot(rb.linearVelocity, fwd);
        speedKmh = forwardSpeed * 3.6f;
        if (engine != null) {   // CarAudio.Speed is a fraction of 500 km/h
            engine.Speed = Mathf.Abs(speedKmh) / 500f;
            engine.Throttle = Mathf.Clamp01(throttle);
        }

        // engine / reverse, top speed ~240 km/h
        float force = throttle * 26000f;
        if (Mathf.Abs(forwardSpeed) > 66f && Mathf.Sign(throttle) == Mathf.Sign(forwardSpeed))
            force = 0;
        rb.AddForce(fwd * force);

        if (brake) rb.linearVelocity *= 0.94f;

        // steering scales with speed, no turn at standstill
        float turn = steer * Mathf.Clamp(Mathf.Abs(forwardSpeed) / 18f, 0, 1.6f)
                     * Mathf.Sign(forwardSpeed == 0 ? 1 : forwardSpeed);
        rb.MoveRotation(rb.rotation * Quaternion.Euler(0, turn * 55f * Time.fixedDeltaTime, 0));

        // grip: kill sideways slide
        Vector3 side = transform.right;
        float sideSpeed = Vector3.Dot(rb.linearVelocity, side);
        rb.AddForce(-side * sideSpeed * rb.mass * 2.2f);
    }

    void OnGUI() {
        UiFont.Apply();
        if (btnStyle == null) {
            btnStyle = new GUIStyle(GUI.skin.button) { fontSize = 28 };
            speedStyle = new GUIStyle(GUI.skin.label) { fontSize = 34 };
            rpmStyle = new GUIStyle(GUI.skin.label) { fontSize = 22 };
        }
        var style = btnStyle;
        float w = Screen.width, h = Screen.height;
        GUI.Label(new Rect(24, 18, 320, 50), $"{Mathf.Abs(speedKmh):F0} km/h", speedStyle);
        // generic V12: gear + revs, same text/colour rule as PeakRoadHud's speed card
        // (yellow near the redline); rpm/gear come from CarAudio's gearbox model
        float rpm = engine != null ? engine.Rpm : CarAudio.IdleRpm;
        int gear = engine != null ? engine.Gear : 1;
        int rpmKey = gear * 100 + Mathf.RoundToInt(rpm / 100f);
        if (rpmKey != rpmTextKey) { rpmTextKey = rpmKey; rpmText = $"V12 {gear}档 {rpm / 1000f:0.0}k"; }
        rpmStyle.normal.textColor = rpm > CarAudio.RedlineRpm - 600f
            ? new Color(1f, 0.84f, 0.25f) : new Color(1f, 1f, 1f, 0.85f);
        GUI.Label(new Rect(24, 66, 320, 36), rpmText, rpmStyle);
        // left / right
        touchSteer = 0;
        if (GUI.RepeatButton(new Rect(30, h - 190, 130, 130), "◀", style)) touchSteer = -1;
        if (GUI.RepeatButton(new Rect(185, h - 190, 130, 130), "▶", style)) touchSteer = 1;
        // throttle / brake
        touchThrottle = 0; touchBrake = false;
        if (GUI.RepeatButton(new Rect(w - 175, h - 230, 145, 170), "油门", style)) touchThrottle = 1;
        if (GUI.RepeatButton(new Rect(w - 345, h - 190, 145, 130), "刹车", style)) touchBrake = true;
        if (GUI.Button(new Rect(w - 175, 24, 145, 64), "回正", style)) {
            rb.linearVelocity = Vector3.zero;
            transform.position += Vector3.up * 2;
            transform.rotation = Quaternion.Euler(0, transform.eulerAngles.y, 0);
        }
    }
}

public class CameraFollow : MonoBehaviour {
    public Transform target;
    Vector3 vel;
    void LateUpdate() {
        if (target == null) return;
        Vector3 want = target.position - target.forward * 13f + Vector3.up * 5.5f;
        transform.position = Vector3.SmoothDamp(transform.position, want, ref vel, 0.18f);
        transform.LookAt(target.position + target.forward * 18f + Vector3.up * 1.6f);
    }
}
