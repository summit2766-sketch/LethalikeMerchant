using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Random = System.Random;

/// 상인의 장부. 마을에서 일어나는 모든 돈 계산은 여기서만 한다.
/// 호스트만 값을 바꾸고, 참가자는 스냅샷으로 받은 사본을 화면에 보여 준다.
/// 숫자는 모두 Resources/Data의 데이터테이블에서 읽는다.
public sealed class Ledger
{
    public struct Race
    {
        public string id, name, note, model, rigM, rigF; public bool selectable, oneSlot, priceSight, ears;
        public float hp, speed, stamina, jump, height, bulk, nose; public Color skin, tint;
    }
    public struct Star { public int star, cost, hp; public float speed, sprintSeconds; }
    public struct Quest { public string name, note; public int rooms, loot, chests, bodies, mines, pits, powerStart, powerMax; public float bigChance, waveSeconds, asleepChance; public float[] foeWeight; }
    /// 재고 한 점. 등급과 흔들림은 주웠을 때 이미 정해져 있고, 감정해야 드러난다.
    public struct Stock { public byte kind, durability, grade, swing, askPct; public bool appraised, listed; }

    public static readonly Race[] Races = LoadRaces();
    public static readonly Star[] Stars = LoadStars();
    public static readonly Quest[] Quests = LoadQuests();
    public static readonly string[] GradeNames; private static readonly int[] GradeChance;
    private static readonly int[] CurveAsk, CurveChance;

    public static readonly int StartGold = Data.I("economy.start_gold_g"), ExpeditionsPerQuota = Data.I("economy.expeditions_per_quota");
    public static readonly int QuotaBase = Data.I("economy.quota_base_g"); public static readonly float QuotaGrowth = Data.F("economy.quota_growth_mult");
    public static readonly int PriceSwing = Data.I("economy.price_swing_pct");
    public static readonly int AskMin = Data.I("sale.ask_min_pct"), AskMax = Data.I("sale.ask_max_pct"), AskStep = Data.I("sale.ask_step_pct"), QuickSellPct = Data.I("sale.quick_sell_pct");
    public static readonly int HumanRace = Data.IndexOf("race", "race_human");

    static Ledger()
    {
        var grades = Data.Table("grade");
        GradeNames = new string[grades.Count]; GradeChance = new int[grades.Count];
        for (int i = 0; i < grades.Count; i++) { GradeNames[i] = grades[i].S("name_ko"); GradeChance[i] = grades[i].I("chance_pct"); }
        var curve = Data.Table("sale_curve");
        CurveAsk = new int[curve.Count]; CurveChance = new int[curve.Count];
        for (int i = 0; i < curve.Count; i++) { CurveAsk[i] = curve[i].I("ask_pct"); CurveChance[i] = curve[i].I("chance_pct"); }
    }

    private static Race[] LoadRaces()
    {
        var rows = Data.Table("race"); var list = new Race[rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            list[i] = new Race
            {
                id = r.Id, name = r.S("name_ko"), note = r.S("note_ko"), selectable = r.B("is_selectable"),
                hp = r.F("hp_mult"), speed = r.F("speed_mult"), stamina = r.F("stamina_mult"), jump = r.F("jump_mult"),
                height = r.F("height_mult"), bulk = r.F("bulk_mult"), oneSlot = r.B("is_one_slot_all"), priceSight = r.B("is_price_sight"),
                ears = r.B("has_big_ears"), skin = r.C("skin_hex"), nose = r.F("nose_m"), model = r.Has("model") ? r.S("model") : "", tint = r.Has("model_tint_hex") ? r.C("model_tint_hex") : Color.white,
                rigM = r.Has("rig_m") ? r.S("rig_m") : "", rigF = r.Has("rig_f") ? r.S("rig_f") : "",
            };
        }
        return list;
    }

    private static Star[] LoadStars()
    {
        var rows = Data.Table("merc_star"); var list = new Star[rows.Count];
        for (int i = 0; i < rows.Count; i++)
            list[i] = new Star { star = rows[i].I("star"), cost = rows[i].I("cost_g"), hp = rows[i].I("hp"), speed = rows[i].F("speed_mult"), sprintSeconds = rows[i].F("sprint_sec") };
        return list;
    }

    private static Quest[] LoadQuests()
    {
        var rows = Data.Table("quest"); var list = new Quest[rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            list[i] = new Quest
            {
                name = r.S("name_ko"), note = r.S("note_ko"), rooms = r.I("rooms"), loot = r.I("floor_items"), chests = r.I("chests"), bodies = r.I("bodies"),
                powerStart = r.I("enemy_power_start"), powerMax = r.I("enemy_power_max"), waveSeconds = r.F("enemy_wave_sec"), asleepChance = r.F("goblin_asleep_pct") / 100f,
                foeWeight = new[] { r.F("goblin_weight"), r.F("orc_weight"), r.F("mimic_weight") }, mines = r.I("traps"), pits = r.I("pits"),
                bigChance = r.F("big_item_pct") / 100f,
            };
        }
        return list;
    }

