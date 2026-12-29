namespace CraftPivot;

// Never retry an unacknowledged request. A normal action advances the step,
// while Material Miracle must appear as an active status on the same step.
sealed class AutoGate
{
    public bool Running { get; private set; }
    public bool Single { get; private set; }
    public bool Continuous => Running && !Single;
    public bool Waiting => Running && sent != Move.None;
    public string Message { get; private set; } = "";
    private int step;
    private Move sent;
    private int stock;
    private int previousManip;
    private bool syncingManip;
    private long deadline, notBefore;

    public void Start(int current, long now, bool single = false)
    {
        notBefore = now;
        Running = true;
        Single = single;
        step = current;
        deadline = now + 10000;
        sent = Move.None;
        Message = "";
    }

    public void Stop(string reason = "")
    {
        Running = false;
        Message = reason;
    }

    // Each polling pass sets the first blocker it encounters. Keep that
    // reason on timeout so a stopped craft still explains what happened.
    public void Pause(string reason)
    {
        if (Running) Message = reason;
    }

    public void Sent(Move action, long now, int inventory = 0, int delay = 0, int manip = 0)
    {
        notBefore = now + (Single ? 0 : delay);
        stock = inventory;
        previousManip = manip;
        syncingManip = false;
        sent = action;
        Message = $"Confirming {Solver.Name(action)}";
        deadline = now + 8000;
    }

    public bool Ready(State s, long now)
    {
        if (!Running) return false;
        // The game can update the status list and synthesis window on different frames.
        // Never repeat the action or advance a step based only on an existing buff.
        if (sent == Move.Manipulation)
        {
            bool advanced = s.Step == step + 1;
            bool refreshed = s.Manip > previousManip;
            if (!advanced && s.Step != step)
            {
                Stop($"Unexpected step after Manipulation. Expected {step + 1}, saw {s.Step}.");
                return false;
            }
            if (!advanced || s.Manip == 0)
            {
                if (!syncingManip && (advanced || refreshed))
                {
                    syncingManip = true;
                    deadline = Math.Max(deadline, now + 3000);
                }
                string? wait = advanced ? $"Step {s.Step} reached. Waiting for Manipulation status." :
                    refreshed ? $"Manipulation active. Waiting for step {step + 1}." : null;
                if (now > deadline)
                {
                    string reason = advanced ? $"Step {s.Step} reached without Manipulation status." :
                        s.Manip > 0 ? $"Manipulation active ({s.Manip} turns). Step stayed at {step}." :
                        $"Manipulation not confirmed. No buff or step change at step {step}.";
                    Stop($"{(Single ? "Step" : "Auto")} timed out. {reason}");
                }
                else if (wait != null) Message = wait;
                return false;
            }
            // Both signals are present, including on the first frame after a long pause.
        }
        else if (now > deadline)
        {
            string reason = sent != Move.None ? $"{Solver.Name(sent)} not confirmed" :
                Message.Length > 0 ? Message : "No usable action";
            Stop($"{(Single ? "Step" : "Auto")} timed out. {reason}");
            return false;
        }
        if (sent != Move.None)
        {
            if (Specialist.CostsItem(sent))
            {
                if (s.Step == step && (s.Special.Stock >= stock || sent == Move.HeartAndSoul && !s.Heart ||
                    sent == Move.QuickInnovation && s.Inn == 0)) return false;
            }
            else if (sent == Move.FinalAppraisal)
            {
                if (s.Step == step && s.Appraisal == 0) return false;
            }
            else if (sent == Move.Miracle)
            {
                if (s.Step == step && !s.MiracleActive) return false;
            }
            else
            {
                if (s.Step == step) return false;
                step++;
            }
            sent = Move.None;
            if (Single) { Stop(); return false; }
            deadline = Math.Max(now, notBefore) + 10000;
        }
        if (s.Step != step) { Stop("Auto stopped. Unexpected step change."); return false; }
        if (now < notBefore)
        {
            Message = $"Action delay   {(notBefore - now + 99) / 100 / 10.0:F1}s left";
            return false;
        }
        Message = "";
        return true;
    }
}
