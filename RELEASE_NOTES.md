# FS-20 Vortex Family 0.7.7.7

**This update fixes a timeout that could leave players stuck on “Getting AuthTicket” when joining a multiplayer session.** Update the host and every player to **0.7.7.7** before reconnecting. The default multiplayer settings work for matching installations.

## What changed

- The client now checks installed mods once per connection attempt, down from four times. The server performs one check at startup instead of three.
- The check finishes before the connection opens. Multiple plugin entries that share one DLL now read that file once per check.
- The family waits for the game to complete Steam authentication before exchanging compatibility messages. Passwords, game build checks and matching mod requirements remain in effect.

All eleven variants, liveries and the faster startup introduced in 0.7.7.6 carry over.

## Verification

A Steam client joined a password-protected dedicated server, loaded the map, disconnected and rejoined. Under an artificial delay of 6.5 seconds per client check, 0.7.7.6 timed out. The fix completed the check before connecting and reached the map. The server and client ran on one PC. A session between two separate PCs remains unverified.

## Updating

Download **FS-20-Vortex-Family.zip** for the playable mod. Requires Nuclear Option **0.34.6**, BepInEx 5 and Blueprinter 2.1.1 or newer. Close the game before updating. Keep a single installation of the family and make sure the host and all clients use matching game and mod versions. If you use NOMM, update the existing entry once the catalog lists 0.7.7.7.

The versioned source ZIP is for developers. SHA256SUMS.txt covers both archives.

If you still get stuck, please report the step shown on screen, the game and mod versions on both sides, and the relevant lines from both BepInEx logs. Remove personal information before sharing.
