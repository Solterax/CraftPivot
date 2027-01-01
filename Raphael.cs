using System.Diagnostics;
using System.Globalization;

namespace CraftPivot;

static class Timing
{
    internal static readonly string[] Modes = ["Fastest", "Custom interval", "Macro timing"];
    internal static int Seconds(Move move) => move == Move.None ? 3 : Solver.Skills[(int)move - 1].Seconds;
    internal static int ActionsLeft(long seconds, int mode, int ms) =>
        seconds > 86400 ? int.MaxValue : (int)(Math.Max(0, seconds - 2) * 1000 /
            Math.Max(2500, Delay(Move.Basic, mode, ms)));

    internal static int Delay(Move move, int mode, int ms) => mode switch
    {
        1 => Math.Clamp(ms, 0, 10000),
        2 => Seconds(move) * 1000,
        _ => 0
    };
}

record MacroResult(State End, int Observed, int Missing, string? Error)
{
    internal int? Steps => Error == null ? Observed + Missing : null;
}

record Raphael(MacroInput Input, Move[] Moves) : Rotation(Input, Moves)
{
    internal bool Cached { get; init; }

    internal static bool DeferGeneration(uint recipe, uint requested, uint? ready, uint? live, bool browsingDelay) =>
        recipe == requested || ready == recipe || (browsingDelay && live != recipe);

    internal string[] Parts => Moves.Chunk(15).Select(chunk => string.Join("\n",
        chunk.Select(m => $"/ac \"{Solver.Name(m)}\" <wait.{Timing.Seconds(m)}>"))).ToArray();

    internal MacroResult Replay(RecipeStats r, State start, Dictionary<int, Condition>? conditions = null)
    {
        int observed = 0, missing = 0;
        var s = start;
        foreach (var m in Moves)
        {
            if (conditions != null && conditions.TryGetValue(s.Step, out var c)) { s.Condition = c; observed++; }
            else missing++;
            if (!Solver.Advance(r, s, Solver.Skills[(int)m - 1], out var n, replay: true))
                return new(s, observed, missing, $"Cannot simulate step {s.Step} ({Solver.Name(m)}).");
            n.Q = Math.Min(r.Target, n.Q);
            s = n;
            if (s.P >= r.Goal) return new(s, observed, missing, null);
        }
        return new(s, observed, missing, "Rotation ended before completing progress.");
    }

    internal static Move[] Parse(string output)
    {
        int left = output.IndexOf('['), right = output.IndexOf(']');
        if (left < 0 || right <= left + 1) throw new InvalidDataException("Raphael returned no rotation.");
        return output[(left + 1)..right].Split(',', StringSplitOptions.TrimEntries).Select(token =>
        {
            if (token == "WasteNot2") return Move.WasteII;
            if (token == "MasterMend") return Move.Mend;
            foreach (var a in Solver.Skills)
                if (string.Equals(string.Concat(a.Name.Where(char.IsLetterOrDigit)), token, StringComparison.OrdinalIgnoreCase)) return a.Id;
            throw new InvalidDataException($"Unsupported Raphael action {token}.");
        }).ToArray();
    }

    internal static string Locate(string directory)
    {
        string local = Path.Combine(directory, "raphael-cli.exe");
        if (File.Exists(local)) return local;
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "XIVLauncher", "installedPlugins", "Provenance");
        if (Directory.Exists(folder))
            foreach (var version in Directory.EnumerateDirectories(folder).OrderByDescending(d =>
                Version.TryParse(Path.GetFileName(d), out var v) ? v : null))
            {
                string path = Path.Combine(version, "raphael-cli.exe");
                if (File.Exists(path)) return path;
            }
        throw new FileNotFoundException("Place raphael-cli.exe next to CraftPivot.dll to generate rotations.");
    }

    internal static async Task<Raphael> Generate(string exe, MacroInput input, CancellationToken token, bool preferReliable = false)
    {
        var standard = await Solve(exe, input, false, token).ConfigureAwait(false);
        if (!preferReliable || input.Expert) return standard;
        var r = input.Stats;
        State first = new(1, 0, input.Initial, r.Durability, r.MaxCp, CanFree: Solver.Unlocked(Move.Perfection, r.Level));
        if (standard.Replay(r, first).End.Q < r.Target ||
            ReliableRotation.Check(standard, input.Id, r, first, 15, false, token) != null) return standard;
        // A Normal-only cap can fail on Poor. Ask the CLI for an alternative,
        // then independently verify it before replacing the comparison macro.
        try
        {
            var robust = await Solve(exe, input, true, token).ConfigureAwait(false);
            if (ReliableRotation.Check(robust, input.Id, r, first, 15, false, token) != null) return robust;
        }
        catch (Exception e) when (!token.IsCancellationRequested &&
            e is InvalidOperationException or InvalidDataException or OperationCanceledException)
        { }
        token.ThrowIfCancellationRequested();
        return standard;
    }

    private static async Task<Raphael> Solve(string exe, MacroInput input, bool adversarial, CancellationToken token)
    {
        var r = input.Stats;
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        void Add(params object[] args)
        {
            foreach (var x in args) info.ArgumentList.Add(Convert.ToString(x, CultureInfo.InvariantCulture)!);
        }
        Add("solve", "--custom-recipe", input.Table, r.Goal, r.Target, r.Durability, input.Expert ? 1 : 0,
            "--override-base-increases", input.RecipeLevel, r.BaseP, r.BaseQ, "--level", r.Level,
            "--stats", input.Craftsmanship, input.Control, r.MaxCp, "--initial-quality", input.Initial,
            "--threads", Math.Clamp(Environment.ProcessorCount / 2, 1, 4), "--output-variables", "actions");
        if (r.Manip) Add("--manipulation");
        if (adversarial) Add("--adversarial");
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Raphael failed to start.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        using var registration = timeout.Token.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(true); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        });
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        var output = await stdout.ConfigureAwait(false);
        var error = (await stderr.ConfigureAwait(false)).Trim();
        timeout.Token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0) throw new InvalidOperationException("Raphael failed. " + error[..Math.Min(240, error.Length)]);
        return new(input, Parse(output));
    }
}
