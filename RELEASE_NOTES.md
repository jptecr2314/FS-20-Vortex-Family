# FS-20 Vortex Family 0.7.8.2

## Joining a mission in progress

On a dedicated server, joining while the host loads a mission could start the same map twice and disconnect the player. During mission rotation, the server now uses the scheduled map broadcast. Clients still completing the FS-20 compatibility check receive their map after admission. Steam authentication, matching builds and the native duplicate character check remain required.

## E/F-20G in the Mission Editor

The G now builds its 29 presets from the live FS-20E loadouts. Each preset keeps seven station slots, including empty positions. The G applies its own four-missile ARAD option, paired escort pods and fixed wingtip ECM without editing the E or EX presets.

Install the same build on the server and every client. Use Nuclear Option 0.35.1, Blueprinter 2.2.0 and BepInEx 5.4.23.6.
