using Android.App;
using Android.OS;
using Android.Util;
using Android.Widget;
using StArray.ModManager.Android.Interop;
using StArray.ModManager.Runtime;

namespace CrossPlatformMod;

internal static class Platform
{
    public static string Read(IModContext context)
    {
        var report = $"Android API {(int)Build.VERSION.SdkInt}, app {Application.Context.PackageName}";
        var dexPath = Path.Combine(context.ModDirectory, "classes.dex");
        if (File.Exists(dexPath))
            report += System.Environment.NewLine + ReadFromDex(dexPath);
        Log.Info("CrossPlatformMod", report);
        return report;
    }

    public static void RegisterClickExample(IModContext context)
    {
        // The EGL sample supplies this view. The headless AAR sample can still run the API probe.
        if (context.Services.GetService(typeof(LinearLayout)) is LinearLayout controls)
        {
            var example = context.Own(new ClickExample(controls));
            example.Attach();
        }
    }

    private sealed class ClickExample(LinearLayout controls) : IDisposable
    {
        private readonly Handler _ui = new(Looper.MainLooper!);
        private Button? _button;
        private int _clicks;
        private int _disposed;

        public void Attach()
        {
            if (!_ui.Post(() =>
            {
                if (Volatile.Read(ref _disposed) != 0) return;
                _button = new Button(controls.Context!) { Text = "Test Android OnClick" };
                _button.SetAllCaps(false);
                // The binding supplies View.OnClickListener and forwards onClick to this event.
                _button.Click += OnClick;
                controls.AddView(_button);
            }))
                throw new InvalidOperationException("The Android main looper is unavailable.");
        }

        private void OnClick(object? sender, EventArgs args)
        {
            if (Volatile.Read(ref _disposed) != 0 || sender is not Button button) return;
            button.Text = $"Android OnClick: {++_clicks}";
            Log.Info("CrossPlatformMod", $"Android OnClick invoked ({_clicks}).");
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _ui.Post(() =>
            {
                if (_button is { } button)
                {
                    button.Click -= OnClick;
                    controls.RemoveView(button);
                    button.Dispose();
                    _button = null;
                }
                _ui.Dispose();
            });
        }
    }

    private static string ReadFromDex(string dexPath)
    {
        // This call is synchronous. Dispose the Java peers in reverse order when done.
        using var loader = AndroidModDex.Load(File.ReadAllBytes(dexPath));
        using var entry = loader.LoadClass("com.starray.modmanager.samples.crossplatform.DeviceInfo")
            ?? throw new InvalidDataException("DeviceInfo is missing from the Mod DEX.");
        using var method = entry.GetMethod("manufacturer", [])
            ?? throw new InvalidDataException("DeviceInfo.manufacturer() is missing.");
        using var result = method.Invoke(null, []);
        return $"Optional DEX manufacturer: {result}";
    }
}
