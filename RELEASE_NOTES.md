# FS-20 Vortex Family 0.8.3

**Update the host and every client together.** This pre-release uses multiplayer protocol 7. Older versions cannot join. If you kept the withdrawn December 27 build numbered 0.8.3, replace it with this download even if your mod manager shows the same version. Check SHA256SUMS.txt to identify the new build.

## Multiplayer fixes

- A cosmetic object added beside a damage part could prevent a join even when the synchronized parts matched. The FS-20E, FS-20EX and E/F-20G now ignore unrelated visual siblings when comparing component paths.
- When network content differs, the join window and host log show the first differing entry on each side. A weapon mismatch can identify the aircraft, station, option and weapon keys. Indices start at zero. Compare the short fingerprints if the names match.
- A connection that closes before the host replies now reports an unconfirmed check. Save BepInEx/LogOutput.log from both sides before restarting if this happens.
- The check still blocks incompatible network data. Fix the first reported difference and reconnect to check for any others.

## Installation

Use **FS-20-Vortex-Family.zip** with Nuclear Option 0.35.4, BepInEx 5.4.23.6 and Blueprinter 2.2.0 or newer. Extract the BepInEx folder into the game directory or use the bundled installer. Keep one complete copy including BuiltinPaints and Pathfinder. Leave Pathfinder unequipped in multiplayer.

Multiplayer remains experimental. Local dedicated server checks used Blueprinter 2.2.2 and 240 ms simulated round-trip delay. Separate PCs and the original players' mod collection were not tested.

Jp.T
