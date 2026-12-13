"""Stage a private Linux x86-64 playtest with a verified Microsoft runtime."""

import argparse
from pathlib import Path
import shutil
import subprocess

from stage_praystation_mac import ROOT, stage


def stage_linux(destination: Path, runtime: Path) -> None:
    dotnet = runtime / "dotnet"
    with dotnet.open("rb") as header:
        elf = header.read(20)
    if elf[:6] != b"\x7fELF\x02\x01" or elf[18:20] != b"\x3e\x00":
        raise ValueError("Provide the Microsoft glibc Linux x86-64 runtime, not a macOS or ARM build.")
    if (runtime / "sdk").exists() or not list((runtime / "shared/Microsoft.NETCore.App").glob("10.*")):
        raise ValueError("Provide a clean extracted .NET 10 Runtime, not the SDK.")
    engine_client = ROOT / "bin/Content.Client/Robust.Client.dll"
    if "libopenal.1.dylib".encode("utf-16-le") in engine_client.read_bytes():
        raise ValueError("This is a macOS-targeted client. Build both projects with -p:TargetOS=Linux first.")
    stage(destination, rid="linux-x64", launcher=Path("Tools/play_praystation_joint_linux.sh"))
    try:
        # Keep the official runtime, including its notices; don't copy any machine config.
        out = destination / "Runtime"
        out.mkdir()
        for name in ("dotnet", "LICENSE.txt", "ThirdPartyNotices.txt"):
            shutil.copy2(runtime / name, out / name)
        for name in ("host", "shared"):
            source = runtime / name
            if any(path.is_symlink() for path in source.rglob("*")) or source.is_symlink():
                raise ValueError("Use an official, unmodified runtime without symlinks.")
            shutil.copytree(source, out / name)
        entry = destination / "play-praystation.sh"
        (destination / "Tools/play_praystation_joint_linux.sh").rename(entry)
        entry.chmod(0o755)
        (destination / "Tools").rmdir()
        readme = (ROOT / "Documentation/Praystation/JointPracticeLinux.txt").read_text()
        revision = subprocess.check_output(["git", "rev-parse", "--short=10", "HEAD"], cwd=ROOT, text=True).strip()
        (destination / "START HERE.txt").write_text(readme + f"\nGame checkout: {revision}\n")
        notices = destination / "Notices"
        notices.mkdir()
        shutil.copyfile(ROOT / "LICENSE.TXT", notices / "Praystation-LICENSE.txt")
        for path in (ROOT / "RobustToolbox").glob("LICENSE*.TXT"):
            shutil.copyfile(path, notices / path.name)
        subprocess.run(["git", "archive", "--format=zip", "--prefix=RobustToolbox-source/",
                        "-o", str((notices / "RobustToolbox-source.zip").absolute()), "HEAD"],
                       cwd=ROOT / "RobustToolbox", check=True)
    except BaseException:
        shutil.rmtree(destination)
        raise


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("destination", type=Path, help="New directory outside the checkout")
    parser.add_argument("--runtime", required=True, type=Path, help="Verified extracted Linux x64 .NET 10 Runtime")
    args = parser.parse_args()
    stage_linux(args.destination, args.runtime)
