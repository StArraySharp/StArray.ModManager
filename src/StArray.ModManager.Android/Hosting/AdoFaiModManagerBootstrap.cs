using System.IO;
using Android.OS;
using AndroidEnvironment = Android.OS.Environment;

namespace StArray.ModManager.Android.Hosting;

/// <summary>ADOFAI's shared-storage paths for the Android Mod Manager.</summary>
public static class AdoFaiModManagerBootstrap
{
    private const string RootName = "ADOFAI";
    private const string ManagerName = "ModManager";
    private const string ModsName = "mods";
    private const string EnableFileName = "enable_mod_manager";

    public static string AdoFaiDirectory => Path.Combine(AndroidEnvironment.ExternalStorageDirectory!.AbsolutePath!, RootName);
    public static string ModDirectory => Path.Combine(AdoFaiDirectory, ManagerName, ModsName);
    public static string EnableMarkerPath => Path.Combine(AdoFaiDirectory, EnableFileName);
    public static bool IsEnabled => File.Exists(EnableMarkerPath);
}
