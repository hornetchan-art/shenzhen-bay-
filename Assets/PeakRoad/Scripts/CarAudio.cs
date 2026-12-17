using UnityEngine;

// Procedural car sound, no recorded samples: the whine of an electric drive motor and its
// inverter, its pitch proportional to the speed (single-speed drive: motor revs are linear in
// road speed) and silent below ~20 km/h like a real EV, plus filtered white noise for wind and
// tyres (rougher and louder off the road), and crashes: a thud of low noise, with the ringing of
// steel when a guardrail breaks. Generated on the audio thread into a streamed clip.
public class CarAudio : MonoBehaviour {
    static bool muted, loaded;
    public static bool Muted {
        get { if (!loaded) { muted = PlayerPrefs.GetInt("sound.muted", 0) == 1; loaded = true; } return muted; }
        set { muted = value; loaded = true; PlayerPrefs.SetInt("sound.muted", value ? 1 : 0); PlayerPrefs.Save(); }
    }

    public float Speed;      // 0..1 of top speed (500 km/h)
    public float Throttle;   // 0..1
    public bool OffRoad;

    AudioSource src;
    int rate = 44100;
    // targets, written on the main thread
    volatile float tSpeed, tThrottle, tRough, tVolume;
    // audio thread state
    double ph1, ph2, ph3, ph4;
    float sSpeed, sThrottle, sRough, sVol, lp1, lp2, f0 = 70f;
    int count;
    readonly System.Random rnd = new System.Random(7);
    // crashes: written on the main thread (Impact), started on the audio thread
    volatile int impactId; volatile float impactGain, impactMetal;
    int impactSeen; float envThud, envRing, lpT1, lpT2; double pr1, pr2, pr3, pr4;

    // a crash of strength 0..1; metal: a guardrail (the steel rings)
    public void Impact(float strength, bool metal) {
        impactGain = Mathf.Clamp01(strength); impactMetal = metal ? 1f : 0f; impactId++;
    }

    void Start() {
        rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 44100;
        if (FindAnyObjectByType<AudioListener>() == null && Camera.main != null) Camera.main.gameObject.AddComponent<AudioListener>();
        src = gameObject.AddComponent<AudioSource>();
        src.playOnAwake = false; src.loop = true; src.spatialBlend = 0f; src.volume = 1f;
        src.clip = AudioClip.Create("car", rate, 1, rate, true, OnRead);
        src.Play();
    }

    void Update() {
        tSpeed = Mathf.Clamp01(Speed); tThrottle = Mathf.Clamp01(Throttle); tRough = OffRoad ? 1f : 0f;
        tVolume = Muted ? 0f : 0.6f;
    }

    void OnRead(float[] data) {
        float dt = 1f / rate, k = 1f - Mathf.Exp(-dt * 8f);       // ~0.12 s parameter smoothing
        for (int i = 0; i < data.Length; i++) {
            sSpeed += (tSpeed - sSpeed) * k; sThrottle += (tThrottle - sThrottle) * k;
            sRough += (tRough - sRough) * k; sVol += (tVolume - sVol) * k;
            if ((count++ & 63) == 0) f0 = 2600f * sSpeed;                      // motor pitch: linear in speed (2.6 kHz at 500 km/h)
            ph1 += f0 * dt; ph2 += f0 * 2.02f * dt; ph3 += f0 * 4.7f * dt; ph4 += f0 * 9.3f * dt;
            if (ph1 > 1) ph1 -= System.Math.Floor(ph1);
            if (ph2 > 1) ph2 -= System.Math.Floor(ph2);
            if (ph3 > 1) ph3 -= System.Math.Floor(ph3);
            if (ph4 > 1) ph4 -= System.Math.Floor(ph4);
            const float Tau = 6.2831853f;
            float load = 0.25f + 0.75f * sThrottle;
            float motor = (0.35f * Mathf.Sin(Tau * (float)ph1) + 0.2f * Mathf.Sin(Tau * (float)ph2)) * load
                        + (0.12f + 0.18f * sThrottle) * (0.4f + 0.6f * sSpeed) * Mathf.Sin(Tau * (float)ph3)
                        + 0.05f * sSpeed * Mathf.Sin(Tau * (float)ph4);
            // silent at low speed: fades in between ~20 and ~45 km/h (0.04 .. 0.09 of top speed)
            float fade = Mathf.Clamp01((sSpeed - 0.04f) / 0.05f);
            float gain = fade * fade * (0.15f + 0.45f * Mathf.Min(1f, sSpeed * 1.9f));
            // wind and tyres: white noise through two one-pole low-passes, brighter with speed
            float white = (float)rnd.NextDouble() * 2f - 1f;
            float fc = 300f + 5000f * Mathf.Min(1f, sSpeed * 1.9f) + 1500f * sRough;
            float a = 1f - Mathf.Exp(-Tau * fc * dt);
            lp1 += a * (white - lp1); lp2 += a * (lp1 - lp2);
            float ws = Mathf.Min(1.4f, sSpeed * 1.9f);                                 // 1 at ~260 km/h
            float wind = lp2 * (0.25f * ws + 0.45f * ws * ws) * (1f + 1.5f * sRough);   // nothing at standstill
            if (impactId != impactSeen) { impactSeen = impactId; envThud = Mathf.Max(envThud, impactGain); envRing = Mathf.Max(envRing, impactGain * impactMetal); }
            float crash = 0;
            if (envThud > 1e-4f || envRing > 1e-4f) {
                float bT = 1f - Mathf.Exp(-Tau * 180f * dt);                            // a low thud: noise below ~180 Hz
                lpT1 += bT * (white - lpT1); lpT2 += bT * (lpT1 - lpT2);
                pr1 += 337.0 * dt; pr2 += 873.0 * dt; pr3 += 1461.0 * dt; pr4 += 2290.0 * dt;   // inharmonic steel partials
                float ring = 0.5f * Mathf.Sin(Tau * (float)(pr1 % 1.0)) + 0.3f * Mathf.Sin(Tau * (float)(pr2 % 1.0))
                           + 0.2f * Mathf.Sin(Tau * (float)(pr3 % 1.0)) + 0.12f * Mathf.Sin(Tau * (float)(pr4 % 1.0));
                crash = lpT2 * 9f * envThud + ring * 0.35f * envRing + white * 0.25f * envThud * envThud;
                envThud *= Mathf.Exp(-dt * 14f); envRing *= Mathf.Exp(-dt * 5f);
            }
            float x = (motor * gain + wind + crash) * sVol;
            data[i] = x * (27f + x * x) / (27f + 9f * x * x);   // soft clip
        }
    }
}
