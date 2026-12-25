using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace CraftPivot;

public sealed unsafe partial class Plugin
{
    private readonly ConditionBook book;
    private RecipeHistory? live, selected;
    private bool showStats, wholeSet, follow = true;
    private int mode, from = -1;
    private double[]? currentOdds;
    private static readonly string[] Modes = ["Regular steps", "Material Miracle steps", "Miracle activation", "Careful Observation", "Careful Observation during Miracle"];

    private void SaveHistory()
    {
        if (book.Unsaved == 0) return;
        pi.SavePluginConfig(config);
        book.Saved();
    }

    private void OpenStats()
    {
        showStats = true;
        follow = true;
        selected = live ?? config.History.LastOrDefault();
    }

    private Specialist Availability(uint job, int level, InventoryManager* inv, ActionManager* am, State s)
    {
        if (inv == null || level < 55) return default;
        var slot = inv->GetInventorySlot(InventoryType.EquippedItems, 13);
        if (slot == null || slot->ItemId == 0) return default;
        int stock = inv->GetInventoryItemCount(28724);
        bool Ready(Move m)
        {
            if (!config.Delineations || stock <= 0) return false;
            uint id = FindAction(job, m);
            return id != 0 && am->GetActionStatus(ActionType.CraftAction, id) == 0;
        }
        return new(stock, Ready(Move.CarefulObservation), level >= 86 && !s.Heart && Ready(Move.HeartAndSoul),
            level >= 96 && s.Inn == 0 && Ready(Move.QuickInnovation));
    }

    private void Statistics()
    {
        if (!showStats) return;
        if (!ImGui.Begin("Craft Pivot - Condition statistics", ref showStats, ImGuiWindowFlags.AlwaysAutoResize))
        { ImGui.End(); return; }
        try
        {
            if (config.History.Count == 0)
            {
                ImGui.TextUnformatted("Start a synthesis to see estimates and collect observations.");
                return;
            }
            if (follow && live != null && snapshot is { } craft)
            {
                selected = live; mode = craft.S.MiracleActive ? 1 : 0; from = (int)craft.S.Condition;
            }
            selected ??= config.History[^1];
            ImGui.Checkbox("Follow live craft and condition", ref follow);
            static string Label(RecipeHistory h) => $"{h.Name}  #{h.Recipe}  /  Set {h.Flags}  /  {(h.Trait ? "63+" : "1-62")}";
            ImGui.SetNextItemWidth(400);
            if (ImGui.BeginCombo("Recipe", Label(selected)))
            {
                foreach (var h in config.History.AsEnumerable().Reverse())
                    if (ImGui.Selectable(Label(h), h == selected)) { selected = h; follow = false; }
                ImGui.EndCombo();
            }
            ImGui.Checkbox("Pool recipes in this condition set", ref wholeSet);
            ImGui.SetNextItemWidth(300);
            if (ImGui.BeginCombo("Source", Modes[mode]))
            {
                for (int i = 0; i < Modes.Length; i++)
                    if (ImGui.Selectable(Modes[i], mode == i)) { mode = i; follow = false; }
                ImGui.EndCombo();
            }
            ImGui.SetNextItemWidth(220);
            if (ImGui.BeginCombo("From", from < 0 ? "All random transitions" : ((Condition)from).ToString()))
            {
                if (ImGui.Selectable("All random transitions", from < 0)) { from = -1; follow = false; }
                foreach (var c in ConditionBook.All)
                    if (ImGui.Selectable(c.ToString(), from == (int)c)) { from = (int)c; follow = false; }
                ImGui.EndCombo();
            }
            var odds = book.Read(selected, mode, from, wholeSet, config.Learn);
            ImGui.TextUnformatted($"{odds.Samples:N0} observations    {odds.OtherSamples:N0} from related recipes");
            if (odds.Forced) ImGui.TextDisabled("Fixed transition. Excluded from random odds.");
            else if (!config.Learn) ImGui.TextDisabled("Learning paused. The planner uses starting estimates.");
            else ImGui.TextDisabled("Estimates start with 100 sample equivalents. Live counts adjust them.");
            if (ImGui.BeginTable("ConditionRates", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
            {
                foreach (var title in new[] { "Next condition", "Starting", "Observed", "Count", "Adjusted" })
                    ImGui.TableSetupColumn(title);
                ImGui.TableHeadersRow();
                foreach (var c in ConditionBook.All)
                {
                    int i = (int)c;
                    if (odds.Initial[i] == 0 && odds.Used[i] == 0 && odds.Observed[i] == 0) continue;
                    ImGui.TableNextRow();
                    void Cell(string value) { ImGui.TableNextColumn(); ImGui.TextUnformatted(value); }
                    Cell(c.ToString()); Cell(odds.Initial[i].ToString("P2"));
                    Cell(odds.Samples == 0 ? "-" : ((double)odds.Observed[i] / odds.Samples).ToString("P2"));
                    Cell(odds.Observed[i].ToString("N0")); Cell(odds.Used[i].ToString("P2"));
                }
                ImGui.EndTable();
            }
            ImGui.TextDisabled("Stored locally. These are estimates, not official game probabilities.");
        }
        finally { ImGui.End(); }
    }
}
