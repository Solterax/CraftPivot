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
            if (!config.Delineations || !x.S.Special.Can(move)) { auto.Stop("Specialist action unavailable."); return; }
        }
        else if (move == Move.Miracle)
        {
            if (x.S.Miracles < 1 || x.S.MiracleActive)
            { auto.Pause(x.S.MiracleActive ? "Material Miracle already active" : "No Material Miracle charge"); return; }
        }
        else if (move == Move.FinalAppraisal || ExpertRisk.Risk(move) && x.S.Steady == 0)
        {
            if (live?.Expert != true || !plan.Recheck || !new ExpertRisk(ExpertRisk.Objective(x.R, requiredQuality)).Allowed(x.R, x.S, move))
            { auto.Stop("Expert action no longer safe. Recheck the craft."); return; }
        }
        else if (!Solver.Advance(x.R, x.S, Solver.Skills[(int)move - 1], out var n, replay: plan.FromRaphael) ||
                !Completion.Allowed(x.R, n, minimum))
        {
            auto.Stop("Auto stopped. Invalid move or insufficient required quality.");
            return;
        }
        var id = FindAction(player.ClassJob.RowId, move);
        if (id == 0) { auto.Stop("Auto stopped. Unknown action."); return; }
        var type = id >= 100000 ? ActionType.CraftAction : ActionType.Action;
        if (conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.ExecutingCraftingAction])
        { auto.Pause("Finishing previous action"); return; }
        var status = am->GetActionStatus(type, id);
        if (status != 0)
        {
            auto.Pause($"{Solver.Name(move)} unavailable (game code {status})");
            // A manual click must only attempt the displayed move. In Auto, allow transient
            // status updates to settle before looking for a game-ready finishing move.
            if (!auto.Continuous || now - changed < 1500) return;
            bool Usable(Move candidate)
            {
                uint action = FindAction(player.ClassJob.RowId, candidate);
                return (x.R.Target > 0 || candidate != Move.Delicate) && action >= 100000 && am->GetActionStatus(ActionType.CraftAction, action) == 0;
            }
            var fallback = Completion.Immediate(x.R, x.S, minimum, Usable);
            if (fallback == null) return;
            move = fallback.Moves[0];
            id = FindAction(player.ClassJob.RowId, move);
            type = ActionType.CraftAction;
        }
        if (Read() != snapshot || !auto.Running) { auto.Pause("Craft changed. Rechecking step"); return; }
        status = am->GetActionStatus(type, id);
        if (status != 0) { auto.Pause($"{Solver.Name(move)} unavailable (game code {status})"); return; }
        var usable = mission.Usable((uint)recipeId, x.S.Miracles, x.S.Charges);
        if (move == Move.Miracle && usable.Miracles == 0 || move == Move.Steady && usable.Steady == 0)
        { auto.Pause($"No {Solver.Name(move)} charge"); return; }
        int delay = Timing.Delay(move, config.TimingMode, config.IntervalMs);
        long sentAt = Environment.TickCount64;
        diagnostics.Record(sentAt, $"Send {Solver.Name(move)} ({type} {id}) at step {x.S.Step} | " +
            $"Plan {Solver.Name(plan.Moves[0])} Delay {(auto.Single ? 0 : delay)}ms Poll age {sentAt - now}ms", level: CraftLevel.Information);
        auto.Sent(move, now, x.S, delay, wasteEffect);
        bool accepted = am->UseAction(type, id);
        diagnostics.Record(Environment.TickCount64, $"UseAction returned {accepted}");
        if (!accepted) auto.Stop("Auto stopped. Game rejected the action.");
    }
}