    // ───────── 용병: 종족 × 성급 ─────────

    /// 고르지 않은 사람이 타고 나가는 종족. 표에서 고를 수 있는 첫 종족이다.
    public static int DefaultRace { get { for (int i = 0; i < Races.Length; i++) if (Races[i].selectable) return i; return 0; } }
    public static int MercHp(int race, int star) { return Mathf.Max(1, Mathf.RoundToInt(Stars[star].hp * Races[race].hp)); }
    public static string StarText(int star) { return new string('★', Stars[star].star); }

    // ───────── 장물 값 ─────────

    public static byte RollGrade(Random rng)
    {
        int total = 0; foreach (int c in GradeChance) total += c;
        int roll = rng.Next(Math.Max(1, total));
        for (int i = 0; i < GradeChance.Length; i++) { if (roll < GradeChance[i]) return (byte)i; roll -= GradeChance[i]; }
        return 0;
    }

    public static byte RollSwing(Random rng) { return (byte)(100 - PriceSwing + rng.Next(PriceSwing * 2 + 1)); }

    /// 기준가: 등급별 값에 상태와 흔들림을 곱한 것.
    public static int BasePrice(int kind, int grade, int swing, int durability)
    {
        var def = Loot.Defs[kind];
        double wear = def.maxDurability > 0 ? durability / (double)def.maxDurability : 1.0;
        return Math.Max(1, (int)Math.Round(def.price[Mathf.Clamp(grade, 0, 2)] * wear * swing / 100.0));
    }

    public static int BasePrice(Stock s) { return BasePrice(s.kind, s.grade, s.swing, s.durability); }
    public static int AskPrice(Stock s) { return Math.Max(1, (int)Math.Round(BasePrice(s) * s.askPct / 100.0)); }
    public static int QuickPrice(Stock s) { return Math.Max(1, BasePrice(s) * QuickSellPct / 100); }

    /// 부른 값(기준가 대비 %)에 따른 판매 확률(%). sale_curve.csv의 점 사이를 곧게 잇는다.
    public static int SaleChance(int askPct)
    {
        if (CurveAsk.Length == 0) return 0;
        if (askPct <= CurveAsk[0]) return CurveChance[0];
        for (int i = 1; i < CurveAsk.Length; i++)
            if (askPct <= CurveAsk[i])
                return Mathf.RoundToInt(Mathf.Lerp(CurveChance[i - 1], CurveChance[i], Mathf.InverseLerp(CurveAsk[i - 1], CurveAsk[i], askPct)));
        return CurveChance[CurveChance.Length - 1];
    }

    // ───────── 장부 ─────────

    public int gold = StartGold, quotaIndex, expeditionsLeft = ExpeditionsPerQuota, quest = -1, tributes;
    public readonly List<Stock> stock = new List<Stock>();
    public string notice = "";

    public int Quota => (int)(QuotaBase * Math.Pow(QuotaGrowth, quotaIndex) / 5) * 5;
    public bool Overdue => expeditionsLeft <= 0;

    public bool SelectQuest(int q)
    {
        if (q < 0 || q >= Quests.Length) return false;
        quest = q; notice = "의뢰 수주: " + Quests[q].name; return true;
    }

    /// hireCost는 지금 모인 사람들이 고른 용병 값의 합이다.
    public bool CanDepart(int hireCost, out string why)
    {
        why = null;
        if (Overdue) why = "상납 기한이다. 길드에 상납해야 다시 떠날 수 있다.";
        else if (quest < 0) why = "의뢰 게시판에서 의뢰를 먼저 고른다.";
        else if (hireCost > gold) why = "고용비가 모자란다. (" + gold + " / " + hireCost + "G) 더 싼 용병을 고른다.";
        return why == null;
    }

    /// 출발 확정. 고용비는 이때 낸다.
    public bool Depart(int hireCost)
    {
        if (!CanDepart(hireCost, out var why)) { notice = why; return false; }
        gold -= hireCost; notice = ""; return true;
    }

    public void AddCargo(int kind, int durability, int grade, int swing, bool known)
    {
        stock.Add(new Stock { kind = (byte)kind, durability = (byte)durability, grade = (byte)grade, swing = (byte)swing, askPct = 100, appraised = known });
    }

