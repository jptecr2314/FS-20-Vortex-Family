# FS-20 Vortex Family 0.8.4

## Missing aircraft or a missing family menu

Check the last **[FS-20] Compatibility report** in **BepInEx/LogOutput.log** after the main menu loads. **11/11 variants + stock B** describes the aircraft catalog. A base, faction, mission, escalation level or host setting can still limit the menu. **COMPATIBILITY** identifies a shared method with other patches. **INCOMPLETE** names a step that failed. Check the earlier error for that step. If you see **online blocked**, resolve that failure and restart the game before joining.

## Multiplayer compatibility

Install the same 0.8.4 package on both ends for multiplayer (protocol 7). When the join window names a conflict, compare the host and client entries in BepInEx/LogOutput.log. If a connection closes before verification completes, check both logs from the same attempt.


**By Jp.T** · Nuclear Option 0.35.4

Select **FS-20** at a compatible base to choose from up to twelve aircraft, including the original FS-20B. Fly a two-seat strike mission, set up an escort jammer, refuel another aircraft or send a Pathfinder ahead to scout an area.

## Install or update

1. Close Nuclear Option. Install **BepInEx 5.4.23.6** and **Blueprinter 2.2.0 or later**. Keep only one copy of Blueprinter.
2. Disable standalone copies of SR-116 Pathfinder, Buddy, Escort Pod, AAM-98i and Shared Airframes. The family includes these features.
3. Choose one installation method.
   - **NOMM** — Use the existing FS-20 Vortex Family entry (`fs20vortexfamily`). Choose **Update** when available. Keep the mod enabled.
   - **Manual** — Extract **FS-20-Vortex-Family.zip** outside the game. Move any previous manual `VortexConventional` folder outside the plugin tree. Copy the complete `BepInEx/plugins/VortexConventional` folder into the matching location under the game. Alternatively, run `Install.ps1` from the extracted package with `-GamePath` set to the game folder. It backs up replaced files and includes Pathfinder. Run it again with `-CheckOnly` to verify the installed files against the extracted package without changing them.
4. Check that `VortexConventional.dll`, `BuiltinPaints` and `Pathfinder` are together. The latter contains `StagedReconPrototype.dll` and the SR-116 content bundle. Leave the bundle filename unchanged.
5. Launch the game and choose **FS-20**. If a variant is missing, check the mission, hangar and host settings. With BepInEx Configuration Manager, use **F1 → FS-20 Vortex Family → Variants** to adjust availability.

The separate source archive is for developers. To verify a ZIP before extracting it, compare its SHA-256 with the matching entry in `SHA256SUMS.txt`.

## Choose an aircraft

| Variant | Role and equipment |
| --- | --- |
| FS-20A | Conventional runway fighter with extra internal fuel |
| FS-20AHS | A with all-moving horizontal stabilators |
| FQ-20A | Uncrewed variant with a seat-mounted camera |
| FS-20B | Original VTOL Vortex |
| FS-20C | Wider wings and an arresting hook for carrier operations |
| FS-20CHS | Carrier variant with horizontal stabilators |
| FS-20E Strike Vortex | Twin engines, tandem seats and a combined internal bay |
| FS-20EX | Higher thrust and split flaperons |
| E/F-20G | Escort jamming, wingtip ECM and optional external tanks |
| FS-20T | VTOL delta wing with articulated slats |
| FS-20NA | Night attack with dedicated sensors |
| FQ-20AN | Uncrewed Vortex with an escalation-dependent Strategic bay |

## FQ-20AN

The FQ-20AN is a separate uncrewed Vortex with a single **Strategic bay** in place of the two internal weapon bays. The standard FQ-20A keeps its existing role and AI handover.

The AN appears in the mission selector only when nuclear authorization reaches one of these two levels. Rank, faction and stockpile rules still apply.

| Mission level | Bay selection | Payload | Uses shown |
| --- | --- | --- | --- |
| Tactical Nuclear | **10kt Ogive** | One GPO-10N | 1 |
| Strategic Nuclear | **500 Kt Ogive** | Two 250 kt GPO-Ns, triggered together | 1 |

The strategic pair draws two stores from the stockpile. The HUD, weapon list and MFD count it as **one activation**. An empty bay cannot produce a nuclear blast.

## Countdown and camera

- Select the loaded bay and press **Fire** to start a five-second countdown. The timer appears in the cockpit weapon readout. Destruction of a loaded drone also starts the countdown, even with another weapon selected.
- **Eject** (default **J**) while you still have control to cancel the countdown and destroy the AN conventionally. No AI pilot takes over.
- The remote link disconnects just before detonation. The camera pulls back to frame the blast, with distinct flash, fireball and cloud effects for each yield.
- The map opens five seconds after the blast. Open it manually to skip the external view.

The radiation badge is drawn separately beside the aircraft name so it fits the selector tile and does not depend on the font supporting the symbol.

## SR-116 Pathfinder

**Single player only.** Choose an ARAD-116-compatible station and select **SR-116 Pathfinder**. Select a target before firing. The carrier uses its position at launch, then releases a sensor near that area. The sensor descends under a parachute and shares contacts over the datalink. The original ARAD-116 remains selectable.

## Buddy refueling

**Receive fuel.** With the gear up, hold **REFUEL** on the radial menu, center the stick, select **Request Refueling** and release. Follow the bearing and range to your assigned tanker. Approach the basket under its left wing with your probe extended on the right. An AI tanker needs a suitable base, aircraft and mission resources. If the mission cannot dispatch one, place a tanker in the editor or have a player offer fuel.

**Read the displays.** In close formation the MFD shows the probe tip as a diamond. Move it toward the center. The HUD's **MOVE** cue gives the correction. **GAP** is distance in meters. Positive closure means you are approaching, negative means you are falling behind. Closure uses the selected speed unit, in km/h or kt. Watch for **CONNECTED** and an increasing kilogram count. Match the tanker's turn and speed. Fall back gently or select **Disconnect** to end transfer.

**Supply fuel.** Choose **Inner wing pylons → Buddy refueling**. Fly level with the gear up, then use **REFUEL → Available for Refueling**, **Deploy Hose** and **Clear for Contact**. The hose deploys from the left pod. The tanker retains a 35% reserve. The maximum flow is 12 kg/s.

## Rear cockpit and multiplayer

- On the FS-20E, FS-20EX and E/F-20G, choose pilot or WSO in the hangar. Invite a teammate flying the same variant, opt into Quick Match or choose an AI pilot. The crew shortcut defaults to F9.
- The rear cockpit keeps the Vortex panel. Hold Alt and click the side keys for FLT, TAC, STRS and SYS. Both TAC displays share a zoom setting. Radar state, weapon counts, countermeasures and warnings follow the aircraft.
- Select a tracked hostile on the map to designate it. Open NAV and right-click to set a destination. Shift and right-click append waypoints, up to 12 in total. Set altitude and speed per leg. A human pilot gets guidance and retains control.
- Two human crew members share the aircraft's personal damage credit equally. A solo player or a WSO with an AI pilot keeps the full share. Faction rewards are counted once.

Multiplayer is experimental. Use the same family package, game build, Blueprinter version and shared aircraft and weapon content on the host and clients. Leave Pathfinder unequipped in network sessions. Update all participants together. Wait for the mods to load before starting a session.

## Credits

The MIT license covers the author's contributions. See the included LICENSE and THIRD_PARTY_NOTICES.md for asset and dependency terms. AI assisted code, tooling and verification. Details are in the AI_ASSISTANCE.md files inside the family and Pathfinder folders.
