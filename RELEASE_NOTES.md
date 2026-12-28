# FS-20 Vortex Family 0.8.2.7

## Hangar variant selector

Select **FS-20** in the hangar to open the available Vortex variants. This update addresses a report of separate aircraft tiles when using multiple mods. The family now groups its tiles at Harmony Priority.Last when the inventory opens or refreshes, matching the Ifrit and Mercator selectors.

The exact mod combination behind the report is unknown. If you still see separate entries, please share your NOMM modpack, the mission name and your BepInEx/LogOutput.log from the affected session.

Aircraft, loadouts and flight controls are unchanged. The FQ-20A camera recovery fix from 0.8.2.6 is included.

## Update the whole group

1. Close Nuclear Option and stop the server. Update **both the host and every client** to **0.8.2.7**.
2. In NOMM, choose the FS-20 Vortex Family pre-release. If you previously installed 0.8.3, select 0.8.2.7 manually. For a manual installation, download **FS-20-Vortex-Family.zip** and replace the entire `BepInEx/plugins/VortexConventional` folder.
3. Keep **BuiltinPaints** and **Pathfinder** inside that folder. Disable any standalone Pathfinder copy. Restart the host and wait for the mods to finish loading before joining.

Requires **BepInEx 5.4.23.6** and **Blueprinter 2.2.0 or later**. Use the same Blueprinter build and aircraft and weapon packs on both sides. Check that your exported mod list actually includes the FS-20 entry.

If joining still fails, save the host and affected client's `BepInEx/LogOutput.log` from the same attempt. Include the game build and mod versions with your report.

AI assisted development and verification. See the included notices for details.
