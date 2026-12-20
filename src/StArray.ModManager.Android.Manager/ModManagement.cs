using StArray.ModManager.Android.Manager;
using Android.Content;
using Android.Util;
using StArray.ModManager.Android.Hosting;
using StArray.ModManager.Hosting;
using StArray.ModManager.Mods;
using Uri = Android.Net.Uri;

namespace StArray.ModManager.Mobile;

internal sealed partial class ModManagement(Context context, Func<Task<Uri?>> pickFile, IServiceProvider applicationServices)
    : IAndroidManager
{
    public IAndroidManagerPanel CreatePanel(float density) => new ModManagerPanel(this, density);

    private readonly DirectoryModSource _source = new(AdoFaiModManagerBootstrap.ModDirectory);
    private readonly ISharedPreferences _preferences = context.GetSharedPreferences("mod-manager", FileCreationMode.Private)!;

    public void Initialize() => Run(async () =>
    {
        if (!AdoFaiModManagerBootstrap.IsEnabled)
        {
            Status = "Mod Manager disabled: create ADOFAI/enable_mod_manager";
            return;
        }
        _disabled = new HashSet<string>(_preferences.GetStringSet("disabled", Array.Empty<string>())!,
            StringComparer.Ordinal);
        UiScale = Math.Clamp(_preferences.GetFloat("ui-scale", 1), 0.85f, 1.5f);
        ScrollbarWidth = Math.Clamp(_preferences.GetFloat("scrollbar-width", 16), 12, 28);
        GrabSize = Math.Clamp(_preferences.GetFloat("grab-size", 20), 16, 36);
        await StartHost();
    });

    public void Import() => Run(async () =>
    {
        var uri = await pickFile();
        if (uri is null || _closing) return;
        var name = await Task.Run(() => ModPackageImport.Install(context.ContentResolver!, uri, DirectoryPath));
        AddLog($"Installed {name}");
        await Scan();
        await ReloadIfActive();
        Status = $"Installed {name}";
    });

    private async Task StoreSelection(HashSet<string> disabled)
    {
        using var edit = _preferences.Edit()!;
        edit.PutStringSet("disabled", disabled);
        if (!await Task.Run(edit.Commit))
            throw new IOException("Could not save the Mod selection.");
    }

    public void SaveSettings() => Run(async () =>
    {
        using var edit = _preferences.Edit()!;
        edit.PutFloat("ui-scale", UiScale);
        edit.PutFloat("scrollbar-width", ScrollbarWidth);
        edit.PutFloat("grab-size", GrabSize);
        if (!await Task.Run(edit.Commit))
            throw new IOException("Could not save the interface settings.");
        Status = "Settings saved";
        AddLog(Status);
    });

    private ModManagerHostBuilder CreateBuilder(IModSource selection) =>
        AndroidHostServices.CreateBuilderWithModSource(context, selection, applicationServices);

    private static void WriteLog(string message, Exception? error) =>
        Log.WriteLine(error is null ? LogPriority.Info : LogPriority.Error, ManagerFactory.LogTag,
            error is null ? message : $"{message}: {error}");
}
