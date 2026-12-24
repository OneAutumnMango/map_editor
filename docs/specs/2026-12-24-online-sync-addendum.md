# Addendum: Online map sync (pulled forward from sub-project 4)

**Status:** approved by the user on 2026-12-24. It supersedes the Core spec's "solo/local only" online rule.

## Decision

The user plays online with friends who all have the mod installed, so online play must work.

- **The host is the authority.** The host's `ActiveMap` decides the map for everyone in the session. A client's own `ActiveMap` is ignored while it is a client.
- **A file is sent only when it is needed.** Each client checks whether it already has the identical map file, by matching `id` and SHA-256 of the file bytes.
  - If it has it, it uses its local copy and nothing is transferred.
  - If not, the host sends the file to that client.
- **Clients without the mod** never get a map message. They play the stock level as usual. This mismatch is unsupported; we log what we can.

## Protocol (Unity Netcode named messages, `CustomMessagingManager`)

The game itself registers no named messages. Message names are prefixed `slipskid.mapeditor/`.

| Message | Direction | Payload |
|---|---|---|
| `announce` | host → client | protocol version (int), map id, map version, SHA-256 hex, byte length, host level name. An empty id means "stock". |
| `request` | client → host | map id and SHA-256 that the client wants |
| `chunk` | host → client | SHA-256, chunk index, chunk count, bytes (≤ 32 KB each, reliable fragmented delivery) |
| `ack` | client → host | SHA-256 and status: ok, rejected or error text |

**When the host sends `announce`:**
- to each client as it connects (`OnClientConnectedCallback`);
- to all clients whenever the host's active map changes (F8 reload or config change);
- again right before the host builds the map in `InitLevel`.

**What a client does when it gets `announce`:**
1. It looks up the map: first the user maps folder, then plugin `maps/` folders, then `BepInEx/config/MapEditor/maps/received/`.
2. If the id and hash match a local file, it sets `PendingMap` to that file.
3. Otherwise it sends `request`, receives the chunks, and checks length and SHA-256.
4. It parses with `MapSerializer` and validates with `MapValidator`, using the normal 5 MB cap.
5. It saves the file as `received/<id>-<sha8>.ssmap.json` and sets `PendingMap` to it.
6. If the received file fails validation, it stays stock and logs an error. It never executes or loads anything except the JSON map.

**Race timing:**
- Clients build in their own `InitLevel` prefix, exactly as the host does.
- If a client reaches `InitLevel` while its transfer is still incomplete, it waits up to 10 s in the prefix's coroutine path before the level-ready signal. Failing that, it logs a clear warning and plays stock.
- The implementation must find a safe way to delay, or must guarantee transfer during the lobby phase. That might mean holding the client's map-loaded acknowledgement. Check the decompiled `GameManager` / `SceneManager` flow and document the choice.
- Announcing during the lobby makes the race-start case rare.

**Determinism:** every machine builds from identical bytes, so tile ids (`TileIdHasher`), spawn positions and the death plane match. Networked surface swaps therefore resolve to the same tiles.

**Limits:**
- Map bytes ≤ 5 MB, the same as the scanner cap.
- One transfer per client at a time.
- The host ignores `request`s for any hash other than its current one.
- At most 4 concurrent outgoing transfers.

## Replaces

The online guard added in commits ec28013 and d2580ea, which skipped the build in online sessions, is removed. The mid-round join warning stays: a player who joins mid-round gets the map from the next round.

## Not covered

- Spectators.
- Late joiners mid-round. They get the map at the next `InitLevel`.
- Mixed mod versions. `announce` carries a protocol version, and a mismatch is logged and leaves the client on stock.

## Implementation decisions (2026-12-24)

- **Delay mechanism: hold the client's map-loaded flag.** Decompiled flow: `SceneManager.LoadLevel`'s scene-loaded callback sets every local `PlayerData.loadedMap` (owner-written `NetworkVariable<bool>`) to true, then calls `ObstacleManager.InitLevel`, `LevelManager.InitLevel` and `SetState(WaitingForMapLoaded)` (server only). In `WaitingForMapLoaded` the server polls `GameManager.CheckIfPlayersLoadedMap` every `FixedUpdate`, with no timeout, and only moves on to `WaitingForPlayerToBeReady` (which spawns players) when every player's flag is true. `LevelManager.InitLevel` has no other caller. So when a client's transfer for the current level is unfinished, the `InitLevel` prefix returns false (skipping the original), sets the local flags back to false in the same frame (before Netcode's tick sends the true), waits in a coroutine up to 10 s, then re-runs `LevelManager.InitLevel` (with the build) and sets the flags true. On timeout the client plays stock for that round. The host keeps waiting meanwhile, so nobody spawns early.
- **Received files are never listed by the scanner.** The scanner reads only the top level of the user folder, so `maps/received/` is ignored by `MapRepository`; files there are used only as exact id + SHA-256 matches for an announce. They never appear in the F8 list and never satisfy a local `ActiveMap`.
- **Host determinism:** when hosting, the plugin snapshots the active map's file bytes and builds from a document parsed from exactly those bytes, so the bytes it announces and sends are the ones it builds.
- **Transport:** every sync message uses `NetworkDelivery.ReliableFragmentedSequenced` (chunks exceed the 1296-byte non-fragmented limit); FacepunchTransport maps all reliable deliveries to Steam's reliable ordered send. Fix round 1: the host paces chunks by bytes (160 KB/s total, round-robin between transfers, 64 KB burst), because FacepunchTransport silently drops sends once Steam's ~512 KB reliable buffer is full. A client sends `resend` (sha + up to 64 missing indexes) when the last chunk index arrives with gaps or after 3 s without a chunk; the host re-queues those inside the same budget. Maps rejected for their content are remembered per session and not requested again; `received/` keeps the newest 20 files.
