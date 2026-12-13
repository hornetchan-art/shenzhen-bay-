using UnityEngine;

// Procedural car sound, no recorded samples: the high whine of an electric drive motor and its
// inverter rising with speed and load, plus filtered white noise for wind and tyres (rougher and
// louder off the road). Generated on the audio thread into a streamed mono clip.
public class CarAudio : MonoBehaviour {
    static bool muted, loaded;
    public static bool Muted {
        get { if (!loaded) { muted = PlayerPrefs.GetInt("sound.muted", 0) == 1; loaded = true; } return muted; }
        set { muted = value; loaded = true; PlayerPrefs.SetInt("sound.muted", value ? 1 : 0); PlayerPrefs.Save(); }
    }

    public float Speed;      // 0..1 of top speed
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
            if ((count++ & 63) == 0) f0 = 70f + 1500f * Mathf.Pow(sSpeed, 0.85f);   // motor pitch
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
            float gain = 0.08f + 0.5f * Mathf.Sqrt(sSpeed);
            // wind and tyres: white noise through two one-pole low-passes, brighter with speed
            float white = (float)rnd.NextDouble() * 2f - 1f;
            float fc = 300f + 5000f * sSpeed + 1500f * sRough;
            float a = 1f - Mathf.Exp(-Tau * fc * dt);
            lp1 += a * (white - lp1); lp2 += a * (lp1 - lp2);
            float wind = lp2 * (0.03f + 0.55f * sSpeed * sSpeed) * (1f + 1.5f * sRough);
            float x = (motor * gain + wind) * sVol;
            data[i] = x * (27f + x * x) / (27f + 9f * x * x);   // soft clip
        }
    }
}
