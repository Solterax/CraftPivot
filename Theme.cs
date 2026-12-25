using System.Numerics;

namespace CraftPivot;

internal enum Tone
{
    Bar, Surface, Divider, Button, Hover, Controls, Heading,
    Text, Muted, Streak, Reward, Remaining, Met,
    Track, Start, Half, Near, Full
}

internal sealed class Theme
{
    internal static readonly string[] Names = ["Dalamud blue", "Iris", "Ember", "Sea glass"];
    internal static readonly string[] Labels = [
        "Title bar", "Background", "Dividers", "Buttons", "Button hover", "Button text", "Window name",
        "Main text", "Secondary text", "Step and status", "Next action", "Below target", "Target met",
        "Empty track", "Start (0%)", "Halfway (50%)", "Nearly there (90%)", "Full (100%)"
    ];
    private static readonly int[] Defaults = [
        0x294D78, 0x191E26, 0x424D5C, 0x303D50, 0x405C7D, 0xF0F2FA, 0xF0F2FA,
        0xF0F2FA, 0xB3C2D4, 0xFFD680, 0xFFD680, 0xFF8785, 0x75E6A6,
        0x303D50, 0xFF333D, 0xFFD42E, 0x29F26B, 0xFF52B8
    ];
    private static int[] Preset(int bar, int surface, int btn, int hover, int border, int streak,
        int reward, int half, int near, int full)
    {
        var p = Defaults.ToArray();
        p[(int)Tone.Bar] = bar;
        p[(int)Tone.Surface] = surface;
        p[(int)Tone.Button] = p[(int)Tone.Track] = btn;
        p[(int)Tone.Hover] = hover;
        p[(int)Tone.Divider] = border;
        p[(int)Tone.Streak] = streak;
        p[(int)Tone.Reward] = reward;
        p[(int)Tone.Half] = half;
        p[(int)Tone.Near] = near;
        p[(int)Tone.Full] = full;
        return p;
    }
    private static readonly int[][] Presets = [
        Defaults,
        Preset(0x604483,0x211B31,0x49375E,0x705491,0x58466C,0xEBB9FF,0xEBB9FF,0xB19BFF,0x81E8E1,0xFF88DA),
        Preset(0x863F34,0x251D1C,0x52372F,0x995A41,0x67453D,0xFFD29F,0xFFAC70,0xFF964B,0xF5CE75,0xFFF0BA),
        Preset(0x155B60,0x112629,0x25484B,0x32666C,0x355D61,0x91EEDC,0x91EEDC,0x66C0F4,0x53D6B2,0xB6FFDD)
    ];

    private readonly int[] values = Defaults.ToArray();
    internal Theme(Dictionary<string, int>? stored = null) => Load(stored);

    internal void Load(Dictionary<string, int>? stored)
    {
        Apply(0);
        if (stored == null) return;
        foreach (var t in Enum.GetValues<Tone>())
            if (stored.TryGetValue(t.ToString(), out var rgb) && rgb is >= 0 and <= 0xFFFFFF)
                values[(int)t] = rgb;
    }

    internal Dictionary<string, int> Export() => Enum.GetValues<Tone>().Where(Changed)
        .ToDictionary(t => t.ToString(), t => values[(int)t]);
    internal bool Same(Theme other) => values.AsSpan().SequenceEqual(other.values);
    internal int PresetIndex => Array.FindIndex(Presets, p => values.AsSpan().SequenceEqual(p));
    internal bool Changed(Tone t) => values[(int)t] != Defaults[(int)t];
    internal int Changes => values.Where((v, i) => v != Defaults[i]).Count();
    internal void Reset(Tone t) => values[(int)t] = Defaults[(int)t];
    internal void Apply(int preset) => Presets[preset].CopyTo(values, 0);
    internal Vector4 this[Tone t]
    {
        get
        {
            var c = values[(int)t];
            return new Vector4((c >> 16) / 255f, ((c >> 8) & 255) / 255f, (c & 255) / 255f, 1);
        }
        set
        {
            static int Byte(float component) => (int)MathF.Round(Math.Clamp(component, 0, 1) * 255);
            values[(int)t] = Byte(value.X) << 16 | Byte(value.Y) << 8 | Byte(value.Z);
        }
    }
}
