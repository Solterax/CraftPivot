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

    public void Sent(Move action, long now, int inventory = 0, int delay = 0)
    {
        notBefore = now + (Single ? 0 : delay);
        stock = inventory;
        sent = action;
        deadline = now + 8000;
    }

    public bool Ready(State s, long now)
    {
        if (!Running) return false;
        if (now > deadline) { Stop(Single ? "Step not confirmed. Check the craft before trying again." : "Auto stopped. No game confirmation or usable action."); return false; }
        if (sent != Move.None)
        {
            if (Specialist.CostsItem(sent))
            {
                if (s.Step == step && (s.Special.Stock >= stock || sent == Move.HeartAndSoul && !s.Heart ||
                    sent == Move.QuickInnovation && s.Inn == 0)) return false;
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
        return now >= notBefore;
    }
}
