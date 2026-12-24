# FS-20 Vortex Family 0.8 · Multiplayer inventory, tactical map and AI bay fixes

* **Multiplayer inventory.** Spent missiles, flare counts and jettisoned E/F-20G tanks stay in sync when you rejoin.
* **Map and MFD.** An early map request during a multiplayer scene change is ignored until the grid and mission clock are ready. Press the map key again after loading.
* **Combined bay.** The E, EX and G distribute the load across both sides of the bay even under simplified physics, preventing AI instability during repeated launches.

# FS-20 Vortex Family 0.7.9.4 · Multiplayer compatibility and Buddy pod previews

* **Multiplayer.** A local display plugin can now differ between players if it leaves the shared catalog and network components unchanged. Keep the game, family package, Blueprinter DLL and simulation content aligned across the session. Update the host and clients together.
* **Mission Editor.** Select **Buddy refueling** under **Inner wing pylons** to preview both pods. The left pod houses the hose. Fuel transfer activates when you fly.
* **Installation.** Run `.\Install.ps1 -GamePath "C:\Path\To\Nuclear Option" -CheckOnly` from the extracted runtime folder to check your installation without changing any files. Replace the example path with your game directory.
* **Source build.** The public build script uses the same Roslyn settings and virtual source paths as the tested DLL.

# FS-20 Vortex Family 0.7.9.3 · Rear crew station

- Added Pilot and WSO selection, in-flight rear-seat requests, station release and reconnect support on the E, EX and E/F-20G.
- Added the rear copy of the pilot's physical panel with independent tactical, flight, stores and systems pages. The pilot supplies the rear station's engine and electrical readings over the network.
- Added single-player WSO sorties with an AI pilot. F9 opens crew functions and Alt allows direct page selection on the lower displays.
- Included the AI refueling orbit from the 0.7.9.2 test build in this public update.

# FS-20 Vortex Family 0.7.9.2 · AI tanker orbit

- AI tankers enter a circular hold when fuel starts flowing. A long approach or the edge of the map can trigger the turn earlier. The hold stays anchored to the map during repeated attempts.
- AI receivers match the bank and relative motion of the tanker in the turn. The contact tests, flow rate, reserve and breakaway limits of the hose are unchanged.
- The receiver HUD shows the tanker's bank direction and angle during a turn. Both human pilots retain control.

# FS-20 Vortex Family 0.7.9.1 · IR warnings and multiplayer feedback

The AAM-98i CinderSpear now uses the same IR alert key as the native IRM-S2. It still uses datalink guidance before infrared handoff. The native warning system decides when the missile is detected.

After Steam authentication the join screen identifies the FS-20 compatibility check. If the connection closes during that check, the client gets a failure message. The client now completes native setup before acknowledging the host. Use this version on both sides and compare the active plugins, definitions and load order if a connection is refused. The host's BepInEx/LogOutput.log records mismatches.

# FS-20 Vortex Family 0.7.9.0 · buddy refueling preview

This version adds a probe alignment page to the tactical MFD during buddy refueling. The HUD and MFD now use the same basket axis and closure measurement.

It also adds REFUEL to the native radial menu. Select your role, operate the probe or hose and clear one receiver at a time. The HUD shows rendezvous data, alignment, closure and transferred fuel. New profiles use no extra shortcut by default.

Integrated the probe, two fuel cells, hose and drogue, buddy requests, AI dispatch and receiver guidance. Added queue management, separate tanker and receiver settings, disconnect logic and return to base. Restricted the store to the inboard pair. Added host-managed multiplayer refueling, receiver queues, fuel replication, probe and hose state, and the AAR director in the tactical display. The reel tracks actual closure through small multiplayer interpolation jumps. Nearby pairs are preferred for similar fuel requests. High-lift devices now send their effective deployment, so a native actuator command beyond full extension no longer stops multiplayer surface updates. See RELEASE_NOTES.md for controls and current limits.

