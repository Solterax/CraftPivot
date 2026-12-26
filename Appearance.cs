using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace CraftPivot;

public sealed partial class Plugin
{
    private static readonly Theme EditorStyle = new();
    private static readonly string[] Groups = ["Window", "Text", "Progress"];
    private static readonly int[] Boundaries = [0, (int)Tone.Text, (int)Tone.Track, Theme.Labels.Length];
    private bool focusAppearance;
    private int group;
    private int previewProgress = 50;

    private void OpenAppearance()
    {
        if (draft == null)
        {
            draft = new Theme(savedTheme.Export());
            library = new(config.CustomThemes, StringComparer.OrdinalIgnoreCase);
            selectedTheme = config.ActiveThemeName is { } name && library.ContainsKey(name) ? name : null;
            themeName = selectedTheme ?? "";
            libraryChanged = false;
            themeMessage = "";
        }
        focusAppearance = true;
    }

    private void DrawAppearance(Theme edit)
    {
        var open = true;
        var s = Unit;
        var wide = ImGui.GetIO().DisplaySize.X > s * 58;
        if (focusAppearance) ImGui.SetNextWindowFocus();
        focusAppearance = false;
        PushPalette(EditorStyle);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(s * .9f));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(s * .5f, s * .36f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(s * .5f, s * .48f));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, s * .25f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, s * .45f);
        try
        {
            var show = ImGui.Begin("Craft Pivot | Appearance", ref open,
                ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse);
            try
            {
                if (!show || !open) return;
                ImGui.BeginGroup();
                DrawEditor(edit);
                ImGui.EndGroup();
                if (wide) ImGui.SameLine(0, s * 1.2f);
                else ImGui.Separator();
                ImGui.BeginGroup();
                DrawSample(edit);
                ImGui.EndGroup();
            }
            finally { ImGui.End(); }
        }
        finally
        {
            ImGui.PopStyleVar(5);
            ImGui.PopStyleColor(Palette.Length);
            if (!open) draft = null;
        }
    }

    private static bool ActionButton(string name, bool enabled)
    {
        ImGui.BeginDisabled(!enabled);
        var hit = ImGui.Button(name);
        ImGui.EndDisabled();
        return enabled && hit;
    }

    private void DrawEditor(Theme edit)
    {
        var s = Unit;
        var x = ImGui.GetCursorPosX();
        DrawThemeLibrary(edit);
        ImGui.Spacing();
        for (int i = 0; i < Groups.Length; i++)
        {
            if (i > 0) ImGui.SameLine();
            var changed = 0;
            for (int k = Boundaries[i]; k < Boundaries[i + 1]; k++)
                if (edit.Changed((Tone)k)) changed++;
            var label = Groups[i] + (changed > 0 ? $" ({changed})" : "");
            if (group == i) ImGui.PushStyleColor(ImGuiCol.Button, EditorStyle[Tone.Bar]);
            bool clicked = ImGui.Button($"{label}##group{i}", new Vector2(s * 8, 0));
            if (group == i) ImGui.PopStyleColor();
            if (clicked) group = i;
        }
        ImGui.Spacing();
        for (int i = Boundaries[group]; i < Boundaries[group + 1]; i++)
        {
            var tone = (Tone)i;
            ImGui.PushID(i);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(Theme.Labels[i]);
            ImGui.SameLine(x + s * 11);
            var col = edit[tone];
            var rgb = new Vector3(col.X, col.Y, col.Z);
            ImGui.SetNextItemWidth(s * 8.7f);
            if (ImGui.ColorEdit3("##rgb", ref rgb, ImGuiColorEditFlags.DisplayHex |
                ImGuiColorEditFlags.NoOptions | ImGuiColorEditFlags.NoLabel))
                edit[tone] = new Vector4(rgb, 1);
            ImGui.SameLine(x + s * 20.25f);
            if (ActionButton("Reset", edit.Changed(tone))) edit.Reset(tone);
            ImGui.PopID();
        }
        for (int i = Boundaries[group + 1] - Boundaries[group]; i < 7; i++)
            ImGui.Dummy(new Vector2(1, ImGui.GetFrameHeight()));
        ImGui.Spacing();
        if (ActionButton("Reset theme", edit.Changes > 0)) edit.Apply(0);
        ImGui.SameLine();
        ImGui.TextDisabled(edit.Changes == 0 ? "Default colours" : $"{edit.Changes} changed");
        ImGui.Spacing();
        bool dirty = libraryChanged || selectedTheme != config.ActiveThemeName || !edit.Same(savedTheme);
        if (ActionButton("Save", dirty))
        {
            if (selectedTheme != null) library[selectedTheme] = edit.Export();
            config.CustomThemes = library;
            config.ActiveThemeName = selectedTheme;
            config.ThemeColours = edit.Export();
            pi.SavePluginConfig(config);
            savedTheme = edit;
            draft = null;
        }
        ImGui.SameLine();
        if (ActionButton("Cancel", true)) draft = null;
        ImGui.SameLine();
        ImGui.TextDisabled(dirty ? "Unsaved changes" : VersionText);
    }
    private void DrawSample(Theme edit)
    {
        float s = Unit;
        PushPalette(edit);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(s * .75f));
        try
        {
            if (ImGui.BeginChild("##sample", new Vector2(26 * s, 21 * s), true))
            {
                var origin = ImGui.GetCursorScreenPos();
                ImGui.GetWindowDrawList().AddRectFilled(origin - new Vector2(s * .75f),
                    origin + new Vector2(25.25f * s, 1.45f * s), ImGui.GetColorU32(edit[Tone.Bar]));
                Pair("Craft Pivot", "Step 18", edit[Tone.Heading], edit[Tone.Streak]);
                ImGui.Spacing();
                Pair("Byregot's Blessing", "Good", edit[Tone.Reward], edit[Tone.Met]);
                Pair("241 CP   ·   35 durability", "IQ 10", edit[Tone.Muted], edit[Tone.Muted]);
                Divider();
                Button("Start Auto##preview");
                ImGui.SameLine();
                ToolIcon(true);
                Divider();
                ImGui.SetNextItemOpen(true, ImGuiCond.Once);
                if (ImGui.CollapsingHeader("Details##preview"))
                {
                    ToolIcon(false);
                    ImGui.SameLine();
                    Button("Stats##preview");
                    Pair("Next condition", "Good 16.7%", edit[Tone.Muted], edit[Tone.Muted]);
                }
                Divider();
                Gauge("Simulations", previewProgress, 100);
            }
            ImGui.EndChild();
        }
        finally { ImGui.PopStyleVar(); ImGui.PopStyleColor(Palette.Length); }
        ImGui.TextUnformatted("Preview simulation progress");
        ImGui.SetNextItemWidth(26 * s);
        ImGui.SliderInt("##sampleProgress", ref previewProgress, 0, 100, "%d%%", ImGuiSliderFlags.AlwaysClamp);
    }
}
