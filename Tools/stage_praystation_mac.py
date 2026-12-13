"""Stage a trusted framework-dependent Joint Practice build for an Apple Silicon tester."""

import argparse
import json
from pathlib import Path
import shutil
import subprocess

ROOT = Path(__file__).resolve().parents[1]
LAUNCHER = Path("Tools/play_praystation_engineer_practice.sh")
CONTENT = (
    "Audio", "Changelog", "Credits", "Fonts", "Licenses", "Locale", "Maps", "Prototypes",
    "ServerInfo", "Textures", "clientCommandPerms.yml", "engineCommandPerms.yml", "keybinds.yml",
    "manifest.yml", "map_attributions.txt", "mapping_actions.yml", "migration.yml",
    "shuttle_attributions.txt", "toolshedEngineCommandPerms.yml",
)
ENGINE = ("EngineCredits", "EngineFonts", "EngineLicenses", "EnginePrototypes",
          "Locale", "Midi", "Shaders", "Textures")
ASSETS = {".png", ".json", ".yml", ".ogg", ".ftl", ".xml", ".svg", ".swsl", ".txt",
          ".ttf", ".webp", ".sf2", ".ico", ".md"}


def resources(repo, roots):
    # Only committed game assets. Never walk a developer's working tree for extra files.
    if not (repo / ".git").exists():
        raise ValueError(f"Initialize the checkout and engine submodule first: {repo}")
    subprocess.run(["git", "diff", "--quiet", "HEAD", "--", "Resources"], cwd=repo, check=True)
    paths = ["Resources/" + root for root in roots]
    names = subprocess.check_output(
        ["git", "ls-tree", "-rz", "--name-only", "HEAD", "--", *paths], cwd=repo)
    for name in names.decode().split("\0"):
        path = Path(name)
        if (path.suffix.lower() in ASSETS or path.name in {"LICENSE", "README"}
                or path.match("Resources/Prototypes/Parallaxes/parallax_config*.toml")):
            yield path


def binaries(directory, name, rid="osx-arm64"):
    # Restrict output to the game's two manifests and their managed and selected native dependencies.
    deps = directory / (name + ".deps.json")
    yield deps
    yield directory / (name + ".runtimeconfig.json")
    manifest = json.loads(deps.read_text())
    libraries = manifest["targets"][".NETCoreApp,Version=v10.0"]
    files = {directory / (name + ".dll")}
    native_dir = Path("runtimes") / rid / "native"
    for library in libraries.values():
        for entry in library.get("runtime", {}):
            if entry.endswith(".dll"):
                files.add(directory / Path(entry).name)
        for entry in library.get("runtimeTargets", {}):
            if Path(entry).parent == native_dir:
                files.add(directory / entry)
    yield from sorted(files)


def inputs(rid="osx-arm64", launcher=LAUNCHER):
    yield launcher
    for name in ("Content.Client", "Content.Server"):
        yield from binaries(Path("bin") / name, name, rid)
    yield from resources(ROOT, CONTENT)
    engine = Path("RobustToolbox")
    yield from (engine / path for path in resources(ROOT / engine, ENGINE))


def stage(destination, *, rid="osx-arm64", launcher=LAUNCHER):
    destination = destination.absolute()
    if destination.resolve().is_relative_to(ROOT):
        raise ValueError("Choose a new directory outside the checkout.")
    if destination.parent.resolve(strict=True) != destination.parent:
        raise ValueError("Use a physical parent path without symlinks.")
    destination.mkdir(mode=0o700)
    try:
        for relative in inputs(rid, launcher):
            source = ROOT / relative
            if source.resolve(strict=True) != source or not source.is_file():
                raise ValueError(f"Expected a regular file without symlinks: {relative}")
            target = destination / relative
            target.parent.mkdir(parents=True, exist_ok=True)
            with source.open("rb") as src, target.open("xb") as dst:
                shutil.copyfileobj(src, dst)
    except BaseException:
        shutil.rmtree(destination)
        raise


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("destination", type=Path, help="New directory under an existing private parent")
    stage(parser.parse_args().destination)
