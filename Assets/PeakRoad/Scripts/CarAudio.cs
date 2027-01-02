using UnityEngine;

// Engine sound: real CC0 (public-domain) V12 recordings, three loops
// (idle / mid / high in Resources/engine_*.wav) crossfaded and pitch-shifted
// by rpm; the procedural model below remains as fallback if clips are missing.
// Sources (both CC0 1.0, commercial use, no attribution required; credited in
// docs/SOURCES_AUDIO.md): idle loop from "Auston Martin Rapide Start Engine,
// Engine Revs & Stut Off.wav" by Paul368 (freesound.org/people/Paul368/sounds/320096),
// mid/high loops from "Lambo idle and rev.mp3" by cheesepuff
// (freesound.org/people/cheesepuff/sounds/112075). No brand names/logos in game.
// Procedural fallback: a generic naturally-aspirated V12.
// v2 model (v1 summed pure sine harmonics of rpm, which sounded electronic):
// the exhaust is a train of asymmetric pressure pulses (6 firings per rev) with
// per-cylinder amplitude/timing variation over the 12-cylinder cycle, exciting a
// bank of fixed-frequency resonators (exhaust pipe/manifold formants). Fixed
// formants against a moving pulse rate is what makes it sound like an engine.
// Plus: exhaust turbulence noise riding each pulse, intake growl (band-passed
// noise modulated by intake pulses, only under throttle), valvetrain ticks and
// a faint chain whine, load-dependent muffling (closed throttle = dark),
// tanh saturation whose drive follows throttle, overrun crackle pops on
// lift-off, and idle lope (rpm wander + deeper cylinder variation at idle).
// An 8-speed gearbox model drives rpm (8,500 redline, drops on upshift), idle
// 900 rpm. Wind/tyre noise and crash thud/ring as before. No manufacturer
// recordings, names or logos; specs below are generic V12 figures.
// Offline twin of this algorithm: workspace/bayspeed-car/synth_v12.py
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
    public float Water;      // 0..1 amphibious: hull lap + wake splash
    public float City;       // 0..1 urban ambience: rumble, distant traffic, rare horn

    // per-cylinder variation, index = firing number mod 12 (2 crank revs)
    static readonly float[] CylAmp = { 1.00f, 0.90f, 1.06f, 0.94f, 1.02f, 0.87f, 1.04f, 0.92f, 0.98f, 1.07f, 0.89f, 0.96f };
    static readonly float[] CylJit = { 0.000f, 0.018f, -0.014f, 0.022f, -0.008f, 0.026f, -0.020f, 0.012f, -0.024f, 0.006f, 0.020f, -0.012f };
    // exhaust formants: freq Hz, pole radius, gain
    static readonly float[] FormF = { 105f, 230f, 460f, 900f, 1700f, 3000f };
    static readonly float[] FormR = { 0.986f, 0.980f, 0.968f, 0.950f, 0.920f, 0.880f };
    static readonly float[] FormG = { 1.00f, 0.78f, 0.52f, 0.34f, 0.13f, 0.06f };

    AudioSource src;
    int rate = 44100;
    // targets, written on the main thread
    volatile float tSpeed, tThrottle, tRough, tVolume, tWater, tCity;
    // audio thread state
    float sSpeed, sThrottle, sRough, sVol, lp1, lp2, sRpm = IdleRpm;
    float sWater, sCity, waterLp, waterLp2, cityLp, cityLp2, hornEnv, hornPhase; double ambT;
    int count;
    readonly System.Random rnd = new System.Random(7);
    // engine
    double crankPhase, firePhase, nextFire;   // nextFire = firePhase of next firing
    long fireCount;
    int ageSamples;                            // samples since last firing
    double lopeT;
    readonly float[] resY1 = new float[10], resY2 = new float[10];   // 6 formants + 2 intake + 2 turbulence
    readonly float[] resA1 = new float[10], resA2 = new float[10], resB = new float[10];
    float bodyLp, exLp, exHpLp, tickLp, hissLp, crackLp;
    float aBody = 0.05f, aCut = 0.07f;         // load-dependent, updated per block
    float popThumpEnv, popNoiseEnv, popThumpFreq = 100f; double popPhase;
    // sampled CC0 loops
    float[][] loopData; int[] loopRate; readonly double[] loopPos = new double[3];
    static readonly float[] LoopBaseRpm = { 900f, 3500f, 6000f };
    float sampleLp; bool haveLoops; float aSample = 0.1f;   // sampled loops present: skip the synth
    // crashes: written on the main thread (Impact), started on the audio thread
    volatile int impactId; volatile float impactGain, impactMetal;
    int impactSeen; float envThud, envRing, lpT1, lpT2; double pr1, pr2, pr3, pr4;

    // a crash of strength 0..1; metal: a guardrail (the steel rings)
    public void Impact(float strength, bool metal) {
        impactGain = Mathf.Clamp01(strength); impactMetal = metal ? 1f : 0f; impactId++;
    }

    void SetResonator(int i, float freq, float r, float gain) {
        float th = 6.2831853f * freq / rate;
        resB[i] = (1f - r) * gain; resA1[i] = -2f * r * Mathf.Cos(th); resA2[i] = r * r;
    }
    float Resonate(int i, float x) {
        float y = resB[i] * x - resA1[i] * resY1[i] - resA2[i] * resY2[i];
        resY2[i] = resY1[i]; resY1[i] = y; return y;
    }

    void Start() {
        rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 44100;
        for (int i = 0; i < 6; i++) SetResonator(i, FormF[i], FormR[i], FormG[i]);
        SetResonator(6, 680f, 0.90f, 1f); SetResonator(7, 1350f, 0.88f, 0.7f);    // intake
        SetResonator(8, 520f, 0.92f, 1f); SetResonator(9, 1250f, 0.90f, 0.6f);    // turbulence
        nextFire = CylJit[0];
        string[] loopNames = { "engine_idle", "engine_mid", "engine_high" };
        loopData = new float[3][]; loopRate = new int[3];
        for (int i = 0; i < 3; i++) {
            var clip = Resources.Load<AudioClip>(loopNames[i]);
            if (clip != null) {
                var buf = new float[clip.samples * clip.channels];
                if (clip.GetData(buf, 0)) {
                    if (clip.channels > 1) {   // downmix to mono
                        var mono = new float[clip.samples];
                        for (int j = 0; j < clip.samples; j++) { float a = 0; for (int c = 0; c < clip.channels; c++) a += buf[j * clip.channels + c]; mono[j] = a / clip.channels; }
                        buf = mono;
                    }
                    loopData[i] = buf; loopRate[i] = clip.frequency;
                }
            }
        }
        haveLoops = loopData[0] != null && loopData[1] != null && loopData[2] != null;
        if (FindAnyObjectByType<AudioListener>() == null && Camera.main != null) Camera.main.gameObject.AddComponent<AudioListener>();
        SystemMusic.EnsureMix(false);   // mix only at entry; Spotify pre-connects when the pause sheet opens (night21)
        src = gameObject.AddComponent<AudioSource>();
        src.playOnAwake = false; src.loop = true; src.spatialBlend = 0f; src.volume = 1f;
        src.clip = AudioClip.Create("car", rate, 1, rate, true, OnRead);
        src.Play();
    }

    void Update() {
        tSpeed = Mathf.Clamp01(Speed); tThrottle = Mathf.Clamp01(Throttle); tRough = OffRoad ? 1f : 0f;
        tWater = Mathf.Clamp01(Water); tCity = Mathf.Clamp01(City);
        tVolume = Muted ? 0f : 0.6f;
        Rpm = ComputeRpm(tSpeed * 500f, tThrottle, out int gear); Gear = gear;
    }

    void OnRead(float[] data) {
        const float Tau = 6.2831853f;
        float dt = 1f / rate, k = 1f - Mathf.Exp(-dt * 8f);       // ~0.12 s parameter smoothing
        float aHp = 1f - Mathf.Exp(-Tau * 40f * dt);               // exhaust DC block
        float aTick = 1f - Mathf.Exp(-Tau * 2800f * dt);
        float aHiss = 1f - Mathf.Exp(-Tau * 9000f * dt);
        float aCrack = 1f - Mathf.Exp(-Tau * 1100f * dt);
        for (int i = 0; i < data.Length; i++) {
            sSpeed += (tSpeed - sSpeed) * k; sThrottle += (tThrottle - sThrottle) * k;
            sRough += (tRough - sRough) * k; sVol += (tVolume - sVol) * k;
            sWater += (tWater - sWater) * k * 0.4f; sCity += (tCity - sCity) * k * 0.2f;
            if ((count++ & 63) == 0) {
                float targetRpm = ComputeRpm(sSpeed * 500f, sThrottle, out _);
                sRpm += (targetRpm - sRpm) * 0.35f;               // revs chase the gearbox model
                float revB = Mathf.Clamp01((sRpm - IdleRpm) / (RedlineRpm - IdleRpm));
                aBody = 1f - Mathf.Exp(-Tau * (350f + 500f * sThrottle) * dt);
                float cutoff = 480f + 3400f * Mathf.Pow(sThrottle, 1.4f) + 800f * revB * sThrottle;
                aCut = 1f - Mathf.Exp(-Tau * cutoff * dt);
                aSample = 1f - Mathf.Exp(-Tau * (700f + 9000f * sThrottle) * dt);
            }
            float rev = Mathf.Clamp01((sRpm - IdleRpm) / (RedlineRpm - IdleRpm));
            float idleF = Mathf.Clamp01(1f - (sRpm - IdleRpm) / 700f) * Mathf.Clamp01(1f - sThrottle * 4f);
            lopeT += dt;
            float rpmEff = sRpm + idleF * (34f * Mathf.Sin(Tau * 2.3f * (float)lopeT)
                                          + 18f * Mathf.Sin(Tau * 0.71f * (float)lopeT + 1.3f));
            float ff = rpmEff / 10f;                               // firing frequency, Hz (6/rev)
            crankPhase += rpmEff / 60f * dt; if (crankPhase > 1) crankPhase -= System.Math.Floor(crankPhase);
            firePhase += ff * dt;
            float load = 0.32f + 0.68f * sThrottle;
            // firing event: impulse into the formant bank, per-cylinder variation
            float exc = 0f;
            if (firePhase >= nextFire) {
                int cyl = (int)(fireCount % 12);
                float depth = 0.45f + 0.9f * idleF + 0.5f * Mathf.Clamp01(1f - sThrottle * 3f) * rev;
                float amp = 1f + (CylAmp[cyl] - 1f) * depth;
                exc = amp * load * Mathf.Sqrt(110f / Mathf.Max(ff, 40f));
                fireCount++; ageSamples = 0;
                nextFire = fireCount + CylJit[(int)(fireCount % 12)];
            }
            float age = ageSamples++ * dt;
            float noise = (float)rnd.NextDouble() * 2f - 1f;
            // exhaust: formant resonators + direct asymmetric pressure pulse + turbulence
            // (skipped when the CC0 loops loaded: sampled engine replaces it below, and
            // running the full synth per sample on the audio thread was pure waste)
            float exhaust = 0f, intake = 0f, ticks = 0f, whine = 0f;
            if (!haveLoops) {
            for (int r = 0; r < 6; r++) exhaust += Resonate(r, exc);
            exhaust *= 1.35f;
            float tau = 0.0016f - 0.0007f * sThrottle;             // sharper pulse under load
            float pulse = (1f - Mathf.Exp(-age / 0.00018f)) * Mathf.Exp(-age / tau)
                        - 0.80f * (1f - Mathf.Exp(-age / 0.0005f)) * Mathf.Exp(-age / 0.0022f);
            pulse *= load * (0.75f + 0.25f * CylAmp[(int)(fireCount % 12)]);
            bodyLp += aBody * (pulse - bodyLp);
            float turb = Resonate(8, noise) + Resonate(9, noise);
            exhaust += bodyLp * 0.30f + turb * Mathf.Exp(-age / 0.0022f) * (0.06f + 0.20f * load);
            // saturation (drive follows throttle) then load-dependent muffling + DC block
            float drive = 0.8f + 1.3f * sThrottle;
            exhaust = (float)System.Math.Tanh(drive * exhaust) / (float)System.Math.Tanh(drive * 0.70f);
            exLp += aCut * (exhaust - exLp); exhaust = exLp;
            exHpLp += aHp * (exhaust - exHpLp); exhaust -= exHpLp;
            // intake growl: band-passed noise modulated by intake pulses, throttle only
            float intakeBp = Resonate(6, noise) + Resonate(7, noise);
            float intakeEnv = Mathf.Exp(-Mathf.Max(age - 0.5f / Mathf.Max(ff, 40f), 0f) / 0.0012f);
            intake = intakeBp * (0.35f + 0.65f * intakeEnv)
                         * Mathf.Pow(sThrottle, 1.5f) * (0.25f + 0.75f * rev) * 0.75f;
            hissLp += aHiss * (noise - hissLp);
            intake += (noise - hissLp) * 0.018f * sThrottle * rev;
            // mechanical: valvetrain tick burst each firing + faint chain whine (order 38)
            ticks = age < 0.004f
                ? noise * Mathf.Exp(-age / 0.00045f) * (0.035f * (1f - 0.6f * rev) + 0.010f) * (0.5f + 0.5f * load)
                : 0f;
            tickLp += aTick * (ticks - tickLp); ticks -= tickLp;
            whine = (Mathf.Sin(Tau * 38f * (float)crankPhase)
                         + 0.45f * Mathf.Sin(Tau * 76f * (float)crankPhase + 0.7f)) * 0.014f * rev * rev;
            }
            // overrun crackle: random pops on lift-off at high rpm
            float crackle = 0f;
            if (sThrottle < 0.18f && sRpm > 2800f && rnd.NextDouble() < (6f + 22f * rev) * dt) {
                float popAmp = 0.35f + 0.65f * (float)rnd.NextDouble();
                popThumpEnv = popAmp; popNoiseEnv = popAmp;
                popThumpFreq = 65f + 80f * (float)rnd.NextDouble(); popPhase = 0;
            }
            if (popThumpEnv > 1e-4f || popNoiseEnv > 1e-4f) {
                popPhase += popThumpFreq * dt;
                crackle = Mathf.Sin(Tau * (float)(popPhase % 1.0)) * popThumpEnv
                        + 0.7f * noise * popNoiseEnv;
                popThumpEnv *= Mathf.Exp(-dt / 0.028f); popNoiseEnv *= Mathf.Exp(-dt / 0.009f);
            }
            crackLp += aCrack * (crackle - crackLp); crackle = crackLp;
            float gain = 0.38f + 0.40f * rev + 0.15f * sThrottle;
            float engine = (float)System.Math.Tanh(0.9f * (exhaust * 0.85f + intake * 0.40f
                         + ticks + whine + crackle * 0.65f) * gain) * 0.95f;
            if (haveLoops) {
                // real CC0 V12 loops: crossfade by rpm, pitch = rpm / loop base rpm
                float wi = Mathf.Clamp01((2600f - sRpm) / 1700f);
                float wh = Mathf.Clamp01((sRpm - 4200f) / 1800f);
                float wm = Mathf.Max(0f, 1f - wi - wh);
                float sampled = 0f;
                for (int L = 0; L < 3; L++) {
                    var arr = loopData[L];
                    double p = loopPos[L] % arr.Length; int i0 = (int)p; float fr = (float)(p - i0);
                    float wL = L == 0 ? wi : (L == 1 ? wm : wh);
                    if (wL > 0f) sampled += wL * (arr[i0] * (1f - fr) + arr[(i0 + 1) % arr.Length] * fr);
                    float ratio = Mathf.Clamp(sRpm / LoopBaseRpm[L], 0.55f, 1.65f);
                    loopPos[L] += ratio * loopRate[L] / rate;
                    if (loopPos[L] > arr.Length * 1024.0) loopPos[L] %= arr.Length;
                }
                // closed throttle = muffled, open throttle = raw recording
                sampleLp += aSample * (sampled - sampleLp);
                float sGain = 0.55f + 0.65f * sThrottle + 0.25f * rev;
                engine = (float)System.Math.Tanh(1.15f * sampleLp * sGain) * 0.95f + crackle * 0.25f;
            }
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
            // water: band-passed noise lapping at ~0.45 Hz, splash hiss with speed
            ambT += dt;
            float lap = 0.55f + 0.45f * Mathf.Sin(Tau * 0.45f * (float)ambT)
                              * Mathf.Sin(Tau * 0.13f * (float)ambT + 0.8f);
            float aW = 1f - Mathf.Exp(-Tau * (500f + 1600f * sWater) * dt);
            waterLp += aW * (white - waterLp); waterLp2 += aW * (waterLp - waterLp2);
            float water = (waterLp - waterLp2) * 2.4f * lap * sWater
                        + (white - waterLp) * 0.10f * sWater * sWater;
            // city: deep traffic rumble with slow swells (passing vehicles),
            // a faint two-tone horn every ~20-40 s
            float swell = 0.6f + 0.4f * Mathf.Sin(Tau * 0.05f * (float)ambT + 2f)
                                * Mathf.Sin(Tau * 0.021f * (float)ambT);
            float aC = 1f - Mathf.Exp(-Tau * 220f * dt);
            cityLp += aC * (white - cityLp); cityLp2 += aC * (cityLp - cityLp2);
            float city = cityLp2 * 3.2f * swell * sCity;
            if (hornEnv <= 1e-3f && sCity > 0.3f && rnd.NextDouble() < dt / 28f) hornEnv = 1f;
            if (hornEnv > 1e-3f) {
                hornPhase += dt;
                float honk = Mathf.Sin(Tau * 370f * hornPhase) + 0.8f * Mathf.Sin(Tau * 466f * hornPhase);
                float env = Mathf.Min(1f, hornPhase * 18f) * Mathf.Exp(-Mathf.Max(0f, hornPhase - 0.35f) * 6f);
                city += honk * 0.012f * env * sCity;
                if (hornPhase > 1.2f) { hornEnv = 0f; hornPhase = 0f; }
            }
            float x = (engine + wind * 0.7f + crash + water * 0.5f + city * 0.35f) * sVol;
            data[i] = x * (27f + x * x) / (27f + 9f * x * x);   // soft clip
        }
    }
}
