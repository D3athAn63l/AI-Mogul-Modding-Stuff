# Build Mogul Toolkit from source

These projects build five ZIPs for AI Mogul 1.0.11 on Windows x64,
Steam build 27220342. MC Start, Auto-Procurement, and MarketAdvisor are
v1.0.3. F-Series Racks and Challenge Ability Search are v1.0.2.
Each ZIP installs into its own folder under `BepInEx/plugins`.

## Build requirements

- .NET 8 SDK. The in-game projects target .NET 6 and restore the reference packs
  from NuGet. The desktop projects target .NET 8 for Windows.
- Python 3.10 or later.
- MSVC x64 build tools and the Windows SDK for the MC Start native adapter.
- The `BepInEx/core` directory from
  [Dykke's AI Mogul pack v0.1.0](https://github.com/Dykke/AIMogulMods/releases/tag/v0.1.0).
- [MinHook v1.3.4 binaries](https://github.com/TsudaKageyu/minhook/releases/tag/v1.3.4)
  (`MinHook_134_bin.zip`) and
  [SafetyHook v0.7.0 with Zydis](https://github.com/cursey/safetyhook/releases/tag/v0.7.0)
  (`safetyhook-amalgamated-zydis.zip`). The build checks both archive hashes.

Run from this directory, using the paths of the downloaded dependencies:

```powershell
.\build-release.ps1 -BepInExCoreDirectory '<path to BepInEx/core>' -MinHookZip '<path to MinHook_134_bin.zip>' -SafetyHookZip '<path to safetyhook-amalgamated-zydis.zip>'
```

The script writes the five ZIPs and `SHA256SUMS.txt` to `artifacts/releases`.
See the [mod guides](../README.md) for installation and configuration.

## Source layout

| Path | Contents |
| --- | --- |
| `Plugins/` | Individual BepInEx entry points |
| `MCStartMod/` | Company perks, Auto-Procurement, panel, and native economy adapter |
| `FSeriesRacks/` | Generated rack layouts and on-site power plant grouping |
| `MarketAdvisor/` | Live publisher, desktop advisor, GPU calendar, and market checks |
| `ChallengeAbilitySearch/` | Python and Tkinter challenge catalogue |

MC Start, Auto-Procurement, and MarketAdvisor each ship the matching shared
runtime. This lets each run by itself and lets Auto-Procurement and MarketAdvisor
share the Unity update hook when both are installed. The native plugins check
their supported game file hashes at startup.

The four in-game plugins optionally register with Dykke's Mod Manager 0.2.0
through its public registry. They use a small compatibility patch for that
version's unmanaged list so an integrated plugin appears once.
Without Mod Manager they start through BepInEx as usual. The build uses the
BepInEx core assemblies and discovers Mod Manager at runtime when present.
MC Start exposes Inheritance of Tomorrow in **Mods → Mod configs → MC Start**.
The manager's saved values override the individual JSON settings on restart.
Its **Reset to defaults** clears those overrides and restores the settings from
`MCStart/config/inheritance-of-tomorrow.json`.
