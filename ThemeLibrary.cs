using Dalamud.Bindings.ImGui;

namespace CraftPivot;

public sealed partial class Plugin
{
    private Dictionary<string, Dictionary<string, int>> library = new(StringComparer.OrdinalIgnoreCase);
    private string? selectedTheme;
    private string themeName = "", themeMessage = "";
    private bool libraryChanged;

    private void KeepThemeEdits(Theme edit)
    {
        if (selectedTheme == null || edit.Same(new Theme(library[selectedTheme]))) return;
        library[selectedTheme] = edit.Export();
        libraryChanged = true;
    }

    private bool NameTaken(string name) =>
        library.ContainsKey(name) || Theme.Names.Contains(name, StringComparer.OrdinalIgnoreCase);

    private void DrawThemeLibrary(Theme edit)
    {
        int preset = edit.PresetIndex;
        var label = selectedTheme ?? (preset < 0 ? "Custom" : Theme.Names[preset]);
        ImGui.SetNextItemWidth(Unit * 24);
        if (ImGui.BeginCombo("##theme", label))
        {
            for (int i = 0; i < Theme.Names.Length; i++)
            {
                if (!ImGui.Selectable(Theme.Names[i], selectedTheme == null && preset == i)) continue;
                KeepThemeEdits(edit);
                edit.Apply(i);
                selectedTheme = null;
                themeName = themeMessage = "";
            }
            foreach (var name in library.Keys.Order(StringComparer.OrdinalIgnoreCase).ToArray())
            {
                if (!ImGui.Selectable(name, name == selectedTheme)) continue;
                KeepThemeEdits(edit);
                edit.Load(library[name]);
                selectedTheme = themeName = name;
                themeMessage = "";
            }
            ImGui.EndCombo();
        }
        ImGui.SetNextItemWidth(Unit * 24);
        ImGui.InputTextWithHint("##themeName", "Custom theme name", ref themeName, 193);
        var proposed = themeName.Trim();
        bool available = SharedTheme.ValidName(proposed) && !NameTaken(proposed);
        if (ActionButton("Save as new", available))
        {
            library[proposed] = edit.Export();
            selectedTheme = themeName = proposed;
            libraryChanged = true;
            themeMessage = "";
        }
        ImGui.SameLine();
        bool caseChange = selectedTheme != proposed && string.Equals(selectedTheme, proposed, StringComparison.OrdinalIgnoreCase);
        if (ActionButton("Rename", selectedTheme != null && (available || caseChange)))
        {
            library.Remove(selectedTheme!);
            library[proposed] = edit.Export();
            selectedTheme = themeName = proposed;
            libraryChanged = true;
            themeMessage = "";
        }
        ImGui.SameLine();
        if (ActionButton("Delete", selectedTheme != null))
        {
            library.Remove(selectedTheme!);
            selectedTheme = null;
            themeName = themeMessage = "";
            libraryChanged = true;
        }
        if (ImGui.Button("Export to clipboard"))
        {
            ImGui.SetClipboardText(SharedTheme.Encode(selectedTheme ?? (available ? proposed : label), edit));
            themeMessage = "Theme copied.";
        }
        ImGui.SameLine();
        if (ImGui.Button("Import from clipboard"))
        {
            var incoming = SharedTheme.Decode(ImGui.GetClipboardText());
            if (incoming == null) themeMessage = "Clipboard does not contain a compatible theme.";
            else
            {
                KeepThemeEdits(edit);
                string name = incoming.Name;
                for (int n = 2; NameTaken(name); n++)
                {
                    var suffix = $" ({n})";
                    name = incoming.Name[..Math.Min(incoming.Name.Length, 48 - suffix.Length)] + suffix;
                }
                library[name] = incoming.Colours;
                edit.Load(incoming.Colours);
                selectedTheme = themeName = name;
                libraryChanged = true;
                themeMessage = "Imported. Click Save to keep it.";
            }
        }
        if (themeMessage.Length > 0) ImGui.TextWrapped(themeMessage);
    }
}
