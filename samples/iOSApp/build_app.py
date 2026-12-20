#!/usr/bin/env python3
"""Stage or build the unsigned iOS ARM64 Mod Manager sample."""

import argparse
import plistlib
import shutil
import subprocess
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo


SAMPLE = Path(__file__).resolve().parent
ROOT = SAMPLE.parents[1]
MANAGED = ROOT / "src/StArray.ModManager.iOS"
HELLO_MOD = ROOT / "samples/HelloMod"
RID = "runtimes/ios-arm64/"
MIN_IOS = "15.0"


def build_target(project):
    project_file = project / (project.name + ".csproj")
    subprocess.run(["dotnet", "build", str(project_file), "-c", "Release"], cwd=ROOT, check=True)
    output = subprocess.check_output(
        ["dotnet", "msbuild", str(project_file), "-nologo", "-p:Configuration=Release", "-getProperty:TargetPath"],
        cwd=ROOT, text=True).strip()
    # Windows dotnet returns a drive path even to the POSIX Python shipped by MSYS2.
    if sys.platform in {"msys", "cygwin"}:
        output = subprocess.check_output(["cygpath", "-u", output], text=True).strip()
    target = Path(output)
    if not target.is_file():
        raise FileNotFoundError(f"{project_file} did not produce the expected assembly {target}")
    return target


def stage_runtime(package, coreclr, jit, app, host, hello):
    managed = app / "managed"
    frameworks = app / "Frameworks"
    managed.mkdir()
    frameworks.mkdir()
    with ZipFile(package) as archive:
        bcl = RID + "lib/net11.0/"
        native = RID + "native/"
        archive.getinfo(bcl + "System.Private.CoreLib.dll")
        for entry in archive.namelist():
            path = Path(entry)
            if entry.startswith(bcl) and path.suffix == ".dll":
                (managed / path.name).write_bytes(archive.read(entry))
            elif entry.startswith(native) and path.name.startswith("libSystem.") and path.suffix == ".dylib":
                (frameworks / path.name).write_bytes(archive.read(entry))
        for name in ("LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT"):
            (app / ("dotnet-" + name)).write_bytes(archive.read(name))

    shutil.copyfile(coreclr, frameworks / "libcoreclr.dylib")
    if jit:
        shutil.copyfile(jit, frameworks / "libclrjit.dylib")
    for name in ("StArray.ModManager.iOS", "StArray.ModManager", "StArray.ModManager.Backend.Common", "Seam", "Iced"):
        shutil.copyfile(host.parent / (name + ".dll"), managed / (name + ".dll"))
    sample_mods = app / "sample-mods"
    sample_mods.mkdir()
    shutil.copyfile(hello, sample_mods / "HelloMod.dll")


