using System;
using System.Collections.Generic;

public enum Stage { Village, Expedition, Paid, Bankrupt }
public enum LotStatus { Unappraised, Appraised, Listed, Sold }

[Serializable]
public sealed class Lot
{
    public int id;
    public string name;
    public int price;
    public LotStatus status;
    public float saleTime;
}

[Serializable]
public sealed class RunState
{
    public const int Quota = 180;
    public const int OutingLimit = 3;
    public const int HireFee = 12;

    public Stage stage;
    public int outings;
    public int purse;
    public int epoch;
    public int destination;
    public int seed;
    public bool hired = true;
    public List<Lot> lots = new List<Lot>();

    public bool Depart(int place, int expeditionSeed)
    {
        if (stage != Stage.Village || !hired || outings >= OutingLimit || place < 0 || place > 1)
            return false;
        destination = place;
        seed = expeditionSeed;
        outings++;
        hired = false;
        stage = Stage.Expedition;
        epoch++;
        return true;
    }

    public bool Return(string[] cargo)
    {
        if (stage != Stage.Expedition) return false;
        foreach (string item in cargo)
            lots.Add(new Lot { id = lots.Count, name = item, status = LotStatus.Unappraised });
        epoch++;
        stage = Stage.Village;
        CheckEnding();
        return true;
    }

    public int HireCost { get { return Math.Min(purse, HireFee); } }

    public bool Hire()
    {
        if (stage != Stage.Village || hired || outings >= OutingLimit) return false;
        purse -= HireCost;
        hired = true;
        return true;
    }

    public bool Appraise(int id, int quality)
    {
        if (!CanChangeLot(id, LotStatus.Unappraised)) return false;
        var lot = lots[id];
        int basic;
        switch (lot.name)
        {
            case "봉인된 공물궤": basic = 70; break;
            case "의식용 왕관": basic = 53; break;
            case "부장용 장검": basic = 39; break;
            case "문장 방패": basic = 36; break;
            case "순례자의 성배": basic = 32; break;
            case "가죽 장정 성서": basic = 28; break;
            case "치유 약병": basic = 26; break;
            case "서약의 금가면": basic = 86; break;
            default: basic = 24; break;
        }
        lot.price = Math.Max(1, basic * Math.Max(30, Math.Min(175, quality)) / 100);
        lot.status = LotStatus.Appraised;
        return true;
    }

    public bool ListForSale(int id)
    {
        if (!CanChangeLot(id, LotStatus.Appraised)) return false;
        lots[id].status = LotStatus.Listed;
        lots[id].saleTime = 2.5f;
        return true;
    }

    bool CanChangeLot(int id, LotStatus expected)
    {
        return stage == Stage.Village && id >= 0 && id < lots.Count && lots[id].status == expected;
    }

    public void TickSales(float seconds)
    {
        if (stage == Stage.Paid || stage == Stage.Bankrupt) return;
        foreach (Lot lot in lots)
        {
            if (lot.status != LotStatus.Listed) continue;
            lot.saleTime -= seconds;
            if (lot.saleTime > 0) continue;
            lot.status = LotStatus.Sold;
            purse += lot.price;
        }
        CheckEnding();
    }

    void CheckEnding()
    {
        if (purse >= Quota) { stage = Stage.Paid; return; }
        if (stage == Stage.Village && outings == OutingLimit && lots.TrueForAll(lot => lot.status == LotStatus.Sold))
            stage = Stage.Bankrupt;
    }
}
