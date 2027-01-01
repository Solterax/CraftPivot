namespace CraftPivot;

internal enum CraftLevel { Debug, Information, Warning, Error }

// Never retry an unacknowledged request. A normal action advances the step,
// while Material Miracle must appear as an active status on the same step.
sealed class AutoGate
{
    internal Action<string, bool, CraftLevel>? Trace;
    public bool Running { get; private set; }
    public bool Single { get; private set; }
    public bool Continuous => Running && !Single;
    public bool Waiting => Running && sent != Move.None;
    public string Message { get; private set; } = "";
    private int step;
    private Move sent;
    private int stock;
    private int previousEffect;
    private bool syncing, warned;
    private long deadline, notBefore, sentAt;

    private Move unavailable;
    private long unavailableSince;
    internal ulong Excluded { get; private set; }

    internal void ResetAvailability()
    {
        unavailable = Move.None;
        Excluded = 0;
    }

    // Only continuous Auto may substitute a move. An accepted request remains
    // under Confirm's control, even if the client now reports it unavailable.
    internal bool Reject(Move move, long now, string reason, bool explicitFailure = false)
    {
        if (!Running || Waiting) return false;
        Pause(reason);
        if (!Continuous) return false;
        if (unavailable != move)
        {
            unavailable = move;
            unavailableSince = now;
        }
        if (!explicitFailure && now - unavailableSince < 1500) return false;
        ulong bit = 1UL << (int)move;
        if ((Excluded & bit) != 0) return false;
        Excluded |= bit;
        unavailable = Move.None;
        // A failed send can coincide with a delayed client state update.
        if (explicitFailure) notBefore = Math.Max(notBefore, now + 1500);
        Trace?.Invoke($"{reason}. Replanning step {step} without {Solver.Name(move)}.", false, CraftLevel.Warning);
        return true;
    }

    public void Start(int current, long now, bool single = false)
    {
        ResetAvailability();
        notBefore = now;
        Trace?.Invoke($"{(single ? "Manual step" : "Auto")} started at step {current}", false, CraftLevel.Information);
        Running = true;
        Single = single;
        step = current;
        deadline = now + 10000;
        sent = Move.None;
        Message = "";
    }

    public void Stop(string reason = "", CraftLevel level = CraftLevel.Error)
    {
        if (Running)
            Trace?.Invoke(reason.Length == 0 ? (Single ? "Manual step ended" : "Auto stopped") : reason, reason.Length > 0,
                reason.Length > 0 ? level : CraftLevel.Information);
        Running = false;
        Message = reason;
    }

    // Each polling pass sets the first blocker it encounters. Keep that
    // reason on timeout so a stopped craft still explains what happened.
    public void Pause(string reason)
    {
        if (Running) Message = reason;
    }

    // Negative means the action has no guaranteed status to confirm.
    private static int Effect(Move action, in State s, Move waste) => action switch
    {
        Move.Innovation or Move.QuickInnovation => s.Inn,
        Move.Strides => s.GS,
        Move.Veneration => s.Ven,
        Move.Waste or Move.WasteII => waste == action ? s.Waste : 0,
        Move.Muscle => s.MM,
        Move.Manipulation => s.Manip,
        Move.Perfection => s.Free ? 1 : 0,
        Move.Steady => s.Steady,
        Move.Miracle => s.MiracleActive ? 1 : 0,
        Move.FinalAppraisal => s.Appraisal,
        Move.HeartAndSoul => s.Heart ? 1 : 0,
        _ => -1
    };

    public void Sent(Move action, long now, State before = default, int delay = 0, Move waste = Move.None)
    {
        ResetAvailability();
        notBefore = now + (Single ? 0 : delay);
        stock = before.Special.Stock;
        previousEffect = Effect(action, before, waste);
        syncing = warned = false;
        sentAt = now;
        sent = action;
        Message = $"Confirming {Solver.Name(action)}";
        deadline = now + 8000;
    }

    private bool Confirm(in State s, long now, Move waste)
    {
        bool paid = Specialist.CostsItem(sent);
        bool advances = !paid && sent is not (Move.FinalAppraisal or Move.Miracle);
        int expected = advances ? step + 1 : step;
        if (s.Step != expected && s.Step != step)
        {
            Stop($"Unexpected step after {Solver.Name(sent)}. Expected {expected}, saw {s.Step}.", CraftLevel.Warning);
            return false;
        }

        int effect = Effect(sent, s, waste);
        bool status = effect < 0 || effect > previousEffect;
        bool stepReady = s.Step == expected;
        bool spent = !paid || s.Special.Stock < stock;
        // A slow frame can deliver the full confirmation after the original deadline.
        if (stepReady && status && spent)
        {
            Trace?.Invoke($"Confirmed {Solver.Name(sent)} at step {s.Step} after {now - sentAt}ms", false, CraftLevel.Debug);
            step = expected;
            return true;
        }

        // At most one grace period for split step, buff and inventory updates.
        bool partial = advances && stepReady || paid && spent || effect > previousEffect;
        if (!syncing && partial)
        {
            Trace?.Invoke($"Partial confirmation for {Solver.Name(sent)} | step {s.Step} expected {expected} " +
                $"effect {previousEffect} to {effect} stock {stock} to {s.Special.Stock}", false, CraftLevel.Debug);
            syncing = true;
            deadline = Math.Max(deadline, now + 3000);
        }
        if (!warned && now - sentAt >= 3000 && now <= deadline)
        {
            warned = true;
            Trace?.Invoke($"Still waiting for {Solver.Name(sent)} after {now - sentAt}ms. Step {s.Step}, expected {expected}.",
                false, CraftLevel.Warning);
        }
        if (!partial && now <= deadline) return false;

        string name = Solver.Name(sent);
        if (now > deadline)
        {
            string reason = !stepReady && effect > 0 ? $"{name} active ({effect} turns). Last step at timeout was {step}." :
                !stepReady && effect == 0 ? $"{name} not confirmed. No buff or step change at step {step}." :
                !status && effect > 0 ? $"{name} did not refresh at step {s.Step}." :
                !status && advances ? $"Step {s.Step} reached without {name} status." :
                !status ? $"{name} status missing at step {s.Step}." :
                !spent ? $"{name} delineation use not confirmed." :
                $"{name} not confirmed. Last step at timeout was {step}.";
            Stop($"{(Single ? "Step" : "Auto")} timed out. {reason}");
        }
        else if (!stepReady) Message = $"{name} active. Waiting for step {expected}.";
        else if (!status) Message = $"Step {s.Step}. Waiting for {name} status.";
        else Message = $"Waiting for {name} delineation use.";
        return false;
    }

    public bool Ready(State s, long now, Move waste = Move.None)
    {
        if (!Running) return false;
        if (sent != Move.None)
        {
            if (!Confirm(s, now, waste)) return false;
            sent = Move.None;
            if (Single) { Stop(); return false; }
            deadline = Math.Max(now, notBefore) + 10000;
        }
        else if (now > deadline)
        {
            string reason = Message.Length > 0 ? Message : "No usable action";
            Stop($"{(Single ? "Step" : "Auto")} timed out. {reason}");
            return false;
        }
        if (s.Step != step) { Stop("Auto stopped. Unexpected step change.", CraftLevel.Warning); return false; }
        if (now < notBefore)
        {
            Message = $"Action delay   {(notBefore - now + 99) / 100 / 10.0:F1}s left";
            return false;
        }
        Message = "";
        return true;
    }
}
