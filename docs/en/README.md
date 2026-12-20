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

## Release archive

With the build prerequisites above, Python 3, `zip`, and `unzip`, run `python tools/package_dlls.py 2.0.0` from the repository root in Bash. The script builds the Release DLLs and Android AAR and writes `artifacts/release/StArray.ModManager-2.0.0.zip` with `core/`, `android/`, `linux/`, `windows/`, and `analyzer/` at the archive root, together with the full `LICENSE` and `COPYING` texts.

Java and Kotlin apps can use `android/StArray.ModManager.Android.net11-coreclr-arm64.aar` through Gradle. `android/ref/` contains the Android workload's compile-time `Mono.Android.dll` and `Java.Interop.dll`. The app supplies their runtime implementations. [Android integration guide](ANDROID.md)

Push a version tag such as `2.0.0` or `v2.0.0`, or run **Build release archive** manually and enter a version. Download the ZIP from **Artifacts** on the Actions run. Attach that ZIP manually when creating a GitHub Release. [Build workflow](../../.github/workflows/build-dlls.yml)

Pull requests and pushes to main run tests, build the iOS managed project and run the headless sample on Windows and Linux. Tagged and manual builds must pass both jobs before packaging.

## Integration guides

| Scenario | Guide |
| --- | --- |
| Moving from 1.x, legacy updates and compatibility | [Migration guide](MIGRATION.md) |
| iOS ARM64, CoreCLR JIT and Metal (experimental, packaged separately) | [iOS sample](../../samples/iOSApp/README.md) |
| Windows Corehold deployment, arguments, and lifecycle | [Corehold](COREHOLD.md) |
| Graphics integration and ImGui on Windows, Linux, and Android | [Graphics](GRAPHICS.md) |
| Android managed hosting, Java bridge, and AAR packaging | [Android](ANDROID.md) |
| Unity Mono / IL2CPP reflection and main-thread scheduling | [Unity backend](UNITY.md) |
| Native hook lifecycle and thread coordination | [Seam](SEAM.md) |
| Declare Mod hooks with attributes and a source generator | [Attribute-based hooks](HOOKS.md) |

## License

This project is licensed under the [GNU Lesser General Public License, version 3 (LGPL-3.0-only)](../../LICENSE); the SPDX identifier is `LGPL-3.0-only`.

LGPLv3 builds on the terms of the [GNU General Public License, version 3 (GPL-3.0-only)](../../COPYING) and adds the additional permissions of LGPLv3. When distributing this project or derivative works, comply with those terms and include the full [LGPLv3](../../LICENSE) and [GPLv3](../../COPYING) texts. Third-party dependencies retain their own licenses.
