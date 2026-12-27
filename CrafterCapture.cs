using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace CraftPivot;

public sealed unsafe partial class Plugin
{
    private readonly IFramework framework;
    private readonly IPlayerState playerState;
    private readonly CrafterSnapshots crafters;
    private long nextStatSample;

    private CrafterStats EquippedCrafter()
    {
        if (!playerState.IsLoaded || objects.LocalPlayer is not { } player ||
            conditions[ConditionFlag.BetweenAreas] || conditions[ConditionFlag.BetweenAreas51]) return default;
        uint job = player.ClassJob.RowId;
        if (job is < 8 or > 15 || playerState.ClassJob.RowId != job) return default;
        var ps = PlayerState.Instance();
        var inv = InventoryManager.Instance();
        if (ps == null || inv == null) return default;
        var tool = inv->GetInventorySlot(InventoryType.EquippedItems, 0);
        var soul = inv->GetInventorySlot(InventoryType.EquippedItems, 13);
        if (tool == null || soul == null) return default;
        return new(job, player.Level, ps->Attributes[70], ps->Attributes[71], (int)player.MaxCp,
            tool->ItemId, EnhancedTool(tool->ItemId), QuestManager.IsQuestComplete(Quests[job - 8]), soul->ItemId != 0);
    }

    private void SampleCrafter(IFramework _)
    {
        long now = Environment.TickCount64;
        if (now < nextStatSample) return;
        nextStatSample = now + 250;
        var stats = EquippedCrafter();
        if (crafters.Observe(stats.Valid ? playerState.ContentId : 0, stats, now))
            pi.SavePluginConfig(config);
    }

    private JobSnapshot? SimulationStats(uint job)
    {
        if (!playerState.IsLoaded || objects.LocalPlayer is not { } player) return null;
        return crafters.Find(playerState.ContentId, job, player.ClassJob.RowId == job ? EquippedCrafter() : null);
    }
}
