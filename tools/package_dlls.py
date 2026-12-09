#!/usr/bin/env python3
"""Build and package the ModManager Release DLLs."""

import argparse
import json
import re
import subprocess
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZIP_DEFLATED, ZipFile


ROOT = Path(__file__).resolve().parents[1]
ANDROID_PROJECT = "src/StArray.ModManager.Android/StArray.ModManager.Android.csproj"
COREHOLD = "src/StArray.ModManager.Windows/Bootstrap/Corehold"
RELEASE = "bin/Release"
LIBRARIES = (
    ("core", "src/StArray.ModManager", "net10.0", "StArray.ModManager"),
    ("core", "src/StArray.ModManager.Backend.Common", "net10.0", "StArray.ModManager.Backend.Common"),
    ("core", "src/StArray.ModManager.Backend.Unity", "net10.0", "StArray.ModManager.Backend.Unity"),
    ("core", "src/StArray.ModManager/ImGui", "net10.0", "StArray.ModManager.ImGui"),
    ("core", "external/Seam", "net10.0", "Seam"),
    ("android", "src/StArray.ModManager.Android", "net11.0-android/android-arm64", "StArray.ModManager.Android"),
    ("android", "src/StArray.ModManager.Android.Manager", "net11.0-android", "StArray.ModManager.Android.Manager"),
    ("linux", "src/StArray.ModManager.Linux", "net10.0", "StArray.ModManager.Linux"),
    ("windows", "src/StArray.ModManager.Windows", "net10.0", "StArray.ModManager.Windows"),
    ("windows", COREHOLD, "net10.0", "StArray.ModManager.Windows.Corehold"),
    ("analyzer", "src/StArray.ModManager.Analyzer", "netstandard2.0", "StArray.ModManager.Analyzer"),
)


def build_libraries():
    # Build the Android manager before the explicit ARM64 target. Both appear in
    # the archive, and the manager build resolves its Android project reference.
    for project, arguments in (
        ("src/StArray.ModManager.Android.Manager", []),
        (ANDROID_PROJECT, ["-r", "android-arm64"]),
        (COREHOLD, []),
        ("src/StArray.ModManager.Linux", []),
        ("src/StArray.ModManager.Analyzer", []),
    ):
        subprocess.run(["dotnet", "build", project, "-c", "Release", *arguments], cwd=ROOT, check=True)


def android_references():
    result = subprocess.run(
        [
            "dotnet", "msbuild", ANDROID_PROJECT, "-t:ResolveReferences", "-getItem:ReferencePath",
            "-p:Configuration=Release", "-p:RuntimeIdentifier=android-arm64", "-nologo", "-v:quiet",
        ],
        cwd=ROOT,
        check=True,
        stdout=subprocess.PIPE,
        encoding="utf-8-sig",
    )
    references = {
        item["Filename"]: Path(item["FullPath"])
        for item in json.loads(result.stdout)["Items"]["ReferencePath"]
        if item.get("NuGetPackageId", "").startswith("Microsoft.Android.Ref.")
    }
    return {
        f"android/ref/{name}.dll": references[name]
        for name in ("Mono.Android", "Java.Interop")
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("version", help="Release version, for example 2.0.0 or 2.0.0-preview.1")
    args = parser.parse_args()
    if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?", args.version):
        parser.error("Provide a version such as 2.0.0 or 2.0.0-preview.1.")

    build_libraries()
    dlls = {
        f"{group}/{name}.dll": ROOT / project / RELEASE / framework / f"{name}.dll"
        for group, project, framework, name in LIBRARIES
    }
    dlls.update(android_references())

    output = ROOT / "artifacts" / "release" / f"StArray.ModManager-{args.version}.zip"
    output.parent.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(dir=output.parent) as directory:
        temporary = Path(directory) / output.name
        with ZipFile(temporary, "w", compression=ZIP_DEFLATED) as archive:
            for name, source in dlls.items():
                if not source.is_file() or source.stat().st_size == 0:
                    raise FileNotFoundError(f"Missing or empty DLL: {source}")
                archive.write(source, name)
        with ZipFile(temporary) as archive:
            if archive.testzip() is not None or set(archive.namelist()) != dlls.keys():
                raise RuntimeError("The DLL archive failed verification.")
        temporary.replace(output)
    print(output)


if __name__ == "__main__":
    main()
