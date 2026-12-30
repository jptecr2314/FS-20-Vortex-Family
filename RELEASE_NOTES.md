# FS-20 Vortex Family 0.8.2.9

## Hangar fix

If the aircraft list was still loading when you opened the hangar, the FS-20 menu could show only the original Vortex or miss individual variants. The menu now picks up late arrivals while the aircraft grid is open. You can keep your existing stock and variant settings.

The hangar fix cannot restore a plugin that failed to load. If variants are still missing, please include the mission, your mod list and the BepInEx/LogOutput.log from that session.

## Two-seat Vortex updates

- On the FS-20E, FS-20EX and E/F-20G, choose pilot or WSO in the hangar. Invite a teammate flying the same variant, opt into Quick Match or choose an AI pilot. The crew shortcut defaults to F9.
- The rear cockpit keeps the Vortex panel. Hold Alt and click the side keys for FLT, TAC, STRS and SYS. Both TAC displays share a zoom setting. Radar state, weapon counts, countermeasures and warnings follow the aircraft.
- Select a tracked hostile on the map to designate it. Open NAV and right-click to set a destination. Shift and right-click append waypoints, up to 12 in total. Set altitude and speed per leg. A human pilot gets guidance and retains control.
- Two human crew members share the aircraft's personal damage credit equally. A solo player or a WSO with an AI pilot keeps the full share. Faction rewards are counted once.

## Installation

- Close the game and stop the server. Use the same 0.8.2.9 package on the host and all clients.
- In NOMM, update the existing FS-20 Vortex Family entry on the pre-release channel. For a manual install, use FS-20-Vortex-Family.zip and replace the entire BepInEx/plugins/VortexConventional folder.
- Keep BuiltinPaints and Pathfinder inside that folder. Disable any standalone Pathfinder copy.
- Requires BepInEx 5.4.23.6 and Blueprinter 2.2.0 or later. Use the same Blueprinter build on both sides.

Target game version is Nuclear Option 0.35.4.

Jp.T