def stage_imgui(args, app, temp):
    source = args.imgui4net.resolve()
    imgui = source / "imgui"
    if "IMGUI_VERSION_NUM   19310" not in (imgui / "imgui.h").read_text(encoding="utf-8"):
        raise ValueError("ImGui4NET and Dear ImGui 1.93.1 are required")
    shutil.copyfile(imgui / "LICENSE.txt", app / "imgui-LICENSE.txt")
    shutil.copyfile(source / "LICENSE", app / "ImGui4NET-LICENSE.txt")

    # 1.93.1 guards Darwin ARM64 variadic calls with IsMacOS(). This copy is
    # exclusively for the device IPA, including CoreCLR builds reporting Unix.
    bindings = temp / "bindings"
    shutil.copytree(source / "src/ImGui4NET", bindings,
                    ignore=shutil.ignore_patterns("bin", "obj", "runtimes"))
    for name in ("methods.cs", "ImGuiTextBuffer.cs"):
        file = bindings / "Generated" / name
        code = file.read_text(encoding="utf-8").replace("System.OperatingSystem.IsMacOS() && ", "")
        file.write_text(code, encoding="utf-8")
    subprocess.run(["dotnet", "build", str(bindings), "-c", "Release", "-p:Version=1.93.1.0",
                    "-p:TargetFramework=net10.0"], cwd=ROOT, check=True)
    shutil.copyfile(bindings / "bin/Release/net10.0/ImGui4NET.dll", app / "managed/ImGui4NET.dll")

    library = app / "Frameworks/libimgui.dylib"
    # The generated imports use Windows size_t mangling. Export aliases for
    # Darwin's LP64 names, including InputTextWithHint and ImGui::MemAlloc.
    aliases = [sys.executable, str(source / "tools/lp64-aliases.py"),
               "--entrypoints", str(bindings / "Generated"), "--library", str(library)]
    if args.imgui_dylib:
        shutil.copyfile(args.imgui_dylib, library)
        if subprocess.check_output(aliases + ["--format", "list"]).strip():
            raise ValueError("Re-link libimgui.dylib with ImGui4NET LP64 aliases")
    if not args.sdk:
        return
    command = [args.clang, "-target", f"arm64-apple-ios{MIN_IOS}", "-isysroot", str(args.sdk.resolve()),
               "-std=c++17", "-O2", "-DNDEBUG", "-I", str(imgui), "-fobjc-arc", "-lc++",
               "-framework", "Foundation", "-framework", "QuartzCore", "-framework", "Metal"]
    if args.lld:
        command.append("-fuse-ld=lld")
    if not args.imgui_dylib:
        sources = [str(imgui / ("imgui" + suffix + ".cpp")) for suffix in ("", "_draw", "_tables", "_widgets", "_demo")]
        link = command + sources + [str(imgui / "backends/imgui_impl_metal.mm"), "-dynamiclib",
                       "-install_name", "@rpath/libimgui.dylib", "-o", str(library)]
        subprocess.run(link, check=True)
        asm = temp / "aliases.s"
        subprocess.run(aliases + ["--format", "asm", "--output", str(asm)], check=True)
        obj = temp / "aliases.o"
        subprocess.run(command[:5] + ["-c", str(asm), "-o", str(obj)], check=True)
        subprocess.run(link + [str(obj)], check=True)
    subprocess.run(command + [str(SAMPLE / "main.mm"), str(library), "-framework", "UIKit",
                   "-framework", "CoreText", "-framework", "CoreFoundation",
                   "-framework", "MetalKit", "-framework", "UniformTypeIdentifiers", "-framework", "CoreGraphics",
                   "-Wl,-rpath,@executable_path/Frameworks", "-o", str(app / "ModManager")], check=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--imgui4net", type=Path, default=ROOT.parent / "ImGui4NET")
    parser.add_argument("--imgui-dylib", type=Path, help="Prebuilt iOS libimgui.dylib including Metal")
    parser.add_argument("--coreclr", type=Path, required=True)
    parser.add_argument("--bcl", type=Path, required=True)
    parser.add_argument("--clrjit", type=Path, help="Optional companion JIT from the same CoreCLR build")
    parser.add_argument("--output", type=Path, required=True, help="New .app directory")
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--sdk", type=Path, help="Path to iPhoneOS.sdk")
    mode.add_argument("--executable", type=Path, help="ARM64 iOS executable built from main.mm")
    mode.add_argument("--stage-only", action="store_true", help="Stage resources without compiling the native executable")
    parser.add_argument("--clang", default="clang++")
    parser.add_argument("--lld", action="store_true", help="Use ld64.lld through Clang")
    parser.add_argument("--ipa", action="store_true", help="Also write an unsigned IPA next to the .app")
    args = parser.parse_args()
    if args.executable and not args.imgui_dylib:
        parser.error("--executable requires --imgui-dylib")
    if args.output.suffix != ".app" or args.output.exists():
        parser.error("--output must be a new .app directory")
    if args.sdk and not (args.sdk / "System/Library/Frameworks/UIKit.framework").is_dir():
        parser.error("--sdk must point to an iPhoneOS SDK containing UIKit")
    ipa = args.output.resolve().with_suffix(".ipa")
    if args.ipa and (args.stage_only or ipa.exists()):
        parser.error("--ipa requires an executable and a new IPA path")

    host = build_target(MANAGED)
    hello = build_target(HELLO_MOD)
    output = args.output.resolve()
    output.parent.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(dir=output.parent) as temp:
        app = Path(temp) / output.name
        app.mkdir()
        stage_runtime(args.bcl, args.coreclr, args.clrjit, app, host, hello)
        with (app / "Info.plist").open("wb") as stream:
            plistlib.dump({
                "CFBundleDisplayName": "Mod Manager",
                "CFBundleExecutable": "ModManager",
                "CFBundleIdentifier": "dev.starray.modmanager.ios",
                "CFBundleInfoDictionaryVersion": "6.0",
                "CFBundleName": "ModManager",
                "CFBundlePackageType": "APPL",
                "CFBundleShortVersionString": "1.0",
                "CFBundleVersion": "1",
                "CFBundleSupportedPlatforms": ["iPhoneOS"],
                "MinimumOSVersion": MIN_IOS,
                "UIDeviceFamily": [1, 2],
                "UILaunchScreen": {},
                "UIApplicationSceneManifest": {
                    "UIApplicationSupportsMultipleScenes": False,
                    "UISceneConfigurations": {
                        "UIWindowSceneSessionRoleApplication": [
                            {"UISceneConfigurationName": "Manager", "UISceneDelegateClassName": "ManagerScene"}
                        ]
                    },
                },
                "UIFileSharingEnabled": True,
                "LSSupportsOpeningDocumentsInPlace": True,
            }, stream)
        stage_imgui(args, app, Path(temp))
        if args.executable:
            shutil.copyfile(args.executable, app / "ModManager")
        if not args.stage_only:
            (app / "ModManager").chmod(0o755)
        if args.ipa:
            archive_path = Path(temp) / ipa.name
            with ZipFile(archive_path, "w", ZIP_DEFLATED) as archive:
                for file in sorted(app.rglob("*")):
                    if not file.is_file():
                        continue
                    entry = f"Payload/{app.name}/{file.relative_to(app).as_posix()}"
                    metadata = ZipInfo.from_file(file, entry)
                    metadata.create_system = 3
                    mode = 0o100755 if file.name == "ModManager" or file.suffix == ".dylib" else 0o100644
                    metadata.external_attr = mode << 16
                    archive.writestr(metadata, file.read_bytes(), compress_type=ZIP_DEFLATED)
            archive_path.rename(ipa)
        app.rename(output)
    print(output)
    if args.ipa:
        print(ipa)


if __name__ == "__main__":
    main()
