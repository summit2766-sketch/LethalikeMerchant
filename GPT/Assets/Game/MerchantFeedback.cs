using System.Collections.Generic;
using UnityEngine;

public partial class MerchantGame
{
    string injuryText, actionText;
    float injuryUntil, actionUntil, flashUntil;
    float escapedUntil;
    bool pursuedHere;
    AudioSource personalAudio;
    readonly Dictionary<string, AudioClip> personalClips = new Dictionary<string, AudioClip>();
    static readonly Color Wound = new Color(.95f,.46f,.33f);

    void ClearLocalFeedback()
    {
        injuryUntil = actionUntil = flashUntil = 0;
        pursuedHere = false;
        escapedUntil = 0;
        if (personalAudio) personalAudio.Stop();
    }

    void LocalFeedback(string kind)
    {
        float now = Time.unscaledTime;
        if (kind == "pursuit") { pursuedHere = true; escapedUntil = 0; return; }
        if (kind == "escape")
        {
            pursuedHere = false;
            escapedUntil = now + 2.1f;
            world.SoundAt(party.Eye(party.LocalId), "clear");
            return;
        }
        if (kind == "hit" || kind == "death" || kind == "cargoHit" || kind == "cargoDeath")
        {
            bool fatal = kind == "death" || kind == "cargoDeath";
            injuryText = fatal ? "전사  ·  체력 0 / 3"
                               : "피격  −1  ·  남은 체력 "+health[party.LocalId]+" / 3";
            if (kind == "cargoHit" || kind == "cargoDeath") injuryText = "날아온 짐  ·  " + injuryText;
            if (fatal) pursuedHere = false;
            injuryUntil = now + (fatal ? 3.2f : 1.3f);
            flashUntil = now + .55f;
            PlayCue("hit", fatal ? .95f : .8f);
            return;
        }

        switch (kind)
        {
            case "block": actionText = "방어 성공  ·  피해 0"; PlayCue("metal",.68f); break;
            case "guard": actionText = "방패를 들었다"; PlayCue("metal",.23f); break;
            case "strike": actionText = "검 명중  ·  경비가 비틀거린다"; PlayCue("metal",.53f); break;
            case "down": actionText = "경비를 쓰러뜨렸다"; PlayCue("metal",.7f); break;
            case "swing": actionText = "검 휘두름"; PlayCue("swing",.55f); break;
            case "heal": actionText = "회복  +1  ·  체력 "+health[party.LocalId]+" / 3"; PlayCue("chime",.45f); break;
            case "healthy": actionText = "체력이 가득 차 있다  ·  약병 보존"; break;
            case "goods": actionText = "마차에 실어 감정할 수 있는 회수품"; break;
            case "equipped": actionText = "벨트에서 꺼냈다"; break;
            case "lantern": actionText = "등불 선택  ·  F로 켜고 끄기"; break;
            case "blockedspace": actionText = "앞에 꺼낼 공간이 부족하다"; break;
            case "pack":
            case "stowed": actionText = "벨트에 보관했다"; break;
            case "full": actionText = "벨트 세 칸이 모두 찼습니다"; break;
            case "space3": actionText = "큰 짐에는 빈칸 3개가 필요합니다"; break;
            case "beltneeded": actionText = "벨트에 빈칸을 마련하세요"; break;
            case "large": actionText = "큰 짐은 Q로 먼저 내려놓으세요"; break;
            case "empty": actionText = "빈 칸"; break;
            default: return;
        }
        actionUntil = now + (kind == "guard" ? .85f : kind == "swing" ? .55f : 1.2f);
    }

    void DrawPersonalFeedback()
    {
        float now = Time.unscaledTime;
        if (now < flashUntil)
        {
            float fade = Mathf.Clamp01((flashUntil-now)/.55f);
            for (int layer=0; layer<4; layer++)
            {
                float edge = 8+12*layer;
                Color shade = new Color(.7f,.09f,.04f,fade*(.37f-.085f*layer));
                Fill(new Rect(0,0,uiW,edge),shade);
                Fill(new Rect(0,uiH-edge,uiW,edge),shade);
                Fill(new Rect(0,edge,edge,uiH-2*edge),shade);
                Fill(new Rect(uiW-edge,edge,edge,uiH-2*edge),shade);
            }
        }
        // A fatal blow can return the party to the village before the next draw.
        if (now < injuryUntil)
        {
            var r = new Rect((uiW-394)/2, uiH*.24f, 394, 47);
            Fill(r,Ink);
            Fill(new Rect(r.x,r.y,4,r.height),Wound);
            Write(r,injuryText,21,Paper,true,TextAnchor.MiddleCenter);
        }
        if (now < actionUntil && run.stage == Stage.Expedition && panel == "")
            Strip(actionText,uiH*.40f);
    }

    void PlayCue(string sound,float volume)
    {
        if (!personalAudio)
        {
            personalAudio = gameObject.AddComponent<AudioSource>();
            personalAudio.playOnAwake = false;
            personalAudio.spatialBlend = 0;
        }
        if (!personalClips.TryGetValue(sound,out AudioClip clip))
        {
            const int rate = 22050;
            bool impact = sound == "hit", metal = sound == "metal", chime = sound == "chime";
            float duration = chime ? .39f : impact ? .25f : metal ? .32f : .17f;
            var samples = new float[Mathf.CeilToInt(duration*rate)];
            var noise = new System.Random(73);
            float smoothNoise = 0;
            for (int i=0; i<samples.Length; i++)
            {
                float t = i/(float)rate, u = t/duration;
                smoothNoise = Mathf.Lerp(smoothNoise,(float)noise.NextDouble()*2-1,.38f);
                float sample = impact ? .76f*Mathf.Sin(2*Mathf.PI*(133*t-135*t*t))+.5f*smoothNoise :
                               metal ? .52f*Mathf.Sin(2*Mathf.PI*715*t)+.21f*Mathf.Sin(2*Mathf.PI*1123*t) :
                               chime ? .64f*Mathf.Sin(2*Mathf.PI*(410*t+160*t*t)) :
                               .9f*smoothNoise;
                float envelope = sound == "swing" || chime ? Mathf.Pow(Mathf.Sin(Mathf.PI*u),2)
                                                           : Mathf.Min(t/.004f,1)*Mathf.Exp(-7*u);
                samples[i] = Mathf.Clamp(sample*envelope,-1,1);
            }
            clip = AudioClip.Create("Local "+sound,samples.Length,1,rate,false);
            clip.SetData(samples,0);
            personalClips.Add(sound,clip);
        }
        personalAudio.PlayOneShot(clip,volume);
    }

    void OnDestroy()
    {
        foreach (var clip in personalClips.Values) if (clip) Destroy(clip);
        if (gameFont) Destroy(gameFont);
    }
}
