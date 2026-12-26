using Dalamud.Bindings.ImGui;
using System.Text;

namespace CraftPivot;

public sealed partial class Plugin
{
    private int activityId;
    private long copied;
    private static string TimeText(long ms)
    {
        var t = TimeSpan.FromMilliseconds(ms);
        return $"{(long)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}";
    }
    private static string Rate(long n, long total) => total == 0 ? "-" : $"{100d * n / total:F1}%";

    private void DrawActivity(int tab)
    {
        bool lifetime = tab == 2;
        string label = activityId == 0 ? "All recipes" : config.History.Find(x => x.Recipe == activityId)?.Name ?? $"Recipe {activityId}";
        ImGui.SetNextItemWidth(Width - 5 * Unit);
        if (ImGui.BeginCombo("Recipe##activity", label))
        {
            if (ImGui.Selectable("All recipes", activityId == 0)) activityId = 0;
            foreach (var h in config.History.DistinctBy(x => x.Recipe).OrderBy(x => x.Name))
                if (ImGui.Selectable($"{h.Name}  #{h.Recipe}", activityId == h.Recipe)) activityId = h.Recipe;
            ImGui.EndCombo();
        }
        var a = activity.Get(lifetime, activityId);
        long total = a.AutoMs + a.ManualMs;
        var report = new StringBuilder($"Craft Pivot {VersionText} | {(lifetime ? "All time" : "Session")} | {label}");
        void Row(string key, string value, bool accent = false)
        {
            Pair(key, value, accent ? Gold : Muted, accent ? Good : Ink);
            report.AppendLine().Append(key).Append("   ").Append(value);
        }
        Divider();
        Row("Active synthesis time", TimeText(total), true);
        Row("Manual / Auto", $"{TimeText(a.ManualMs)}   /   {TimeText(a.AutoMs)}");
        Row("Completed", $"{a.Done:N0}   ·   {Rate(a.Done, a.Done + a.Failed)} of known outcomes");
        Row("Failed / Unconfirmed", $"{a.Failed:N0}   /   {a.Unknown:N0}");
        Row("Trial syntheses", $"{a.Trials:N0}");
        Row("Per active hour", total > 0 ? $"{a.Done * 3600000d / total:N1}" : "-");
        Divider();
        Row("Maximum quality", $"{a.Capped:N0} / {a.Rated:N0}   ·   {Rate(a.Capped, a.Rated)}", true);
        if (a.Rated > 0) Bar((int)Math.Round(a.Capped * 10000d / a.Rated), 10000);
        Row("Average quality", a.Rated > 0 ? $"{a.QualityPoints / 100d / a.Rated:F2}%" : "-");
        Row("Observed steps", $"{a.Steps:N0}");
        Row("Material Miracle / Stellar Steady Hand", $"{a.Miracles:N0}   /   {a.Steady:N0}");
        Row("Materia extracted / repairs", $"{a.Extracted:N0} / {a.Repairs:N0}");
        Row("Food / medicine used", $"{a.Meals:N0} / {a.Medicines:N0}");
        Row("Delineations used", $"{a.Items:N0}");
        Divider();
        Row("Solver runs", $"{a.Plans:N0}");
        Row("Mean solver time", a.Plans > 0 ? $"{a.SolveUs / 1000d / a.Plans:N2} ms" : "-");
        Row("Solver allocations", $"{a.Bytes / 1048576d:N2} MiB");
        if (tab == 3)
        {
            if (activityId == 0) Row("Peak solver time", $"{activity.PeakUs / 1000d:N2} ms");
            var list = activity.Recent.Reverse().Where(x => activityId == 0 || activityId == x.Recipe).ToArray();
            Divider();
            ImGui.TextColored(Gold, "Last 20 full session crafts   ·   filtered");
            for (int i = 0; i < 2; i++)
            {
                var group = list.Skip(i * 10).Take(10).ToArray();
                var rated = group.Where(x => x.Quality >= 0).ToArray();
                var quality = rated.Length > 0 ? $"{rated.Average(x => x.Quality) / 100:F2}% quality" : "No quality data";
                Row(i == 0 ? "Latest 10" : "Previous 10", group.Length == 0 ? "-" : $"{group.Length} crafts   ·   {group.Average(x => x.Duration) / 1000:F1}s avg   ·   {quality}");
            }
        }
        if (lifetime) ImGui.TextDisabled("All characters on this installation, including this session.");
        else ImGui.TextDisabled("Trials and unconfirmed results are excluded from success rates.");
        Divider();
        if (Button("Copy report"))
        {
            ImGui.SetClipboardText(report.ToString());
            copied = Environment.TickCount64 + 2000;
        }
        if (!lifetime)
        {
            ImGui.SameLine();
            ImGui.BeginDisabled(!ImGui.GetIO().KeyCtrl);
            if (Button("Reset session (Ctrl+click)") && ImGui.GetIO().KeyCtrl) activity.Reset();
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Reset session data for all recipes. Keep all-time totals and condition history.");
        }
        if (copied > Environment.TickCount64) ImGui.TextColored(Good, "Report copied");
    }
}
