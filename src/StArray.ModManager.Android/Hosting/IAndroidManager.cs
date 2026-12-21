using Android.Content;
using Uri = Android.Net.Uri;

namespace StArray.ModManager.Android.Hosting;

/// <summary>Optional locations supplied by an app that owns its own Mod installation.</summary>
public sealed record AndroidManagerPaths(string ModDirectory, string StateDirectory, string ImGuiDirectory)
{
    public bool UseLegacySelection { get; init; }
}

/// <summary>Version 1 of the APK-owned contract for a replaceable Android manager.</summary>
public interface IAndroidManagerFactoryV1
{
    IAndroidManager Create(Context application, Func<Task<Uri?>> pickModFile, IServiceProvider services);
}

public interface IAndroidManager : IAsyncDisposable
{
    void Initialize();
    IAndroidManagerPanel CreatePanel(float density);
}

public interface IAndroidManagerPanel
{
    void InitializeStyle();
    void Draw();
}
