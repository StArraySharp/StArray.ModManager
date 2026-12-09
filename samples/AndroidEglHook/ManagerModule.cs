using System.Runtime.Loader;
using Android.Content;
using Android.Util;
using StArray.ModManager.Android.Hosting;
using StArray.ModManager.Android.Manager;
using Uri = Android.Net.Uri;

namespace AndroidEglHook;

internal static class ManagerModule
{
    private const string ModuleName = "StArray.ModManager.Android.Manager";
    private const string FactoryName = ModuleName + ".ManagerFactory";
    private static Func<Context, Func<Task<Uri?>>, IServiceProvider, IAndroidManager>? _create;

    // Called on the Activity UI thread. Keep the chosen version for the life of this process.
    public static IAndroidManager Create(Context application, Func<Task<Uri?>> pickModFile,
        IServiceProvider services)
    {
        if (_create is not null) return _create(application, pickModFile, services);

        var path = Path.Combine(application.FilesDir!.AbsolutePath!, "manager-update", ModuleName + ".dll");
        if (File.Exists(path))
        {
            var loadContext = new AssemblyLoadContext("Android manager update", isCollectible: true);
            try
            {
                using var stream = File.OpenRead(path);
                var assembly = loadContext.LoadFromStream(stream);
                if (assembly.GetName().Name != ModuleName ||
                    Activator.CreateInstance(assembly.GetType(FactoryName, throwOnError: true)!)
                        is not IAndroidManagerFactoryV1 factory)
                    throw new InvalidDataException("The update does not implement the manager V1 contract.");

                var manager = factory.Create(application, pickModFile, services);
                _create = factory.Create;
                Log.Info(MainActivity.LogTag, "Using external Android manager module.");
                return manager;
            }
            catch (Exception error)
            {
                loadContext.Unload();
                Log.Warn(MainActivity.LogTag, $"Could not activate the Android manager update: {error.Message}");
            }
        }

        _create = new ManagerFactory().Create;
        Log.Info(MainActivity.LogTag, "Using built-in Android manager module.");
        return _create(application, pickModFile, services);
    }
}
