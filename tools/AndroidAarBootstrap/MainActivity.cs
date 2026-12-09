using Android.App;
using Android.OS;
using Android.Widget;
using StArray.ModManager.Android.Hosting;

namespace StArray.ModManager.AndroidAarBootstrap;

[Activity(Label = "StArray ModManager AAR Bootstrap", MainLauncher = true)]
public sealed class MainActivity : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var bridge = new AndroidModManagerBridge();
        var state = new TextView(this) { Text = $"AAR bridge ready: {bridge.GetState()}" };
        var start = new Button(this) { Text = "Start ModManager" };
        var stop = new Button(this) { Text = "Stop ModManager" };
        start.Click += async (_, _) => state.Text = await Task.Run(() => bridge.Start(this, null));
        stop.Click += async (_, _) => state.Text = await Task.Run(bridge.Stop);
        var layout = new LinearLayout(this) { Orientation = Orientation.Vertical };
        layout.AddView(state);
        layout.AddView(start);
        layout.AddView(stop);
        SetContentView(layout);
    }
}
