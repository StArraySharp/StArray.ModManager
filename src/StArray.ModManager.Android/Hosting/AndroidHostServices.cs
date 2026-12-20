using Android.Content;
using Android.Util;
using StArray.ModManager.Backend.Common.Hooks;
using StArray.ModManager.Hosting;
using StArray.ModManager.Mods;

namespace StArray.ModManager.Android.Hosting;

/// <summary>App-private paths and lazy native services for a .NET for Android embedding application.</summary>
public static class AndroidHostServices
{
    /// <summary>Creates a headless builder using the application's existing CLR. Graphics remain opt-in.</summary>
    public static ModManagerHostBuilder CreateBuilder(Context context, string? modDirectory = null,
        ISeamPatchCoordinator? patchCoordinator = null, IServiceProvider? applicationServices = null)
    {
        var root = GetFilesDirectory(context);
        return CreateAppBuilder(context, root, patchCoordinator, applicationServices)
            .AddModDirectory(modDirectory ?? AdoFaiModManagerBootstrap.ModDirectory);
    }

    /// <summary>Uses the supplied discovery source with the default Android services and storage.</summary>
    public static ModManagerHostBuilder CreateBuilderWithModSource(Context context, IModSource source) =>
        CreateBuilderWithModSource(context, source, applicationServices: null);

    /// <summary>Uses the supplied discovery source and application-owned services.</summary>
    public static ModManagerHostBuilder CreateBuilderWithModSource(Context context, IModSource source,
        IServiceProvider? applicationServices) =>
        CreateAppBuilder(context, GetFilesDirectory(context), null, applicationServices).AddModSource(source);

    private static string GetFilesDirectory(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.FilesDir?.AbsolutePath ?? throw new InvalidOperationException("The Android app has no files directory.");
    }

    private static ModManagerHostBuilder CreateAppBuilder(Context context, string root, ISeamPatchCoordinator? patchCoordinator,
        IServiceProvider? applicationServices) =>
        ModManagerHost.CreateBuilder(root)
            .UseModDataDirectory(Path.Combine(root, "mod-data"))
            .UseModInstallDirectory(Path.Combine(root, "mods"))
            .UseNativeLibraryCacheDirectory(Path.Combine(context.CacheDir?.AbsolutePath ??
                throw new InvalidOperationException("The Android app has no cache directory."), "mod-native"))
            .UseServices(new NativeServices(patchCoordinator, applicationServices))
            .ShareAssembly(typeof(AndroidHostServices).Assembly)
            // A collectible Mod must use the application's Java peer/type identities.
            .ShareAssembly(typeof(global::Android.App.Activity).Assembly)
            .ShareAssembly(typeof(Java.Interop.JniEnvironment).Assembly)
            .UseDiagnostics((message, error) => Log.WriteLine(error is null ? LogPriority.Info : LogPriority.Error,
                "StArray.ModManager", error is null ? message : message + Environment.NewLine + error));
    private sealed class NativeServices(ISeamPatchCoordinator? coordinator, IServiceProvider? applicationServices) : IServiceProvider
    {
        private readonly Lazy<INativeHookFactory> _hooks = new(() => new SeamNativeHookFactory(coordinator));
        public object? GetService(Type serviceType) => applicationServices?.GetService(serviceType) ??
            (serviceType == typeof(INativeHookFactory) ? _hooks.Value : null);
    }
}
