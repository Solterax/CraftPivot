using CraftPivot;
using static CraftPivot.Move;
using static CraftPivot.Condition;
static class ConditionChecks
{
    public static void Run(Action<bool, string> check)
    {
        List<RecipeHistory> rows = [];
        var book = new ConditionBook(rows);
        var a = book.Find(11, "One", 15, false, true);
        var b = book.Find(12, "Two", 15, false, true);
        var ex = book.Find(13, "Three", 115, true, true);
        var essentials = book.Find(37670, "Oizys Essentials", 1459, true, true);
        int stale = 11 * (int)Primed + (int)Pliant;
        essentials.Regular[stale] = essentials.Rerolls[stale] = 4;
        var regular = book.Read(essentials, 0, (int)Primed).Used;
        var reroll = book.Read(essentials, 3, (int)Primed).Used;
        check(regular[(int)Pliant] == 0 && reroll[(int)Pliant] == 0, "Oizys cannot learn impossible Pliant");
        check(book.Read(essentials, 1, (int)Primed).Used[(int)Pliant] > 0, "Miracle conditions stay independent");
        var oizys = new RecipeStats(100, 332, 346, 7500, 21000, 35, 791, true, true);
        var fragile = new State(25, 2688, 2680, 2, 400, Primed, IQ: 6, Inn: 3);
        var repair = Expert.PlanStep(oizys, fragile, 21000, regular, reroll, null, 0);
        check(repair?.Moves[0] == Mend, "repair Oizys Essentials instead of fishing at two durability");
        var ready = fragile with { D = 15, Inn = 0 };
        check(Expert.PlanStep(oizys, ready, 21000, regular, reroll, null, 0)?.Moves[0] == Veneration,
            "prioritize Primed Veneration while substantial progress remains without Pliant");
        check(Expert.PlanStep(oizys, ready with { Ven = 3 }, 21000, regular, reroll, null, 0)?.Moves[0] == Manipulation,
            "use Primed Manipulation with usable durability");
        var centered = ready with { Condition = Centered };
        check(Expert.PlanStep(oizys, centered, 21000, regular, reroll, null, 0)?.Moves[0] == Rapid &&
            new ExpertRisk(21000).Allowed(oizys, centered, Rapid), "Centered progress without duty charges");
        check(!ExpertRisk.Demanding(oizys, 21000, ready with { Charges = 1 }) &&
            !ExpertRisk.Demanding(oizys, 21000, ready with { DutyUsed = true }) &&
            !ExpertRisk.Demanding(oizys, 21000, ready with { Miracles = 1 }) &&
            ExpertRisk.Demanding(oizys, 21000, ready), "only use short bar setup on unaided crafts");
        var older = oizys with { Level = 90, Durability = 60 };
        var olderRepair = Expert.PlanStep(older, fragile, 21000, regular, reroll, null, 0);
        check(olderRepair?.Moves[0] == Mend, "respect level requirements for repairs without Pliant");
        var low = book.Find(11, "One", 15, false, false);
        State s = new(1, 0, 0, 80, 600);
        book.See(a, s);
        book.See(a, s);
        check(book.Unsaved == 0, "initial step");
        book.See(a, s with { Step = 2, Condition = Good });
        book.See(a, s with { Step = 2, Condition = Good, Cp = 500 });
        book.See(a, s with { Step = 3 });
        check(book.Read(a, 0, -1).Samples == 1, "random only");
        check(book.Read(a, 0, 1).Forced && book.Read(a, 0, 1).Used[0] == 1, "forced normal");
        check(book.Read(a, 0, 0).Used[1] > .25 && book.Read(a, 0, 0, false, false).Used[1] == .25, "adaptive toggle");
        check(book.Read(b, 0, 0).Samples == 0 && book.Read(b, 0, 0).OtherSamples == 1, "set prior");
        check(book.Read(b, 0, 0, true).Samples == 1, "pooled view");
        check(book.Read(low, 0, 0).Used[1] == .2, "trait split");
        check(book.Read(ex, 0, 0).Used[1] == .12, "expert estimates");
        check(book.Read(ex, 0, 9).Used[1] == 1 && book.Read(ex, 0, 10).Used[5] == 1, "expert forced");
        book.See(a, s with { Step = 5 });
        book.See(b, s with { Step = 6 });
        book.End();
        book.See(b, s with { Step = 7 });
        check(book.Unsaved == 2, "no invented transitions");
        var miracle = s with { Step = 7, MiracleActive = true, Condition = Pliant };
        book.See(b, miracle);
        book.See(b, miracle with { Step = 8, Condition = Good });
        book.See(b, miracle with { Step = 9, Condition = Good });
        check(book.Read(b, 2, 0).Observed[6] == 1, "activation");
        check(book.Read(b, 1, 6).Observed[1] == 1 && book.Read(b, 1, 1).Observed[1] == 1, "Miracle rolls");
        check(!book.Read(b, 1, 1).Forced && book.Read(b, 0, 0).Samples == 0, "Good can repeat");
        var paid = new Specialist(3, true, true, true);
        var after = paid with { Stock = 2 };
        book.See(b, s with { Step = 10, Special = paid });
        book.See(b, s with { Step = 10, Special = after, Condition = Excellent });
        check(book.Read(b, 3, 0).Observed[2] == 1, "specialist reroll");
        var options = new System.Text.Json.JsonSerializerOptions { IncludeFields = true };
        var json = System.Text.Json.JsonSerializer.Serialize(rows, options);
        var copy = System.Text.Json.JsonSerializer.Deserialize<List<RecipeHistory>>(json, options)!;
        check(new ConditionBook(copy).Read(copy[1], 1, -1).Samples == 2, "history round trip");
        foreach (var mode in Enumerable.Range(0, 5))
            foreach (var h in rows)
                check(Math.Abs(book.Read(h, mode, -1).Used.Sum() - 1) < 1e-8, "normalized");
        var r = new RecipeStats(100, 100, 100, 120, 5000, 70, 710, false, true);
        var fin = new State(12, 0, 0, 20, 31, Normal, 10, GS: 3, Special: paid);
        var plan = Solver.Replay(r, fin, [Blessing, Basic])!;
        double[] favorable = new double[11]; favorable[1] = 1;
        double[] flat = new double[11]; flat[0] = 1;
        check(Lookahead.Choose(r, fin, plan, flat)!.Moves[0] == Blessing, "no needless wait");
        check(Lookahead.Choose(r, fin, plan, favorable)!.Moves[0] == Observe, "wait for favorable odds");
        check(Lookahead.Choose(r, fin with { Cp = 24 }, plan, favorable)!.Moves[0] == Blessing, "preserve CP");
        check(Specialist.Improve(r, fin with { Special = default }, plan, favorable, 0) == plan, "off by default");
        check(Specialist.Improve(r, fin with { Special = paid with { Stock = 0 } }, plan, favorable, 0) == plan, "no inventory");
        check(Specialist.Improve(r, fin, plan, flat, 0)!.Moves[0] == QuickInnovation, "quick buff");
        check(Specialist.Improve(r, fin, plan, favorable, 0)!.Moves[0] == CarefulObservation, "specialist reroll");
        check(Specialist.Improve(r with { Goal = 400 }, fin with { D = 5 }, null, flat, 0)!.Moves[0] == HeartAndSoul, "intensive rescue");
        check(Specialist.Improve(r with { Target = 100 }, fin, plan, favorable, 0) == plan, "save item when capped");
        var resin = new RecipeStats(100, 315, 305, 7200, 24100, 80, 776, true, true);
        var endgame = new State(21, 7182, 12000, 30, 135, Normal, 10, Inn: 3, GS: 2);
        foreach (var rates in new[] { book.Read(a, 0, 0).Used, book.Read(b, 1, 1).Used, book.Read(ex, 0, 0).Used })
        {
            var forecast = Resin.Project(resin, endgame, live: rates);
            check(forecast != null && forecast.End.P >= 7200, "weighted resin forecast");
        }
        check(book.Read(b, 3, 0).Used[2] > book.Read(b, 0, 0).Used[2], "reroll learning");
        ConditionCacheChecks.Run(copy);
        var gate = new AutoGate();
        foreach (var action in new[] { HeartAndSoul, CarefulObservation, QuickInnovation })
        {
            gate.Start(fin.Step, 0);
            gate.Sent(action, 100, fin);
            check(!gate.Ready(fin, 200), "await inventory");
            var changed = fin with { Special = after, Heart = action == HeartAndSoul, Inn = action == QuickInnovation ? 1 : 0 };
            check(gate.Ready(changed, 500), "no-step confirmation");
        }
    }
}
