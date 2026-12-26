using System.Security.Cryptography;
using System.Text.Json;

namespace CraftPivot;

// Called only on the generation worker. Store complete rotations, never live state,
// predicted scores or the decision to trust a rotation on the next step.
sealed class RaphaelCache(string directory)
{
    private readonly string folder = Path.Combine(directory, "raphael-cache-v1");
    private const int Limit = 256;
    private sealed record Key(MacroInput Input, bool PreferReliable);
    private sealed record Entry(Key Key, string[] Actions);

    private static bool Valid(Raphael rotation)
    {
        if (rotation.Moves.Length is < 1 or > 128 ||
            rotation.Moves.Any(m => (int)m < 1 || (int)m > Solver.Skills.Length)) return false;
        var r = rotation.Input.Stats;
        var first = new State(1, 0, rotation.Input.Initial, r.Durability, r.MaxCp, CanFree: Solver.Unlocked(Move.Perfection, r.Level));
        var result = rotation.Replay(r, first);
        return result.Error == null && result.Steps == rotation.Moves.Length;
    }

    internal async Task<Raphael> Resolve(MacroInput input, bool reliable, bool refresh,
        Func<Task<Raphael>> solve, CancellationToken token, Action<string> warn)
    {
        token.ThrowIfCancellationRequested();
        // Display names can change with client language.
        var key = new Key(input with { Name = "" }, reliable);
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(key)));
        string path = Path.Combine(folder, hash + ".json");
        if (!refresh && File.Exists(path))
        {
            try
            {
                if (new FileInfo(path).Length <= 16384 &&
                    JsonSerializer.Deserialize<Entry>(File.ReadAllBytes(path)) is { Actions.Length: > 0 and <= 128 } entry &&
                    entry.Key == key)
                {
                    var moves = entry.Actions.Select(name => Enum.TryParse<Move>(name, out var m) && name == m.ToString() ? m : Move.None).ToArray();
                    var cached = new Raphael(input, moves) { Cached = true };
                    if (Valid(cached)) return cached;
                }
                warn("Invalid Raphael cache entry. Solving again.");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            { warn($"Could not read Raphael cache. {e.Message}"); }
        }

        token.ThrowIfCancellationRequested();
        var result = await solve().ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (result.Input != input || !Valid(result)) return result;
        try
        {
            Directory.CreateDirectory(folder);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var entry = new Entry(key, result.Moves.Select(m => m.ToString()).ToArray());
                File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(entry));
                File.Move(temp, path, true);
            }
            finally { File.Delete(temp); }

            foreach (var old in new DirectoryInfo(folder).EnumerateFiles("*.json")
                .Where(f => f.Name.Length == 69 && f.Name[..64].All(Uri.IsHexDigit))
                .OrderByDescending(f => f.LastWriteTimeUtc).Skip(Limit))
                old.Delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { warn($"Could not save Raphael cache. {e.Message}"); }
        return result;
    }
}
