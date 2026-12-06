# Island Pilot: the plan

This document explains **what** we're building, **how** it works, **in what order**, and **what you need to do**.
It assumes you have never made a plugin before.

---

## 1. The short answer

**Yes, this is doable**, and a lot of the hard groundwork already exists:

- The game keeps Island Sanctuary state in memory (rank, granaries, farm, pasture, workshops, supply and demand). The community library **FFXIVClientStructs**, which every Dalamud plugin ships with, already maps most of it. It even exposes the game's own functions for "collect granary", "collect all crops", "collect leavings" and "schedule a workshop craft".
- **vnavmesh** walks your character anywhere using pathfinding. We control it from our plugin.
- **Visland** (same authors as vnavmesh) already automates parts of Island Sanctuary: gathering routes and helper panels on the granary, farm, pasture and workshop windows. We don't copy its code (it has no open-source license). We use it as an optional helper for gathering routes and build our own features on top.

What Island Pilot adds is **one place** that shows everything, tells you what to do next, and does it for you in one click, in a custom-styled UI.

### Honest caveats

1. **Terms of Service.** Every third-party plugin breaks FFXIV's ToS, and automation plugins break it more. Island Sanctuary is a private instance with no other players, which makes it one of the lowest-risk places to automate, but the risk is never zero. Never talk about plugins in-game.
2. **I can't run the game.** I write and compile the code in the cloud, but only you can test it in-game. Development will be a loop: I build → you install the update → you test → you tell me what happened (and send `/xllog` output) → I fix.
3. Patches can break things. After a big FFXIV patch, Dalamud and our plugin need updates. Usually that's a version bump plus small fixes.

---

## 2. How a Dalamud plugin works (60-second version)

