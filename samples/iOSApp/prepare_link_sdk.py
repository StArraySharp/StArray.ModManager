#!/usr/bin/env python3
"""Copy iPhoneOS 27.1 linker stubs for an ARM64 ld64.lld build."""

import argparse
import re
from pathlib import Path


def compatible_targets(match):
    targets = [name.strip().replace("arm64e.x1-", "arm64e-") for name in match[2].split(",")]
    if "arm64e-ios" in targets:
        targets.append("arm64-ios")
    return match[1] + "[ " + ", ".join(dict.fromkeys(targets)) + " ]"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("sdk", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    sdk = args.sdk.resolve()
    output = args.output.resolve()
    if output.exists() or output.is_relative_to(sdk):
        parser.error("output must be a new directory outside the original SDK")
    if not (sdk / "usr/lib/libSystem.tbd").is_file():
        parser.error("the SDK must contain usr/lib/libSystem.tbd")

    for subtree in ("usr/lib", "System/Library"):
        for stub in (sdk / subtree).rglob("*.tbd"):
            if not stub.is_file():
                continue
            text = re.sub(r"(targets:\s*)\[([^\]]+)\]", compatible_targets, stub.read_text(encoding="utf-8"))
            destination = output / stub.relative_to(sdk)
            destination.parent.mkdir(parents=True, exist_ok=True)
            destination.write_text(text, encoding="utf-8", newline="\n")


if __name__ == "__main__":
    main()
