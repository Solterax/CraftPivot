namespace CraftPivot;

internal readonly record struct Supply(uint ActionId, string Name, int Status, int Effect, int HqEffect)
{
    internal const uint Hq = 1000000;
    internal bool HighQuality => ActionId >= Hq;
    internal uint Id => ActionId % Hq;
    internal bool Matches(uint status, int param, float remaining) =>
        status == Status && remaining > 0 &&
        (param == HqEffect + 10000 || !HighQuality && param == Effect);
}

internal enum PrepAction { Wait, Food, Medicine, Start, Stop }

internal sealed class Preparation(Preview recipe, ulong character, Supply? food, Supply? medicine, bool useAuto, long now, int count)
{
    internal readonly Preview Recipe = recipe;
    internal readonly ulong Character = character;
    internal readonly Supply? Food = food, Medicine = medicine;
    internal readonly bool UseAuto = useAuto;
    internal readonly int Total = Math.Clamp(count, 1, 999);
    internal int Done { get; private set; }
    internal bool Live { get; private set; }
    internal bool Returning { get; private set; }
    internal long ResumeAt { get; private set; }
    internal bool Starting { get; private set; }
    internal bool Reopening { get; private set; }
    internal bool OpenRequested { get; set; }
    private byte[]? qualityMix;
    internal bool SameMix(ReadOnlySpan<byte> hq)
    {
        qualityMix ??= hq.ToArray();
        return hq.SequenceEqual(qualityMix);
    }

    internal void LeaveStance(long time)
    {
        Reopening = true;
        OpenRequested = false;
        ResumeAt = time + 1000;
        deadline = time + 15000;
        Message = "Leaving crafting stance to refresh buffs...";
    }

    internal void Reopened() => Reopening = false;

    internal void Enter()
    {
        Starting = false;
        Live = true;
    }

    internal bool Complete(long time)
    {
        if (!Live) return false;
        Live = false;
        Done++;
        if (Done == Total) return false;
        Returning = true;
        ResumeAt = time + 1500;
        deadline = time + 30000;
        Message = $"Completed {Done} of {Total}. Waiting for the recipe...";
        foodSent = medicineSent = false;
        return true;
    }

    internal void Ready() => Returning = false;
    internal bool Expired(long time) => time >= deadline;
    internal string Message { get; private set; } = "Checking recipe...";
    private long deadline = now + 30000;
    private bool foodSent, medicineSent;

    internal PrepAction Next(long time, bool fed, bool medicated, bool haveFood, bool haveMedicine)
    {
        if (Expired(time)) return Fail("Timed out. Check buffs and item cooldowns.");
        if (Starting || Live || Returning || Reopening || Done >= Total) return PrepAction.Wait;
        if (Food != null && !fed && !foodSent && !haveFood) return Fail("Selected food is out of stock.");
        if (Medicine != null && !medicated && !medicineSent && !haveMedicine) return Fail("Selected medicine is out of stock.");
        if (Food != null && !fed)
        {
            Message = foodSent ? "Waiting for Well Fed..." : "Waiting to use food...";
            return foodSent ? PrepAction.Wait : PrepAction.Food;
        }
        if (Medicine != null && !medicated)
        {
            Message = medicineSent ? "Waiting for Medicated..." : "Waiting to use medicine...";
            return medicineSent ? PrepAction.Wait : PrepAction.Medicine;
        }
        Message = "Waiting to start synthesis...";
        return PrepAction.Start;
    }

    private PrepAction Fail(string message)
    {
        Message = message;
        return PrepAction.Stop;
    }

    private PrepAction pendingItem;
    internal PrepAction ConfirmItem(bool fed, bool medicated)
    {
        if (pendingItem == PrepAction.Food && !fed || pendingItem == PrepAction.Medicine && !medicated)
            return PrepAction.Wait;
        var item = pendingItem;
        pendingItem = PrepAction.Wait;
        return item;
    }

    internal void Sent(PrepAction action, long time)
    {
        if (action is PrepAction.Food or PrepAction.Medicine) pendingItem = action;
        if (action == PrepAction.Food) foodSent = true;
        if (action == PrepAction.Medicine) medicineSent = true;
        if (action == PrepAction.Start) { Starting = true; Message = "Starting synthesis..."; }
        deadline = time + (Starting ? 12000 : 30000);
    }
}
