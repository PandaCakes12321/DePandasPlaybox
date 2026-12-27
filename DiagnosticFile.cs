using System.Text;
using Dalamud.Plugin.Services;

namespace Plappy4ALL;

/// <summary>
/// Plappy4ALL's own log, for sending along with a report. Lines are written from a task, so a slow disk never holds up a frame; what is left is
/// written when the plugin unloads. Any thread.
/// </summary>
internal sealed class DiagnosticFile : IDisposable
{
    private const long MaxSize = 2 * 1024 * 1024;

    // Guard the lines not written yet, and the file. Flush takes file first, then gate; nothing takes them the other way round.
    private readonly object gate = new(), file = new();
    private readonly IPluginLog log;
    private readonly string path;
    private readonly StringBuilder waiting = new();
    private bool writing, warned;

    public DiagnosticFile(string directory, IPluginLog log)
    {
        this.log = log;
        path = Path.Combine(directory, "diagnostics.log");
    }

    public void Write(string message, Exception? error = null)
    {
        lock (gate)
        {
            waiting.Append($"[{DateTimeOffset.Now:O}] ").AppendLine(message);
            if (error != null)
                waiting.AppendLine(error.ToString());
            if (writing)
                return;
            writing = true;
        }
        _ = Task.Run(Flush);
    }

    private void Flush()
    {
        lock (file)
        {
            string text;
            lock (gate)
            {
                text = waiting.ToString();
                waiting.Clear();
                writing = false;
            }
            if (text.Length == 0)
                return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                // One older file is kept beside it, so it never grows for good.
                if (new FileInfo(path) is { Exists: true, Length: > MaxSize })
                    File.Move(path, Path.ChangeExtension(path, ".old.log"), true);
                File.AppendAllText(path, text);
                warned = false;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                if (!warned)
                    log.Warning(e, "[Plappy4ALL] Could not write the diagnostic file.");
                warned = true;
            }
        }
    }

    public void Dispose() => Flush();
}