    /// 원정이 끝났다. 성공이든 전멸이든 기한 한 번을 쓰고, 그동안 진열해 둔 물건의 판매를 정산한다.
    public string EndExpedition(Random rng)
    {
        expeditionsLeft--; quest = -1;
        int sold = 0, income = 0, kept = 0;
        for (int i = stock.Count - 1; i >= 0; i--)
        {
            var s = stock[i];
            if (!s.listed) continue;
            if (rng.Next(100) >= SaleChance(s.askPct)) { kept++; continue; }
            income += AskPrice(s); sold++;
            stock.RemoveAt(i);
        }
        gold += income;
        if (sold + kept == 0) return "";
        notice = "원정 동안 " + sold + "점이 팔려 " + income + "G가 들어왔다." + (kept > 0 ? " " + kept + "점은 안 팔렸다." : "");
        return notice;
    }

    public bool Appraise(int i)
    {
        if (i < 0 || i >= stock.Count || stock[i].appraised) return false;
        var s = stock[i]; s.appraised = true; s.askPct = 100; stock[i] = s;
        notice = Loot.Defs[s.kind].name + " 감정: " + GradeNames[s.grade] + " · 기준가 " + BasePrice(s) + "G";
        return true;
    }

    /// 부르는 값을 한 칸 올리거나 내린다.
    public bool ChangeAsk(int i, int steps)
    {
        if (i < 0 || i >= stock.Count || !stock[i].appraised) return false;
        var s = stock[i]; s.askPct = (byte)Mathf.Clamp(s.askPct + steps * AskStep, AskMin, AskMax); stock[i] = s;
        return true;
    }

    /// 진열하거나 내린다. 진열한 물건만 다음 원정에서 돌아왔을 때 팔렸는지 정해진다.
    public bool List(int i)
    {
        if (i < 0 || i >= stock.Count || !stock[i].appraised) return false;
        var s = stock[i]; s.listed = !s.listed; stock[i] = s;
        notice = Loot.Defs[s.kind].name + (s.listed ? "을(를) " + AskPrice(s) + "G에 진열했다. 팔릴 확률 " + SaleChance(s.askPct) + "%." : "을(를) 진열대에서 내렸다.");
        return true;
    }

    /// 기다리지 않고 헐값에 바로 판다.
    public bool QuickSell(int i)
    {
        if (i < 0 || i >= stock.Count || !stock[i].appraised) return false;
        var s = stock[i]; int price = QuickPrice(s);
        gold += price; stock.RemoveAt(i);
        notice = Loot.Defs[s.kind].name + " 급매 +" + price + "G"; return true;
    }

    public bool PayTribute()
    {
        if (gold < Quota) { notice = "상납금이 모자란다. (" + gold + " / " + Quota + "G)"; return false; }
        gold -= Quota; quotaIndex++; tributes++; expeditionsLeft = ExpeditionsPerQuota;
        notice = "길드에 상납했다. 다음 상납금은 " + Quota + "G."; return true;
    }

    /// 기한 안에 상납하지 못했을 때만 고를 수 있다. 처음부터 다시 시작한다.
    public bool Bankrupt()
    {
        if (!Overdue) return false;
        gold = StartGold; quotaIndex = 0; tributes = 0; expeditionsLeft = ExpeditionsPerQuota; quest = -1;
        stock.Clear(); notice = "상점이 문을 닫았다. 새 상인으로 다시 시작한다."; return true;
    }

    public void Write(FastBufferWriter w)
    {
        w.WriteValueSafe(gold); w.WriteValueSafe(quotaIndex); w.WriteValueSafe(expeditionsLeft);
        w.WriteValueSafe(quest); w.WriteValueSafe(tributes);
        w.WriteValueSafe(notice ?? "");
        w.WriteValueSafe((short)stock.Count);
        foreach (var s in stock)
        {
            w.WriteValueSafe(s.kind); w.WriteValueSafe(s.durability); w.WriteValueSafe(s.grade); w.WriteValueSafe(s.swing);
            w.WriteValueSafe(s.askPct); w.WriteValueSafe((byte)((s.appraised ? 1 : 0) | (s.listed ? 2 : 0)));
        }
    }

    public void Read(FastBufferReader r)
    {
        r.ReadValueSafe(out gold); r.ReadValueSafe(out quotaIndex); r.ReadValueSafe(out expeditionsLeft);
        r.ReadValueSafe(out quest); r.ReadValueSafe(out tributes);
        r.ReadValueSafe(out notice);
        r.ReadValueSafe(out short n);
        stock.Clear();
        for (int i = 0; i < n; i++)
        {
            var s = new Stock();
            r.ReadValueSafe(out s.kind); r.ReadValueSafe(out s.durability); r.ReadValueSafe(out s.grade); r.ReadValueSafe(out s.swing);
            r.ReadValueSafe(out s.askPct); r.ReadValueSafe(out byte flags);
            s.appraised = (flags & 1) != 0; s.listed = (flags & 2) != 0;
            stock.Add(s);
        }
    }
}