# FS-20 Vortex Family 0.7.8.3

Fixed persistent black skies and white streaks on the FS-20E, FS-20EX and E/F-20G. Their front MFD render texture now fits the game window while preserving its 4:3 layout.

# FS-20 Vortex Family 0.7.8.2

## Joining a mission in progress

On a dedicated server, joining while the host loads a mission could start the same map twice and disconnect the player. During mission rotation, the server now uses the scheduled map broadcast. Clients still completing the FS-20 compatibility check receive their map after admission. Steam authentication, matching builds and the native duplicate character check remain required.

## E/F-20G in the Mission Editor

The G now builds its 29 presets from the live FS-20E loadouts. Each preset keeps seven station slots, including empty positions. The G applies its own four-missile ARAD option, paired escort pods and fixed wingtip ECM without editing the E or EX presets.

Install the same build on the server and every client. Use Nuclear Option 0.35.1, Blueprinter 2.2.0 and BepInEx 5.4.23.6.

# FS-20 Vortex Family 0.7.8.1

- Added JPTSA_OS startup profiles for the ten mod aircraft and a synchronized three-screen sequence on the E, EX and G. Restored custom instrument rendering on Cold Front.
- Added separate left and right thrust, afterburner and fault indicators plus signed AoA and G scales on the E and EX.
- Removed stray VTOL indicators from conventional cockpits and restored the T's swivel angle in both HUD modes.
- Gave the T separate quad rack offsets for AAM-98i, AAM-29, MMR-S3 and AAM-36. The previous position cleared the doors and legs but intersected the moving tyres.
- Clocked the lower CinderSpear fins diagonally and spread their rails on the T to increase runway clearance as the suspension compresses.
- The flange cache now distinguishes both the lateral and vertical offsets. Other variants retain their mounts.

## FS-20 Vortex Family 0.7.8.0

- Ported all ten variants to Nuclear Option 0.35 and Blueprinter 2.2.0. Use BepInEx 5.4.23.6 on Unity 6.
- Restored A and C wing conversion on the new stock mesh, including derived aircraft. Bound the tandem cockpit to the current inner glass and updated the crew seat indices.
- Fixed FS-20NA livery errors on optical glass and mechanical materials in the loadout preview.
- Adapted the EX AI evasion hook, CinderSpear IR seeker, collision extents and structural damage forwarding to the new game API.
- Migrated weapons, saved selections, quad racks, bay restrictions, ECM stores, external fuel, costs and load estimates to the native mount system.
- Retained the stock physical HUD assets and updated stock IR baseline, the EX's relative IR tuning and remote slat and vapor synchronization.

# FS-20 Vortex Family 0.7.7.9

Fixed missing slat and condensation updates on remote A, AHS, C, CHS, T, NA and FQ-20A aircraft. The multiplayer code now uses the aircraft's indexed parts to find the slats after physics separates the wings from the body hierarchy. It also checks for detached parts and layout changes before applying a visual update.

# FS-20 Vortex Family 0.7.7.8

Reworked condensation for all ten mod variants. Narrower streams form along the forward fuselage, with gradual buildup and evaporation over the wings. Added independent stabilator mist on AHS and CHS and local canard response on E, EX and E/F-20G. Improved coverage of slats and moving trailing edges, including the split upper panels on NA and EX. The stock B retains its native effects.

# FS-20 Vortex Family 0.7.7.7

Fixed a multiplayer timeout during “Getting AuthTicket” on slower installations. The family now checks files once per connection attempt, before transport starts. Compatibility messages wait for native authentication. Hosts and clients must update together.

# FS-20 Vortex Family 0.7.7.6

Reduced startup stalls by indexing fuselage and vapor geometry, reusing texture samples and preparing stabilator data in the background.

# FS-20 Vortex Family 0.7.7.5

