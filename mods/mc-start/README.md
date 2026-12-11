# MC Start · Inheritance of Tomorrow

MC Start applies a configurable passive trait to the player’s company. With the packaged settings, effective staff skill is multiplied by five, ordinary hiring fees and payroll expenses are waived, and Personal Investment credits $250,000 at each in-game month rollover. Guiding Hands multiplies research speed by 2.5 and the training perk multiplies model training speed by five.

Construction settings scale supported project durations to 10% and rush costs to 50%. Green Power raises the firm contribution of qualifying solar capacity as the company completes more capacity.

**Requirements** — Install the [shared Windows game and loader setup](../../README.md#requirements-and-installation). MC Start runs inside the game.

## Configure Inheritance of Tomorrow

With optional Mod Manager 0.2.0 installed, open **Mods → Mod configs → MC Start**. Adjust the active perks, their multipliers, and the monthly investment amount, then restart AI Mogul to apply the changes.

The menu uses `BepInEx/plugins/MCStart/config/inheritance-of-tomorrow.json` for its defaults. Mod Manager saves edits as overrides. **Reset to defaults** clears the overrides, and restarting restores the JSON values. With BepInEx alone, edit the JSON while the game is closed.

Check `BepInEx/plugins/MCStart/runtime.log` for the enabled hooks. Employee development, recruitment attractiveness, retention, and poaching settings are inactive in this build.
