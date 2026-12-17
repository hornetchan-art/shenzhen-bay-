using UnityEngine;

// Procedural car sound, no recorded samples: a generic naturally-aspirated V12 synthesised
// from harmonics of the firing frequency (6 firings per rev, so f0 = rpm/10 Hz), with an
// 8-speed gearbox model (rpm climbs to the 8,500 redline in each gear and drops on the
// upshift), idle at 900 rpm, plus filtered white noise for wind and tyres (rougher and
// louder off the road), and crashes: a thud of low noise, with the ringing of steel when a
// guardrail breaks. Generated on the audio thread into a streamed clip. No manufacturer
// recordings, names or logos are used; the specs below are generic V12 figures.
public class CarAudio : MonoBehaviour {
    // Generic 6.5 L naturally-aspirated V12 data (inspired by modern V12 hypercars,
    // not any manufacturer's published figures or branding).
    public const float IdleRpm = 900f, RedlineRpm = 8500f;
    public const float DisplacementLitres = 6.5f, PowerPs = 780f, TorqueNm = 720f;
    // Top speed of each gear, km/h (8-speed DCT-style spacing, top gear geared for 500).
    static readonly float[] GearTopKmh = { 72f, 112f, 156f, 206f, 262f, 324f, 398f, 500f };

    public float Rpm { get; private set; } = IdleRpm;
    public int Gear { get; private set; } = 1;

    // Engine speed for a road speed and throttle: idle/blip at a standstill, otherwise
    // rpm follows the gear (about 3,400 rpm just after an upshift, 8,500 at the top).
    public static float ComputeRpm(float kmh, float throttle, out int gear) {
        gear = 1;
        if (kmh < 3f) return IdleRpm + throttle * 4200f;   // launch blip
        while (gear < GearTopKmh.Length && kmh > GearTopKmh[gear - 1]) gear++;
        float frac = kmh / GearTopKmh[gear - 1];
        float rpm = Mathf.Lerp(3400f, RedlineRpm, Mathf.Clamp01(frac));
        return Mathf.Max(rpm, IdleRpm + throttle * 1500f * (1f - Mathf.Clamp01(kmh / 60f)));
    }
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
    double ph1, ph2, ph3, ph4, ph5, ph6;
    float sSpeed, sThrottle, sRough, sVol, lp1, lp2, f0 = 90f, sRpm = IdleRpm, lpEx;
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
        Rpm = ComputeRpm(tSpeed * 500f, tThrottle, out int gear); Gear = gear;
    }

    void OnRead(float[] data) {
        float dt = 1f / rate, k = 1f - Mathf.Exp(-dt * 8f);       // ~0.12 s parameter smoothing
        for (int i = 0; i < data.Length; i++) {
            sSpeed += (tSpeed - sSpeed) * k; sThrottle += (tThrottle - sThrottle) * k;
            sRough += (tRough - sRough) * k; sVol += (tVolume - sVol) * k;
            if ((count++ & 63) == 0) {
                float targetRpm = ComputeRpm(sSpeed * 500f, sThrottle, out _);
                sRpm += (targetRpm - sRpm) * 0.35f;               // revs chase the gearbox model
                f0 = sRpm / 10f;                                   // V12 firing frequency, Hz
            }
            // harmonics of the firing frequency; the half-order adds exhaust burble
            ph1 += f0 * 0.5f * dt; ph2 += f0 * dt; ph3 += f0 * 1.5f * dt;
            ph4 += f0 * 2f * dt; ph5 += f0 * 3f * dt; ph6 += f0 * 4.5f * dt;
            if (ph1 > 1) ph1 -= System.Math.Floor(ph1);
            if (ph2 > 1) ph2 -= System.Math.Floor(ph2);
            if (ph3 > 1) ph3 -= System.Math.Floor(ph3);
            if (ph4 > 1) ph4 -= System.Math.Floor(ph4);
            if (ph5 > 1) ph5 -= System.Math.Floor(ph5);
            if (ph6 > 1) ph6 -= System.Math.Floor(ph6);
            const float Tau = 6.2831853f;
            float load = 0.3f + 0.7f * sThrottle;
            float rev = Mathf.Clamp01((sRpm - IdleRpm) / (RedlineRpm - IdleRpm));
            float engine = load * (0.30f * Mathf.Sin(Tau * (float)ph1)
                        + 0.42f * Mathf.Sin(Tau * (float)ph2)
                        + 0.26f * Mathf.Sin(Tau * (float)ph3)
                        + (0.14f + 0.16f * rev) * Mathf.Sin(Tau * (float)ph4)
                        + (0.05f + 0.14f * rev) * Mathf.Sin(Tau * (float)ph5)
                        + 0.08f * rev * Mathf.Sin(Tau * (float)ph6));
            // exhaust breath: low-passed noise swelling with revs and throttle
            float white0 = (float)rnd.NextDouble() * 2f - 1f;
            float aEx = 1f - Mathf.Exp(-Tau * (250f + 1800f * rev) * dt);
            lpEx += aEx * (white0 - lpEx);
            engine += lpEx * (0.05f + 0.30f * rev) * load;
            float gain = 0.16f + 0.38f * rev + 0.18f * sThrottle;   // audible at idle, screams at redline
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
            float x = (engine * gain + wind * 0.7f + crash) * sVol;
            data[i] = x * (27f + x * x) / (27f + 9f * x * x);   // soft clip
        }
    }
}
