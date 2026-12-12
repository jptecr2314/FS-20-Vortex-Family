# FS-20 Vortex Family 0.7.7.6

**Faster startup for all eleven variants.** This update addresses reports that Nuclear Option appeared to freeze while Blueprinter loaded the FS-20 family. It keeps the previous release's aircraft, liveries and cockpit display fixes.

## What changed

- Fuselage cutouts now check nearby triangles and skip unnecessary work on panels outside the cut.
- Wing vapor setup looks up just the strip of wing it needs. Repeated texture samples on the NA are reused.
- The AHS and CHS start reading their geometry in the background. Unity still builds the aircraft on the main thread.

## What we measured

In an isolated Nuclear Option 0.34.6 profile with Blueprinter 2.1.2 and a NOMM-style installation, the longest pause between frames fell from **35.3 seconds to 4.9–5.0 seconds**. Blueprinter reported 36.0 seconds before the changes and 5.5–5.6 seconds afterward. These are measurements from the optimization candidate, not total game launch times. The reported crash was not reproduced on this machine.

## Updating

Download **FS-20-Vortex-Family.zip** for the playable mod. Keep only one installation active and use matching builds for multiplayer. The versioned source archive is for developers.

If startup still hangs, please include your game version, mod list and the end of BepInEx/LogOutput.log in your report.
