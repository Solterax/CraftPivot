using System.Text;
using System.Threading.Channels;

namespace CraftPivot;

// Never block a game frame on disk access. One writer drains a bounded queue on unload.
internal sealed class CraftJournal : IDisposable
{
    private readonly string directory;
    private readonly long maxBytes;
    private readonly Action<CraftLevel, string> publish;
    private readonly Channel<string> queue = Channel.CreateBounded<string>(new BoundedChannelOptions(1024)
    {
        SingleReader = true, AllowSynchronousContinuations = false
    });
    private readonly Task writer;
    private int dropped;

    internal CraftJournal(string directory, Action<CraftLevel, string> publish, long maxBytes = 5 * 1024 * 1024)
    {
        this.directory = directory;
        this.publish = publish;
        this.maxBytes = maxBytes;
        writer = Task.Run(Drain);
    }

    internal bool Verbose { get; set; }

    internal void Write(CraftLevel level, string text)
    {
        if (level == CraftLevel.Debug && !Verbose) return;
        text = text.Replace('\r', ' ').Replace('\n', ' ');
        publish(level, text);
        if (!queue.Writer.TryWrite($"{DateTime.UtcNow:O} [{level}] {text}\n"))
            Interlocked.Increment(ref dropped);
    }

    private async Task Drain()
    {
        long nextWarning = 0;
        var batch = new List<string>(64);
        while (await queue.Reader.WaitToReadAsync().ConfigureAwait(false))
        {
            batch.Clear();
            while (batch.Count < 64 && queue.Reader.TryRead(out string? line)) batch.Add(line);
            try
            {
                Append(batch);
                int lost = Interlocked.Exchange(ref dropped, 0);
                if (lost > 0) publish(CraftLevel.Warning, $"CraftPivot.log queue full. Skipped {lost} entries.");
            }
            catch (Exception e)
            {
                if (Environment.TickCount64 < nextWarning) continue;
                nextWarning = Environment.TickCount64 + 60000;
                publish(CraftLevel.Warning, $"Could not write CraftPivot.log ({e.GetType().Name}). Check the CraftLogs folder.");
            }
        }
    }

    private void Append(List<string> batch)
    {
        // Several game clients can share one Dalamud configuration directory.
        using var mutex = new Mutex(false, "Solterax.CraftPivot.CraftJournal");
        try { if (!mutex.WaitOne(1000)) throw new TimeoutException(); }
        catch (AbandonedMutexException) { } // The previous writer exited. We own the mutex now.
        try
        {
            Directory.CreateDirectory(directory);
            string FileName(int n) => Path.Combine(directory, n == 0 ? "CraftPivot.log" : $"CraftPivot.{n}.log");
            string active = FileName(0);
            long size = File.Exists(active) ? new FileInfo(active).Length : 0;
            foreach (string line in batch)
            {
                int bytes = Encoding.UTF8.GetByteCount(line);
                if (size > 0 && size + bytes > maxBytes)
                {
                    for (int n = 4; n >= 1; n--)
                    {
                        string source = FileName(n - 1);
                        if (File.Exists(source)) File.Move(source, FileName(n), true);
                    }
                    size = 0;
                }
                File.AppendAllText(active, line);
                size += bytes;
            }
        }
        finally { mutex.ReleaseMutex(); }
    }

    public void Dispose()
    {
        queue.Writer.TryComplete();
        writer.GetAwaiter().GetResult();
    }
}
