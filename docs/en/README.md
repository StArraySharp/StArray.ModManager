# StArray.ModManager documentation

[简体中文](../zh/README.md)

## Build and verify

Install .NET SDK 11.0.100 or a later patch in the same feature band, and the .NET 10 runtime. The full solution also requires the .NET 11 Android workload, the Android SDK, and JDK 17. [Seam source setup](SEAM.md) · [Android prerequisites](ANDROID.md)

Run these commands from the repository root. On Windows, use MSYS2 Bash.

```bash
dotnet build StArray.ModManager.slnx -c Release
dotnet test tests/StArray.ModManager.Remake.Tests -c Release
dotnet run --project samples/HeadlessHost -c Release -- --once
```

Use the test project and `HeadlessHost` independently of the Android workload. The `HeadlessHost` build copies `HelloMod`, then the host loads it and exits when invoked with `--once`. [Sample index](../../samples/INTEGRATIONS.md)

## Release DLL archive

With the build prerequisites above and Python 3, run `python tools/package_dlls.py 2.0.0` from the repository root. The script builds the Release binaries and writes `artifacts/release/StArray.ModManager-2.0.0.zip` with `core/`, `android/`, `linux/`, `windows/`, and `analyzer/` at the archive root. `android/ref/` contains the Android workload's compile-time `Mono.Android.dll` and `Java.Interop.dll`. The app supplies their runtime implementations.

Push a version tag such as `2.0.0` or `v2.0.0`, or run **Build DLL archive** manually and enter a version. Download the ZIP from **Artifacts** on the Actions run. Attach that ZIP manually when creating a GitHub Release. [Build workflow](../../.github/workflows/build-dlls.yml)

## Integration guides

| Scenario | Guide |
| --- | --- |
| Windows Corehold deployment, arguments, and lifecycle | [Corehold](COREHOLD.md) |
| Graphics integration and ImGui on Windows, Linux, and Android | [Graphics](GRAPHICS.md) |
| Android managed hosting, Java bridge, and AAR packaging | [Android](ANDROID.md) |
| Unity Mono / IL2CPP reflection and main-thread scheduling | [Unity backend](UNITY.md) |
| Native hook lifecycle and thread coordination | [Seam](SEAM.md) |
| Declare Mod hooks with attributes and a source generator | [Attribute-based hooks](HOOKS.md) |
