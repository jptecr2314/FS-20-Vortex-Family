# FS-20 Vortex Family 0.7.8.0

**Cold Front brings a new cockpit renderer, changes to AI and a new loadout format. This update brings all ten Vortex variants to Nuclear Option 0.35.** The stock FS-20B stays in the family selector with its native flight model and vapor.

## What you will notice

- **Aircraft selection.** The A and C wing conversion now fits the revised stock mesh. A failed conversion used to prevent several aircraft further down the family tree from appearing. The original paint coordinates and the removal of the VTOL roll posts are preserved.
- **Night Attack paint.** Changing the FS-20NA camouflage now checks the texture slots declared by each shader, keeping the optical glass and mechanical parts separate from the painted skin.
- **Cockpit visibility.** The FS-20E, FS-20EX and E/F-20G now take the inner canopy glass directly from the stock Vortex. A renamed material could put an opaque metal panel across the pilot's view. The tandem seats also use the game's new crew indices.
- **AI and infrared signature.** The EX reads the incoming missile tracked by the new AI when responding to an IR warning. This fixes the startup error in `RunEvadeMode`. The family inherits the updated Vortex nozzle values once. The EX retains its own 20% reduction per engine relative to the E.
- **Weapons and stores.** The bays, wing stations, quad racks, wingtip ECM, escort pods and external tanks now use the new mount format. Saved weapon selections, station restrictions, store costs and takeoff estimates follow that format. CinderSpear uses the updated native IR seeker settings.
- **Damage and multiplayer.** Updated collision bounds and damage forwarding for the new physics API. This build keeps the remote slat and condensation synchronization introduced in 0.7.7.9.

## Installation

1. Close Nuclear Option. Use game version **0.35**, **BepInEx 5.4.23.6** and [Blueprinter 2.2.0](https://github.com/nikkorap/NOBlueprinter-Releases/releases). Install the dependencies separately.
2. Update the existing mod in NOMM when the new version appears, or download **FS-20-Vortex-Family.zip** below. For manual installation, update the contents of your existing `BepInEx/plugins/VortexConventional` folder. Keep one copy of the DLL and the complete `BuiltinPaints` folder.
3. Match the game, mod and dependency versions on the server and every client. Players staying on 0.34.6 should keep [0.7.7.9](https://github.com/jptecr2314/FS-20-Vortex-Family/releases/tag/fs20-v0.7.7.9).

The versioned source ZIP is for developers. **SHA256SUMS.txt** covers both downloads.

## Tests on 0.35

All ten variants opened from the family selector. The test resolved 864 station and weapon entries, checked the new HUD and HMD connections, and ran the Strike Vortex alongside ten AI aircraft. A private Steam client joined a dedicated server and reconnected on the same PC. All ten remote aircraft received slat updates and all 262 vapor layers had fresh load data on both passes.

A session between separate PCs, extended combat and compatibility with every third-party loadout are still unverified. See the [test notes](https://github.com/jptecr2314/FS-20-Vortex-Family/blob/fs20-v0.7.8.0/QA.md) for scope and limits.