- **XIVLauncher** starts the game with **Dalamud**, a framework that loads plugins (C# `.dll` files) into the game.
- A plugin can **read game memory** (your island state), **call game functions** (like pressing "Collect"), **draw windows** (with *ImGui*, the UI library BossMod also uses) and **talk to other plugins** over *IPC*, e.g. "vnavmesh, walk to these coordinates".
- Plugins are installed through `/xlplugins`. Besides the official list, you can add **custom repositories**: a URL to a small `repo.json` file that says "here is a plugin, download it from here". That's how you'll install Island Pilot on your gaming PC.

---

## 3. Architecture

```
┌────────────────────────── Island Pilot ───────────────────────────┐
│                                                                   │
│  Game/IslandSnapshot      every 0.5 s: copy island state out of   │
│        │                  game memory into plain C# objects       │
│        ▼                                                          │
│  Recommendations/         rules: "granary idle → send it",        │
│  RecommendationEngine     "crops ready → collect", "rank up!"…    │
│        │                                                          │
│        ▼                                                          │
│  UI/ (MainWindow + Pages) custom theme, sidebar, dashboard,       │
│        │                  cards, STOP button                      │
│        │  "Do it" click                                           │
│        ▼                                                          │
│  Automation/Routines      e.g. CollectFarm = [walk, interact,     │
│        │                  wait for window, collect, close]        │
│        ▼                                                          │
│  Automation/TaskRunner    runs one step per frame, timeouts,      │
│        │                  stops on any failure or on STOP         │
│        ▼                                                          │
│  Integrations/            vnavmesh (walking), Visland (gathering) │
└───────────────────────────────────────────────────────────────────┘
```

Design rules we stick to:

- **Read-only first.** The snapshot never changes anything. If reading fails, only the display breaks.
- **Act like a human.** Game functions are only called while the matching game window is open, after walking there and interacting, exactly as you would. No calling "collect" from across the island.
- **Always stoppable.** A big STOP button, `/ip stop`, leaving the island, or any failed step stops everything.
- **Fail loudly.** Every step has a timeout. On failure we print to chat what went wrong.

### Folder layout

| Path | What's in it |
|---|---|
| `IslandPilot/Plugin.cs` | Entry point: wires everything together, `/islandpilot` command |
| `IslandPilot/Configuration.cs` | Saved settings (recorded building locations, preferences) |
| `IslandPilot/Game/IslandSnapshot.cs` | Reads island state from game memory |
| `IslandPilot/Recommendations/` | The "what should I do now" rules |
| `IslandPilot/Automation/` | TaskRunner, generic steps (walk/interact/wait/close), routines |
| `IslandPilot/Integrations/` | vnavmesh + Visland IPC, dependency checks |
| `IslandPilot/UI/` | Theme, custom widgets, main window, one file per page |
| `.github/workflows/build.yml` | Builds every push; publishes releases + `repo.json` from `main` |

---

## 4. The UI

It isn't the default Dalamud look. The UI is custom-drawn:

- **Header** with gradient, island rank, cycle day and cowries.
- **Sidebar** with icons: Dashboard · Granaries · Farm · Pasture · Workshop · Gathering · Setup · Settings. The Dashboard shows a red badge with the number of urgent items.
- **Dashboard**: stat tiles (rank/xp, cowries, granaries busy, workshops), quick actions, and a **prioritised recommendation list** (Urgent / Suggested / Info) with a **"Do it"** button where automation exists.
- **Status bar** (always visible): what the automation is doing, a progress bar, and a big red **STOP**.
- **Settings**: accent colour presets (Lagoon, Sunset, Orchid, Sky, Leaf), pacing, overcap protection.

All colours and styles live in `UI/Theme.cs`, so restyling everything means editing one file.

---

## 5. Roadmap

Each phase ends with something you can test. Report back after each one.

### Phase 0: Foundation ✅ (this version, 0.1)
- Project, build pipeline, custom plugin repository for installing on another PC.
- Custom-themed window, sidebar, pages, STOP button.
- Live island snapshot: rank/xp, cowries, granaries, farm plots, pasture animals, workshops.
- Recommendation engine (first set of rules).
- Setup page: dependency checker (vnavmesh / Visland) and **recording building locations**.

**Test checklist for you:**
1. Plugin installs from the custom repo and opens with `/ip`.
2. On the island, the header shows the correct rank and cowries.
3. Granaries/Farm/Pasture pages show data (you may need to open each building once).
4. Setup page detects vnavmesh as LOADED.
5. Record all 4 buildings.

### Phase 1: Collect automations 🧪 (code written, needs your testing)
- "Walk there & collect" for granaries, farm, pasture; "Collect everything"; `/ip collect`.
- Each one is walk (vnavmesh) → interact with the recorded sign → wait for window → collect → close.
- **Things that may need fixing after your test:** whether interacting with the sign opens the window directly or shows a menu first; the exact window names; distances.

### Phase 2: Granary expeditions & overcap safety 🧪 (code written, needs your testing)
- Island Pilot learns your unlocked destinations the first time you open a granary window.
- Pick a preferred destination per granary on the Granaries page, or keep the current one.
- "Walk there, collect & re-send": collects, then starts/extends expeditions (default 7 days, extend at ≤1 day left), only if you have the cowries (50/day).
- Overcap protection: granary loot that would push a material past 999 is not collected (switchable in Settings). The page shows POUCH FULL / SOME OVERCAP.
- **Test checklist:** open a granary once by hand → the destination dropdown fills. Set a preferred destination → the Dashboard "Do it" button collects and re-sends. Check in the game window that the destination and days are right.

### Phase 2.5: Gathering list, build planner, quality of life 🧪 (code written, needs your testing)
- **Gathering list** (GatherBuddy-style): pick materials + total amount wanted. Island Pilot picks the nearest node that gives a needed material, travels there, switches to Gather mode, gathers, and repeats until every target is met.
  - Where to look comes from the game's own gathering-log areas. Every node it gathers from is **learned** (position + what it gave), so later runs go straight to known nodes.
  - If it can't find a node for something 3 times, it skips it and tells you. Gather one by hand once and it learns the spot.
- **Build planner**: next facility upgrades and landmarks with have/missing materials, READY TO BUILD badges, and **Gather missing**, which puts the missing gatherable materials on the gathering list. Placing the building is still done by you in the game's construction menu.
- **Auto-mount** (mount roulette) for trips longer than 30 yalms, auto-dismount before interacting.
- **Auto-answers**: while automating, Yes/No prompts are confirmed and "what do you want to do" menus pick the first option.
- **Minimize button** (or double-click the header): shrinks the window to a small bar with status + STOP.
- **Test checklist:** add one material (e.g. 20 of something you see nearby) and press Start gathering. Watch: does it mount, walk to a node, switch to Gather mode, gather, and repeat? Paste `/xllog` lines if it gets stuck.

### Phase 3: Workshop (the big one; most cowries)
- Read the **supply & demand** and **popularity** data the game already has.
- **Solver**: pick the best daily schedule with the known community heuristics (peak cycles, efficiency bonus for chaining related items, groove). Or **import** a schedule from the community (Overseas Casuals format).
- "Apply" button: fill tomorrow's (or the whole week's) agenda in all workshops using the game's own `ScheduleCraft` function, with the agenda window open.
- Show which **materials** the schedule needs versus what you have, and feed missing materials into the gathering planner.

