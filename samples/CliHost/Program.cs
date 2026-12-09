using StArray.ModManager.Hosting;

// This is the same embedding shape on Windows, Linux and macOS. The process
// remains responsible for its own console, signals and working directory.
var options = CliOptions.Parse(args);
await using var host = ModManagerHost.CreateBuilder(options.BaseDirectory)
    .AddModDirectory(options.ModDirectory)
    .UseModDataDirectory(options.DataDirectory)
    .UseModInstallDirectory(options.InstallDirectory)
    .UseDiagnostics((message, error) =>
        Console.Error.WriteLine(error is null ? message : $"{message}\n{error}"))
    .Build();

await host.StartAsync();
PrintState(host);

if (!options.Once)
{
    using var cancellation = new CancellationTokenSource();
    ConsoleCancelEventHandler handler = (_, eventArgs) =>
    {
        eventArgs.Cancel = true;
        cancellation.Cancel();
    };
    Console.CancelKeyPress += handler;
    try
    {
        Console.WriteLine("ModManager is running. Press Ctrl+C to stop.");
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellation.Token);
    }
    catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    finally { Console.CancelKeyPress -= handler; }
}

await host.StopAsync();

static void PrintState(ModManagerHost host)
{
    Console.WriteLine($"Host: {host.State}");
    foreach (var mod in host.Mods)
        Console.WriteLine($"Mod: {mod.Id} {mod.Version} ({mod.Directory})");
}

internal sealed record CliOptions(
    string BaseDirectory,
    string ModDirectory,
    string DataDirectory,
    string InstallDirectory,
    bool Once)
{
    public static CliOptions Parse(string[] args)
    {
        var baseDirectory = AppContext.BaseDirectory;
        string? mods = null;
        string? data = null;
        string? install = null;
        var once = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--once":
                    once = true;
                    break;
                case "--base":
                    baseDirectory = FullPath(Next(args, ref i));
                    break;
                case "--mods":
                    mods = Next(args, ref i);
                    break;
                case "--data":
                    data = Next(args, ref i);
                    break;
                case "--install":
                    install = Next(args, ref i);
                    break;
                case "--help":
                case "-h":
                    PrintHelp();
                    Environment.Exit(0);
                    break;
                default:
                    throw new ArgumentException($"Unknown option '{args[i]}'. Use --help for usage.");
            }
        }

        baseDirectory = FullPath(baseDirectory);
        string Resolve(string? value, string fallback) =>
            Path.GetFullPath(value ?? fallback, baseDirectory);
        var modDirectory = Resolve(mods, "Mods");
        var dataDirectory = Resolve(data, "ModData");
        var installDirectory = Resolve(install, modDirectory);
        Directory.CreateDirectory(baseDirectory);
        Directory.CreateDirectory(modDirectory);
        Directory.CreateDirectory(dataDirectory);
        Directory.CreateDirectory(installDirectory);
        return new(baseDirectory, modDirectory, dataDirectory, installDirectory, once);
    }

    private static string Next(string[] args, ref int index)
    {
        if (++index >= args.Length || string.IsNullOrWhiteSpace(args[index]))
            throw new ArgumentException($"{args[index - 1]} requires a value.");
        return args[index];
    }

    private static string FullPath(string value) => Path.GetFullPath(value);

    private static void PrintHelp() => Console.WriteLine("""
        StArray.ModManager cross-platform CLI host

        Usage: dotnet StArray.ModManager.CliHost.dll [options]
          --base <dir>       Host base directory (default: application directory)
          --mods <dir>       Mod search directory (default: <base>/Mods)
          --data <dir>       Mod data directory (default: <base>/ModData)
          --install <dir>    Recorded install target (default: --mods directory)
          --once             Start, print state, and stop immediately
          --help             Show this help

        The CLI host does not install graphics hooks or take over stdin/stdout.
        """);
}
