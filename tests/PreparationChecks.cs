using CraftPivot;
using static CraftPivot.PrepAction;
static class PreparationChecks
{
    internal static void Run(Action<bool, string> check)
    {
        Supply food = new(1046253, "All i Pebre HQ", 48, 694, 694);
        Supply medicine = new(1234, "Medicine NQ", 49, 100, 101);
        Preview recipe = new(37842, "Codex", 10040, 21200, 70, false);
        check(food.Id == 46253 && food.HighQuality && !medicine.HighQuality, "HQ item action ID");
        check(food.Matches(48, 10694, 30) && !food.Matches(48, 694, 30), "HQ food requires HQ buff");
        check(!food.Matches(49, 10694, 30) && !food.Matches(48, 10694, 0) && !food.Matches(48, 10695, 30), "wrong or expired buff");
        check(medicine.Matches(49, 100, 30) && medicine.Matches(49, 10101, 30), "preserve stronger HQ buff");
        var p = new Preparation(recipe, 1, food, medicine, true, 0, 2);
        check(p.SameMix([0, 2]) && p.SameMix([0, 2]) && !p.SameMix([0, 1]), "lock ingredient quality");
        check(p.Next(0, false, false, true, false) == Stop, "preflight both stocks before eating");
        check(p.Next(1, false, false, true, true) == Food, "first missing item");
        p.Sent(Food, 2);
        check(p.Next(3, false, false, false, true) == Wait, "wait for food after last item without retrying");
        check(p.Next(4, true, false, false, true) == Medicine, "use medicine after food");
        check(p.ConfirmItem(false, false) == Wait && p.ConfirmItem(true, false) == Food && p.ConfirmItem(true, false) == Wait, "count confirmed food once");
        p.Sent(Medicine, 4);
        check(p.Next(5, true, false, false, false) == Wait, "wait for medicine");
        check(p.Next(6, true, true, false, false) == Start, "both active even with empty bags");
        check(p.ConfirmItem(true, true) == Medicine && p.ConfirmItem(true, true) == Wait, "count confirmed medicine once");
        p.Sent(Start, 6);
        check(p.Next(7, true, true, false, false) == Wait, "no duplicate start");
        p.Enter();
        check(p.Live && p.Complete(8) && p.Returning && p.Done == 1, "repeat after confirmation");
        check(!p.Complete(9) && p.Done == 1, "ignore repeated terminal snapshot");
        p.Ready();
        check(p.Next(2000, true, false, false, true) == Medicine, "refresh only expired buffs");
        p.LeaveStance(2001);
        check(p.Next(3200, true, false, false, true) == Wait, "wait while reopening");
        p.Reopened();
        check(p.Next(3300, true, true, false, false) == Start, "skip active supplies");
        p.Sent(Start, 3300);
        p.Enter();
        check(!p.Complete(4000) && p.Done == 2 && p.Next(4100, true, true, true, true) == Wait, "batch stops at exact count");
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