- Bundles the AAM-98i CinderSpear in the family DLL, preserving existing loadout keys.
- Adds conformal quad racks for the CinderSpear, MMR-S3, AAM-29 Scythe and AAM-36 Scimitar on all eleven variants, with a separate fit for the T.
- Shows the native datalink failure screen after confirmed nose detachment on the E, EX and E/F-20G. The displays stay on their normal pages when the part reference is temporarily missing.

# FS-20 Vortex Family 0.7.7

- Unified the finish across the wingtip ECM shell and cap and moved the MJP-67 stencil clear of its side panel.
- Refined external tank paint and curved shell normals on the tanks and pods, preserving the chamfers and hard edges.
- Separated the MJP-67 catalog identity from the game's JammingPod1.
- Updated the MJP-67 and its HUD to a 100 km cutoff and integrated passive radar location on the E/F-20G.

# FS-20 Vortex Family 0.7.6.9

- Adds the integrated E/F-20G to the downloadable family with fixed wingtip ECM, paired MJP-67 escort jammers, external tanks and a dedicated full-bay option.
- Reorders all eleven variants in the two-row selector and raises the EX price to 210 million.
- Improves pitch damping on the A/C and high-incidence response on the FQ-20A. Retunes EX consumption and infrared output.


# FS-20 Vortex Family 0.7.6.8

## FS-20EX

- Adds the EX, a Strike Vortex derivative with 75% more nominal thrust per engine, independently vectoring nozzles, and split inner and outer flaperons.
- The game's combat AI can recover energy with afterburner when a confirmed contact pulls away, and damp pitch corrections when settling the gun sight. It can also recover from a post-stall reversal and resume its normal combat behavior outside the demonstration mission.

## Two-row variant selector

The FS-20 tile now opens two rows of five. The grid rearranges itself as you hide variants in F1, and the arrow keys move between rows. Selecting a tile opens the aircraft's native preview.

## FS-20E Strike Vortex

- Smooths the canopy over the rear seat and restores missing surfaces around the intakes, engine outlets, airbrake and other openings.
- Adds shaded intake liners and a matte finish around the fin roots above the nozzles. The aircraft keeps its existing livery mapping.

## FQ-20A

- The AI now relinquishes control after a fatal hit, structural loss or a crash. It keeps flying after minor damage and retains the existing remote-exit and AI handover behavior.

# FS-20 Vortex Family 0.7.6.6

### 0.7.6.7 - FS-20E full bay mass balance

The combined internal bay now distributes load mass equally across both sides instead of assigning the full load to the left bay. Total mass, fore-aft placement, and Flight Assist are unchanged. In offline A/B tests, the initial bank during the loaded pull with Flight Assist off fell from 23.6 to 1.2 degrees. Multiplayer was not tested.


- Unifies RADAR, STORES, NAV and ENGINE/SYSTEMS on the FS-20E front display. The EO/IR feed remains live, and the rear display keeps its native output.
- Keeps FS-20E combined-bay weapon packs in the Full internal bay. Older LoadoutPresets saves leave incompatible slots empty, including on other aircraft.

# FS-20 Vortex Family 0.7.6.5

- Adds the uncrewed FQ-20A. It uses the FS-20A airframe and a compact articulated camera on the original ejection seat.
- Adds an independent FQ-20A variant option. The matching-build multiplayer policy transmits nine availability flags in protocol 5.
- Restores the Eject command as a remote disconnect on the FQ-20A, including under jamming. Sets its catalog price to 80 million.
- Hands the intact airborne FQ-20A to the game's AI after the local server player leaves it.
- Hands control to the native combat AI under strong jamming and restores manual control when the signal recovers.
- Adds one metre of wingspan to the FS-20E with corresponding pylon clearance and canard vapor updates.
- Revises the FS-20E pilot displays with a larger EO/IR target view, separate bay indicators, and clearer NAV and engine readouts.
- Composites the FS-20E pilot MFD in a single pass, with the EO/IR sensor feed and rear-seat display still available.
- Restricts FS-20E combined bay loadouts to the Full internal bay, including when older presets are applied to other aircraft.

