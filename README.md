# FS-20 Vortex Family 0.8

**Multiplayer inventory, tactical map and AI bay fixes** · Nuclear Option 0.35.4 · BepInEx 5.4.23.6 · Blueprinter 2.2.0 or later

[Download the game package](https://github.com/jptecr2314/FS-20-Vortex-Family/releases/download/fs20-v0.8/FS-20-Vortex-Family.zip) · [Installation and controls](https://github.com/jptecr2314/FS-20-Vortex-Family/blob/fs20-v0.8/README.md) · [Checksums](https://github.com/jptecr2314/FS-20-Vortex-Family/releases/download/fs20-v0.8/SHA256SUMS.txt)

* **Multiplayer inventory.** Spent missiles, flare counts and jettisoned E/F-20G tanks stay in sync when you rejoin.
* **Map and MFD.** An early map request during a multiplayer scene change is ignored until the grid and mission clock are ready. Press the map key again after loading.
* **Combined bay.** The E, EX and G distribute the load across both sides of the bay even under simplified physics, preventing AI instability during repeated launches.
* **Multiplayer.** A local display plugin can now differ between players if it leaves the shared catalog and network components unchanged. Keep the game, family package, Blueprinter DLL and simulation content aligned across the session. Update the host and clients together.
* **Mission Editor.** Select **Buddy refueling** under **Inner wing pylons** to preview both pods. The left pod houses the hose. Fuel transfer activates when you fly.
* **Installation.** Run `.\Install.ps1 -GamePath "C:\Path\To\Nuclear Option" -CheckOnly` from the extracted runtime folder to check your installation without changing any files. Replace the example path with your game directory.

## Fly as a crew

Two people can now fly the **FS-20E Strike Vortex**, **FS-20EX** or **E/F-20G** together. The pilot flies the aircraft. The weapons systems officer (WSO) has a separate view, radar controls, target designation, guided weapons and countermeasures.

* **Start together.** Select the same team and two-seat variant. Choose Pilot and WSO in the aircraft selector. The pilot launches the sortie. For a solo flight, keep Pilot selected.
* **Join in flight.** The pilot selects **F9 → Open rear seat**. A teammate without an aircraft selects **F9 → Find a rear seat**. The pilot can keep flying while the other player joins or leaves.
* **Fly with AI.** In single player, choose WSO and press **Fly** at a compatible base. An AI pilot takes off from the hangar.
* **Work from the back seat.** The rear cockpit uses the front panel's geometry, bezels, switches and glass. Its upper display keeps the tactical picture and designation visible. Hold **Alt** to select a tab on either lower display, or use the mapped MFD controls. Choose **FLT** for flight data, **TAC** for tracks, **STRS** for stores or **SYS** for engine and electrical indications. In multiplayer the pilot supplies RPM, thrust, fire warnings and charge. Stale readings clear after 1.5 seconds.
* **Manage the station.** Press **F9** for systems and weapons. **Focus MFDs** returns to the displays. **Leave aircraft** releases the seat. **Eject** starts the escape sequence. The menu key is configurable.

## Refuel in a turn

An AI tanker starts a gradual orbit as fuel begins flowing. It can start earlier near a map edge or after a long approach. The orbit stays anchored to the map, and AI receivers follow the tanker's bank and relative motion. If you're receiving fuel, watch the bank cue on the HUD. **BANK L 12°** means the tanker is banking twelve degrees left. Match its turn and speed, and keep the probe in the basket. Player tankers keep manual control.

## Update from 0.7.9.4

Download **FS-20-Vortex-Family.zip** and close the game. Replace the complete **BepInEx/plugins/VortexConventional** folder with the one from the archive. Keep a backup outside the plugin tree. Disable any separate FS20Buddy prototype. The rear station and refueling system are included in the family plugin. No additional crew mod is required.

Use the same package on the host and every client. The host checks the family version and definitions. For a refused connection, compare the family ZIP, Blueprinter and aircraft and weapon packs and check the host's BepInEx/LogOutput.log. Multiplayer remains experimental. Local tests on one PC cannot confirm behavior between two independent Steam accounts or on high-latency connections.

## Buddy refueling

**Probe alignment on the MFD.** With an assigned partner inside 400 m, the radar window switches to AAR RX (receiving) or AAR TX (supplying). Target and landing video take priority. The radar view returns when service ends. No extra key is required.

Once both systems are extended, the center marks the basket and the diamond shows the probe tip as seen facing forward. Steer the tip toward the center. The numbers give its lateral and vertical offsets in meters. Beyond the one-meter ring a chevron points to the tip. GAP shows the remaining distance and positive M/S means closing. Amber calls for a correction. Wait for CONNECTED and the increasing kilogram count to confirm transfer.

**As a receiver**, fly a family aircraft with the gear up. Open the native radial menu and hold **REFUEL** for 0.4 seconds. Center the stick, point to **Request Refueling** and release. If you released on REFUEL, reopen the wheel within five seconds. **Cancel Request** leaves the queue. **Disconnect** ends transfer. **Extend Probe** is optional. **Retract Probe** also cancels an active approach. The F1 shortcut is unbound on fresh profiles. Existing custom bindings are kept. Follow the reported bearing, range, altitude and ground speed. Move behind the tanker and line up with the hose under its left wing. The probe opens on your right. Approach from behind with less than 3 m/s relative speed. The close-in readout gives the direction to move, remaining distance and closure. Once connected, move forward another meter or two at walking pace to put some slack in the reel, then match the tanker’s speed. Fall back gently to disconnect. The pilot retains control. In single-player, a player aircraft already in position behind a free tanker can also join without using the shortcut.

**As a tanker**, equip Buddy refueling on the inner wing pylons. The two stores carry up to 650 kg each. The cannon stays available. Fly straight above 500 m AGL at about 160 m/s, gear up. Use **REFUEL → Available for Refueling** to accept a join. Select **Deploy Hose** to trail the left drogue. Once it is fully out and the receiver is assigned, hold level and select **Clear for Contact**. The HUD shows receiver range and fuel delivered. **Breakaway** directs the receiver away and reels in. **End Service** also closes the station. The BUDDY trigger can still toggle the hose. Avoid banking, sudden speed changes or descending into terrain. The store cannot pump below 35% of usable tank capacity. The maximum transfer rate is 12 kg/s.

**AI dispatch** uses the mission's own AI launch opportunities. A request or an unengaged AI receiver with 16–38% fuel can trigger a sortie. An existing tanker is preferred. A new one requires a free AI slot, an eligible friendly base and aircraft above the faction reserve. There is no free spawn. Free Flight with no AI launch budget needs a preplaced tanker or a player-operated pod. Missions with scripted takeoffs and missions without native dispatch may require manual placement. In F1, AI dispatch and AI receivers can be disabled separately.

An AI tanker climbs, joins the track, assigns one receiver at a time and extends the hose once steady. Its target speed is 160 m/s and its nominal orbit radius is 10.5 km. Leave room to turn. A tanker already too close to a boundary may still overshoot it. Priority accounts for fuel, waiting time, player requests and distance. Aircraft with comparable needs prefer nearby tankers so they can stay in formation. A receiving AI aims for 82% fuel, then exits to the left. A low donor reserve, long idle period, launch or approach timeout, missed basket, high relative speed, damage or threat may interrupt service. Monitor fuel and divert before an unsafe wait. Automatic flight uses the game autopilot and a limited acceleration assist on the receiving AI during formation. No automatic flight assistance is applied to a player by this feature.

Waiting AI aircraft stage to the right and above the tanker when one is available. The thresholds are gameplay tuning. Network support is experimental. The stock B and ten added models can carry the pod. Physical fit, flight handling, pilot proficiency, weather, traffic and map boundaries still vary. Use matching versions on the server and all clients. The private network bench uses two processes on a single PC. Expect more movement over high-latency links.

## Previous family features

**0.7.8.3** fixes the black sky and white streaks that could appear when starting the FS-20E, FS-20EX or E/F-20G. Close the game completely before updating.

**Cockpit startup.** All ten added aircraft load their own JPTSA_OS profiles. The E, EX and G use synchronized three-screen checks. The E and EX display left and right thrust and afterburner status separately on the visor and 2D HUD. Conventional models no longer show VTOL indicators. The stock B retains its native displays.

**FS-20T rack clearance.** The four inner quad racks now clear the moving wheels in the tested gear cycle. Revised CinderSpear rail spacing and fin orientation also increase ground clearance. Disable the separate Escort Pod and AAM-98i packages, including their asset bundles.

**Cold Front compatibility.** Use Nuclear Option 0.35.4, Blueprinter 2.2.0 or later and BepInEx 5.4.23.6. Update the host and every client together.

**Wing vapor overhaul.** All ten mod variants now use gradual condensation that follows local airflow and moving surfaces. The stock B keeps its original effects. With BepInEx Configuration Manager, adjust **F1 > FS-20 Vortex Family > Vapor > Assumed relative humidity percent** (default 85%). See the [release notes](RELEASE_NOTES.md).

**[FS-20CHS 1:100 scale model](https://github.com/jptecr2314/FS-20-Vortex-Family/tree/fs20chs-print-kit)** · Free, non-commercial 3D printing kit with one-piece and split STLs, a flight stand, and BDF and PALA decals. Download it separately from the game mod.

Open the FS-20 tile in the aircraft selector to choose from eleven variants. The FQ-20A is an uncrewed FS-20A with the original canopy and ejection seat. A compact articulated camera mounts to the seat's headrest and tracks the local view. Pitch uses a rate command independent of G load. The airframe remains subject to native damage and part separation.

Use the game's Eject command to leave the FQ-20A and return to the map, including during a control-link interruption. The canopy and camera stay attached. In offline play or when flying as the host, the game's AI keeps an intact FQ-20A airborne after you leave. An aircraft with damage is abandoned in flight. A parked aircraft at a nearby friendly airbase returns to inventory.

The E includes 25 complete internal-bay loadouts in addition to its four existing presets. Mission restrictions still apply. If upgrading from the private standalone E, disable that separate plugin before loading the integrated family.

**Fuel efficiency.** Open F1 > FS-20 Vortex Family > Fuel to adjust all mod variants together or tune each one individually. Each control defaults to 100% and ranges from 25% to 200%. The two efficiencies multiply. With the general setting at 100%, setting the C to 50% doubles its fuel burn, including afterburner. The stock B keeps its original rates. Multiplayer players should match settings manually.

**Carrier hook.** Fixed sparks and scraping audio on stationary hook contact for the C, CHS and NA. The effect still plays when the hook slides across a solid surface.

**CinderSpear and quad racks.** The AAM-98i CinderSpear ships with the family. Under **Inner wing pylons**, every FS-20 variant can carry four MMR-S3s, AAM-29s, AAM-36s or AAM-98is per side. The T uses a different flange to clear the landing gear and its middle pylons. The family supersedes the standalone CinderSpear 0.3.7 and keeps its existing loadout keys.

## Selectable variants

With BepInEx Configuration Manager, open **F1 > FS-20 Vortex Family > Variants** to choose which aircraft are available for new purchases, reservations and AI selection. All eleven start enabled. You can still fly or sell aircraft you already own.

Offline changes update the selector immediately. Multiplayer uses the host's selection when the session starts. Host and clients need the same family version. Each client keeps its own settings for later offline games and hosted sessions.

| Variant | Configuration | Base price |
|---|---|---:|
| A | Runway aircraft, original wings and extra internal fuel | 75 million |
| AHS | A-derived runway aircraft with all-moving horizontal stabilators | 77 million |
| FQ-20A | Uncrewed A with an articulated camera on the original seat | 80 million |
| B | Original native VTOL aircraft | 90 million |
| C | Wider-wing conventional aircraft with arresting hook | 105 million |
| CHS | C-derived carrier-capable aircraft with horizontal stabilators | 107 million |
| E | Twin-engine, tandem-seat runway aircraft with canards and an internal bay | 155 million |
| EX | Strike Vortex derivative with increased thrust and split flaperons | 210 million |
| E/F-20G | Electronic warfare variant with paired escort jammers, fixed wingtip ECM and optional external tanks | 170 million |
| T | Integrated-delta VTOL, articulated slats and separate wing damage sections | 125 million |
| NA | Night Attack aircraft with dedicated sensors | 150 million |

## Finding the other variants

Select the **FS-20** tile in a compatible hangar. It opens the family selector. Check **F1 → Variants**, the mission and the host's availability settings. If the tile behaves like the stock aircraft, look for **FS-20 catalog ready** in the current BepInEx log. If the entry is missing, check for loader errors and confirm you extracted the runtime ZIP instead of the source package.

From the extracted installer directory, run the optional file check with the game path on your PC.

```powershell
.\Install.ps1 -GamePath 'C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option' -CheckOnly
```

The E/F-20G's fixed wingtip devices help nearby allies automatically within 15 km. For targeted jamming, equip the MJP-67 pair on the outer pylons. The displayed 100 km is the outer edge of the falloff curve. Effectiveness decreases with distance.

The CinderSpear uses datalink first, then infrared guidance. A detected IR approach uses the missile warning system, so a radar lock tone is not expected from its seeker.

## Requirements and installation

Requires Nuclear Option **0.35**, **BepInEx 5.4.23.6** and **Blueprinter 2.2.0 or later**, supplied separately. Close the game before installing. For NOMM, update the existing family entry when the release is available in its catalog. For manual installation, copy the package's plugin contents into the existing VortexConventional plugin directory, preserving configuration and custom paints. Keep exactly one VortexConventional.dll. Keep backups outside BepInEx/plugins.

Optional `Install.ps1 -GamePath 'PATH_TO_NUCLEAR_OPTION'` validates the complete paint catalog and keeps rollback files. It reuses an existing family DLL directory, including NOMM's nested layout, and refuses ambiguous multiple copies. It does not launch or close the game. The canonical plugin/catalog ID remains `fs20vortexfamily`; the old standalone Shared Airframes plugin is superseded.

Keep all of **BuiltinPaints/** beside the DLL. The 13 compressed bundles and catalog are required; replacing only the DLL is insufficient for a fresh or incomplete installation. Optional A/T/NA coats load asynchronously and share native handles and renderer ownership. Existing `.fs20paint` packs keep their format and location. AHS/CHS use compatible existing donor paints; arbitrary Workshop markings are not guaranteed to align perfectly over new surfaces.

Faction stock sharing is optional in F1 > FS-20 Vortex Family > Inventory, with BepInEx Configuration Manager. Purchase, flight and resale keep each aircraft's exact identity and price. The A/C/NA/AHS takeoff advisor is an estimate, not a guaranteed launch or an AI rotation command. CHS has no falsely reused C force grid. Optional C/NA Penumbra rules remain under packaging/fs20-penumbra; their third-party catapult loader is not bundled.

## Experimental matching-install multiplayer

Host and every client need the **same complete package**, game version and compatible weapon mods. Mixed family builds and unmodded servers are unsupported. Native Steam/password/build authentication, host authority and native position/control/weapon/damage replication remain in use.

The host and each client compute a fresh compatibility signature for each connection attempt. Leave multiplayer settings at their defaults for matching installations. See [QA](QA.md) for the Steam join and reconnect tests and their limits.

## Building the source

```powershell
./build.ps1 -GamePath 'PATH_TO_NUCLEAR_OPTION'
```

The ordered `build-spec.json` lists every compiled source and resource. The compiler restorer verifies Roslyn 4.8.0. You can also pass `-Compiler 'PATH_TO_CSC.EXE'` with the matching net472 toolset. The release builder uses Roslyn with stable virtual source paths. To reproduce the shipped DLL, use the game assemblies from build 27560655 and BepInEx 5.4.23.6 on Windows. The game, Unity and loader assemblies are supplied separately. Blueprinter is required at runtime. The build output includes all required paint bundles. Historical authoring/test scripts can contain fixed local paths; read their prerequisites and never run them blindly against a player's installed game.

After building, run `python tools/package_release.py PATH_TO_OUTPUT` to create the NOMM ZIP. Add `--sources` from a clean Git checkout to archive the same source revision.

## Version history and attribution

The old 6.0.7 number was a numbering error. Users on that old line must explicitly select/reinstall a 0.x family version once; normal updates then advance through 0.7.5 and later 1.x releases. Old releases do not need to be deleted. GitHub availability and NOMM catalog approval are separate steps.

MIT applies to the author's contributions only. See LICENSE, THIRD_PARTY_NOTICES.md and AI_ASSISTANCE.md for dependencies, derived-content boundaries and AI assistance. The separate NO Manual Tailhook plugin is optional and is not bundled.
