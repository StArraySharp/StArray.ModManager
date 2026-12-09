using System.Runtime.InteropServices;
using System.Text;

namespace StArray.ModManager.Windows.Bootstrap;

internal sealed class CoreholdLog : IDisposable
{
    private readonly object _gate = new();
    private StreamWriter? _writer;

    internal CoreholdLog(string? path)
    {
        if (path is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false))
        { AutoFlush = true };
    }

    internal void Write(string message, Exception? error = null)
    {
        string text = $"[{DateTimeOffset.UtcNow:O}] {message}{(error is null ? "" : Environment.NewLine + error)}";
        Debug(text);
        lock (_gate)
            try { _writer?.WriteLine(text); } catch (Exception loggingError) { Debug(loggingError.Message); }
    }

    internal static void Debug(string text)
    {
        if (!OperatingSystem.IsWindows()) return;
        try { OutputDebugStringW("[ModManager/Corehold] " + text + Environment.NewLine); } catch { }
    }

    public void Dispose()
    { lock (_gate) { _writer?.Dispose(); _writer = null; } }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern void OutputDebugStringW(string output);
}
