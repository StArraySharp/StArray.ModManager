using StArray.ModManager.Mobile;
using Android.Content;
using StArray.ModManager.Android.Hosting;
using Uri = Android.Net.Uri;

namespace StArray.ModManager.Android.Manager;

public sealed class ManagerFactory : IAndroidManagerFactoryV1
{
    internal const string LogTag = "ModManagerEglSample";

    public async Task<IAndroidManager> StartAsync(Context application, IServiceProvider services, AndroidManagerPaths paths)
    {
        var manager = new ModManagement(application, static () => Task.FromResult<Uri?>(null), services, paths);
        try
        {
            await manager.InitializeAsync();
            return manager;
        }
        catch
        {
            await manager.DisposeAsync();
            throw;
        }
    }

    public IAndroidManager Create(Context application, Func<Task<Uri?>> pickModFile, IServiceProvider services) =>
        new ModManagement(application, pickModFile, services,
            services.GetService(typeof(AndroidManagerPaths)) as AndroidManagerPaths);
}
