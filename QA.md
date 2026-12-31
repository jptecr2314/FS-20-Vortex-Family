# 0.8.4 compatibility checks

In Nuclear Option 0.35.4, all 11 variants and the original B appeared in one hangar group and passed 96 selection checks. All 12 flew and fired their guns in controlled AI scenarios with and without simulated autopilot, mount and map conflicts.

Four private dedicated sessions on one PC covered the E, EX and G with simulated latency, WSO reconnection and rejection of incompatible weapon options. Multiplayer remains experimental. These tests did not cover every mod combination or separate PCs.

Normal encyclopedia navigation passed. Rapid cycling can log a physics exception, also observed without the family installed.

## Earlier test history and procedures

# Multiplayer checks

## 0.8.3

Check a clean join, a client-only cosmetic child in the hierarchy and a changed weapon option. The first two should connect. The third should fail before the map loads and identify both entries. Reconnect with a compatible client.

# Hangar and crew checks for 0.8.2.9

At a compatible airbase, open the FS-20 menu, select the Night Attack variant and reopen the menu. Check that each allowed variant appears once. Repeat with one variant disabled. For delayed registration, hold entries out of the initial inventory snapshot and return them while the grid is open. Confirm that other families keep their own selectors.

On E, EX and G, check seat selection, shared targeting, radar, NAV and rear display interaction. With a private server and matching clients, check the pilot and WSO shares, a disconnect and a new reservation.

# Hangar compatibility in 0.8.2.7

The inventory patches now use Priority.Last. Other plugins can still modify the grid after grouping. See the release page for the tested combination.

# FQ-20A recovery checks for 0.8.2.6

On 0.35.4, returning the FQ-20A could leave the cockpit camera attached to the removed airframe. The offline regression used a positive sortie score in a hangar and checked the bonus, inventory, map, camera and next spawn. See the GitHub release for the multiplayer test scope.

# Compatibility and checks for 0.8.2.5

The 0.8.2 failure was reproduced with identical installations on a private dedicated server and local Steam client. The server checked the catalog before the SR-116 added its mounts. A later scan matched the client exactly.

The local fix passed initial connection, mission entry, FS-20NA replication, disconnect and reconnect on Nuclear Option 0.35.4 with Blueprinter 2.2.2. This included a second run with KR-67 Ifrit Family 0.1.15, Mercator Family 0.1.5.2 and a client-only HUD probe. Different binaries were still rejected. These checks were on one computer. They do not cover two separate PCs or every mod combination.

## Previous checks for 0.8.2

The aircraft list preserves all eleven entries from 0.8.1 in their previous mask positions and appends FQ-20AN. The offline variant policy test exercised all 4,096 subsets and 16,777,216 acknowledgement pairs. This checks policy and serialization only.

Earlier FQ-20AN mission tests on Nuclear Option 0.35.4 covered escalation changes, activation, loss of the drone, conventional ejection and the transition from remote control to external camera and map. The later badge, visual effects and combined count still need an in-game check. The original 0.8.2 release did not receive flight or multiplayer testing before publication.

## Previous Pathfinder checks from 0.8.1

Nuclear Option 0.35.4 with BepInEx 5.4.23.6 and Blueprinter 2.2.2.

- The loadout check found 28 compatible positions across eleven FS-20 variants. Repeating registration kept a single option per compatible mount.
- In an automated offline mission, the FS-20E fired both rounds from its internal station. The count fell from two to one to zero, and both sensors separated.
- In a separate sensor check, the parachute opened and the sensor shared two contacts over the datalink.

The firing sequence was automated. These checks do not cover manual flight or multiplayer. Pathfinder is for single player only.
