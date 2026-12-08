using System;
using System.Collections.Generic;
using Unity.Netcode;

/// 상인의 장부. 마을에서 일어나는 모든 돈 계산은 여기서만 한다.
/// 호스트만 값을 바꾸고, 참가자는 스냅샷으로 받은 사본을 화면에 보여 준다.
public sealed class Ledger
{
    public const byte Unappraised = 255;
    public const int ExpeditionsPerQuota = 3;
    public const float SaleSeconds = 5f;
    public const int SwordDurability = 12;

    public struct Tier { public string name, note; public int cost, hp; public float speed, sprintSeconds; }
    public struct Quest { public string name, note; public int rooms, loot, chests, bodies, goblins, sleepers, orcs, mimics, mines, pits; public float bigChance; }
    public struct Stock { public byte kind, durability, grade; public short price; public float saleTimer; }

    // 조정용 숫자는 모두 이 표에 모아 둔다.
    public static readonly Tier[] Tiers =
    {
        new Tier { name = "부랑자 패거리", note = "체력 6 · 느리고 금방 지친다", cost = 0,  hp = 6,  speed = 0.92f, sprintSeconds = 3.5f },
        new Tier { name = "떠돌이 용병단", note = "체력 10 · 평범하다",          cost = 25, hp = 10, speed = 1.00f, sprintSeconds = 5.0f },
        new Tier { name = "정예 용병단",   note = "체력 14 · 빠르고 오래 달린다", cost = 60, hp = 14, speed = 1.08f, sprintSeconds = 7.0f },
    };
    public static readonly Quest[] Quests =
    {
        new Quest { name = "굴 외곽 회수", note = "방 6칸 · 고블린 몇 마리 · 함정 적음",
            rooms = 6, loot = 4,  chests = 2, bodies = 3, goblins = 1, sleepers = 1, orcs = 0, mimics = 0, mines = 2, pits = 1, bigChance = 0.25f },
        new Quest { name = "깊은 굴 회수", note = "방 9칸 · 오크가 돈다 · 함정 많음 · 상자가 수상하다",
            rooms = 9, loot = 6,  chests = 3, bodies = 5, goblins = 2, sleepers = 2, orcs = 1, mimics = 1, mines = 4, pits = 2, bigChance = 0.45f },
    };
    public static readonly string[] GradeNames = { "하품", "보통", "상급" };
    private static readonly int[] GradeChance = { 35, 45, 20 };
    public const float PriceSwing = 0.15f;

    public int gold = 20, quotaIndex, expeditionsLeft = ExpeditionsPerQuota, tier = -1, quest = -1, tributes;
    public readonly List<Stock> stock = new List<Stock>();
    public string notice = "";

    public int Quota => (int)(150 * Math.Pow(1.5, quotaIndex) / 5) * 5;
    public bool Overdue => expeditionsLeft <= 0;

    public bool Hire(int t)
    {
        if (t < 0 || t >= Tiers.Length) return false;
        if (Tiers[t].cost > gold) { notice = "고용비가 모자란다."; return false; }
        tier = t; notice = Tiers[t].name + "과 계약했다. 출발할 때 " + Tiers[t].cost + "G를 낸다."; return true;
    }

    public bool SelectQuest(int q)
    {
        if (q < 0 || q >= Quests.Length) return false;
        quest = q; notice = "의뢰 수주: " + Quests[q].name; return true;
    }

    public bool CanDepart(out string why)
    {
        why = null;
        if (Overdue) why = "상납 기한이다. 길드에 상납해야 다시 떠날 수 있다.";
        else if (quest < 0) why = "의뢰서 벽에서 의뢰를 먼저 고른다.";
        else if (tier < 0) why = "주점에서 용병단을 먼저 고용한다.";
        else if (Tiers[tier].cost > gold) why = "고용비가 모자란다. 다른 용병단을 고른다.";
        return why == null;
    }