# FS-20 Vortex Family 0.7.6.4

- **FS-20E flight controls.** Pitch blends from a rate command at low speed into a mass-adjusted G command as dynamic pressure rises. Matched filtering helps settle sustained pulls. Roll and sideslip measurements feed the yaw assistance, and pedal input takes priority immediately.
- **Landing gear and exhaust.** The wheels now spin and the nose wheel visibly steers. Revised exhaust liners and afterburner placement close gaps around the nozzles.

The flight-control model was inspired by the Vortex Family FCS 0.8.3 by duythinh2022-ui and adapted to the E's native game controls. The behavior build passed 20 offline player-control cases. In five paired runs, RMS sideslip fell by 10 to 43 percent. One inverted roll reversal was slower.

**Known issue.** Two of three maximum-load AI landing circuits broke the landing gear at touchdown. The third completed without damage. This prerelease covers the player FBW revision. Multiplayer remains experimental and requires matching packages on host and clients.

Use Nuclear Option 0.34.6 with BepInEx 5 and Blueprinter 2.1.1 or newer. Install the complete package with the game closed.

# FS-20 Vortex Family 0.7.6.3

- **FS-20E flight controls.** Recalibrated the pitch response, sustained-pull AoA protection and mass-dependent load protection. Stability Assist reduces unwanted bank during a pull, stays active through an airborne go-around with the gear extended, and fades lateral correction as AoA falls after pitch release. The pilot retains manual roll and yaw. The native twin engines can vary thrust independently to assist yaw.
- **FS-20E AI landings.** On land runways, the AI smoothly lowers the nose after the main gear takes weight. This corrects the pitch-up that could lift the aircraft off the runway again just after touchdown. Tested with the E clean and with a full combined bay and full fuel.
- **FS-20E cockpit and systems.** Added the revised cockpit with three working displays and animated controls. The cockpit warning lights and damage display follow the correct aircraft state. The landing gear supports heavy bay loads, and the E carries **164 flares**.
- **FS-20E performance and economy.** Recalibrated thrust and radar return, including the change in signature as the internal bay doors open. The Strike Vortex now costs **155 million** in the native purchase and resale menus.


# FS-20 Vortex Family 0.7.6.2

**Fuel efficiency.** Open F1 > FS-20 Vortex Family > Fuel to adjust all mod variants together or tune the A, AHS, C, CHS, T, NA and E individually. Each control defaults to 100% and ranges from 25% to 200%. The two efficiencies multiply. With the general setting at 100%, setting the C to 50% doubles its fuel burn, including afterburner. The stock B keeps its original rates. Multiplayer players should match settings manually.

**Carrier hook.** Fixed sparks and scraping audio on stationary hook contact for the C, CHS and NA. The effect still plays when the hook slides across a solid surface.

# 0.7.6.1

- Names the FS-20E Strike Vortex and fixes full-bay self-collisions at spawn.

# 0.7.6

- Adds 25 full-bay loadouts for the E; restricted weapons follow mission availability.

- Integrates the two-seat, twin-engine FS-20E into the family package, hangar selector, variant settings and multiplayer compatibility check.
- The E includes its cockpit and ejection sequence, flight controls, internal-bay presets and exterior model with the repaired aft belly.

# 0.7.5.5

- Add F1 variant availability options for selectors, new purchases and automatic AI; multiplayer follows the host session policy. Existing owned aircraft and stable definitions are preserved.
- Retain 0.7.5 geometry, paints, damage, flight controls and prices.

# 0.7.5

