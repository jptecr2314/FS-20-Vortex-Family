# FS-20 Vortex Family 0.8.2.5

**Multiplayer hotfix for Nuclear Option 0.35.4** · Jp.T

Some players saw **Connection lost during FS-20 check** even when everyone had installed the same files. A dedicated server could check its weapon list before the SR-116 Pathfinder had finished adding its loadout options. A client joining later would see a different list and get disconnected.

The family now registers those options before comparing the host and client. The compatibility check still rejects mismatched builds. The aircraft roster and loadouts are unchanged from 0.8.2. The SR-116 remains single-player only.

## Update the whole group

1. Close Nuclear Option and stop the server. Update **both the host and every client** to **0.8.2.5**.
2. In NOMM, choose the FS-20 Vortex Family pre-release. If you previously installed 0.8.3, select 0.8.2.5 manually. For a manual installation, download **FS-20-Vortex-Family.zip** and replace the entire `BepInEx/plugins/VortexConventional` folder.
3. Keep **BuiltinPaints** and **Pathfinder** inside that folder. Disable any standalone Pathfinder copy. Restart the host and wait for the mods to finish loading before joining.

Requires **BepInEx 5.4.23.6** and **Blueprinter 2.2.0 or later**. Use the same Blueprinter build and aircraft and weapon packs on both sides. Check that your exported mod list actually includes the FS-20 entry.

If joining still fails, save the host and affected client's `BepInEx/LogOutput.log` from the same attempt. Include the game build and mod versions with your report.

AI assisted development and verification. See the included notices for details.
