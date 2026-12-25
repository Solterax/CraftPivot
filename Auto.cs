using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace CraftPivot;

public sealed unsafe partial class Plugin
{
    private readonly AutoGate auto = new();
    private int requiredQuality;
    private readonly Dictionary<(uint, Move), uint> jobActions = new();

    private uint FindAction(uint job, Move move)
    {
        if (jobActions.TryGetValue((job, move), out var cached)) return cached;
        uint id = move switch
        {
            Move.Basic => 100001,
            Move.Careful => 100203,
            Move.Groundwork => 100403,
            Move.PrudentSynth => 100427,
            Move.Intensive => 100315,
            Move.Muscle => 100379,
            Move.Rapid => 100363,
            Move.Reflect => 100387,
            Move.Touch => 100002,
            Move.Standard => 100004,
            Move.Advanced => 100411,
            Move.Refined => 100443,
            Move.Precise => 100128,
            Move.Prep => 100299,
            Move.Prudent => 100227,
            Move.Finesse => 100435,
            Move.Blessing => 100339,
            Move.Delicate => 100323,
            Move.Hasty => 100355,
            Move.Daring => 100451,
            Move.Innovation => 19004,
            Move.Strides => 260,
            Move.Veneration => 19297,
            Move.Mend => 100003,
            Move.FullMend => 100467,
            Move.Manipulation => 4574,
            Move.Waste => 4631,
            Move.WasteII => 4639,
            Move.Observe => 100010,
            Move.Perfection => 100475,
            Move.Steady => 46843,
            Move.Miracle => 41269,
            Move.Tricks => 100371,
            Move.Eye => 100283,
            Move.CarefulObservation => 100395,
            Move.HeartAndSoul => 100419,
            Move.QuickInnovation => 100459,
            _ => 0
        };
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
            if (auto.Running && !auto.Waiting) auto.Stop("Action not ready. Try again when the game is ready.");
        }
        catch (Exception e)
        {
            auto.Stop("Step unavailable. Check the craft.");
            log.Error(e, "Executing one craft action");
        }
    }

    private void TryAuto(long now)
    {
        if (!auto.Running) return;
        if (snapshot is not { } x) { auto.Stop(); return; }
        if (!auto.Ready(x.S, now) || pending == null || !pending.IsCompleted) return;
        if (!pending.IsCompletedSuccessfully || pending.Result is not { } plan)
        {
            auto.Stop("Auto stopped. No plan available.");
            return;
        }
        var am = ActionManager.Instance();
        var player = objects.LocalPlayer;
        if (player == null || am == null || am->AnimationLock > 0 || am->ActionQueued || am->CastActionId != 0) return;
        var move = plan.Moves[0];
        if (Specialist.CostsItem(move))
        {
            if (!config.Delineations || !x.S.Special.Can(move)) { auto.Stop("Specialist action unavailable."); return; }
        }
        else if (move == Move.Miracle)
        {
            if (x.S.Miracles < 1 || x.S.MiracleActive) return;
        }
        else if (!Solver.Advance(x.R, x.S, Solver.Skills[(int)move - 1], out var n, replay: plan.FromRaphael) ||
                !Completion.Allowed(x.R, n, requiredQuality))
        {
            auto.Stop("Auto stopped. Invalid move or insufficient required quality.");
            return;
        }
        var id = FindAction(player.ClassJob.RowId, move);
        if (id == 0) { auto.Stop("Auto stopped. Unknown action."); return; }
        var type = id >= 100000 ? ActionType.CraftAction : ActionType.Action;
        if (conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.ExecutingCraftingAction]) return;
        if (am->GetActionStatus(type, id) != 0)
        {
            // A manual click must only attempt the displayed move. In Auto, allow transient
            // status updates to settle before looking for a game-ready finishing move.
            if (!auto.Continuous || now - changed < 1500) return;
            bool Usable(Move candidate)
            {
                uint action = FindAction(player.ClassJob.RowId, candidate);
                return action >= 100000 && am->GetActionStatus(ActionType.CraftAction, action) == 0;
            }
            var fallback = Completion.Immediate(x.R, x.S, requiredQuality, Usable);
            if (fallback == null) return;
            move = fallback.Moves[0];
            id = FindAction(player.ClassJob.RowId, move);
            type = ActionType.CraftAction;
        }
        if (Read() != snapshot || !auto.Running || am->GetActionStatus(type, id) != 0) return;
        if (move == Move.Miracle && mission.Miracle == 0 || move == Move.Steady && mission.Steady == 0) return;
        auto.Sent(move, now, x.S.Special.Stock, Timing.Delay(move, config.TimingMode, config.IntervalMs));
        if (!am->UseAction(type, id)) auto.Stop("Auto stopped. Game rejected the action.");
    }
}
