using System;
using UnityEngine;

/// 소리 파일 없이 코드로 합성한 효과음. 나중에 실제 녹음으로 바꿀 때는 아래 Clip 줄만 갈아 끼우면 된다.
public sealed class Sfx : MonoBehaviour
{
    public static AudioClip Step, Thud, Growl, Screech, Chomp, DoorCreak, Bash, Boom, Beep, Click, Bell, Pick, Shatter, Hurt, Coin, Whoosh, Drip, Mutter, Snore;
    private static AudioClip drone, heart;
    public static float Danger;   // 0~1. 쫓기고 있으면 심장 소리가 커진다.

    private const int Rate = 44100;
    private static readonly System.Random rng = new System.Random(7);
    private AudioSource droneSource, heartSource;
    private float dripTimer = 5f; private int lastGold = -1;

    private static float Noise() { return (float)(rng.NextDouble() * 2 - 1); }
    private static float Saw(float phase) { return 2f * (phase - Mathf.Floor(phase + 0.5f)); }

    /// make(t, u): t는 초, u는 0~1 진행도. 반환값이 파형이다.
    private static AudioClip Clip(string name, float seconds, Func<float, float, float> make, float lowpass = 1f)
    {
        int n = (int)(seconds * Rate); var data = new float[n]; float held = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            held += (make(t, i / (float)n) - held) * lowpass;
            data[i] = Mathf.Clamp(held, -1f, 1f);
        }
        var clip = AudioClip.Create(name, n, 1, Rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static void Build()
    {
        if (Step) return;
        const float TAU = Mathf.PI * 2f;
        Step = Clip("step", 0.10f, (t, u) => Noise() * Mathf.Exp(-t * 45f), 0.12f);
        Thud = Clip("thud", 0.30f, (t, u) => (Mathf.Sin(TAU * 70f * t) + Noise() * 0.5f) * Mathf.Exp(-t * 14f), 0.2f);
        Growl = Clip("growl", 0.8f, (t, u) => Saw(t * (72f + 10f * Mathf.Sin(t * 9f))) * (0.6f + 0.4f * Mathf.Sin(TAU * 19f * t)) * Mathf.Sin(Mathf.PI * u), 0.18f);
        Mutter = Clip("mutter", 0.5f, (t, u) => Saw(t * (150f + 40f * Mathf.Sin(t * 23f))) * (0.5f + 0.5f * Mathf.Sin(TAU * 11f * t)) * Mathf.Sin(Mathf.PI * u) * 0.6f, 0.15f);
        float sweep = 0f;
        Screech = Clip("screech", 0.65f, (t, u) => { sweep += Mathf.Lerp(950f, 380f, u) / Rate; return (Saw(sweep) * 0.7f + Noise() * 0.3f) * (0.6f + 0.4f * Mathf.Sin(TAU * 31f * t)) * Mathf.Sin(Mathf.PI * Mathf.Sqrt(u)); }, 0.5f);
        Chomp = Clip("chomp", 0.22f, (t, u) => (Noise() * 0.7f + Mathf.Sin(TAU * 110f * t)) * (Mathf.Exp(-t * 60f) + Mathf.Exp(-Mathf.Abs(t - 0.11f) * 70f)), 0.35f);
        DoorCreak = Clip("door", 0.40f, (t, u) => Mathf.Sign(Mathf.Sin(TAU * Mathf.Lerp(190f, 120f, u) * t)) * (0.5f + 0.5f * Mathf.Sin(TAU * 27f * t)) * 0.35f * (1f - u) + Noise() * Mathf.Exp(-Mathf.Abs(t - 0.34f) * 80f), 0.2f);
        Bash = Clip("bash", 0.25f, (t, u) => (Noise() + Mathf.Sin(TAU * 95f * t)) * Mathf.Exp(-t * 22f), 0.25f);
        Boom = Clip("boom", 1.4f, (t, u) => (Noise() + Mathf.Sin(TAU * 45f * t) * 1.5f) * Mathf.Exp(-t * 4.5f), 0.10f);
        Click = Clip("click", 0.22f, (t, u) => (Noise() * 0.35f + Mathf.Sin(TAU * 240f * t)) * Mathf.Exp(-t * 45f) + (u > 0.45f ? Mathf.Sin(TAU * 170f * t) * Mathf.Exp(-(t - 0.1f) * 50f) * 0.8f : 0f));
        Bell = Clip("bell", 2.2f, (t, u) => (Mathf.Sin(TAU * 410f * t) + 0.6f * Mathf.Sin(TAU * 823f * t) + 0.4f * Mathf.Sin(TAU * 1236f * t) + 0.25f * Mathf.Sin(TAU * 1690f * t)) * Mathf.Exp(-t * 2.0f) * 0.45f);
        Beep = Clip("beep", 0.16f, (t, u) => Mathf.Sin(TAU * 1850f * t) * (u < 0.4f || u > 0.6f ? 0.6f : 0f));
        Pick = Clip("pick", 0.09f, (t, u) => Mathf.Sin(TAU * Mathf.Lerp(900f, 1400f, u) * t) * (1f - u) * 0.5f);
        float last = 0f;
        Shatter = Clip("shatter", 0.45f, (t, u) => { float n = Noise(); float hi = n - last; last = n; return (hi * 0.6f + Mathf.Sin(TAU * (2600f + 900f * Mathf.Sin(t * 140f)) * t) * 0.3f) * Mathf.Exp(-t * 9f); });
        Hurt = Clip("hurt", 0.22f, (t, u) => (Noise() * 0.5f + Mathf.Sin(TAU * Mathf.Lerp(210f, 90f, u) * t)) * (1f - u), 0.3f);
        Coin = Clip("coin", 0.35f, (t, u) => (Mathf.Sin(TAU * 2200f * t) + Mathf.Sin(TAU * 3310f * t) * 0.6f) * Mathf.Exp(-t * 12f) * 0.4f);
        Whoosh = Clip("whoosh", 0.22f, (t, u) => Noise() * Mathf.Sin(Mathf.PI * u), 0.08f);
        Drip = Clip("drip", 0.16f, (t, u) => Mathf.Sin(TAU * Mathf.Lerp(1300f, 700f, u) * t) * Mathf.Exp(-t * 30f) * 0.5f);
        float brown = 0f;
        drone = Clip("drone", 6f, (t, u) => { brown = Mathf.Clamp(brown + Noise() * 0.02f, -1f, 1f); float edge = Mathf.Min(1f, Mathf.Min(u, 1f - u) * 12f); return (brown * 0.8f + Mathf.Sin(TAU * 55f * t) * 0.25f * (0.6f + 0.4f * Mathf.Sin(t * 1.3f))) * edge; }, 0.05f);
        Snore = Mutter;
        // 녹음된 소리가 Resources/Sfx에 있으면 합성음 대신 쓴다. 이름_1, 이름_2…가 있으면 그 가운데 하나를 골라 낸다.
        Recorded(ref Step, "step"); Recorded(ref Thud, "thud"); Recorded(ref Growl, "growl"); Recorded(ref Screech, "screech"); Recorded(ref Mutter, "mutter"); Recorded(ref Snore, "snore");
        Recorded(ref Chomp, "chomp"); Recorded(ref DoorCreak, "door"); Recorded(ref Bash, "bash"); Recorded(ref Boom, "boom"); Recorded(ref Click, "click"); Recorded(ref Bell, "bell");
        Recorded(ref Pick, "pick"); Recorded(ref Shatter, "shatter"); Recorded(ref Hurt, "hurt"); Recorded(ref Coin, "coin"); Recorded(ref Whoosh, "whoosh"); Recorded(ref Drip, "drip");
        heart = Clip("heart", 0.8f, (t, u) => Mathf.Sin(TAU * 58f * t) * (Mathf.Exp(-t * 28f) + 0.7f * Mathf.Exp(-Mathf.Abs(t - 0.24f) * 28f) * (t > 0.2f ? 1f : 0f)), 0.3f);
    }

    // 소리 정리 규칙. 수치는 config.csv의 sound.* 값이다.
    private static readonly float RangeScale = Data.F("sound.range_mult"), WallVolume = Data.F("sound.wall_volume_mult"), WallCutoff = Data.F("sound.wall_cutoff_hz"), SameGap = Data.F("sound.same_gap_sec");
    private static readonly int MaxVoices = Data.I("sound.max_voices");
    private static readonly System.Collections.Generic.Dictionary<AudioClip, float> lastPlayed = new System.Collections.Generic.Dictionary<AudioClip, float>();
    private static readonly System.Collections.Generic.Dictionary<AudioClip, Vector3> lastPlace = new System.Collections.Generic.Dictionary<AudioClip, Vector3>();
    private static readonly System.Collections.Generic.List<float> voices = new System.Collections.Generic.List<float>();
    private static AnimationCurve falloff;

    private static readonly System.Collections.Generic.Dictionary<AudioClip, AudioClip[]> takes = new System.Collections.Generic.Dictionary<AudioClip, AudioClip[]>();
    private static void Recorded(ref AudioClip slot, string name)
    {
        var found = new System.Collections.Generic.List<AudioClip>();
        for (int i = 1; i <= 6; i++) { var c = Resources.Load<AudioClip>("Sfx/" + name + "_" + i); if (c) found.Add(c); }
        if (found.Count == 0) return;
        slot = found[0]; takes[slot] = found.ToArray();
    }

    public static void Play(AudioClip clip, Vector3 at, float volume = 1f, float pitch = 1f, float range = 24f)
    {
        if (!clip) return;
        var key = clip;   // 겹침 판정은 종류 단위로 한다
        range *= RangeScale;
        var me = Game.I ? Game.I.local : null;
        bool muffled = false;
        if (me && me.cam)
        {
            var ear = me.cam.transform.position;
            float far = Vector3.Distance(ear, at);
            if (far > range) return;   // 안 들릴 소리는 만들지 않는다
            // 같은 소리가 거의 같은 때 가까운 자리에서 또 나면 겹쳐서 뭉개지므로 하나만 낸다.
            if (lastPlayed.TryGetValue(key, out float when) && Time.unscaledTime - when < SameGap && Vector3.Distance(lastPlace[key], at) < 4f) return;
            voices.RemoveAll(end => end < Time.unscaledTime);
            if (voices.Count >= MaxVoices && far > 4f) return;   // 한꺼번에 나는 소리 수를 막는다. 바로 옆 소리는 살린다
            muffled = far > 1.5f && Physics.Linecast(ear, at, World.SolidMask, QueryTriggerInteraction.Ignore);   // 벽이나 문 너머
        }
        lastPlayed[key] = Time.unscaledTime; lastPlace[key] = at;
        if (takes.TryGetValue(clip, out var options)) clip = options[UnityEngine.Random.Range(0, options.Length)];
        voices.Add(Time.unscaledTime + clip.length / Mathf.Max(0.2f, pitch));
        if (falloff == null) falloff = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.08f, 1f), new Keyframe(0.25f, 0.45f), new Keyframe(0.5f, 0.16f), new Keyframe(0.75f, 0.05f), new Keyframe(1f, 0f));
        if (muffled) volume *= WallVolume;
        var go = new GameObject("소리");
        go.transform.position = at;
        var a = go.AddComponent<AudioSource>();
        a.clip = clip; a.volume = volume; a.pitch = pitch * UnityEngine.Random.Range(0.94f, 1.06f);
        a.spatialBlend = 1f; a.rolloffMode = AudioRolloffMode.Custom; a.SetCustomCurve(AudioSourceCurveType.CustomRolloff, falloff); a.maxDistance = range; a.dopplerLevel = 0f; a.spread = 20f;
        if (muffled) go.AddComponent<AudioLowPassFilter>().cutoffFrequency = WallCutoff;
        a.Play();
        Destroy(go, clip.length / Mathf.Max(0.2f, pitch) + 0.2f);
    }

    private AudioSource Loop(AudioClip clip)
    {
        var a = gameObject.AddComponent<AudioSource>();
        a.clip = clip; a.loop = true; a.volume = 0f; a.spatialBlend = 0f;
        a.Play();
        return a;
    }

    private void Awake()
    {
        Build();
        droneSource = Loop(drone);
        heartSource = Loop(heart);
    }

    private void Update()
    {
        // 창이 뒤에 있으면 소리를 끈다. 한 PC에서 창 두 개로 시험할 때 두 창의 소리가 겹치지 않게 한다.
        AudioListener.volume = Application.isFocused ? Options.Volume : 0f;
        var g = Game.I;
        bool dungeon = g && g.local && g.InDungeon;
        float dt = Time.deltaTime;
        droneSource.volume = Mathf.MoveTowards(droneSource.volume, dungeon ? 0.18f : 0f, dt * 0.4f);
        heartSource.volume = Mathf.MoveTowards(heartSource.volume, dungeon ? Danger * 0.9f : 0f, dt * 1.5f);
        heartSource.pitch = 1f + Danger * 0.7f;
        Danger = Mathf.MoveTowards(Danger, 0f, dt * 0.35f);
        if (dungeon)
        {
            dripTimer -= dt;
            if (dripTimer <= 0f)
            {
                // 어디선가 들리는 물방울. 적 소리와 헷갈리지 않게 웅얼거림은 진짜 적만 낸다.
                dripTimer = UnityEngine.Random.Range(6f, 14f);
                var at = g.local.transform.position + Quaternion.Euler(0, UnityEngine.Random.Range(0f, 360f), 0) * Vector3.forward * UnityEngine.Random.Range(5f, 12f);
                Play(Drip, at, 0.35f, UnityEngine.Random.Range(0.8f, 1.2f));
            }
        }
        if (g && g.phase != Phase.Menu)
        {
            if (lastGold >= 0 && g.ledger.gold > lastGold && g.local) Play(Coin, g.local.transform.position + Vector3.up, 0.8f);
            lastGold = g.ledger.gold;
        }
        else lastGold = -1;
    }
}
