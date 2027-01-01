using CraftPivot;

static class ContextChecks
{
    internal static void Run(Action<bool, string> check)
    {
        check(new AnchorBounds(100, 50, 700).Attach(1600, 900, 400, 300, 6) == (806, 50), "follow log on right");
        check(new AnchorBounds(700, 750, 800).Attach(1600, 900, 400, 300, 6) == (294, 600), "left fallback and bottom clamp");
        check(new AnchorBounds(250, -20, 700).Attach(1000, 700, 400, 380, 6) == (0, 0), "narrow screen uses larger left margin");
        check(new AnchorBounds(50, 30, 700).Attach(1000, 700, 400, 380, 6) == (600, 30), "narrow screen uses larger right margin");
        check(OverlayFit.Fits(0, 500) && OverlayFit.Fits(224, 500), "compact log needs no scrollbar");
        check(OverlayFit.Fits(224.75f, 224), "ignore fractional auto-fit overflow");
        check(!OverlayFit.Fits(226, 224) && !OverlayFit.Fits(750, 500), "allow scrolling for overflowing content");
        var quality = new SimulationQuality();
        quality.Select(1, 12001, 50);
        check(quality.Maximum == 6000 && quality.Value == 0, "HQ cap rounds down and defaults to zero");
        quality.Edit("3512");
        quality.Select(1, 12001, 50);
        check(quality.Value == 3512, "same recipe keeps input across frames");
        int revision = quality.Revision;
        quality.Edit("6001");
        check(quality.Value == 6000 && quality.Revision != revision, "replace excessive input immediately");
        quality.Edit(new string('9', 31));
        check(quality.Value == 6000, "saturate long pasted numbers");
        quality.Edit("-12");
        check(quality.Value == 0, "no negative starting quality");
        quality.Edit("6000");
        quality.Select(1, 3000, 50);
        check(quality.Value == 1500, "reclamp on level scaling");
        quality.Select(2, 20000, 85);
        check(quality.Value == 0 && quality.Maximum == 17000, "reset on new recipe and use its material factor");
        quality.Select(3, 21000, 0);
        quality.Edit("9999");
        check(quality.Value == 0 && quality.Maximum == 0, "no HQ material bonus means zero starting quality");
        var panel = new OverlaySettings();
        panel.Set(true, null);
        check(!panel.CloseIfHidden(null) && panel.Open, "standalone settings stay open");
        foreach (var log in new[] { "RecipeNote", "WKSRecipeNotebook" })
        {
            panel.Set(true, log);
            check(!panel.CloseIfHidden(log) && panel.Open, "settings follow visible log");
            check(panel.CloseIfHidden(null) && !panel.Open, "closing log clears attached settings");
            check(!panel.CloseIfHidden(log) && !panel.Open, "reopening log keeps settings closed");
        }
        panel.Set(true, null);
        check(!panel.CloseIfHidden("RecipeNote") && panel.CloseIfHidden("Synthesis") && !panel.Open,
            "settings attach when a log appears and close on transition to synthesis");
        var context = new CraftContext();
        Preview normal = new(5, "Maple Lumber", 9, 100, 40, false);
        Preview cosmic = new(37987, "Archaeological Extraction Resin", 7200, 24100, 80, true);
        check(!context.Show(false), "idle overlay hidden");
        check(context.AnchorAddon == null, "no idle anchor");
        context.Update(normal, false);
        check(context.AnchorAddon == "RecipeNote", "standard preview follows log");
        check(context.Show(true) && context.Selection == normal && !context.Live, "standard selection");
        check(!context.Show(false), "hidden addon overrides cached recipe before next poll");
        check(!context.Show(true, autoShow: false), "respect disabled auto show");
        context.Dismissed = true;
        context.Update(normal, false);
        check(!context.Show(true), "honour dismissal");
        context.Update(cosmic, false);
        check(context.AnchorAddon == "WKSRecipeNotebook", "Cosmic preview follows notebook");
        check(context.Show(true) && context.Selection == cosmic, "Cosmic selection");
        context.Update(null, false);
        check(!context.Show(false), "hide immediately on Cosmic log close");
        check(!context.Show(false, running: true), "preparation cannot leave an idle panel behind");
        context.Update(null, true);
        check(context.AnchorAddon == "Synthesis", "live advice follows synthesis after Cosmic log closes");
        check(new AnchorBounds(20, 10, 376).Attach(1280, 900, 435, 435, 6) == (402, 10), "align with synthesis top right");
        check(new AnchorBounds(870, 600, 376).Attach(1280, 900, 435, 435, 6) == (429, 465), "use live panel height when clamping");
        check(context.Show(false) && context.Live && context.Selection == null, "synthesis takes over");
        context.Update(null, false);
        check(!context.Show(false), "closed synthesis");
        check(context.AnchorAddon == null, "release synthesis anchor");
        context.Update(normal, false);
        context.Update(null, true);
        check(context.AnchorAddon == "Synthesis", "normal synthesis replaces log anchor");
        context.Update(normal, false);
        context.Update(null, false);
        check(!context.Show(false), "hide immediately on normal log close");
        check(!context.Show(true), "no preview without a selected recipe");
        check(MissionActions.From(0, 41269, 2, 46843, 3) == default, "ignore stale duty actions");
        check(MissionActions.From(1, 41269, 2, 467, 4) == new MissionActions(2, 0), "Miracle only");
        check(MissionActions.From(1, 99, 2, 46843, 3) == new MissionActions(0, 3), "Steady only");
        check(MissionActions.From(1, 46843, 0, 41269, 0) == default, "empty charges");
        check(MissionActions.From(1, 46843, 1, 41269, 2) == new MissionActions(2, 1), "swapped slots");
        var pace = new MissionPace();
        pace.Observe(0, 0);
        pace.Observe(0, 10);
        pace.Observe(1, 400);
        check(pace.ForTier(4, 400, 980, 1080) == 2, "estimate attempts to gold from confirmed crafts");
        check(pace.ForTier(4, 400, 980, 3000) == 2, "protect attainable silver when gold is unlikely");
        check(pace.ForTier(4, 400, 0, 0) == 4, "unknown objectives preserve the batch");
        pace.Observe(2, 0);
        check(pace.ForTier(4, 0, 500, 700) == 4, "score reset clears stale estimate");
        check(MissionActions.Budget(60, 2, 25, 30, false) == 26 &&
            MissionActions.Budget(60, 1, 25, 30, false) == 60, "reserve time only for future crafts");
        var split = new MissionActions(3, 3) { MainRecipe = 42 };
        check(split.Usable(41, 5, 5, 2) == (2, 0), "no Steady on precrafts even with multiple charges");
        check(split.Usable(42, 5, 5, 2) == (2, 2) &&
            (split with { Steady = 2 }).Usable(42, 5, 5, 2, 0, 1) == (2, 1), "duty charges split once");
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
        BuffChecks.Run(check);
        var gate = new AutoGate();
        State start = new(3, 500, 0, 30, 89, Special: new(5, true, true, true));
        foreach (var move in new[] { Move.Basic, Move.Miracle, Move.CarefulObservation, Move.QuickInnovation, Move.HeartAndSoul })
        {
            gate.Start(3, 100, true);
            check(!gate.Continuous && gate.Ready(start, 101), "manual step allowed");
            gate.Sent(move, 102, start);
            check(gate.Waiting && !gate.Ready(start, 103), "no double click");
            var next = move switch
            {
                Move.Basic => start with { Step = 4 },
                Move.Miracle => start with { MiracleActive = true },
                _ => start with { Special = start.Special with { Stock = 4 }, Inn = move == Move.QuickInnovation ? 1 : 0, Heart = move == Move.HeartAndSoul }
            };
            check(!gate.Ready(next, 104) && !gate.Running && !gate.Ready(next, 105), "one click ends after one action");
        }
        var before = start with { Step = 6 };
        var buff = before with { Manip = 8 };
        var advanced = before with { Step = 7 };
        var confirmed = advanced with { Manip = 8 };
        void SendManip(bool single = false, int existing = 0, int delay = 0)
        {
            gate.Start(6, 0, single);
            gate.Sent(Move.Manipulation, 100, before with { Manip = existing }, delay);
        }
        SendManip();
        check(gate.Ready(confirmed, 8200) && !gate.Waiting, "late poll checks confirmation before timeout");
        SendManip();
        check(!gate.Ready(buff, 8000) && gate.Waiting && gate.Message.Contains("active") &&
            !gate.Ready(buff, 9000) && gate.Ready(confirmed, 9200), "buff first waits for the step without resending");
        SendManip();
        check(!gate.Ready(advanced, 7800) && gate.Waiting && gate.Message.Contains("status") &&
            gate.Ready(confirmed, 8600), "step first waits for status before using the next plan");
        SendManip();
        check(!gate.Ready(buff, 7900) && !gate.Ready(buff, 10000) &&
            !gate.Ready(buff, 10901) && !gate.Running && gate.Message.Contains("Last step at timeout"), "sync grace is bounded");
        SendManip(existing: 5);
        check(!gate.Ready(before with { Manip = 5 }, 8200) && !gate.Running &&
            gate.Message.Contains("5 turns"), "existing status alone cannot acknowledge another cast");
        SendManip();
        check(!gate.Ready(before, 8200) && !gate.Running && gate.Message.Contains("No buff"), "missing action still times out");
        SendManip();
        check(!gate.Ready(advanced, 500) && !gate.Ready(advanced, 8200) && !gate.Running &&
            gate.Message.Contains("without Manipulation"), "missing buff stops before acting on stale data");
        SendManip();
        check(!gate.Ready(confirmed with { Step = 8 }, 8200) && !gate.Running, "never skip a step");
        SendManip(single: true);
        check(!gate.Ready(confirmed, 8300) && !gate.Running && gate.Message == "", "manual confirmation never starts Auto");
        SendManip(delay: 10000);
        check(!gate.Ready(confirmed, 8200) && gate.Continuous && gate.Ready(confirmed, 10100), "keep configured delay");
        gate.Start(3, 200, true);
        gate.Sent(Move.Touch, 202);
        check(!gate.Ready(start, 10000) && !gate.Running, "manual timeout never repeats");
        gate.Start(3, 12000);
        gate.Sent(Move.Touch, 12001);
        check(gate.Ready(start with { Step = 4 }, 13000) && gate.Continuous, "Auto still continues");
    }
}
