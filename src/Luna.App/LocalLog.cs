using System;
using System.IO;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace Luna.App;

internal sealed class LocalLog : IAsyncDisposable
{
    private readonly string path;
    private readonly Channel<string> queue = Channel.CreateBounded<string>(128);
    private readonly Task worker;
    public bool Verbose { get; set; }
    public bool Failed { get; private set; }

    public LocalLog(string directory)
    {
        path = Path.Combine(directory, "events.log");
        worker = Task.Run(PumpAsync);
    }

    public void Record(string code, bool detail = false)
    {
        if (!detail || Verbose) queue.Writer.TryWrite($"{DateTimeOffset.UtcNow:O} {code}\n");
    }

    private async Task PumpAsync()
    {
        await foreach (var entry in queue.Reader.ReadAllAsync())
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (File.Exists(path) && new FileInfo(path).Length >= 256 * 1024)
                    File.Move(path, path + ".1", true);
                await File.AppendAllTextAsync(path, entry);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Failed = true; }
        }
    }

    public async Task ExportAsync(string destination)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        await using var output = File.Create(destination);
        await input.CopyToAsync(output);
    }

    public async ValueTask DisposeAsync()
    {
        queue.Writer.TryComplete();
        await worker;
    }
}
