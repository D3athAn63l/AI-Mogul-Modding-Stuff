"""Package the five standalone mods from build outputs and upstream MinHook."""

import argparse
from hashlib import sha256
import json
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile


SOURCE = Path(__file__).resolve().parent
VERSION = "1.0.3"
UNCHANGED_VERSIONS = {"FSeriesRacks": "1.0.2", "ChallengeAbilitySearch": "1.0.2"}
GAME = "1.0.11"
LOADER = "https://github.com/Dykke/AIMogulMods/releases/tag/v0.1.0"
DOCS = "https://github.com/D3athAn63l/AI-Mogul-Modding-Stuff"

MODS = {
    "MCStart": ("MC Start", "Give the player company the configurable Inheritance of Tomorrow trait."),
    "AutoProcurement": ("Auto-Procurement", "Set GPU and power equipment purchasing targets. Press F8 with a company loaded."),
    "FSeriesRacks": ("F-Series Racks", "Add rack layouts to eligible future GPUs and group on-site power plants."),
    "MarketAdvisor": ("MarketAdvisor", "Compare subscription and API prices and plan racks in the GPU release calendar."),
    "ChallengeAbilitySearch": ("Challenge Ability Search", "Browse challenge stages and ability thresholds."),
}


def package_assets(mod, minhook, economy):
    if mod == "ChallengeAbilitySearch":
        return {"challenge-ability-search.py": (SOURCE / mod / "challenge-ability-search.py").read_bytes()}

    paths = {f"{mod}.BepInEx.dll": (SOURCE / f"Plugins/bin/{mod}/{mod}.BepInEx.dll").read_bytes()}
    paths["runtime/MinHook.x64.dll"] = minhook
    paths["licenses/MinHook.txt"] = (SOURCE / "licenses/MinHook.txt").read_bytes()
    if mod == "FSeriesRacks":
        directory = SOURCE / "FSeriesRacks/src/bin/Release/net6.0"
        for name in ("FSeriesRacks.dll", "FSeriesRacks.deps.json"):
            paths["runtime/" + name] = (directory / name).read_bytes()
        return paths

    runtime = SOURCE / "MarketAdvisor/src/Runtime/bin/Release/net6.0"
    for name in ("MogulToolkit.SharedRuntime.dll", "MogulToolkit.SharedRuntime.deps.json"):
        paths["runtime/" + name] = (runtime / name).read_bytes()

    if mod == "MCStart":
        config = json.loads((SOURCE / "MCStartMod/config/inheritance-of-tomorrow.json").read_bytes())
        config.pop("AutoProcurementEnabled", None)
        paths["config/inheritance-of-tomorrow.json"] = (json.dumps(config, indent=2) + "\n").encode()
        paths["runtime/MCStartMod.Economy.dll"] = economy.read_bytes()
        for name in ("SafetyHook.txt", "Zydis.txt", "Zycore.txt"):
            paths["licenses/" + name] = (SOURCE / "licenses" / name).read_bytes()
    elif mod == "AutoProcurement":
        panel = SOURCE / "MCStartMod/src/MCStartMod.ProcurementPanel/bin/Release/net8.0-windows"
        for suffix in (".exe", ".dll", ".deps.json", ".runtimeconfig.json"):
            name = "MCStartMod.ProcurementPanel" + suffix
            paths["runtime/panel/" + name] = (panel / name).read_bytes()
    else:
        directory = SOURCE / "MarketAdvisor/src/Desktop/bin/Release/net8.0-windows"
        desktop = "MarketAdvisor.Desktop"
        for suffix in (".exe", ".dll", ".deps.json", ".runtimeconfig.json"):
            name = desktop + suffix
            paths["desktop/" + name] = (directory / name).read_bytes()
        for name in ("desktop-defaults.json", "supported-build.json"):
            paths["config/" + name] = (SOURCE / "MarketAdvisor/config" / name).read_bytes()
    return paths


