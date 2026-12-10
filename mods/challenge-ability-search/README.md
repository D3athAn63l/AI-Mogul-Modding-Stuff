# Challenge Ability Search

Search a challenge by name to see each stage’s ability threshold and the abilities it uses. The tool reads the installed game’s challenge catalogue. With a published MarketAdvisor snapshot, it can also show a player-owned language model’s combined ability for each stage.

**Requirements** — Use the [documented game and collection layout](../../README.md#requirements-and-installation) and Python 3 with Tkinter. Browsing requirements works with the game closed. Model comparisons require a live-company snapshot from [MarketAdvisor](../market-advisor/README.md).

**Open it** — From the folder containing `AIMogul.exe`, run:

```powershell
py -3 ".\BepInEx\plugins\MogulToolkit\ChallengeAbilitySearch\challenge-ability-search.py"
```

Type part of a challenge name and select a result. For a model comparison, load your company in the modded game, click **Refresh models**, then select the model under **Compare model**.
