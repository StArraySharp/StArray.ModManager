using StArray.ModManager.Hosting;

await using var host = ModManagerHost.CreateBuilder(AppContext.BaseDirectory)
    .AddModDirectory("Mods")
    .UseModDataDirectory("ModData")
    .UseDiagnostics((message, error) => Console.Error.WriteLine($"{message} {error}"))
    .Build();

await host.StartAsync();
foreach (var mod in host.Mods) Console.WriteLine($"Loaded {mod.Id} {mod.Version}");
if (!args.Contains("--once", StringComparer.Ordinal))
{
    using var cancellation = new CancellationTokenSource();
    ConsoleCancelEventHandler handler = (_, e) => { e.Cancel = true; cancellation.Cancel(); };
    Console.CancelKeyPress += handler;
    try
    {
        Console.WriteLine("Press Ctrl+C to stop.");
        try { await Task.Delay(Timeout.InfiniteTimeSpan, cancellation.Token); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    }
    finally { Console.CancelKeyPress -= handler; }
}
await host.StopAsync();