    /// 출발 확정. 고용비는 이때 낸다.
    public bool Depart()
    {
        if (!CanDepart(out var why)) { notice = why; return false; }
        gold -= Tiers[tier].cost; notice = ""; return true;
    }

    public void AddCargo(int kind, int durability)
    {
        stock.Add(new Stock { kind = (byte)kind, durability = (byte)durability, grade = Unappraised, saleTimer = -1f });
    }

    /// 원정이 끝났다. 성공이든 전멸이든 기한 한 번을 쓰고 계약은 끝난다.
    public void EndExpedition()
    {
        expeditionsLeft--; tier = -1; quest = -1;
    }

    public bool Appraise(int i, Random rng)
    {
        if (i < 0 || i >= stock.Count || stock[i].grade != Unappraised) return false;
        var s = stock[i];
        int roll = rng.Next(100), grade = roll < GradeChance[0] ? 0 : roll < GradeChance[0] + GradeChance[1] ? 1 : 2;
        var def = Loot.Defs[s.kind];
        double wear = def.maxDurability > 0 ? s.durability / (double)def.maxDurability : 1.0;
        double swing = 1.0 - PriceSwing + rng.NextDouble() * PriceSwing * 2;
        s.grade = (byte)grade;
        s.price = (short)Math.Max(1, (int)Math.Round(def.price[grade] * wear * swing));
        stock[i] = s;
        notice = def.name + " 감정: " + GradeNames[grade] + " " + s.price + "G";
        return true;
    }

    public bool List(int i)
    {
        if (i < 0 || i >= stock.Count || stock[i].grade == Unappraised || stock[i].saleTimer >= 0f) return false;
        var s = stock[i]; s.saleTimer = SaleSeconds; stock[i] = s;
        notice = Loot.Defs[s.kind].name + "을(를) 진열했다."; return true;
    }

    public void Tick(float dt)
    {
        for (int i = stock.Count - 1; i >= 0; i--)
        {
            var s = stock[i];
            if (s.saleTimer < 0f) continue;
            s.saleTimer -= dt;
            if (s.saleTimer > 0f) { stock[i] = s; continue; }
            gold += s.price; notice = Loot.Defs[s.kind].name + " 판매 +" + s.price + "G";
            stock.RemoveAt(i);
        }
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
        gold = 20; quotaIndex = 0; tributes = 0; expeditionsLeft = ExpeditionsPerQuota; tier = -1; quest = -1;
        stock.Clear(); notice = "상점이 문을 닫았다. 새 상인으로 다시 시작한다."; return true;
    }

    public void Write(FastBufferWriter w)
    {
        w.WriteValueSafe(gold); w.WriteValueSafe(quotaIndex); w.WriteValueSafe(expeditionsLeft);
        w.WriteValueSafe(tier); w.WriteValueSafe(quest); w.WriteValueSafe(tributes);
        w.WriteValueSafe(notice ?? "");
        w.WriteValueSafe((short)stock.Count);
        foreach (var s in stock)
        {
            w.WriteValueSafe(s.kind); w.WriteValueSafe(s.durability); w.WriteValueSafe(s.grade);
            w.WriteValueSafe(s.price); w.WriteValueSafe(s.saleTimer);
        }
    }

    public void Read(FastBufferReader r)
    {
        r.ReadValueSafe(out gold); r.ReadValueSafe(out quotaIndex); r.ReadValueSafe(out expeditionsLeft);
        r.ReadValueSafe(out tier); r.ReadValueSafe(out quest); r.ReadValueSafe(out tributes);
        r.ReadValueSafe(out notice);
        r.ReadValueSafe(out short n);
        stock.Clear();
        for (int i = 0; i < n; i++)
        {
            var s = new Stock();
            r.ReadValueSafe(out s.kind); r.ReadValueSafe(out s.durability); r.ReadValueSafe(out s.grade);
            r.ReadValueSafe(out s.price); r.ReadValueSafe(out s.saleTimer);
            stock.Add(s);
        }
    }
}
