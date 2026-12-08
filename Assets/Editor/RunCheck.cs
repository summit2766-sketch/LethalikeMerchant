using System;

public static class RunCheck
{
    static void Require(bool result, string description)
    {
        if (!result) throw new InvalidOperationException(description);
    }

#if UNITY_EDITOR
    [UnityEditor.MenuItem("Dungeon Merchant/Check economy")]
#endif
    public static void Main()
    {
        var r = new RunState();
        Require(r.Depart(0, 13) && !r.Depart(0, 13), "Only one departure per expedition");
        Require(r.Return(new[]{"봉헌 항아리","부장용 장검"}), "Return laden");
        Require(r.lots[0].price == 0 && !r.ListForSale(0), "No field price or unappraised sale");
        Require(r.Appraise(0,100) && !r.Appraise(0,175), "One appraisal per object");
        Require(r.ListForSale(0) && !r.ListForSale(0), "One listing per object");
        r.TickSales(2);
        Require(r.purse == 0, "Pending sale");
        r.TickSales(1);
        r.TickSales(2);
        Require(r.purse == 24, "Single payout");
        Require(!r.Depart(0, 3) && r.Hire() && !r.Hire() && r.purse == 12, "Rehire once");
        Require(r.Depart(1, 2) && r.Return(Array.Empty<string>()), "Wipe round two");
        Require(r.purse == 12 && r.lots.Count == 2 && r.stage == Stage.Village, "Existing stock and gold survive");
        Require(r.Hire() && r.Depart(0, 99) && r.Return(Array.Empty<string>()), "Third round");
        Require(r.stage == Stage.Village && !r.Hire() && !r.Depart(1,10), "Settle leftover stock on third return");
        Require(r.Appraise(1, 100) && r.ListForSale(1), "Last sale available");
        r.TickSales(3);
        Require(r.stage == Stage.Bankrupt && r.purse == 39, "Under quota after final sale");
        var winner = new RunState();
        Require(winner.Depart(0, 9) && winner.Return(new[]{"봉인된 공물궤","봉인된 공물궤"}), "Early sale setup");
        for(int i=0;i<2;i++) Require(winner.Appraise(i,150) && winner.ListForSale(i), "Two individual lots");
        winner.TickSales(3);
        Require(winner.stage == Stage.Paid && winner.outings == 1, "Early success");
        var empty = new RunState();
        for (int i=0; i<3; i++)
        {
            Require(empty.hired || empty.Hire(), "No soft lock at zero gold");
            Require(empty.Depart(0, i) && empty.Return(Array.Empty<string>()), "Empty expedition");
        }
        Require(empty.stage == Stage.Bankrupt && empty.purse == 0, "Three empty returns");
        Console.WriteLine("PASS. Appraisal, registration, single payout, rehire, wipe, three expeditions and both endings.");
    }
}
