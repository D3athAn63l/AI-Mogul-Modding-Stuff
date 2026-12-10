# Mogul Toolkit

(Personal) mods for the free game, AI Mogul.

These mods add company perks, GPU procurement, future-generation racks, and desktop tools for planning a run. Each download installs into its own folder under `BepInEx/plugins`. Choose the mods you want or run them together.

| Guide | What you can do |
| --- | --- |
| [MC Start](mods/mc-start/README.md) | Give your company the configurable *Inheritance of Tomorrow* trait. |
| [Auto-Procurement](mods/auto-procurement/README.md) | Set buying targets for GPUs and power equipment. |
| [F-Series Racks](mods/f-series-racks/README.md) | Build racks for generated GPUs and group on-site power plants by vendor. |
| [MarketAdvisor](mods/market-advisor/README.md) | Compare subscription and API prices, browse GPU releases, and plan server layouts. |
| [Challenge Ability Search](mods/challenge-ability-search/README.md) | Look up challenge stages and compare their requirements with your model. |

## Requirements and installation

The documented build is the Windows x64 Steam edition of **AI Mogul 1.0.11, build 27220342**. The native mods check the game files at startup. A Steam update can require a matching mod update.

1. Close the game and back up the saves you want to keep. Steam’s **Manage → Browse local files** opens the folder containing `AIMogul.exe`.
2. Extract [Dykke’s AIMogulMods v0.1.0](https://github.com/Dykke/AIMogulMods/releases/tag/v0.1.0) into that folder. Our in-game plugin requires the game-specific BepInEx loader and its bundled runtime. Mod Manager and GPU Fab are optional. For a loader-only setup, keep the loader files and omit the third-party plugin folder `BepInEx/plugins/AIMogulMods`. Keep that folder installed when loading saves that rely on GPU Fab. Its first launch needs internet access to prepare Unity reference files.
3. If upgrading from a combined install, move `OurMods` or `MogulToolkit` out of `BepInEx/plugins` first and keep a copy of your customized configuration. Extract the standalone ZIPs you choose beside `AIMogul.exe`. The new folders under `BepInEx/plugins` are `MCStart`, `AutoProcurement`, `FSeriesRacks`, `MarketAdvisor`, and `ChallengeAbilitySearch`. Use the [Releases page](https://github.com/D3athAn63l/AI-Mogul-Modding-Stuff/releases) for packaged downloads or [build from source](source/README.md).
4. For MarketAdvisor and the F8 procurement window, install the **Windows x64 .NET 8 Desktop Runtime** from [Microsoft](https://dotnet.microsoft.com/en-us/download/dotnet/8.0). For Challenge Ability Search, use [Python 3 for Windows](https://www.python.org/downloads/windows/) with Tkinter.
5. Launch through Steam. Check `BepInEx/LogOutput.log` for the individual plugin names. Each in-game mod writes `runtime.log` in its own plugin folder.

## Optional mods included with the loader pack

**Mod Manager** adds the **Mods** menu and manages settings and hotkeys for supported mods. Its default shortcut is **Numpad /**. MC Start settings are available in its own JSON file.

**GPU Fab** lets you build a fab in a city, research Silicon technology, design chips, and earn quarterly payouts. Open its window with **Numpad 7** during a game. Saves that have researched its Silicon technology require the pack to load. Both optional mods are distributed by their author through the [official download](https://github.com/Dykke/AIMogulMods/releases/tag/v0.1.0).

To remove a mod, close the game and companions and move that mod's folder out of `BepInEx/plugins`. Keep a copy of your custom configuration if you plan to reinstall.
