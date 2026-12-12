# Mogul Toolkit

(Personal) mods for the free game, AI Mogul.

Mogul Toolkit adds company perks, GPU procurement, future-generation racks, and desktop tools for planning a run. Each download installs into its own folder under `BepInEx/plugins`. Choose the mods you want or run them together.

| Guide | Download | What you can do |
| --- | --- | --- |
| [MC Start](mods/mc-start/README.md) | [v1.0.3 ZIP](mods/mc-start/MCStart-1.0.3-AIMogul-1.0.11.zip) | Give your company the configurable *Inheritance of Tomorrow* trait. |
| [Auto-Procurement](mods/auto-procurement/README.md) | [v1.0.3 ZIP](mods/auto-procurement/AutoProcurement-1.0.3-AIMogul-1.0.11.zip) | Set buying targets for GPUs and power equipment. |
| [F-Series Racks](mods/f-series-racks/README.md) | [v1.0.2 ZIP](mods/f-series-racks/FSeriesRacks-1.0.2-AIMogul-1.0.11.zip) | Build racks for generated GPUs and group on-site power plants by vendor. |
| [MarketAdvisor](mods/market-advisor/README.md) | [v1.0.3 ZIP](mods/market-advisor/MarketAdvisor-1.0.3-AIMogul-1.0.11.zip) | Compare subscription and API prices, browse GPU releases, and plan server layouts. |
| [Challenge Ability Search](mods/challenge-ability-search/README.md) | [v1.0.2 ZIP](mods/challenge-ability-search/ChallengeAbilitySearch-1.0.2-AIMogul-1.0.11.zip) | Look up challenge stages and compare their requirements with your model. |

Older ZIPs are in each mod's `archive` folder. See the [build instructions](source/README.md) to build from source.

In v1.0.3, Guiding Hands speeds up new GPU Fab chip designs, and MarketAdvisor keeps publishing live data when a generated GPU enters the release calendar. Update MC Start, Auto-Procurement, and MarketAdvisor together if you use more than one of them.

## Requirements and installation

The documented build is the Windows x64 Steam edition of **AI Mogul 1.0.11, build 27220342**. The native mods check the game files at startup. A Steam update can require a matching mod update.

1. Close the game and back up the saves you want to keep. Steam’s **Manage → Browse local files** opens the folder containing `AIMogul.exe`.
2. Install the game-specific BepInEx loader and its bundled runtime for the in-game plugins. Extract [Dykke’s AIMogulMods v0.1.0](https://github.com/Dykke/AIMogulMods/releases/tag/v0.1.0) beside `AIMogul.exe`. For a loader-only setup, keep the loader files and omit `BepInEx/plugins/AIMogulMods`. Keep that folder installed when loading saves that rely on GPU Fab. BepInEx may need internet access on first launch to prepare Unity reference files.
3. Extract the standalone ZIPs you want beside `AIMogul.exe`. When upgrading, back up your customized configuration and move the previous plugin folders out of `BepInEx/plugins`, including `OurMods` or `MogulToolkit` if you used the combined build. Keep MC Start, Auto-Procurement, and MarketAdvisor on matching Toolkit versions when you use them together.
4. For MarketAdvisor and the F8 procurement window, install the **Windows x64 .NET 8 Desktop Runtime** from [Microsoft](https://dotnet.microsoft.com/en-us/download/dotnet/8.0). For Challenge Ability Search, use [Python 3 for Windows](https://www.python.org/downloads/windows/) with Tkinter.
5. Launch through Steam. Check `BepInEx/LogOutput.log` for the individual plugin names. Each in-game mod writes `runtime.log` in its own plugin folder.

## Optional Mod Manager and GPU Fab

**Mod Manager 0.2.0** adds individual switches for MC Start, Auto-Procurement, F-Series Racks, and MarketAdvisor under **Mods → Manage**. You can also open the menu with **Numpad /**. With BepInEx alone, each installed plugin starts normally. Challenge Ability Search is a separate Python tool.

**Mods → Mod configs → MC Start** lets you edit Inheritance of Tomorrow. Restart AI Mogul to apply your changes. The manager saves edits as overrides of the MC Start JSON settings. **Reset to defaults** clears the overrides and restores the JSON values after restart. With BepInEx alone, edit the [MC Start JSON configuration](mods/mc-start/README.md#configure-inheritance-of-tomorrow).

Switching Auto-Procurement off clears active targets. Orders already placed arrive normally. Existing F-Series Racks stay in the save when you switch that mod off.

**GPU Fab** lets you build a fab in a city, research Silicon technology, design chips, and earn quarterly payouts. Open its window with **Numpad 7** during a game. Saves that have researched its Silicon technology require the pack to load. Both optional mods are distributed by their author through the [official download](https://github.com/Dykke/AIMogulMods/releases/tag/v0.1.0).

To remove a mod, close the game and companions and move that mod's folder out of `BepInEx/plugins`. Keep a copy of your custom configuration if you plan to reinstall.