- Adds **FS-20AHS**, an A-derived runway aircraft with integrated, all-moving horizontal stabilators, for **77 million**.
- Adds **FS-20CHS**, the C-derived carrier-capable counterpart, for **107 million**.
- New tails retain independently damageable native owners, finite breakable joints, three LODs and native detachment. Existing A/B/C/T/NA variants remain available in the same family selector.
- AHS/CHS reuse their donor's paints and native skin UV charts, including compatible donor/B Workshop metadata. New surfaces use the existing damage masks and native AircraftSkin health response, exposing permanent internal spars and ribs. No extra paint atlas or texture pack is required.
- AHS includes an initial native-controller gain schedule and its own takeoff-advisor force grid. Player axes, native trim, protection limits and the A donor's launch/AI decisions are retained; this is not a completed combat/landing AI calibration.
- Corrects the HS geometry and AHS calibration readers for the standalone game. Existing validation stays active; malformed resources are rejected.


# 0.7.4

- Fixes the multiplayer lobby error caused by an empty Assembly.Location when BepInEx loads a DLL into memory. Compatibility checks use registered loader paths or the native managed game path, validate the assembly identity and retain full-file SHA256 checks.
- Leaves the native authentication task and Steam/password/build checks intact. After native authentication completes, game admission waits for the matching FS-20 handshake. This fixes the race where the game's Steam-session monitor could read authentication data before Mirage stored it.
- Adds explicit startup diagnostics and full exception logging. Missing or incorrect mod files remain rejected rather than silently skipped.
- Guards VTOL balance refresh during native aircraft/payload teardown, preventing an exception when the owning aircraft has already been destroyed.


# 0.7.3 - 2026-11-25

- A gains wingtip missile rails with relocated NAV lights. A/C rails now offer compatible single-round air-to-air missiles from installed weapon mods, filter out ship/ground-only launchers and duplicate visible choices, and align the round with the rail on attachment.
- A/C wingtips have a 240 kg limit per rail, including the missile and adapter. The limit applies to selection, AI, saved loads, spawning and native server admission. Previously saved overweight rail loads become empty; other stations keep their payload choices.
- C/T pylons follow the selected aircraft paint, T station spacing is improved, and middle pylons inherit the inner station's choices, including compatible installed mods. Loadout columns are ordered without changing saved or network station indices.
- A/C/T/NA stores MFDs reuse the game's native styling and profile assets, with paired right/left station rows and variant-specific stations. Selected weapon-group markers are bright; other attached markers stay dim in their state color. Detached markers disappear. Engine instruments remain separate.
- Fixed the family selector's native initialization hook so an optional UI integration failure does not prevent variant selection.


# 0.7.2 - 2026-11-23

- Continuous A/C/T/NA pitch reference and measured-rate damping retain protection, trim and roll authority without repeatedly resetting player pull commands.
- C/T gain one underwing station per side. New stations accept the tested native single missile and 250/500 kg bomb carriers; C wingtips accept single air-to-air missiles. Existing loadout indices stay intact.
- C NAV lights follow the fixed wing skin; loaded spawn spacing includes tip missiles.
- A/C lower wing skins close the obsolete B VTOL outlet cutouts, with atlas-aware UV boundaries and intact structural owners.
- Keeps all built-in paints and asynchronous loading.

# Changelog

## 0.7.1

- Corrected wing-atlas bindings and the distant paint finish on T and NA.

## 0.7.0 — asynchronous own paints and matching multiplayer

- Four dedicated faction paints per A/T/NA variant, retained UV/BC7 quality and corrected distant vertex-color response.
- Demand-loaded optional coats with shared ownership across native handles, LODs, damage states and detached parts.
- Reviewed A/C/NA AI and NA gun capture; existing T handling preserved.
- Matching-install multiplayer enabled by default; native Steam/password authentication and host authority retained.
- Complete external BuiltinPaints payload, checked rollback installer and optional paint creator kit. See RELEASE_NOTES.md and QA.md for tests and limits.

## 0.6.9 — experimental multiplayer prerelease

- Includes FS-20NA Night Attack alongside A/B/C/T, including six liveries,
  restored cannon doors and body surfaces, and backed split-drag leaves/LODs.
- Integrates newer A/C pitch-governor and native AI-planning work with the
  opt-in multiplayer branch. Existing T VTOL and damage ownership are retained.
