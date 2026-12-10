# Build Mogul Toolkit from source

These projects build five standalone ZIPs for AI Mogul 1.0.11 on Windows x64,
Steam build 27220342. Each ZIP installs into its own folder under
`BepInEx/plugins`.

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
