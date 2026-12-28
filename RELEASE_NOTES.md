# FS-20 Vortex Family 0.8.2.6

## FQ-20A sortie recovery

Returning a drone to base could award the sortie bonus but leave the camera inside the removed aircraft. The map could then stop responding when you tried to fly again.

The FQ-20A now releases its cockpit camera before opening the map. You can take another drone or switch aircraft in the same mission. The FQ-20AN retains its separate camera sequence. Aircraft, loadouts and the previous multiplayer compatibility fix are unchanged.

## Update the whole group

1. Close Nuclear Option and stop the server. Update **both the host and every client** to **0.8.2.6**.
2. In NOMM, choose the FS-20 Vortex Family pre-release. If you previously installed 0.8.3, select 0.8.2.6 manually. For a manual installation, download **FS-20-Vortex-Family.zip** and replace the entire `BepInEx/plugins/VortexConventional` folder.
3. Keep **BuiltinPaints** and **Pathfinder** inside that folder. Disable any standalone Pathfinder copy. Restart the host and wait for the mods to finish loading before joining.

Requires **BepInEx 5.4.23.6** and **Blueprinter 2.2.0 or later**. Use the same Blueprinter build and aircraft and weapon packs on both sides. Check that your exported mod list actually includes the FS-20 entry.

If joining still fails, save the host and affected client's `BepInEx/LogOutput.log` from the same attempt. Include the game build and mod versions with your report.

AI assisted development and verification. See the included notices for details.
