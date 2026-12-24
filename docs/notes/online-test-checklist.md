# Online two-player test checklist

1. Both machines: install this build. Host: set `ActiveMap = straight3`. Friend: remove `straight3` from their maps folder and `maps/received/`, and set their own ActiveMap to something else or leave it empty.
2. Host creates a Steam lobby and the friend joins.
   - Host log: `[MapSync] handlers registered (... host)`, then `announce sent to client N (connected)`.
   - Friend log: `handlers registered (... client)`, `announce received: 'straight3' ...`, `no local copy ... requesting it from the host`, `chunk progress 1/1`, `transfer complete ... SHA-256 verified`, `saved received map to ...received\straight3-xxxxxxxx.ssmap.json`, `map 'straight3' ... ready`.
   - Host log: `request from client N`, `sending ...`, `chunk 1/1 sent`, `client N ack ...: Ok`.
3. Start a race on Snake.
   - Both logs: `Built straight3 on 'Snake' ...`.
   - Friend log: `[MapSync] InitLevel as client: host map ... ready` (plus `own ActiveMap '...' ignored` if they had one set).
   - Visually: both see the same road, and surface swaps and obstacles line up.
4. Leave, then rejoin or start a new lobby. The friend log should show `local hit (received): ...; no transfer needed`.
5. Copy the identical file into the friend's user maps folder. The friend log should show `local hit (user)`. Then edit one byte of the friend's copy, for example the name. It should no longer match, so the friend gets `received` or requests it again.
6. Host presses F8 after changing ActiveMap mid-lobby. Host log: `announce sent to N client(s) (active map changed)`. Friend log: a new announce, then a fetch.
7. Host sets ActiveMap empty and presses F8. The friend log should show `host plays stock`, and the next race is stock on both machines.
8. Race-start case (optional): use a large map and start the race immediately after joining. The friend log should show `InitLevel reached while the map transfer is incomplete ... holding`, then either `map ready after X s; resuming InitLevel` or, after 10 s, `playing stock this round`. The host should wait in the "waiting for players" state until then.
9. Join mid-round. Host log: `client N joined while map 'straight3' is built: they get the map from the next round`.
10. Check that neither log has a `[MapSync] ... failed` line or any exception.

