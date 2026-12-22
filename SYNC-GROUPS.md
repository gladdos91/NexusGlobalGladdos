# Sync groups

Sync groups let one controller and one lobby run several clusters that stay separate, such as Scrapyard, Galaxies and Creative. Before this change, all synced servers on a controller shared one save and one stream of player data.

Each cluster has a **Sync Group** number (0-255). Each server that is not on a cluster has its own. Everything starts in group 0, so existing networks keep sharing player data and keep their current save files.

| Data | Scope |
| --- | --- |
| Identities, factions, reputation, balances, progression, roles | Sync group |
| Chat, respawn locations, laser antenna messages | Sync group |
| Controller save, backups and replay queue | Sync group |
| Sectors and borders | Cluster |
| Online server list, last server, lobby, gate and script configs, sun rotation | Unchanged |

## Set up

1. Back up `WorldSaves` and every world.
2. Update the controller and the plugin on **every** server. An older plugin ignores sync groups and would still accept every group's messages.
3. In the controller, set **Sync Group** on the Clusters page. For servers that are not on a cluster, including the lobby, set it on the Servers page.
4. Restart all servers. A running server keeps its old group until it restarts.

A new group has no save on the controller. The first server to start in it uploads its own world's data, so players keep the factions and balances they had, and the groups drift apart from there.

Group 0 uses `WorldSaves/sandbox.sbc` as before. Other groups use `WorldSaves/SyncGroup_<number>/`. The controller's data page has a group selector, and importing a save only needs the servers in that group to be offline.

## Gates and warps

The Gates and Warps pages have a cluster box. Choose a cluster to see only its gates or warps, and new ones start on its servers. Servers are listed by cluster and sector.

- A gate only reacts to ships on the servers its ends are on, so two clusters can use the same coordinates.
- `!warp`, `!warplist` and the warp LCD only show warps in the server's own sync group, so two clusters can use the same warp name. If clusters in one group share a name, the server's own cluster wins.
- The Gates page warns when a gate joins two sync groups, because ships can't use it.

Clusters in the same sync group can still share gates and warps.

## Travel between groups

- Players can move between groups through the lobby, without their character.
- Gates refuse grids going to another group. `!warp` is refused too, because it carries the character's inventory.
- `!nexus switch <clusterID> <sector ID or "name">` replaces `!nexus switch <serverID>`. Leaving out the sector lists the cluster's sectors. In the same group it moves the character to the sector. To another group it sends the player without the character.

## How it works

- `SyncGroups.cs` (NexusAPI) holds the rules: a server's group, and which message types stay inside a group.
- The network proxy sends messages to every server, so the plugin filters them on arrival. `RegionHandler` sets `NetSubscriber.MessageFilter`, which looks up the sender's group from the server ID already in each message. Controller messages always pass. The message format is unchanged; `ClusterData` and `ServerData` each gain one optional field.
- `SyncGroupSave.cs` holds one group's save, file and backups. `SaveSync` keeps one for each group.
- `CommandSync` keeps one replay queue per group. This has to happen on the controller, because replayed messages no longer carry their sender.
- `GateWarpRules.cs` (NexusAPI) decides which end of a gate a ship enters and which warps a server can use.
- `SyncGroupService` remembers the group each server was given at startup, so editing the config does not move a running server's saves.

## Changes that also affect group 0

- **Two-way gates:** a server with only gate 2 also checked for ships at gate 1's coordinates. Each end now only works on its own server.
- **Sector trees:** `RegionHandler` added every server's sectors to every cluster, so overlapping clusters could send ships to each other's servers. Each cluster now uses only its own servers' sectors, and clients only receive their own cluster's borders. A network that relied on flying from one cluster into another needs a gate instead.
- **`!nexus switch`** has the new arguments described above.

## Known limits

- Admin settings and the creative tools switch are still stored once per player for all clusters.
- After a switch between groups, the client may show the previous group's factions. This comes from reading the Seamless Client code and has not been tested.

## Verification

```powershell
dotnet run --project Tests\SyncGroupChecks\SyncGroupChecks.csproj -- "$env:TEMP\NexusSyncGroupChecks"
```

| Part | Status |
| --- | --- |
| Controller and web controller | Compile in Debug |
| Sync group checks (74) and lobby joining checks (19) | Pass, run under Wine on Linux |
| Plugin sector trees, message filter, group check and switch positions | Pass in a small simulation with stand-ins for the game libraries; not part of this repository |
| Plugin build | Compiles in Debug and Release against the game libraries and Torch built from source |
| Live servers | **Not done yet** |

Check these on a staging network before release:

- A faction, balance or progression change in one group reaches every server in that group and never appears in another, including after restarts.
- A player going lobby, group 1, lobby, group 2 sees the right faction and balance each time.
- A gate refuses a grid going to another group, and the grid stays intact.
- Two clusters with a gate at the same coordinates and a warp with the same name each use only their own.
- An existing one-cluster network upgrades in group 0 with no data lost.
