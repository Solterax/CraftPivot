using System.Text.Json;

namespace CraftPivot;

internal sealed record SharedTheme(string Format, string Name, Dictionary<string, int> Colours)
{
    private const string FormatId = "CCDailyGoal.Theme/1";
    internal static bool ValidName(string name) =>
        name.Length is > 0 and <= 48 && !name.Any(char.IsControl) && !name.Contains('#');

    internal static string Encode(string name, Theme theme) =>
        JsonSerializer.Serialize(new SharedTheme(FormatId, name, theme.Export()));

    internal static SharedTheme? Decode(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 8192) return null;
        try
        {
            var data = JsonSerializer.Deserialize<SharedTheme>(text);
            if (data?.Format != FormatId || data.Name == null || !ValidName(data.Name.Trim()) ||
                data.Colours == null || data.Colours.Any(c => !Enum.GetNames<Tone>().Contains(c.Key) ||
                    c.Value is < 0 or > 0xffffff)) return null;
            return data with { Name = data.Name.Trim() };
        }
        catch (JsonException) { return null; }
    }
}
