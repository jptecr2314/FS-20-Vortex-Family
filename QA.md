# Compatibility and checks for 0.8.2

The aircraft list preserves all eleven entries from 0.8.1 in their previous mask positions and appends FQ-20AN. The offline variant policy test exercised all 4,096 subsets and 16,777,216 acknowledgement pairs. This checks policy and serialization only.

Earlier FQ-20AN mission tests on Nuclear Option 0.35.4 covered escalation changes, activation, loss of the drone, conventional ejection and the transition from remote control to external camera and map. The later badge, visual effects and combined count still need an in-game check. The final package has not been flown or tested in multiplayer.

## Previous Pathfinder checks from 0.8.1

Nuclear Option 0.35.4 with BepInEx 5.4.23.6 and Blueprinter 2.2.2.

- The loadout check found 28 compatible positions across eleven FS-20 variants. Repeating registration kept a single option per compatible mount.
- In an automated offline mission, the FS-20E fired both rounds from its internal station. The count fell from two to one to zero, and both sensors separated.
- In a separate sensor check, the parachute opened and the sensor shared two contacts over the datalink.

The firing sequence was automated. These checks do not cover manual flight or multiplayer. Pathfinder is for single player only.
