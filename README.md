# Island Pilot

A Dalamud plugin for FFXIV's **Island Sanctuary**: a dashboard of your island, a to-do list of what to do right now, and one-click automation (walk to the building, open it, collect, close).

> **Status: early (v0.1).** The dashboard, recommendations and "collect" automations are written and compile, but they **have not been tested in-game yet**. Expect to report issues back so they can be fixed.

## Install (on your gaming PC)

1. **Install the helper plugin MappingTheRealm** (it does the walking; it replaces vnavmesh, which is being discontinued):
   `/xlsettings` → *Experimental* → *Custom Plugin Repositories* → add
   `https://love.puni.sh/ment.json` → Save → `/xlplugins` → install **MappingTheRealm**.
   If you still have vnavmesh installed, disable it. (Island Pilot falls back to vnavmesh only if MappingTheRealm isn't there.)
   (Optional: install **Visland** from `https://puni.sh/api/repository/veyn` for the Gathering page.)
2. **Add Island Pilot's repository** in the same settings list:
   ```
   https://github.com/dazwn/ffplogon/releases/latest/download/repo.json
   ```
   ⚠️ This only works if the GitHub repository is **public**: Dalamud can't log in to GitHub. See `docs/PLAN.md` → "Distribution".
3. `/xlplugins` → search **Island Pilot** → Install.
4. On your island, type `/islandpilot` (or `/ip`).

Updates: every push to `main` builds a new version automatically, and Dalamud offers the update the next time you start the game.

## Commands

| Command | What it does |
|---|---|
| `/islandpilot` or `/ip` | Open / close the window |
| `/ip collect` | Walk to granary, farm and pasture and collect everything |
| `/ip gather` | Start gathering everything on your gathering list |
| `/ip stop` | Stop any automation immediately |

## First-time setup in game

Open the **Setup** page. For each building (Granary, Farm, Pasture, Workshop): walk next to it, **target the sign you normally talk to**, and press **Record**. This only needs to be done once.

## Building it yourself

The GitHub workflow does this for you. Locally: install the .NET 10 SDK and XIVLauncher (which provides the Dalamud libraries), then `dotnet build -c Release`.

The full roadmap and design are in [`docs/PLAN.md`](docs/PLAN.md).