def guide(mod):
    title, description = MODS[mod]
    version = UNCHANGED_VERSIONS.get(mod, VERSION)
    lines = [f"# {title} v{version}", "", description, "",
             f"Supports AI Mogul {GAME}, Windows x64, Steam build 27220342.", ""]
    if mod == "ChallengeAbilitySearch":
        lines.extend([
            "Extract the ZIP beside AIMogul.exe. Run challenge-ability-search.py from",
            "BepInEx/plugins/ChallengeAbilitySearch with Python 3 and Tkinter.",
            "Install and run the separate MarketAdvisor mod to compare live player models.",
        ])
    else:
        lines.extend([
            f"Install the game-specific BepInEx loader from [Dykke's pack]({LOADER}).",
            "Move any previous combined MogulToolkit or OurMods folder out of BepInEx/plugins.",
            f"Extract this ZIP beside AIMogul.exe. The files go in BepInEx/plugins/{mod}.",
            "Start AI Mogul through Steam. Dykke's optional Mod Manager 0.2.0 adds a",
            "switch for this plugin. The plugin also starts through BepInEx alone.",
        ])
        if mod != "FSeriesRacks":
            lines.extend(["Keep MC Start, Auto-Procurement, and MarketAdvisor on matching",
                          "versions when using them together."])
    if mod == "MCStart":
        lines.extend(["", "With Mod Manager installed, open Mods > Mod configs > MC Start to edit",
                      "Inheritance of Tomorrow. Restart after changing a setting.",
                      "The manager saves its edits as overrides of config/inheritance-of-tomorrow.json.",
                      "Reset to defaults returns to the JSON values. With BepInEx alone, edit the JSON",
                      "while the game is closed.",
                      "With GPU Fab installed, Guiding Hands also speeds up new chip designs.",
                      "Silicon technology uses the standard research boost.",
                      "Use the separate Auto-Procurement ZIP if you want buying targets too."])
    if mod == "AutoProcurement":
        lines.extend(["", "The panel uses the Windows x64 .NET 8 Desktop Runtime. Activate it with F8.",
                      "Switching Auto-Procurement off clears its targets. Orders already placed still arrive.",
                      "You can also submit GPU targets from the optional MarketAdvisor calendar."])
    if mod == "FSeriesRacks":
        lines.extend(["", "Switching off stops new layouts and plant grouping. Racks already created",
                      "stay in your game and save. Reload a save to apply the enabled mod to its",
                      "existing eligible GPU definitions."])
    if mod == "MarketAdvisor":
        lines.extend(["", "Run desktop/MarketAdvisor.Desktop.exe with the Windows x64 .NET 8 Desktop Runtime.",
                      "The calendar works offline. Shopping from it requires the separate Auto-Procurement mod.",
                      "The live feed supports generated GPU and rack release dates under the bundled .NET 6 loader."])
    lines.extend(["", f"[Feature guides]({DOCS})"])
    return "\n".join(lines) + "\n"


def build(minhook_archive, economy, release):
    if sha256(minhook_archive.read_bytes()).hexdigest() != "c9d723e18e8919a40a45cf35f3ac1f82936c480314225866424b9056c46f02b6":
        raise ValueError("MinHook v1.3.4 release checksum mismatch.")
    with ZipFile(minhook_archive) as archive:
        minhook = archive.read("bin/MinHook.x64.dll")
    release.mkdir(parents=True, exist_ok=True)
    sums = []
    for mod in MODS:
        prefix = f"BepInEx/plugins/{mod}/"
        entries = package_assets(mod, minhook, economy)
        entries["README.md"] = guide(mod).encode()
        version = UNCHANGED_VERSIONS.get(mod, VERSION)
        destination = release / f"{mod}-{version}-AIMogul-{GAME}.zip"
        stage = destination.with_suffix(".zip.partial")
        with ZipFile(stage, "w", compression=ZIP_DEFLATED) as archive:
            for name, contents in entries.items():
                archive.writestr(prefix + name, contents)
        with ZipFile(stage) as archive:
            if archive.testzip() or any(archive.read(prefix + name) != contents for name, contents in entries.items()):
                raise RuntimeError(f"ZIP verification failed: {mod}")
        stage.replace(destination)
        digest = sha256(destination.read_bytes()).hexdigest()
        sums.append(f"{digest}  {destination.name}")
    (release / "SHA256SUMS.txt").write_text("\n".join(sums) + "\n", encoding="ascii")


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("minhook_zip", type=Path)
    cli.add_argument("economy_dll", type=Path)
    cli.add_argument("release", type=Path)
    args = cli.parse_args()
    build(args.minhook_zip, args.economy_dll, args.release)
