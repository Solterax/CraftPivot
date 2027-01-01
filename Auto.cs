using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace CraftPivot;

public sealed unsafe partial class Plugin
{
    private readonly AutoGate auto = new();
    private Move wasteEffect;
    private int requiredQuality;
    private readonly Dictionary<(uint, Move), uint> jobActions = new();

    private uint FindAction(uint job, Move move)
    {
        if (jobActions.TryGetValue((job, move), out var cached)) return cached;
        uint id = Solver.ActionId(move);
        if (id == 0 || move is Move.Steady or Move.Miracle || job == 8) return id;
        if (id >= 100000)
        {
            var sheet = data.GetExcelSheet<CraftAction>();
            var name = sheet.GetRow(id).Name.ToString();
            id = sheet.FirstOrDefault(x => x.ClassJobCategory.RowId == job + 1 && x.Name.ToString() == name).RowId;
        }
        else
        {
            var sheet = data.GetExcelSheet<Lumina.Excel.Sheets.Action>();
            var name = sheet.GetRow(id).Name.ToString();
            id = sheet.FirstOrDefault(x => x.ClassJob.RowId == job && x.Name.ToString() == name).RowId;
        }
        return jobActions[(job, move)] = id;
    }

    private void UseNextStep(long now)
    {
        if (auto.Running || snapshot is not { } craft || pending is not { IsCompletedSuccessfully: true, Result: not null }) return;
        auto.Start(craft.S.Step, now, true);
        try
        {
            TryAuto(now);
            // Never queue a manual click for a future state or a different recommendation.
            if (auto.Running && !auto.Waiting) auto.Stop(auto.Message.Length == 0 ? "Action not ready. Try again." : $"Step not sent. {auto.Message}");
        }
        catch (Exception e)
        {
            auto.Stop("Step unavailable. Check the craft.");
            log.Error(e, "Executing one craft action");
        }
    }

    private string SolverWait(long now)
    {
        if (pending == null) return "Waiting for stable craft data";
        if (measurement is not { } m) return "Solving next action";
        long ms = Math.Max(0, now - m.Started);
        return ms < 500 ? m.Stage : $"{m.Stage}   {ms / 1000d:F1}s";
    }