- Adds the dynamic A/C/NA takeoff advisor with fuel, payload, CG, inertia,
  conservative external drag and relative-deck-wind inputs.
- Extends the network definition signature and remote slat/hook presentation to
  NA; guards the NA yaw allocator by simulation ownership.
- Preserves matching-build admission, native authentication, host stock/flap
  policy, and C/T measured-vapor replication from the 0.6.8 adapter.


### Per-variant economy

Base airframes: A $75m, B $90m, C $105m, T $125m, NA $150m.
Faction supply sharing remains optional. Purchased and reserved aircraft retain
their exact variant for ownership, flight, sale and return. A purchase of A
does not grant ownership of NA. Native server commands use the definition price;
reserved aircraft remain ineligible for sale. No save inventory is rewritten.

## Historical release notes


- Include the FS-20T as a standard member of the A/B/C/T family in one DLL.
- Retain the four-variant selector and configurable shared or separate stock.
- Retire the old T experimental-enable gate without changing aircraft keys.
- Include the latest C/T volumetric vapor, rear-panel/elevon coverage and
  corrected density-advection direction from the 0.8.11 development build.
- Replace the T's repeated pitch cut/rebuild near the flight envelope with a
  continuous native-FBW rate reference. Retain immediate stick release and
  hard protection for actual G/AoA exceedance; VTOL and manual input bypass it.
- Retain the reviewed geometry, other flight paths, damage states, detachment
  behavior and single-player boundary.
- Use version 6.0.7 consistently in plugin and package metadata.
- Preserve the canonical `fs20vortexfamily` ID and legacy configuration migration.

This is a complete family package. Do not install separate A/C/T aircraft
DLLs alongside it. Publication and catalog acceptance are separate from
local package preparation; see the release receipt for current delivery status.


## 0.5.10

- Rename the plugin/package ID to `fs20vortexfamily`.
- Preserve the previous catalog ID as an update bridge.
- Retain existing settings and atomically migrate this installation's NOMM metadata, with a backup.
- Keep 0.5.8 aircraft/gameplay and single-player behavior.

# 0.5.8 - Auger plus original Outer loadouts

- Restore all six native Outer options alongside Auger in Inner, including saved presets. Keep the original selector groups and C hook slot.
- Repose Auger and paired Outer racks; retarget per-aircraft support meshes and restore default poses for other Inner loads. All 24 stored combinations pass native geometry checks on A/C and both sides.
- Accept author-approved visual rail clipping. Preserve native damage handling, extend paired Outer guided rails and match door hold to travel. Check active native projectile geometry after rail exit.
- Set finite bay joint force to 350 kN for the combined load budget. Preserve flight tuning, mass, fuel, exterior/UV assets and stock B. Current live firing acceptance remains with the author; no game is launched or closed.

# 0.5.7 — native bay finish, one Auger choice, VTOL remnants

- The author confirmed that the visible grey grid was the previous generated finish. Replace it with a structural-liner region of the installed jet_mechanical albedo, normal, metallic/smoothness and AO maps. Keep the continuous interior UV charts and use matching physical scale across maps. No native bitmap is distributed.
- C's saved preset selected the inherited Aryx Auger carrier. Consolidate same-info/native/Aryx/private Auger choices into the one fitted paired inner-bay carrier, exclude them from the outer bay and migrate known old selections. Preserve other weapons, outboard slots and the C hook slot; config files are not rewritten.
- Remove 428 additional mechanical triangles inside the old upper/lower fan covers, retaining their native skin. Sanitize removed-rotor LOD/damage references and run a bounded cleanup after spawn initialization. Preserve the 1,404-triangle main intake and the stock B.
- The current compiled contracts and 48,244 managed option/migration/geometry checks pass. Native-map crops and Blender renders were inspected. Candidate fixed surfaces are a strict subset of 0.5.6 with no native-skin removal; doors/hook and authored geometry/UV resources are unchanged. Prior release clearance evidence remains applicable.
- Current in-game finish, selector and residual-fan acceptance remain with the author. No game is launched or closed by this update. Flight, fuel, mass and release tuning remain unchanged.

