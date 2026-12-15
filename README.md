# Submarine Route Planner

<img src="images/icon.png" width="96" align="right" alt="Submarine Route Planner icon: a submarine with a frog in the hatch">

A small Dalamud plugin that ranks submarine voyages by expected gil per day. Type `/subroute` (or `/srp`) in game.

## Install (custom plugin repository)

It is served from CToss's plugin repository, which also offers Glamourer Reforged. If you already added that URL, skip step 2.

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this URL, click **+**, tick **Enabled**, then **Save and Close**:

   ```
   https://raw.githubusercontent.com/CToss/CTossFFXIVRepos/main/repo.json
   ```
3. Type `/xlplugins`, search for **Submarine Route Planner** under **All Plugins**, and click **Install**.
4. Walk into your company workshop once so it can read your submarines, then type `/subroute`.

Use either this install or the dev plugin below, not both: they share the same internal name and clash. Remove the dev copy from **Dev Plugin Locations** before installing from the repository.

## Releasing a new version

Bump `<Version>` in `SubmarineRoutePlanner.csproj`, run `dotnet build -c Release` in this folder, add `images/icon.png` to `bin/Release/SubmarineRoutePlanner/latest.zip` (`zip latest.zip images/icon.png` from inside `bin/Release`'s output folder), copy it to `dist/latest.zip`, and set this plugin's `AssemblyVersion` and `LastUpdate` in `repo.json` in [CToss/CTossFFXIVRepos](https://github.com/CToss/CTossFFXIVRepos).

## Install as a dev plugin

1. Put `SubmarineRoutePlanner.dll` and `SubmarineRoutePlanner.json` (from `bin/Release` after a build, or inside `dist/latest.zip`) together in a folder, for example `%AppData%\XIVLauncher\TestPlugins\SubmarineRoutePlanner\`.
2. `/xlsettings` > **Experimental** > **Dev Plugin Locations**: add the full path to the `.dll`, click **+**, then **Save and Close**.
3. `/xlplugins` > **Dev Tools > Installed Dev Plugins**: enable **Submarine Route Planner**.
4. Walk into your company workshop once so it can read your submarines, then type `/subroute`.

Built against Dalamud API 15 (December 2026).

## What it does

- **Opens by itself** when you pick Submersible Management at the Voyage Control Panel (the list of your submarines). Turn it off with the checkbox on the first tab.
- **Where to send my subs** (opens first): one line per submarine saying which route to send it on, roughly how much gil per trip and when it's back, plus a reminder to sell the salvage to a merchant. Pick how often you resend them (as soon as they're back, every 12 hours, daily, every 2 days).
- **Your submarines**: read automatically (rank and the four parts) whenever you are in the company workshop, along with the sectors your company has unlocked. Saved between sessions. A **Manual build** option lets you enter a rank and parts yourself.
- **How it works**: baby-steps help (go to the workshop, send the sub where it says, keep fuel and repairs up, sell the salvage) and a short list of the words you'll see.
- **All routes**: searches every sea for routes of 1 to 5 sectors that your build can reach (range) and that you have unlocked, picks the fastest order for each, and ranks them by gil per day. Click a route for a per-sector breakdown: which breakpoints you meet, expected gil per sector, and how many community reports back it.
- **Build finder**: tries every part combination at a rank (untick part classes you don't own) on your best routes plus the well-known gil routes (OJ, JORZ, MROJZ, JOZ, MROJ, MOJZ, and the Sea of Ash ones), and lists the builds with the most gil per day.
- **Assumptions**: how often you resend subs (a 25 hour voyage you collect once a day really takes 48 hours), gil per ceruleum tank, repair gil per voyage, whether to count the Favor second item, max sectors, and an option to ignore unlocks.

## Where the numbers come from, and their limits

- **Gil = merchant sell price** (the game's own value for each item). Only loot that sells for at least 1,000 gil each is counted by default (adjustable). Salvage, which is almost all of a gil route's value, can only be sold to merchants. Tradable materials are also counted at merchant price, so market board value is not included.
- **Loot odds**: community drop records from Submarine Tracker users (about 213 million sector surveys), published by Infi in [FFXIVGachaSpreadsheet](https://github.com/Infiziert90/FFXIVGachaSpreadsheet) (`website/static/data/Submarines.json`, MIT). Per sector: tier odds at your surveillance band, item odds per tier, quantity range at your retrieval level, and the second-item rate when Favor is met. Only the first item of each survey is recorded, so the second item is assumed to follow the same odds. Sectors without records are left out.
- **Breakpoints** (Surveillance T2/T3, Retrieval normal/optimal, Favor) per sector: community submarine spreadsheet via the same repository (`sector.ts`).
- **Voyage time and range**: [Submarine Tracker](https://github.com/Infiziert90/SubmarineTracker)'s formulas (MIT): community-derived, not official, but widely used.
- **Sectors, parts, ranks, item prices**: the game's own data at runtime, so new parts and sectors show up by themselves; their gil estimate needs a newer bundled loot file.
- Results are averages over many voyages. One voyage can land well above or below.

## Build from source

.NET 10 SDK. In this folder run `dotnet build -c Release`. On Windows with XIVLauncher the Dalamud SDK finds Dalamud on its own; elsewhere set `DALAMUD_HOME` to a folder with Dalamud's files.

## Credits

Loot data, breakpoints and voyage formulas: Infi (Infiziert90), MIT licence, Copyright (c) 2023 Infi. Game data (c) SQUARE ENIX.