    private void Unavailable(Move move, long now, string reason, bool rejected = false)
    {
        if (snapshot is not { } x || pending is not { IsCompletedSuccessfully: true, Result: { } prior }) return;
        if (!auto.Reject(move, now, reason, rejected)) return;
        var excluded = auto.Excluded;
        bool relax = prior.FinishStall && config.EndCraftIfStalled;
        int minimum = x.R.Target == 0 || relax ? 0 : requiredQuality;
        var token = cancel!.Token;
        var measure = measurement = new Measurement { Stage = $"Replanning without {Solver.Name(move)}" };
        auto.Pause(measure.Stage);
        StopForecast();
        pending = Task.Run(() =>
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            long before = GC.GetAllocatedBytesForCurrentThread();
            var alternative = Solver.Alternative(x.R, x.S, excluded, minimum, token);
            measure.Us = (long)System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            measure.Bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            return relax && alternative != null ? alternative with { FinishStall = true } : alternative;
        }, token);
    }

    private void TryAuto(long now)
    {
        if (!auto.Running) return;
        if (snapshot is not { } x) { auto.Stop(context.Live ? "Auto stopped. Craft data unavailable." : ""); return; }
        if (diagnostics.SampleDue(now))
        {
            var manager = ActionManager.Instance();
            if (manager != null)
                diagnostics.Record(Environment.TickCount64, $"Poll step {x.S.Step} | {auto.Message} | " +
                    $"Lock {manager->AnimationLock:F2}s Queued {manager->ActionQueued} " +
                    $"Executing {conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.ExecutingCraftingAction]}");
        }
        if (!auto.Ready(x.S, now, wasteEffect)) return;
        if (pending == null || !pending.IsCompleted) { auto.Pause(SolverWait(now)); return; }
        if (!pending.IsCompletedSuccessfully || pending.Result is not { } plan)
        {
            if (auto.Excluded != 0 && pending.IsCompletedSuccessfully)
            {
                auto.Stop("Auto stopped. No safe route around unavailable actions.", CraftLevel.Warning);
                Stop(); // Rebuild normal advice for manual play or a new Auto attempt.
                return;
            }
            auto.Stop(pending.IsFaulted ? "Auto stopped. Solver error." : "Auto stopped. No reliable finish found.",
                pending.IsFaulted ? CraftLevel.Error : CraftLevel.Warning);
            return;
        }
        var am = ActionManager.Instance();
        var player = objects.LocalPlayer;
        if (player == null || am == null) { auto.Pause("Waiting for player data"); return; }
        if (am->AnimationLock > 0) { auto.Pause($"Animation lock   {am->AnimationLock:F1}s"); return; }
        if (am->ActionQueued) { auto.Pause("Game has an action queued"); return; }
        if (am->CastActionId != 0) { auto.Pause("Cast in progress"); return; }
        int minimum = x.R.Target == 0 || (plan.FinishStall && config.EndCraftIfStalled) ? 0 : requiredQuality;
        var move = plan.Moves[0];
        if (Specialist.CostsItem(move))
        {
            if (!config.Delineations || !x.S.Special.Can(move)) { Unavailable(move, now, "Specialist action unavailable."); return; }
        }
        else if (move == Move.Miracle)
        {
            if (x.S.Miracles < 1 || x.S.MiracleActive)
            { Unavailable(move, now, x.S.MiracleActive ? "Material Miracle already active" : "No Material Miracle charge"); return; }
        }
        else if (move == Move.FinalAppraisal || ExpertRisk.Risk(move) && x.S.Steady == 0)
        {
            bool ordinary = live?.Expert == false && x.R.HqCap > 0 && requiredQuality == 0 &&
                move is Move.Hasty or Move.Daring && plan.Moves.Length > 1 &&
                Solver.Replay(x.R, x.S, plan.Moves[1..]) is { } suffix &&
                Completion.SpareTouch(x.R, x.S, suffix)?.Moves[0] == move;
            bool rescue = move == Move.Rapid && plan.FinishStall && config.EndCraftIfStalled &&
                (Completion.TryRescueRapid(x.R, x.S, requiredQuality, out _) || Completion.LastChance(x.R, x.S, requiredQuality, out _));
            if (!plan.Recheck || !rescue && !ordinary && (live?.Expert != true && !plan.Evaluated ||
                !new ExpertRisk(plan.Evaluated ? requiredQuality : ExpertRisk.Objective(x.R, requiredQuality)).Allowed(x.R, x.S, move, plan.Evaluated)))
            { auto.Stop("Action no longer safe. Recheck the craft."); return; }
        }
        else if (!Solver.Advance(x.R, x.S, Solver.Skills[(int)move - 1], out var n, replay: plan.FromRaphael || plan.Evaluated) ||
                !Completion.Allowed(x.R, n, minimum))
        {
            auto.Stop("Auto stopped. Invalid move or insufficient required quality.");
            return;
        }
        var id = FindAction(player.ClassJob.RowId, move);
        if (id == 0) { Unavailable(move, now, $"Unknown action: {Solver.Name(move)}"); return; }
        var type = id >= 100000 ? ActionType.CraftAction : ActionType.Action;
        if (conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.ExecutingCraftingAction])
        { auto.Pause("Finishing previous action"); return; }
        var status = am->GetActionStatus(type, id);
        if (status != 0)
        {
            Unavailable(move, now, $"{Solver.Name(move)} unavailable (game code {status})");
            return;
        }
        if (Read() != snapshot || !auto.Running) { auto.Pause("Craft changed. Rechecking step"); return; }
        status = am->GetActionStatus(type, id);
        if (status != 0) { Unavailable(move, now, $"{Solver.Name(move)} unavailable (game code {status})"); return; }
        var usable = mission.Usable((uint)recipeId, x.S.Miracles, x.S.Charges);
        if (move == Move.Miracle && usable.Miracles == 0 || move == Move.Steady && usable.Steady == 0)
        { Unavailable(move, now, $"No {Solver.Name(move)} charge"); return; }
        int delay = Timing.Delay(move, config.TimingMode, config.IntervalMs);
        long sentAt = Environment.TickCount64;
        diagnostics.Record(sentAt, $"Send {Solver.Name(move)} ({type} {id}) at step {x.S.Step} | " +
            $"Plan {Solver.Name(plan.Moves[0])} Delay {(auto.Single ? 0 : delay)}ms Poll age {sentAt - now}ms", level: CraftLevel.Information);
        bool accepted = am->UseAction(type, id);
        diagnostics.Record(Environment.TickCount64, $"UseAction returned {accepted}");
        if (accepted) auto.Sent(move, now, x.S, delay, wasteEffect);
        else Unavailable(move, now, $"Game rejected {Solver.Name(move)}", rejected: true);
    }
}
