using Android.Content;
using Android.Runtime;
using Android.Util;
using Java.Interop;
using SeamCore;
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.Hosting;

namespace StArray.ModManager.Android.Hosting;

/// <summary>Small Java-callable bridge for embedding the manager AAR in a host application.</summary>
[Register("com/starray/modmanager/AndroidModManager")]
public sealed class AndroidModManagerBridge : Java.Lang.Object
{
    private ModManagerHost? _host;
    private AndroidEglHookController? _egl;
    private SeamCooperativeCoordinator? _coordinator;

    /// <summary>Starts a host using the application's private directories and the requested Mod root.</summary>
    public string Start(Context context, string? modDirectory)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_host is not null) throw new InvalidOperationException("This bridge already owns a running Host.");
        if (!AdoFaiModManagerBootstrap.IsEnabled)
            return "Disabled";
        _coordinator = new SeamCooperativeCoordinator();
        _host = AndroidHostServices.CreateBuilder(context, modDirectory ?? AdoFaiModManagerBootstrap.ModDirectory,
            _coordinator).Build();
        _host.StartAsync().GetAwaiter().GetResult();
        return _host.State.ToString();
    }

    /// <summary>Stops and releases this bridge's Host. Call from a worker thread.</summary>
    public string Stop()
    {
        _egl?.Dispose();
        _egl = null;
        var host = _host;
        if (host is null) return "Stopped";
        host.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _host = null;
        _coordinator?.Dispose();
        _coordinator = null;
        return "Stopped";
    }

    /// <summary>Starts the manager and installs the process EGL interception.</summary>
    public string StartEgl(Context context, string? modDirectory)
    {
        var state = Start(context, modDirectory);
        if (state.StartsWith("Error: ", StringComparison.Ordinal) || state == "Disabled") return state;
        var hooks = new SeamNativeHookFactory(_coordinator);
        _egl ??= new AndroidEglHookController(hooks,
            diagnostic: error => Log.Error("StArray.ModManager", error.ToString()));
        return state;
    }

    [Export("getState")]
    public string GetState() => _host?.State.ToString() ?? "NotStarted";

    [Export("start")]
    public string StartFromJava(Context context, string? modDirectory) =>
        ReportJavaResult(() => Start(context, modDirectory));

    [Export("startEgl")]
    public string StartEglFromJava(Context context, string? modDirectory) =>
        ReportJavaResult(() => StartEgl(context, modDirectory));

    [Export("stop")]
    public string StopFromJava() => ReportJavaResult(Stop);

    private static string ReportJavaResult(Func<string> operation)
    {
        try { return operation(); }
        catch (Exception error)
        {
            Log.Error("StArray.ModManager", error.ToString());
            return "Error: " + error.Message;
        }
    }
}
