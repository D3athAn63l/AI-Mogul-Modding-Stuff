# MarketAdvisor

[Download v1.0.3](MarketAdvisor-1.0.3-AIMogul-1.0.11.zip)

MarketAdvisor is a Windows desktop companion for comparing language-model subscription plans and API prices. It reads live company, competitor, contract, and serving-capacity data. The advisor explains its price scenarios and lets you copy settings for manual entry.

**Requirements** — Follow the [shared setup](../../README.md#requirements-and-installation) and install the Windows x64 .NET 8 Desktop Runtime. A loaded company supplies live comparisons. The shipped GPU release calendar also works offline.

**Open it** — Run `BepInEx/plugins/MarketAdvisor/desktop/MarketAdvisor.Desktop.exe`. Load a company and check that the status row shows its name and in-game date. Choose a language model and strategy in **Subscription Advisor** or **API Advisor**. **Capacity Warnings** highlights serving constraints.

**Plan hardware** — In **In-Game Calendar**, select a year, GPU, server layout, and available floor space. The planner calculates whole servers and GPU packages. If [Auto-Procurement](../auto-procurement/README.md) is installed, **Pre-order** or **Buy GPUs** can send it a confirmed target while a company is loaded.

Version 1.0.3 fixes a live-feed error under the bundled .NET 6 loader. Generated GPU and rack release dates now publish in the date format the desktop app reads. Restart AI Mogul after upgrading and load your company to resume live updates.
