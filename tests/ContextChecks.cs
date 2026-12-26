using CraftPivot;

static class ContextChecks
{
    internal static void Run(Action<bool, string> check)
    {
        check(new LogBounds(100, 50, 700).Attach(1600, 900, 400, 300, 6) == (806, 50), "follow log on right");
        check(new LogBounds(700, 750, 800).Attach(1600, 900, 400, 300, 6) == (294, 600), "left fallback and bottom clamp");
        check(new LogBounds(250, -20, 700).Attach(1000, 700, 400, 380, 6) == (0, 0), "narrow screen uses larger left margin");
        check(new LogBounds(50, 30, 700).Attach(1000, 700, 400, 380, 6) == (600, 30), "narrow screen uses larger right margin");
        var context = new CraftContext();
        Preview normal = new(5, "Maple Lumber", 9, 100, 40, false);
        Preview cosmic = new(37987, "Archaeological Extraction Resin", 7200, 24100, 80, true);
        check(!context.Show(100), "idle overlay hidden");
        context.Update(normal, false, 110);
        check(context.Show(110) && context.Selection == normal && !context.Live, "standard selection");
        context.Dismissed = true;
        context.Update(normal, false, 120);
        check(!context.Show(120), "honour dismissal");
        context.Update(cosmic, false, 130);
        check(context.Show(130) && context.Selection == cosmic, "Cosmic selection");
        context.Update(null, false, 200);
        check(context.Show(900), "keep visible across log handoff");
        context.Update(null, true, 1000);
        check(context.Show(50000) && context.Live && context.Selection == null, "synthesis takes over");
        context.Update(null, false, 51000);
        check(!context.Show(51000), "closed synthesis");
        context.Update(normal, false, 52000);
        context.Update(null, false, 53000);
        check(!context.Show(55000), "log close grace expires");
        check(MissionActions.From(0, 41269, 2, 46843, 3) == default, "ignore stale duty actions");
        check(MissionActions.From(1, 41269, 2, 467, 4) == new MissionActions(2, 0), "Miracle only");
        check(MissionActions.From(1, 99, 2, 46843, 3) == new MissionActions(0, 3), "Steady only");
        check(MissionActions.From(1, 46843, 0, 41269, 0) == default, "empty charges");
        check(MissionActions.From(1, 46843, 1, 41269, 2) == new MissionActions(2, 1), "swapped slots");
        var mission = new MissionActions(2, 1) { MainRecipe = 37671 };
        check(mission.Usable(37670, 5, 5) == (1, 0) && mission.Usable(37671, 5, 5) == (2, 1),
            "save the last charge of each action on precrafts and release both on the main recipe");
        check(mission.Usable(37671, 0, 0) == (0, 0) && mission.Usable(37670, 0, 0) == (0, 0),
            "zero limits disable both actions even on the main craft");
        check((mission with { MainRecipe = null }).Usable(37671, 1, 1) == (1, 0) &&
            (mission with { MainRecipe = 37506 }).Usable(37506, 1, 1) == (1, 1),
            "unknown missions retain the floor and single-recipe missions can spend charges");
        var budget = new Budget();
        var supply = new MissionActions(3, 0) { MainRecipe = 37006 };
        check(supply.Usable(37005, budget.Available(3, 2), 0) == (2, 0) && budget.Used == 0,
            "reservation is not recorded as activity");
        supply = supply with { Miracle = 2 };
        check(supply.Usable(37005, budget.Available(2, 2), 0) == (1, 0) && budget.Used == 1,
            "manual duty use counts once against the cap and leaves the reserve intact");
        supply = supply with { Miracle = 1 };
        check(supply.Usable(37005, budget.Available(1, 5), 0) == (0, 0) && budget.Used == 2 &&
            supply.Usable(37005, 2, 0) == (0, 0), "retries and stale allowances cannot spend the last charge");
        budget.Reset();
        check(supply.Usable(37006, budget.Available(1, 1), 0) == (1, 0), "Miracle unlocked on main craft");
        var gate = new AutoGate();
        State start = new(3, 500, 0, 30, 89, Special: new(5, true, true, true));
        foreach (var move in new[] { Move.Basic, Move.Miracle, Move.CarefulObservation, Move.QuickInnovation, Move.HeartAndSoul })
        {
            gate.Start(3, 100, true);
            check(!gate.Continuous && gate.Ready(start, 101), "manual step allowed");
            gate.Sent(move, 102, 5);
            check(gate.Waiting && !gate.Ready(start, 103), "no double click");
            var next = move switch
            {
                Move.Basic => start with { Step = 4 },
                Move.Miracle => start with { MiracleActive = true },
                _ => start with { Special = start.Special with { Stock = 4 }, Inn = move == Move.QuickInnovation ? 1 : 0, Heart = move == Move.HeartAndSoul }
            };
            check(!gate.Ready(next, 104) && !gate.Running && !gate.Ready(next, 105), "one click ends after one action");
        }
        gate.Start(3, 200, true);
        gate.Sent(Move.Touch, 202);
        check(!gate.Ready(start, 10000) && !gate.Running, "manual timeout never repeats");
        gate.Start(3, 12000);
        gate.Sent(Move.Touch, 12001);
        check(gate.Ready(start with { Step = 4 }, 13000) && gate.Continuous, "Auto still continues");
    }
}
