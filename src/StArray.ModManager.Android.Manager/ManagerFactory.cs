using StArray.ModManager.Mobile;
using Android.Content;
using StArray.ModManager.Android.Hosting;
using Uri = Android.Net.Uri;

namespace StArray.ModManager.Android.Manager;

public sealed class ManagerFactory : IAndroidManagerFactoryV1
{
    internal const string LogTag = "ModManagerEglSample";

    public IAndroidManager Create(Context application, Func<Task<Uri?>> pickModFile, IServiceProvider services) =>
        new ModManagement(application, pickModFile, services);
}