# 0.5.6 — scheduled hook guard and continuous interior UVs

- Guard the native scheduled tailhook callback during departure/spawn. Recover the C fairing controller for C-mounted hooks that arrive without it; leave other aircraft on their original callback. Keep approach arming, go-around relocking and the manual plugin bridge.
- Replace triangle-by-triangle dominant-axis interior projection with authored UV charts. Unfold bay roofs/sidewalls and curved door sections, with deliberate end/rim seams. Embed only new interior coordinates; retain existing geometry and native exterior UVs.
- Reapply conventional paint after part-level livery writes and at the end of initialization. Preserve current livery properties when reusing a cloned material. Log scheduled guard binding and actual GPU atlas pixel changes once per setup.
- Author's 0.5.5 log confirms complete C registration; screenshots report repeated hook notices and broken lining UVs. This revision passes departure scenarios, compiled native callback contracts, interior chart continuity and offline visual review. Gameplay acceptance of this delta remains with the author.
- Fuel, thrust, mass, release geometry, native collider hulls and the stock B assets are unchanged.

# 0.5.5 — inactive-prefab assembly repair

- The author's 0.5.4 game log exposed a NullReferenceException in hook hinge assembly: an inactive-parent search returned no AeroPart. Pass the validated root owner explicitly and pose/scale primitives before registering their renderers.
- Include inactive parents when identifying original bay controllers and structural owners. Preserve the fixed UV skin before retiring the old hinges and clear the intended internal hardware.
- Complete the hook, bay weapon options and paint setup before publishing the C definition, so a failed assembly cannot leave a selectable partial C. Add a completed-template diagnostic to the game log.
- Use lighter grey interior primer, lower metallic/smoothness and explicit opaque rendering instead of the donor's glossy cutout settings. Geometry, fuel, thrust and mass budgets are retained.
- Current compiled contracts, 48,234 managed geometry checks, surface UV/coverage and offline door sweeps pass. The prepared Unity 2022 editor validation could not execute because no active editor license was available; new in-game registration/material confirmation remains pending.

# 0.5.4 — conventional-airframe paint

- Remove both FAN EXHAUST labels and the upper FAN INTAKE warning from A/C paint. Preserve engine blast, canopy and ejection warnings.
- Clone only A/C skin materials and colour textures. Reconstruct the small stencil regions from the surrounding paint; keep native damage, normal, occlusion and metallic maps. No native texture is bundled.
- Reapply the correction after native livery changes. The stock B has no paint component and keeps its original assets.
- Geometry, door motion, flight settings, fuel and mass are unchanged from 0.5.3. Delta checks cover pixel isolation, repeated application, scaled atlases and A/C-only callback registration; previous geometry evidence is retained.

# 0.5.3 — continuous doors and interior finish

- Replace six independently moving leaves per bay with one continuous rigid door on each side, retaining the native exterior paint. Remove internal divider/end-wall seams from the moving lining.
- Use an inner hinge with opening angles of 90 degrees on A and 110 degrees on C, preserving clearance for Auger and the original store rails. No added door colliders.
- Keep the C hook hatch on a stationary hinge axis with captive pins and attachment tabs. Remove the 80 mm translation; retain the door-before-hook interlock and the conformal closed skin.
- Give the bay walls, door interiors and hook well a textured metal finish with panel seams and fasteners. Use metric repeating UVs, one 0.50 m tile, rather than tiny packed triangle islands. Textures are authored procedurally by the plugin; native game textures are not redistributed.
- Offline checks: all four door sweeps, the captive hatch sweep, four Auger release sweeps and 80 legacy-store release cases pass. Live gameplay appearance remains with the author.