### Phase 4: Farm & pasture management
- Plant: pick a seed per empty plot and entrust it to the mammets.
- Pasture: feed/entrust animals and flag hungry ones.
- Daily "maintenance" routine: collect + re-entrust + feed in one click.

### Phase 5: Gathering
- Material planner: "for this week's workshop schedule you need 120 Island Copper Ore" → pick routes.
- Run gathering routes via Visland IPC (works today if you paste a route), later possibly our own route runner on top of vnavmesh.

### Phase 6: Progression assistant
- Rank-up alerts (in from 0.1), what the next rank unlocks.
- Building / upgrade planner: what you can afford right now (cowries + materials) versus what's still missing.
- "Daily loop" button: collect everything → re-send granaries → maintain farm/pasture → check workshop → gather what's missing.

### Phase 7: Polish
- Overlay mini-widget (small always-on panel like BossMod's), keybind for STOP, notifications when granaries finish, multi-character support.

---

## 6. Distribution (installing on your other PC)

You don't need Visual Studio, .NET or anything else on your gaming PC. The flow:

1. Code is pushed to GitHub → **GitHub Actions** builds the plugin in the cloud.
2. On `main`, the workflow publishes a **Release** with `latest.zip` (the plugin) and `repo.json` (the custom repository file).
3. On your gaming PC you add the custom repository URL once:
   `https://github.com/dazwn/ffplogon/releases/latest/download/repo.json`
4. From then on, every new release shows up as a normal plugin update in `/xlplugins`.

### ⚠️ The repository has to be public

Dalamud downloads `repo.json` and `latest.zip` without logging in to GitHub. **While `dazwn/ffplogon` is private, those downloads fail.** Options:

- **A. Make this repo public** (GitHub → Settings → General → Danger zone → Change visibility). Simplest.
- **B. Keep the code private, publish releases to a second, public repo** (e.g. `dazwn/islandpilot-releases`). The workflow needs a token with access to that repo. Ask and I'll set it up.
- **C. Manual install, no repo:** download `latest.zip` from the workflow run's *Artifacts*, unzip it on your PC, and add the folder's `IslandPilot.dll` under `/xlsettings` → *Experimental* → *Dev Plugin Locations*. Works with a private repo, but no automatic updates.

---

## 7. How we'll work together

1. I change code, compile it here, and push to the branch.
2. To publish a version you can install, merge into `main` (I can open a pull request when you ask).
3. You update the plugin in game, test, and tell me what happened. Most useful: what you clicked, what you expected, what happened, and the output of `/xllog` (filter for `IslandPilot`).
4. Repeat.

## 8. Glossary

| Word | Meaning |
|---|---|
| Dalamud | The plugin framework XIVLauncher injects into the game |
| IPC | How plugins call each other (e.g. us → vnavmesh "walk to X") |
| Addon | A game UI window, e.g. `MJIGatheringHouse` = granary window |
| Agent | The game's logic object behind a window |
| MJI | Internal game code name for Island Sanctuary |
| ClientStructs | Community map of game memory and functions |
| Lumina | Reads game data tables (item names, ranks, etc.) |
