using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using StArray.ModManager.Hosting;

namespace StArray.ModManager.Samples.LinuxPreload;

/// <summary>Headless in-process entry invoked by a hostfxr-based native shim.</summary>
public static class PreloadEntry
{
    private static readonly object Gate = new();
    private static ModManagerHost? _host;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    public static int Start()
    {
        lock (Gate)
        {
            if (_host is not null) return 0;
            try
            {
                var root = Environment.GetEnvironmentVariable("MODMANAGER_PRELOAD_DIR");
                if (string.IsNullOrWhiteSpace(root))
                    throw new InvalidOperationException("MODMANAGER_PRELOAD_DIR is required.");
                root = Path.GetFullPath(root);
                var mods = Path.Combine(root, "mods");
                var data = Path.Combine(root, "data");
                Directory.CreateDirectory(mods);
                Directory.CreateDirectory(data);
                var host = ModManagerHost.CreateBuilder(root)
                    .AddModDirectory(mods)
                    .UseModDataDirectory(data)
                    .UseDiagnostics((message, error) => Log(root, message, error))
                    .Build();
                host.StartAsync().GetAwaiter().GetResult();
                _host = host;
                Log(root, $"Host started with {host.Mods.Count} Mod(s).", null);
                return 0;
            }
            catch (Exception error)
            {
                if (Environment.GetEnvironmentVariable("MODMANAGER_PRELOAD_DIR") is { } path)
                    Log(path, "Host startup failed.", error);
                return 1;
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    public static int Stop()
    {
        lock (Gate)
        {
            if (_host is null) return 0;
            try
            {
                _host.DisposeAsync().AsTask().GetAwaiter().GetResult();
                _host = null;
                return 0;
            }
            catch (Exception error)
            {
                if (Environment.GetEnvironmentVariable("MODMANAGER_PRELOAD_DIR") is { } path)
                    Log(path, "Host shutdown failed.", error);
                return 2;
            }
        }
    }

    private static void Log(string root, string message, Exception? error)
    {
        try
        {
            File.AppendAllText(Path.Combine(root, "preload.log"),
                $"[{DateTimeOffset.Now:O}] {message}{Environment.NewLine}{error}{Environment.NewLine}");
        }
        catch { }
    }
}
