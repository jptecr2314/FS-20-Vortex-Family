# FS-20 Vortex Family 0.7.7.9

**Multiplayer fix for missing wing vapor and slat movement.** If a Vortex looked fine from the cockpit but its wings looked static to other players, this update addresses a synchronization bug that could cause that difference.

## What changed

- **FS-20A, AHS, C, CHS, T, NA and FQ-20A** now send both slat positions even after the game starts simulating the wings separately. Previously, a missing pair of slat values caused the receiving client to discard the entire update, including the data used to draw vapor.
- **FS-20E, EX and E/F-20G** keep their existing slat references. The stock **FS-20B** keeps its native effects.
- Remote animation skips detached parts and checks that the current layout still matches the received update. Flight controls and the vapor settings introduced in 0.7.7.8 are unchanged.

## Multiplayer testing

On a private Steam dedicated server with a client on the same PC, the fix brought remote surface updates from **3 of 10 to 10 of 10** AI variants. All ten also passed after reconnecting. A separate run with a 6.5-second delay during the file check delivered fresh data to all 262 vapor layers. A session between two separate PCs remains untested.

## Updating

**Update the server and every client together.** Use the same mod builds and load order. Close Nuclear Option and update your existing copy through NOMM when 0.7.7.9 appears, or download **FS-20-Vortex-Family.zip** below for manual installation. Keep only one copy installed.

Requires Nuclear Option **0.34.6**, BepInEx 5 and Blueprinter **2.1.1 or newer**. The versioned source ZIP is for developers. **SHA256SUMS.txt** covers both ZIPs.