# 0.5.2 — native bay selection, doors and spawn self-contact

- Auger uses the original paired inner-bay selector. Remove the two dedicated Auger-only groups; reserve the outer group only when Auger is selected. Native loadout indices and the C hook slot are retained.
- Resolve the correct left/right carrier and 45-degree pose when spawning Auger; restore the original rack position and rotation for other weapons.
- Retire the old door/linkage meshes after transferring their UV skin. Keep exterior strips attached to the fixed bay, including lower-detail geometry.
- Use conformal, single-sided forward skins with intact native door-panel UVs so the old fan/hinge artwork does not appear as holes or folded metal. Preserve the paint/livery materials and fixed-body UVs; rebuild the adjusted panel tangents.
- Scope internal-skin cuts to hatch portals so the wider structural cuts do not remove skin beside closed doors. Remove obsolete mechanical rails inside the new bay without cutting the shared intake/compressor.
- Remove added solid door boxes: 20 closed-leaf cases intersected native fuselage or wing-root collider hulls at spawn. Native part collision hulls, impact damage, breakable joints and hook/cable behavior remain active.
- Offline checks execute the full production skin partition on 59,676 native triangles, paired-loadout migration/exclusion and skin-area preservation. Auger and legacy-store sweeps include the retained native skin and frames. Live spawn confirmation remains with the author.

# 0.5.1 — restore A/C registration and variant selector

- Remove each center-duct island from its own native material submesh. The combined selector in 0.5.0 required nonexistent islands in each material and aborted registration of both A and C.
- Regression reproduces both old material-selection failures, then executes the corrected production selectors on native triangles after VTOL cleanup. Exactly 400 center-duct triangles are removed and unrelated geometry is retained.

# 0.5.0 — expanded internal bays and recessed C hook

- A/C: contoured enlarged weapons bays, raised internal intake route, native-UV moving panels and one native GPO-2P Auger per bay.
- Native gear safety retained. Auger: 0.20 s opening delay, 1.5 m / 2 m/s rail, 1.20 s door hold.
- Auger groups exclude the original inner/outer bay loadout groups; they cannot occupy the same volume together. Left and right Auger mounts retain their respective native carriers.
- Dry budget: A 10,200 kg; C 9,720 kg without the optional moving hook / 9,820 kg with it. The fixed C well weighs 20 kg, optional hook mechanism 100 kg.
- Fuel stays A 3,100 kg / C 2,800 kg. Repartition 190 kg capacity from the affected aft cell into central-side pockets; no added fuel capacity.
- Preserve native internal loadouts with small, mirrored rack adjustments; native weapon definitions and saved mount keys remain intact.
- Bay joints remain breakable: 250 kN force / 300 kN m torque. C hook releases on overload above 900 kN and remains unavailable until respawn.
- Stock B, shared-stock setting, engine thrust, gear and brakes are preserved. Existing C hook loadout index remains before the appended Auger groups.
- Author will conduct the new in-game release/arrestor tests. Offline checks cover compiled skin cuts, both-side release geometry, native API bindings and modeled load budgets.

# 0.4.2 — prepared 2026-11-09

Single-player FS-20A and FS-20C variants alongside the stock B, with a native-style selector, C tailhook and optional shared A/B/C stock in one plugin. C: 110/165 kN; A/C: up to +11 G. Online sessions are blocked.

0.4.2 aligns the C slat hinge axes with its enlarged wings throughout deployment. A/C no longer render the residual lift-fan casing, drive shaft or wing VTOL feeder pipes; shared engine intake ducts and skin are retained. Existing mass budgets and engine settings are unchanged. Mesh selectors were checked against licensed native geometry; this revision still needs an in-game visual check.

0.4.1 added single-player-only entry/transport guards. 0.4.0 merged aircraft and shared-stock code into one plugin. F1 Inventory > Shared airframe stock selects pooled or separate native counters without changing A/B/C availability. Legacy standalone plugin is incompatible and must be removed.
