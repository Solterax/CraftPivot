using CraftPivot;
using static CraftPivot.PrepAction;
static class PreparationChecks
{
    internal static void Run(Action<bool, string> check)
    {
        check(BatchCount.Parse("5") == 5 && BatchCount.Parse("0") == 0, "read available attempts");
        check(BatchCount.Parse("1,234") == 1234 && BatchCount.Parse("1.234") == 1234 &&
            BatchCount.Parse("1\u202f234") == 1234, "localized inventory counts");
        check(BatchCount.Parse("5/6") == null && BatchCount.Parse("-") == null && BatchCount.Parse("") == null,
            "do not combine unrelated counters");
        check(BatchCount.FromInput("12", 5) == 5 && BatchCount.FromInput("3", 5) == 3 &&
            BatchCount.FromInput("99999999999999999", 5) == 5, "typing and pasting respect available attempts");
        check(BatchCount.Clamp(5, 2) == 2 && BatchCount.Clamp(1, 0) == 0 &&
            BatchCount.Clamp(0, 5) == 1 && BatchCount.Clamp(5, null) == 1, "inventory update and zero availability");
        foreach (float scale in new[] { .8f, 1f, 1.5f, 2f })
        {
            float center = 26 + 14 * scale;
            float height = 20.8f * scale;
            float top = BatchCount.CenteredTop(center, height);
            check(Math.Abs(top + height / 2 - center) <= .5f && top == MathF.Round(top),
                "Cosmic quantity row shares Start button center to nearest pixel");
            var row = BatchCount.QuantityOnlyRow(30, 30 + 459 * scale, scale);
            check(row is { } r && Math.Abs(r.X + r.Width + 5 * scale - (30 + 459 * scale)) < .01f &&
                r.Width == 110 * scale, "Cosmic quantity row stays left of Start Crafting at game scale");
            check(BatchCount.Fits(31 * scale, 35, 92 * scale, 206 * scale, scale), "buttons fit at game scale");
        }
        for (int percent = 50; percent <= 300; percent++)
        foreach (float global in new[] { 1f, 1.5f, 2f, 3f })
        {
            float zoom = percent / 100f, rendered = zoom * global;
            float start = 80 + 206 * rendered;
            var quantities = BatchCount.QuantityOnlyRow(80 + 66 * rendered, start, rendered);
            check(quantities is { } q && q.X >= 80 + 66 * rendered &&
                Math.Abs(q.X + q.Width + 5 * rendered - start) < .01f,
                "locked Quick Synthesis leaves quantities between Trial and Start");
            var quickOnly = BatchCount.QuickOnlyRow(80, 80 + 92 * rendered, start, rendered);
            check(quickOnly is { } quick && Math.Abs(quick.X + quick.Width - start) < .01f,
                "locked Trial leaves room for Quick Synthesis and quantities");
            float trialX = 44, quickX = MathF.Round(trialX + 61 * rendered);
            float startX = MathF.Round(trialX + 175 * rendered);
            float measured = BatchCount.RowScale(startX - trialX, 175, 1, zoom);
            check(BatchCount.Fits(trialX, 35, quickX, startX, measured) &&
                Math.Abs(measured - rendered) * 35 < .2f, "scaled trial boundary and visible controls");
            check(BatchCount.RowScale(0, 0, rendered, zoom) == rendered, "Cosmic uses screen transform");
        }
        check(BatchCount.RowScale(305, 175, 1, 1) is > 1.74f and < 1.75f &&
            BatchCount.Fits(44, 35, 150, 349, BatchCount.RowScale(305, 175, 1, 1)), "large log screenshot");
        check(BatchCount.RowScale(0, 0, 0, 1.25f) == 1.25f, "fallback for missing transform");
        check(BatchCount.QuantityOnlyRow(0, 206, 1) == (91f, 110f),
            "new crafter with both optional buttons hidden");
        check(BatchCount.QuickOnlyRow(0, 20, 206, 1) == null &&
            BatchCount.QuickOnlyRow(100, 110, 206, 1) == null,
            "avoid clipping a visible Quick Synthesis button");
        check(BatchCount.QuantityOnlyRow(30, 40, 1) == null && BatchCount.QuantityOnlyRow(30, 489, 0) == null,
            "skip a Cosmic row until the start button has valid coordinates");
        check(!BatchCount.Fits(31, 35, 92, 130, 1) && !BatchCount.Fits(0, 0, 0, 0, 0), "invalid layout falls back");
        var extraction = new ExtractionPass();
        int[] slots = [2, 3, 4, 6, 7, 8, 9, 10, 11, 12];
        for (int n = 0; n < slots.Length; n++)
        {
            long start = 10000L * n;
            uint id = (uint)(100 + Math.Min(slots[n], 11)); // identical rings
            extraction.Select(slots[n], id, start);
            check(extraction.Slot == slots[n] && extraction.Attempts == 1, "fresh equipped slot each extraction");
            check(extraction.Observe(id, 10000, false, start + 350) == ExtractionStep.Wait, "wait for dialog or reset");
            if (n % 2 == 1)
            {
                check(extraction.Observe(id, 10000, true, start + 400) == ExtractionStep.Confirm, "confirm current piece");
                extraction.Confirmed();
                check(extraction.Observe(id, 10000, false, start + 5000) == ExtractionStep.Wait, "never repeat after confirmation");
            }
            check(extraction.Observe(id, 100, false, start + 5500) == ExtractionStep.Complete &&
                extraction.Completed == n + 1, "detect equipped reset with or without a visible dialog");
            check(extraction.Observe(id, 100, false, start + 5600) == ExtractionStep.Wait &&
                extraction.Completed == n + 1, "count each extraction only once");
        }
        var missed = new ExtractionPass();
        missed.Select(2, 102, 0);
        check(missed.Observe(0, 0, false, 500) == ExtractionStep.Wait &&
            missed.Observe(103, 100, false, 600) == ExtractionStep.Changed, "never count a missing or swapped item");
        check(missed.Observe(102, 10000, false, 4000) == ExtractionStep.Retry, "retry ignored selection after four seconds");
        missed.Select(2, 102, 4000);
        check(missed.Observe(102, 10000, false, 8000) == ExtractionStep.Retry, "second retry permitted");
        missed.Select(2, 102, 8000);
        check(missed.Observe(102, 10000, false, 12000) == ExtractionStep.Wait, "bounded retry count");
        var dismissed = new ExtractionPass();
        dismissed.Select(3, 103, 0);
        check(dismissed.Observe(103, 10000, true, 400) == ExtractionStep.Confirm &&
            dismissed.Observe(103, 10000, false, 4600) == ExtractionStep.Wait, "do not reselect after a dismissed dialog");
        var disabled = default(GearPolicy);
        var self = new GearPolicy(true, true, false, 30);
        var npc = self with { Npc = true };
        check(disabled.Check(0, true) == GearAction.Stop && disabled.Check(1, true) == GearAction.Ready,
            "broken gear blocks even without automation");
        check(self.Check(8999, true) == GearAction.SelfRepair && self.Check(0, false) == GearAction.SelfRepair,
            "repair before extraction including broken gear");
        check(self.Check(9000, false) == GearAction.Ready && self.Check(9000, true) == GearAction.Extract,
            "exact threshold is acceptable, full spiritbond triggers extraction");
        check(npc.Check(8999, false) == GearAction.Mender && npc.Check(0, true) == GearAction.Mender,
            "NPC route only when selected");
        check((self with { Minimum = 100 }).Check(30000, false) == GearAction.Ready &&
            (self with { Minimum = 0 }).Check(0, false) == GearAction.SelfRepair, "clamp saved minimum");
        check(GearPolicy.MissingMatter([(7, "hat"), (8, "tool")], [(8, 1)]) == "hat" &&
            GearPolicy.MissingMatter([(7, "hat"), (8, "tool")], [(8, 2)]) == null &&
            GearPolicy.MissingMatter([(8, "tool")], [(7, 10)]) == "tool", "reserve dark matter by grade");
        check(GearPolicy.Nearby(60) && !GearPolicy.Nearby(61) && !GearPolicy.Nearby(float.NaN), "reject distant or missing menders");
        Supply food = new(1046253, "All i Pebre HQ", 48, 694, 694);
        Supply medicine = new(1234, "Medicine NQ", 49, 100, 101);
        Preview recipe = new(37842, "Codex", 10040, 21200, 70, false);
        check(food.Id == 46253 && food.HighQuality && !medicine.HighQuality, "HQ item action ID");
        check(food.Matches(48, 10694, 30) && !food.Matches(48, 694, 30), "HQ food requires HQ buff");
        check(!food.Matches(49, 10694, 30) && !food.Matches(48, 10694, 0) && !food.Matches(48, 10695, 30), "wrong or expired buff");
        check(medicine.Matches(49, 100, 30) && medicine.Matches(49, 10101, 30), "preserve stronger HQ buff");
        check(JobChange.Eligible(14, 14, true, false) && !JobChange.Eligible(14, 13, true, false) &&
              !JobChange.Eligible(14, 14, false, false) && !JobChange.Eligible(14, 14, true, true) &&
              !JobChange.Eligible(16, 16, true, false), "only valid matching crafting gearsets with a tool");
        var cosmic = recipe with { Cosmic = true };
        var handIn = new Preparation(cosmic, 1, null, null, true, 0, 2) { MissionId = 123 };
        check(!handIn.MissionLost(123) && handIn.MissionLost(0), "Cosmic batch requires its original mission");
        handIn.Sent(Start, 10);
        handIn.Enter();
        check(!handIn.RequiresLog && handIn.CheckRecipe(null, true, 30) == RecipeCheck.Continue, "log can hide during synthesis");
        check(handIn.Complete(100) && handIn.Done == 1, "one of two Cosmic crafts confirmed");
        check(handIn.MissionLost(0) && handIn.MissionLost(124), "hand-in or replacement mission cancels second craft");
        check(handIn.CheckRecipe(null, true, 3200) == RecipeCheck.Continue &&
            handIn.CheckRecipe(null, false, 3240) == RecipeCheck.Wait,
            "final animation longer than the repeat delay does not lose the batch");
        check(handIn.CheckRecipe(null, false, 4500) == RecipeCheck.Wait &&
            handIn.CheckRecipe(cosmic, false, 4540) == RecipeCheck.Continue && handIn.RequiresLog,
            "delayed Cosmic notebook restores the original recipe");
        check(handIn.CheckRecipe(null, false, 4580) == RecipeCheck.Wait &&
            handIn.CheckRecipe(cosmic, false, 4620) == RecipeCheck.Continue, "one unreadable selection during refresh");
        check(handIn.CheckRecipe(recipe, false, 4660) == RecipeCheck.Changed &&
            handIn.CheckRecipe(cosmic with { Id = 123 }, false, 4700) == RecipeCheck.Changed,
            "same id in another log or another recipe stops repeats");
        handIn.Ready();
        handIn.LeaveStance(5000);
        check(handIn.CheckRecipe(null, false, 6100) == RecipeCheck.Continue && handIn.MissionLost(0),
            "intentional buff refresh tolerates a hidden log but never a handed-in mission");
        handIn.Reopened(6300);
        check(handIn.CheckRecipe(cosmic, false, 6400) == RecipeCheck.Continue && !handIn.MissionLost(123) &&
            handIn.Next(6400, true, true, false, false) == Start, "same active mission can continue");
        handIn.Sent(Start, 6500);
        check(!handIn.RequiresLog && handIn.CheckRecipe(null, false, 6501) == RecipeCheck.Continue, "expected log closure on second start");
        var overrides = BatchOptions.Parse("""{"MaxMaterialMiracle":1,"MaxStellarSteadyHand":0,"ProgressOnly":true,"FoodId":0,"MedicineId":1234,"MedicineHq":false,"UseAuto":true}""")!;
        check(overrides.MaxMaterialMiracle == 1 &&
            overrides.MaxStellarSteadyHand == 0 && overrides.ProgressOnly == true && overrides.UseAuto == true,
            "ICE per-craft limits");
        check(BatchOptions.Parse("""{"MaxMaterialMiracle":1,"MinStepsBeforeMiracle":5}""") ==
            BatchOptions.Parse("""{"MaxMaterialMiracle":1}"""), "legacy delay has no effect on the batch");
        var defaults = BatchOptions.Parse("""{"ProgressOnly":null,"MaxMaterialMiracle":null}""")!;
        check(defaults.ProgressOnly == null && defaults.MaxMaterialMiracle == null && defaults.MaxStellarSteadyHand == null &&
            BatchOptions.Parse("""{"progressOnly":false}""")?.ProgressOnly == false, "omit, inherit and explicit false");
        foreach (var invalid in new[] { "", "null", "[]", "{", """{"UseAuto":1}""", """{"FoodId":1000001}""",
            """{"MaxStellarSteadyHand":-1}""", """{"MaxMaterialMiracle":6}""", """{"MaxMaterialMiracle":-1}""",
            """{"ProgressOnly":true,"ProgressOnly":false}""", """{"Unknown":true}""" })
            check(BatchOptions.Parse(invalid) == null, "reject malformed batch options");
        check(BatchOptions.Item(true, food.ActionId, overrides.FoodId, true) == null &&
            BatchOptions.Item(false, 0, overrides.MedicineId, overrides.MedicineHq) == medicine.ActionId &&
            BatchOptions.Item(true, food.ActionId, null, null) == food.ActionId &&
            BatchOptions.Item(true, food.ActionId, null, false) == food.Id &&
            BatchOptions.Item(false, food.ActionId, null, true) == null &&
            BatchOptions.Item(false, 0, food.Id, true) == food.ActionId, "independent consumables and HQ flags");
        var ice = new Preparation(recipe, 1, null, medicine, true, 0, 2) { Options = overrides };
        check(ice.Next(1, false, false, false, true) == Medicine, "medicine without food");
        ice.Enter();
        check(ice.Complete(50) && ice.Options == overrides && ice.Options.MaxMaterialMiracle == 1,
            "per-craft Miracle cap survives repeat");
        check(Preparation.RequiredHq(3, 0, 0, 0, 7) == 3, "HQ only fills all three slots");
        check(Preparation.RequiredHq(5, 2, 0, 2, 4) == 3, "preserve selected NQ and use HQ shortfall");
        check(Preparation.RequiredHq(5, 1, 1, 2, 4) == 3, "account for existing HQ and unused NQ");
        check(Preparation.RequiredHq(5, 2, 3, 2, 4) == -1, "leave complete ingredient alone");
        check(Preparation.RequiredHq(5, 2, 0, 2, 2) == -1, "insufficient total inventory");
        check(Preparation.RequiredHq(5, 2, 0, 5, 5) == 0, "do not substitute HQ with sufficient NQ");
        check(Preparation.RequiredHq(3, 0, 0, 5, 0) == 0, "blank row defaults to available NQ");
        check(Preparation.RequiredHq(3, 0, 1, 5, 1) == 1, "preserve manual HQ and fill remainder NQ");
        var mix = new Preparation(recipe, 1, null, null, true, 0, 3);
        check(mix.SameMix([0, 1]) && mix.PlanIngredients([2, 1], [true, false]), "NQ depleted on repeat");
        check(!mix.PlanIngredients([2, 2], [true, false]) && !mix.PlanIngredients([1, 1], [true, false]),
            "preserve manually selected rows and reject unexpected mix change");
        check(mix.RequestIngredient(0, 1, 0) && !mix.RequestIngredient(0, 1, 1000) &&
            !mix.IngredientTimedOut(4999) && mix.IngredientTimedOut(5000), "never repeat unconfirmed increments");
        check(mix.RequestIngredient(0, 2, 1100) && !mix.RequestIngredient(1, 0, 1110) &&
            mix.RequestIngredient(1, 0, 1200), "throttle and advance ingredient callbacks");
        check(!mix.SameMix([3, 1]) && mix.SameMix([2, 1]) && mix.RequestIngredient(0, 1, 2000),
            "verify actual mix before start and allow next craft");
        var retry = new Preparation(recipe, 1, null, null, true, 0, 3);
        retry.Enter();
        retry.Complete(100);
        retry.Ready();
        check(retry.BlockedStart(1600, "missing", null) == Wait &&
            retry.BlockedStart(6599, "disabled", null) == Wait && retry.Done == 1 && retry.Total == 3,
            "redraw keeps batch count and shares a single five-second window");
        check(retry.Next(6599, true, true, true, true) == Start, "enabled button resumes immediately");
        retry.Sent(Start, 6599);
        check(retry.Next(6600, true, true, true, true) == Wait, "never send start twice");
        retry.Enter();
        retry.Complete(7000);
        retry.Ready();
        check(retry.BlockedStart(8500, "missing", null) == Wait &&
            retry.BlockedStart(13500, "disabled", null) == Stop && retry.Message.Contains("disabled") &&
            retry.Done == 2, "fresh timeout on next craft with latest cause");
        var depleted = new Preparation(cosmic, 1, null, null, true, 0, 2);
        check(depleted.BlockedStart(100, "disabled", "Missing crystal") == Stop &&
            depleted.Message == "Missing crystal", "confirmed material shortage bypasses wait");
        var missing = new Preparation(recipe, 1, null, null, true, 0, 2);
        missing.Enter();
        missing.Complete(100);
        check(missing.CheckRecipe(null, false, 3000) == RecipeCheck.Wait &&
            missing.CheckRecipe(null, false, 8000) == RecipeCheck.Missing, "missing notebook wait is bounded");
        missing.Ready();
        check(missing.CheckRecipe(recipe, false, 8100) == RecipeCheck.Continue &&
            missing.CheckRecipe(null, false, 8200) == RecipeCheck.Wait &&
            missing.CheckRecipe(null, false, 9200) == RecipeCheck.Missing, "persistent selection loss still stops repeats");
        check(!new Preparation(recipe, 1, null, null, true, 0, 2).MissionLost(0), "normal recipes do not need a mission");
        var maintaining = new Preparation(recipe, 1, food, medicine, true, 0, 3) { Gear = npc };
        maintaining.LeaveStance(100);
        maintaining.Maintaining(200, "Repairing");
        check(maintaining.Next(300, true, true, true, true) == Wait, "maintenance blocks start");
        maintaining.Reopened(4000);
        check(maintaining.Next(5000, false, true, true, true) == Food, "check supplies again after repair");
        maintaining.Sent(Start, 6000);
        maintaining.Enter();
        maintaining.Complete(8000);
        maintaining.Ready();
        check(maintaining.Gear.Check(100, false) == GearAction.Mender && maintaining.Done == 1, "batch retains repair policy");
        var switching = new Preparation(recipe, 1, food, medicine, true, 0, 3);
        var job = new JobChange(14, "alchemist", 3);
        switching.ChangeJob(job);
        check(!job.Sent && switching.Next(10, false, false, true, true) == Wait, "job switch precedes supplies");
        switching.LeaveStance(20);
        job.Requested(1100);
        check(job.Sent && !job.Confirmed(14, 1101) && !job.Confirmed(13, 2300) && job.Confirmed(14, 2300),
            "wait for actual job and equipment refresh");
        switching.JobReady(2300, true);
        check(switching.Reopening && switching.Next(2400, true, true, true, true) == Wait,
            "do not synthesize until the log reopens");
        switching.Reopened(2450);
        check(switching.Next(2500, false, false, true, true) == Food && switching.Total == 3 && switching.UseAuto,
            "resume the same batch and supply settings");
        var p = new Preparation(recipe, 1, food, medicine, true, 0, 2);
        var preview = new Preparation(recipe, 1, null, null, false, 0, 1) { TrialPreviewJob = 14 };
        preview.ChangeJob(new(14, "alchemist", 3));
        preview.JobReady(900, false);
        check(preview.PreviewOnly && preview.RequestTrial(1000) && preview.Next(1100, true, true, true, true) == Wait,
            "first trial click opens settings only after job change");
        var resume = new Preparation(recipe, 1, food, medicine, true, 0, 2, new(1250, true));
        resume.TrialDialogSeen = true;
        resume.RefreshTrialAfterSupplies();
        check(!resume.MissingDialogMeansCancelled && resume.Next(1, false, false, true, true) == Food, "trial closes intentionally for food");
        resume.Sent(Food, 2);
        resume.ConfirmItem(true, false, 100);
        check(resume.Next(1000, true, false, true, true) == Medicine, "trial uses medicine after food");
        resume.Sent(Medicine, 1001);
        resume.ConfirmItem(true, true, 1100);
        check(resume.Next(2000, true, true, true, true) == Start && resume.RequestTrial(2000) && !resume.MissingDialogMeansCancelled,
            "wait for trial settings after both buffs instead of cancelling");
        check(!resume.RequestTrial(2100) && resume.RequestTrial(3800) && resume.RequestTrial(5600) &&
            !resume.RequestTrial(7400), "retry only opening settings with bounded delay");
        resume.TrialDialogSeen = true;
        check(resume.MissingDialogMeansCancelled && !resume.RequestTrial(9000), "closing a visible trial dialog cancels");
        resume.Sent(Start, 9001);
        check(resume.Next(9100, true, true, true, true) == Wait && resume.Trial == new TrialSettings(1250, true),
            "submit saved settings once");
        var trial = new Preparation(recipe, 1, food, medicine, true, 0, 2, new(1250, true));
        check(p.MatchesMode(false) && !p.MatchesMode(true) && trial.MatchesMode(true) && !trial.MatchesMode(false),
            "real and trial starts must match the observed synthesis mode");
        check(trial.Next(1, false, false, true, true) == Food && trial.Next(2, true, false, true, true) == Medicine,
            "trial honors food and medicine");
        trial.RequestedTrialDialog = trial.TrialDialogSeen = true;
        trial.Sent(Start, 3);
        trial.Enter();
        check(trial.UseAuto && trial.Complete(100) && !trial.RequestedTrialDialog && !trial.TrialDialogSeen &&
              trial.Trial == new TrialSettings(1250, true), "retain trial settings across repeats");
        trial.Ready();
        check(trial.Next(2000, true, true, false, false) == Start, "trial reuses active supplies");
        trial.Sent(Start, 2001);
        trial.Enter();
        check(!trial.Complete(3000) && trial.Done == 2, "stop after requested trial count");
        check(p.SameMix([0, 2]) && p.SameMix([0, 2]) && !p.SameMix([0, 1]), "lock ingredient quality");
        check(p.Next(0, false, false, true, false) == Stop, "preflight both stocks before eating");
        check(p.Next(1, false, false, true, true) == Food, "first missing item");
        p.Sent(Food, 2);
        check(p.Next(3, false, false, false, true) == Wait, "wait for food after last item without retrying");
        check(p.ConfirmItem(false, false, 3) == Wait && p.ConfirmItem(true, false, 4) == Food && p.ConfirmItem(true, false, 5) == Wait, "count confirmed food once");
        check(p.Next(5, true, false, false, true) == Wait, "food animation in progress");
        check(p.Next(904, true, false, false, true) == Medicine, "use medicine after food");
        p.Sent(Medicine, 904);
        check(p.Next(905, true, false, false, false) == Wait, "wait for medicine");
        check(p.ConfirmItem(true, true, 950) == Medicine && p.ConfirmItem(true, true, 960) == Wait, "count confirmed medicine once");
        check(p.Next(970, true, true, false, false) == Wait, "do not click with stale recipe UI");
        check(p.Next(1850, true, true, false, false) == Start, "both active even with empty bags");
        p.Sent(Start, 1850);
        check(p.Next(1860, true, true, false, false) == Wait, "no duplicate start");
        p.Enter();
        check(p.Live && p.Complete(1900) && p.Returning && p.Done == 1, "repeat after confirmation");
        check(!p.Complete(1910) && p.Done == 1, "ignore repeated terminal snapshot");
        p.Ready();
        check(p.Next(2000, true, false, false, true) == Medicine, "refresh only expired buffs");
        p.LeaveStance(2001);
        check(p.Next(3200, true, false, false, true) == Wait, "wait while reopening");
        p.Reopened(3250);
        check(p.Next(3300, true, true, false, false) == Start, "skip active supplies");
        p.Sent(Start, 3300);
        p.Enter();
        check(!p.Complete(4000) && p.Done == 2 && p.Next(4100, true, true, true, true) == Wait, "batch stops at exact count");
        foreach (bool isTrial in new[] { false, true })
        foreach (bool fed in new[] { false, true })
        foreach (bool medicated in new[] { false, true })
        {
            var repeat = new Preparation(recipe, 1, food, medicine, true, 0, 2, isTrial ? new TrialSettings(75, true) : null);
            repeat.Sent(Start, 10);
            repeat.Enter();
            check(!repeat.NeedsRefresh(fed, medicated) && repeat.Next(100, fed, medicated, true, true) == Wait,
                "never use items during synthesis");
            check(repeat.Complete(200) && repeat.Next(300, fed, medicated, true, true) == Wait,
                "wait for the previous synthesis to close");
            repeat.Ready();
            check(repeat.NeedsRefresh(fed, medicated) == (!fed || !medicated), "refresh only missing batch buffs");
            if (!fed || !medicated)
            {
                check(repeat.Next(1800, fed, medicated, fed, medicated) == Stop, "stop if an expired supply is missing");
                repeat.LeaveStance(1900);
                check(repeat.Next(2500, fed, medicated, true, true) == Wait, "no use during stance change");
                repeat.Reopened(3000);
            }
            if (!fed)
            {
                check(repeat.Next(3100, false, medicated, true, true) == Food, "reapply expired food first");
                repeat.Sent(Food, 3100);
                check(repeat.ConfirmItem(true, medicated, 3200) == Food, "confirm batch food");
            }
            if (!medicated)
            {
                check(repeat.Next(4200, true, false, false, true) == Medicine, "reapply only expired medicine");
                repeat.WaitForCooldown(Medicine, 60, 4200);
                check(!repeat.Expired(50000) && repeat.Expired(80000), "wait through cooldown with a bounded deadline");
                repeat.Sent(Medicine, 64200);
                check(repeat.Next(64300, true, false, false, true) == Wait &&
                    repeat.ConfirmItem(true, true, 64400) == Medicine, "never start before medicine is confirmed");
            }
            long ready = medicated ? 4500 : 65400;
            check(repeat.Next(ready, true, true, false, false) == Start && repeat.Done == 1 && repeat.UseAuto,
                "both buffs confirmed and original batch preserved");
            repeat.Sent(Start, ready);
            repeat.Enter();
            check(!repeat.Complete(ready + 500) && !repeat.NeedsRefresh(false, false), "no refresh after last craft");
        }
        var potionOnly = new Preparation(recipe, 1, food, medicine, true, 0, 3);
        check(potionOnly.Next(0, true, false, false, true) == Medicine, "already fed at click");
        potionOnly.Sent(Medicine, 0);
        check(potionOnly.Refreshing(200) && potionOnly.ConfirmItem(true, false, 200) == Wait, "allow missing log during potion use");
        check(potionOnly.ConfirmItem(true, true, 500) == Medicine, "accept buff before log is ready");
        check(potionOnly.Refreshing(2500) && !potionOnly.Refreshing(6500), "bounded grace for disabled synthesis button");
        check(potionOnly.Next(2600, true, true, false, false) == Start && potionOnly.Total == 3, "one click after potion preserves batch");
        var manual = new Preparation(recipe, 1, null, null, false, 0, 1);
        check(!manual.UseAuto && manual.Next(100, false, false, false, false) == Start, "start without consumables or auto");
        check(manual.Next(30000, false, false, false, false) == Stop, "start timeout");
        var batch = new Preparation(recipe, 1, food, medicine, true, 0, 100);
        for (int i = 1; i <= 100; i++)
        {
            long now = i * 2000;
            check(batch.Next(now, true, true, false, false) == Start, "start once per synthesis");
            batch.Sent(Start, now);
            batch.Enter();
            check(batch.Complete(now + 100) == (i < 100) && batch.Done == i, "exact batch progress");
            batch.Ready();
        }
    }
}
