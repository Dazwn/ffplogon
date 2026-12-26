# Research notes

What each automation relies on, where that knowledge comes from, and how sure we are.
✅ = confirmed in source/data · 🧪 = written, needs in-game confirmation · ❓ = unknown

## Helper plugins

| Plugin | Needed? | Why |
|---|---|---|
| **MappingTheRealm** | Required (since Dec 2026) | vnavmesh's successor by Puni.sh. IPC used: `MappingTheRealm.ApiVersion`, `IsReady`, `GetMeshStatus`, `MoveTo(Vector3, bool fly)` (Task, ends on arrival/failure), `MoveAlongPath`, `IsMoving`, `IsPathfinding`, `GetNearestPointOnMesh`, `GetFloor`, `GetLastRouteFailure`, `Stop`. Never called with fly=true except while diving. ✅ (read from its source) |
| **vnavmesh** | Fallback only (being discontinued) | Pathfinding & walking. We use its IPC: `Nav.IsReady`, `SimpleMove.PathfindAndMoveCloseTo`, `Path.IsRunning/Stop`, `Query.Mesh.PointOnFloor`. ✅ (read from its source) |
| **Visland** | Optional | Runs recorded gathering routes. Its `visland.GatherItem` IPC only works inside the *normal* gathering window, so it does not help on the island. ✅ |
| YesAlready / TextAdvance | Not needed | Island Pilot answers Yes/No and menu prompts itself while automating. |

No other plugin is needed. Everything else is done with the game's own functions (FFXIVClientStructs) and data (Lumina).

## Island gathering

- ✅ Island gathering nodes are **not** regular "gathering points". Visland's island routes identify them by object id (BaseId), and its "is this a node" check is skipped on the island.
- ✅ Node ids come from the data: each `MJIGatheringObject` row names its node via `EObjName`. That row id is the same id the in-world event object has. Island Pilot builds the full list of node ids from this at startup.
- ✅ Visland interacts using `TargetSystem.OpenObjectInteraction(obj)`. Island Pilot now does the same, replacing `InteractWithObject`.
- 🧪 Gather mode is switched by clicking the island HUD (`MJIHud` callback 11 → `ContextIconMenu` 0,1,82042,0,0), copied from Visland.
- ❓ Which node gives which item is not in an obvious data table, so Island Pilot **learns** it (inventory before/after each gather), including when you gather by hand.
- ❌ The gathering-log map areas (`MJIGatheringItem.X/Y/Radius`) don't convert to world positions with the usual map formula (they pointed ~1400y away). They're ignored until calibrated. Plan: fit the conversion from learned node positions.

## Granary / farm / pasture / workshop

- ✅ Functions: `MJIGranariesState.CollectResources / SelectExpeditionCommit`, `MJIFarmState.CollectAll`, `MJIPastureHandler.CollectLeavingsAll`, `MJIManager.ScheduleCraft`. Visland calls these the same way, with the matching window open.
- 🧪 Window names: `MJIGatheringHouse` (granary), `MJIFarmManagement`, `MJIAnimalManagement`, `MJICraftSchedule`.
- 🧪 Whether interacting with each sign opens the window directly or shows a menu first. Island Pilot picks the first menu option if a menu appears.

## Movement

- 🧪 Mount Roulette = general action 9, Dismount = general action 23.
- ✅ vnavmesh `PathfindAndMoveCloseTo` stops next to obstacles (trees/rocks) instead of trying to walk into them.

## Construction / upgrades

- ✅ The game has a construction agent/window (`MJIBuilding`, plus `MJIBuildingMove`). Plot and landmark placements are in `MJIManager` / `IslandState`.
- ❓ No plugin or public source documents the callback the construction window's final button sends. Visland doesn't automate construction.
- 🧪 Island Pilot's "Go there & build" travels to the facility, interacts, answers menus (picks options like *Upgrade/Expand/Construct*, confirms Yes/No) and stops at the construction window.
- 🧪 **Click recorder** (Settings): hooks `AtkUnitBase.FireCallback` read-only and logs every window opened plus every callback. One recorded manual upgrade gives us the exact final click to automate.
