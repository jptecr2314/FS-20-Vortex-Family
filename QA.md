# 0.8 test coverage

Nuclear Option 0.35.4, Steam build 27635720, BepInEx 5.4.23.6 and Blueprinter 2.2.2. Private instrumented sessions on one PC.

## Development builds leading to 0.8

- The inventory and mass fixes passed 143 server/client comparisons across ten family variants and the stock B. One session kept the spent loadout through a reconnect. A second session used the game's rearm routine before reconnecting.
- A separate mission ran all twelve CinderSpear launches on the E, EX and G. The test commanded the shots. The EX and G used AI flight control. Both sides of each combined bay went from 1,745 kg to 485 kg. This checks mass accounting during launch, not autonomous targeting.
- An early tactical map request reproduced 104 grid and clock exceptions across both processes. With the loading guard, three early requests left the map closed. Normal opening, clock reads and closing succeeded after loading on the server, client and reconnect. All 66 inventory comparisons passed in that session.
- These checks used game state and logs. They did not assess individual display pixels, independent Steam accounts, high latency, or third-party combinations.

# 0.7.9.4 test results

Nuclear Option 0.35.3, build 27560655, BepInEx 5.4.23.6. The published runtime uses the tested family DLL with SHA-256 D94C6F98667A8B2B3E89E504968D365DBC630D89F6493264950F2AA4905E37E6.

* A private dedicated Steam server and local client with an extra inert plugin on the client completed two connections. The ten family aircraft replicated on each connection. A 0.7.9.3 client saw an incompatibility message. A separate mission recorded fuel transfer in eleven AI pairs. These runs used Blueprinter 2.2.0 on one PC.
* The editor test selected and cleared the Buddy pair, saved the mission and reloaded it in another process. Each of the eleven models including the original B had two pods, two tanks and one hose in flight. The editor tests used internal game methods.
* The offline comparison with Blueprinter 2.2.0 and 2.2.2 checked material settings on all eleven models. Visual checks covered the external canopy on the B, C and E, and the pilot view and condensation in a pull on the E.
* Separate tests with simulated catalog entries checked incompatible weapon order, seats and shared definitions. They do not establish how every third-party mod behaves online. No test used two independent Steam accounts or measured internet latency.

# 0.7.9.4 network and pod preview checks

Use a private session with clean profiles. Verify connection and rejoin with one UI-only test plugin on the client. Repeat with different weapon definitions and with the previous family package. Expect both mismatched sessions to fail. Leave native authentication in place. Compare the ordered weapon lists and network components on all eleven aircraft. Confirm the host variant policy and crew permissions after joining.

In the Mission Editor, select the buddy pair on each supported aircraft. Change loadouts twice. Confirm the left fairing and right shell remain visible, no live hose or extra fuel cells exist, and both models disappear after clearing the station. Save, reload and fly. Confirm two live tanks and one left hose. Repeat the native IR warning test against the E. These instructions describe the intended coverage. A simulated state check does not demonstrate the rendered result.

# 0.7.9.3 rear station test plan

Use isolated profiles in Heartland. Pick each two-seat variant using the family selector and choose WSO. Check native Fly, AI departure, the shared physical deck, the left and right MFDs, the wide tactical display and HMD. Check focus after returning from the map, navigation from mapped input and Alt across all eight tabs, radar and flare state, independent escape and continued AI flight. In multiplayer, check rear-seat permission, boarding, radar replication, disconnect, rejoin and release. Confirm the plugin loads once without a companion crew DLL. Preserve a copy of the inputs and mission logs. Repeat a sortie over two separate Steam connections before drawing conclusions about remote-session reliability.

# 0.7.9.2 local AI tanker evaluation

Use the same version on every peer. The orbit is flown by the authoritative AI pilot. Check turn entry after contact, an approach close to the map edge and a prolonged wait before contact. Compare bank, heading, fuel delivery and hose retraction. These checks use an isolated Heartland mission with controlled initial positions and free flight physics. The test pilot and telemetry recorder are excluded from the plugin. Offline checks cannot establish remote pilot handling or network timing.

# 0.7.9.0 local buddy flight evaluation

Revision 4 adds experimental network service. Use the same installer on both ends. The private test rig uses separate server and client processes on one machine. Computer-driven cockpit inputs do not establish human handling, and local transport does not cover high latency or packet loss. Check the accompanying evaluation report for actual scenario results and open issues.

Revision 3 checks the probe marker against the measured probe and drogue position, then checks fuel transfer, disconnect, stowage and radar restoration in both roles. The private capture rig renders the native tactical camera before reading the cockpit in the offscreen session. It is excluded from the installer.

Revision 2 checks the native wheel in Free Flight with simulated control axes and release. The player tanker must offer service and authorize the assigned receiver. The receiver has a separate cancellation and disconnect path. Test receipts live alongside the local candidate.

Development runs used the private Free Flight - Heartland offline profile on Nuclear Option 0.35.1, Assembly-CSharp 04AF2C0A, BepInEx 5.4.23.6 and Blueprinter 2.2.0. The private test plugin is not shipped. It sets initial aircraft positions and fuel and can drive player controls. The hose simulation, relative motion, probe, latch checks, fuel transactions and AI are in the family assembly.

A two-AI development sortie started 205 m apart. C delivered 1567.2 kg to E, separated at about 82% receiver fuel and entered the native landing pattern. A separate dispatch test called the faction deployment opportunity with zero then one allowed AI, after a player request. One stock B equipped with Buddy taxied, took off and passed 1100 m AGL. The player-state tests used simulated inputs. The local evaluation report distinguishes those runs from the final build. Do not extrapolate these results to an entire campaign, every pairing, actual human handling, multiplayer or completed runway recovery.

## Older regression record
# 0.7.8.3 cockpit graphics regression

Offline Nuclear Option build 27525286, Unity 6000.3.28f1, Direct3D 11, Radeon RX 9070 XT, BepInEx 5.4.23.6 and Blueprinter 2.2.0. Each package started in a fresh process. The test used instrumented cockpit starts and aircraft changes on the ground.

At 1280 × 720, both 0.7.8.0 and 0.7.8.2 produced a RenderPass attachment mismatch (543 × 407 versus 320 × 180). The world went dark on the EX and stayed dark on returning to the B.

| Window | Start order on 0.7.8.3 | Observed result |
| --- | --- | --- |
| 1280 × 720 | B → EX → B → E → G | Outside view visible, 960 × 720 front display on the two-seaters |
| 1600 × 900 | EX → B | EX visor and instruments readable, stock B controls restored |
| 1920 × 1080 | E → G → EX → B | Outside view visible, 1440 × 1080 front display on the two-seaters |

All 11 starts completed without the render errors. The 720p and 1080p comparison used offscreen requests through the game camera stack. The 720p capture omitted the helmet overlay and the 1080p readback inverted that layer. The separate 900p HUD check used the standard capture orientation for the helmet texture.

Tested DLL SHA-256: 546521c8b7fc88f2524fceab249b027545f94a991b77cc767a052617025fc8a0. Only documentation changed in the installer after these tests. No in-flight resolution changes, VR, other GPUs or multiplayer sessions were tested in this round.

# 0.7.8.2 validation scope

Check dedicated server admission before and after map rotation, disconnect and rejoin, all ten aircraft replicas and the 29 seven-slot G presets. Save, reopen and play the mission. The results below apply only to the earlier build. Two independent Steam accounts and remote WSO operation require a separate test.

# FS-20 Vortex Family 0.7.8.1 validation

## Cockpit and network checks

Nuclear Option 0.35 build 27462665, Unity 6000.3.28f1, BepInEx 5.4.23.6 and Blueprinter 2.2.0. Public packaging updates documentation only. The 0.7.8.1 plugin matches the tested rc10 DLL byte for byte.

- Eleven ground starts covered the ten added variants and the original FS-20B. Checks included throttle or ignition, display power, visor activation, final screen pulse and switching from the 3D HUD to the 2D HUD and back. The added aircraft showed JPTSA_OS and .jprfl. The B retained KRMKA_OS and .kprfl. The shared startup template was unchanged. A separate formatter check covered the spelling ending in the digit 1.
- E and EX both reached all 13 segments on each engine during startup. The EX air start included a pull, negative G, asymmetric commands and a forced left engine failure. Sampled loads included +6.06 G and -2.37 G. The side-specific warning preceded ASYM. The E flight check used the preceding rc9 build. The EX change shares the E readouts without changing flight controls.
- The rear display texture refreshed in external view for the E, EX and G before returning to the cockpit. No second player operated the rear seat. The FQ-20A ran last after the test rig timed out waiting for it to despawn. This test did not validate drone ejection.
- A private dedicated Steam server and client on one PC completed two connections. The first test fixture attempted to spawn aircraft before an airbase was assigned. After the fixture waited for a joinable base, the same package replicated all ten variants on both passes. No separate-PC, extended combat or third-party mod compatibility claim is made.

## FS-20T quad racks

The rack changes were exercised on the earlier 0.7.8.1 rack build. The four loadouts used full fuel and adjacent middle stores. Both main wheels were sampled through extension and retraction. The mesh check covered 7,586 wheel samples and 91,062 mesh pairs without detected rack or missile intersections. The eight controlled touchdowns produced no recorded damage or gear failure.

| Inner quad store | Normal descent (m/s) | Firm descent (m/s) | Minimum clearance, normal / firm (mm) |
| --- | ---: | ---: | ---: |
| AAM-98i CinderSpear | 1.43 | 2.69 | 118.8 / 77.3 |
| MMR-S3 | 1.41 | 2.67 | 501.0 / 457.7 |
| AAM-29 Scythe | 1.42 | 2.68 | 185.4 / 135.3 |
| AAM-36 Scimitar | 1.41 | 2.68 | 550.7 / 503.7 |

Before the fin change, a 2.69 m/s touchdown put the lower fins 18.6 mm into the runway. Eight CinderSpear launches and reloads after the rail correction showed at most 1.53 mm of offset against a 3 mm test tolerance. These discrete checks do not cover rough terrain, banked arrivals or extreme impacts.

## Previous 0.7.8.0 coverage

## Nuclear Option 0.35, Steam build 27462665

Test environment used a separate game profile, Unity 6000.3.28f1, BepInEx 5.4.23.6, Blueprinter 2.2.0, the family and private instrumentation. No standalone weapon or variant plugins were loaded.

- Opened each of the ten added aircraft through the family selector. Verified its preview, catalog key, network index and unique prefab hash. Resolved 864 station and weapon combinations through the native saved-mount lookup. This checks option resolution, not every possible mixed loadout or weapon release.
- Compared the 0.35 stock wing with the previous reference. Both affected wings gained 14 vertices in the removed hardware region. All retained triangle indices matched, with position and UV differences below 0.000001.
- In Heartland, flew the E with ten AI aircraft. Checked the A's CinderSpear quad rack, carrier hooks on C, CHS and NA, a combined bay on EX and both external tanks and escort pods on G. Separately flew an EX through climb, turn and recovery.
- Checked the physical HUD and HMD anchors, HUD overlay and local aircraft binding. Reproduced the opaque inner canopy on E and EX. Confirmed a clear forward view after binding the stock glass. The physical HUD checks cover attachment and activation. They do not cover every symbol, display option or rear-seat transition.
- Compared the stock B's per-nozzle IR range (1.5 to 6.5) with the variants. The E and G have two such engines. The EX uses 1.2 to 5.2 on each. These are game configuration values, not missile detection distances.
- Connected to a hidden Steam dedicated server from a client on the same PC. The client received both slat slots per aircraft and recent load data on 262 of 262 vapor layers across all ten AI variants, on first join and after reconnecting.

Two independent PCs, other mod combinations, extended combat and human crew handoffs remain untested. Results below refer to older game versions.

# FS-20 Vortex Family 0.7.7.9 validation

A hidden Steam dedicated server spawned ten AI aircraft. A client on the same PC joined with Blueprinter 2.1.2. In 0.7.7.8 all ten aircraft appeared, but seven sent zero slat positions where the client expected two. Only E, EX and E/F-20G received surface updates.

The development fix passed all ten on first join and reconnect, including the hook slots on C, CHS and NA. A separate run added 6.5 seconds to the client's pre-connection file check. All 262 vapor layers received recent load data. This measures data delivery, not how much vapor is visible. Two independent PCs and human pilot handoffs remain untested.

# FS-20 Vortex Family 0.7.7.8 validation

The offline development build ran two short formation flights in Nuclear Option 0.34.6. All ten mod variants flew together. Both sides of the forward fuselage showed mist on every variant during the pull. The two runs showed 258 and 260 of 262 regions active at the sampled peak. All monitored surface layers cleared after unloading. The stock FS-20B retained its five native vapor renderers.

Separate flights checked the C, AHS, CHS and E. Both stabilators on each HS variant responded to local incidence. During a roll, only one canard on the E showed mist at the sampled instant. Four EX and two NA split surfaces used their upper leaves.

Across 94 frames with a physics step and all ten aircraft emitting, the vapor controllers took a combined median of 1.59 ms and a 95th percentile of 1.91 ms. The median difference between 96 paired renders with the effect visible and hidden was 0.78 ms at 1080p. Synchronous capture adds measurement noise. These results describe the test scene and do not predict FPS on another machine.

The numerical checks covered 12,006 pressure samples and 864 droplet transport cases. The multiplayer surface packet test passed 70 checks. The general compatibility test executable was blocked by Windows Application Control. The previous version's Steam join tests below are historical. Multiplayer flight between separate PCs remains unverified.

# FS-20 Vortex Family 0.7.7.7 validation

The fix was tested against the published 0.7.7.6 ZIP with Nuclear Option 0.34.6, Blueprinter 2.1.2 and clean mod settings. A hidden dedicated server and a client on the same PC used Steam authentication and a server password.

The initial fix candidate reached the map, disconnected and rejoined. The Getting AuthTicket stage took 400 and 334 ms, compared with 3,468 and 3,411 ms on 0.7.7.6. With 6.5 seconds of extra delay per client signature scan, 0.7.7.6 timed out waiting for the ticket. The candidate completed the scan before connecting and reached the map. Timings refer to this fixture. Separate PCs and internet latency remain unverified.

The protocol checks cover matching and differing signatures, malformed packets, invalid acknowledgements, host settings and native rejection. File checks cover disk and memory-loaded assemblies.

# FS-20 Vortex Family 0.7.7.6

The local optimization candidate produced identical mesh inventories across all eleven aircraft (3,042 entries, including vertex, UV and triangle checks on 2,538 readable meshes). The AHS spawned in Free Flight - Heartland. The release is based on the public 0.7.7.5 commit, including its subsequent MFD fix. The following entries describe earlier tests.

# FS-20 Vortex Family 0.7.7.5 validation

The CinderSpear integration was exercised offline on the eleven variants, covering 44 aircraft-and-rack combinations. Checks covered selector entries, saved loadouts, release from both pylons, rearm and the T's landing gear clearance. Separate offline runs checked compatibility with the standalone 0.3.7, the transition from datalink to infrared guidance, and the nose-detachment display on the E, EX and E/F-20G.

# FS-20 Vortex Family 0.7.7 validation

The native offline bench checked the E/F-20G loadout, both fixed wingtip ECM pods and navigation lights, external tanks, MJP-67 catalog separation from JammingPod1, and the selected equipment materials. Matched native-camera captures documented the wingtip finish and the MJP-67 inscription on both sides. Separate offline checks of the integrated radar changes exercised the 100 km jammer cutoff and passive emitter reporting with the aircraft radar switched off.

# FS-20 Vortex Family 0.7.6.9 validation

The native offline bench covers the eleven-tile selector, vertical focus movement, hidden-variant layouts, purchase and sale, legacy E/F-20G loadout migration, the MJP-67 pair, fixed ECM and navigation lights, and external tank operation. Separate offline tests of the carried-forward revisions cover A/C pitch damping, FQ-20A sustained pitch input without a G limiter, and EX thrust, fuel and IR ratios. There was no new two-installation Steam test.


# FS-20 Vortex Family 0.7.6.8 selector validation

The native aircraft selector showed ten variants in two rows of five. The bench confirmed two-plus-one and single-tile layouts when variants were hidden, moved focus down and up, and opened the FS-20EX preview from row two.

# FS-20 Vortex Family 0.7.6.8 validation

The private native-game bench used the standard EX combat pilot and an Ifrit flown by the game's autopilot. At 26 seconds against the Ifrit in full afterburner, the EX reached 1,492 km/h and was closing from 2.35 km. The previous build was still losing ground at 1,356 km/h and 2.86 km. In the gun alignment comparison, early pitch-command variation fell 32% and the first confirmed hit went from 3.77 to 2.86 seconds. The native pilot also completed the post-stall recovery and resumed standard combat.

The E visual tests covered the canopy, shaded intakes, rear surfaces, and LOD transitions. The FQ-20A loss checks covered fatal damage, structural separation, impact, and continued control after minor damage. These are offline tests.

# FS-20 Vortex Family 0.7.6.7 validation

Offline A/B comparison: identical FS-20E internal load with original and paired mass routing, with and without Flight Assist. The current hotfix data is in [roll-mass.json](docs/qa/0.7.6.7/roll-mass.json). The following entries describe previous builds.

# FS-20 Vortex Family 0.7.6.6 validation

This release includes the unified FS-20E front display and the combined-bay preset fix from the integrated 0.7.6.5 candidate. The bench evidence is recorded in validation.json.

# FS-20 Vortex Family 0.7.6.5 validation

The native Nuclear Option 0.34.6 offline bench selected the FQ-20A and FS-20A separately, spawned the drone in a reinforced hangar on all three wheels, and checked the independent variant switch. At the tested common fuel and loadout, both aircraft measured 10,285 kg and had 34 native parts. The turbine housing, wing and cockpit meshes, canopy, seat and seat finish matched the donor checks.

The 9.8 cm optical housing follows the local view and reached the two yaw/tilt stops and neutral in the game. Captures show the original seat and mount with the canopy open and closed. A separate Blender geometry check sampled 660 combinations against the donor seat and canopy. The native left wing took a 5 HP hit and separated, and the camera stayed attached to the seat when the cockpit separated.

Native pitch-rate demand remained at -0.82 rad/s across the three test settings (1, 11 and 50 G). The original A changed demand across those same settings. The local view returned the same blackout state at 1 and 18 G. On the final DLL, a 2.4-second pull from 345 m/s reached a transient 19.01 G. All 512 nine-variant masks round-tripped through protocol 5 in the loaded game assembly.

Jamming transferred the controls to the game's combat AI and retained the cockpit view. Signal recovery restored Flight Assist, weapon selection and the original player state. With strong jamming active, the Eject command returned the operator to the map and the native AI kept flying the same intact airframe. The selector reopened after the exit. Ejecting with a damaged, attached wing abandoned the aircraft. Ground exit returned to the map. The rig and canopy stayed in place during all three exits and the catalog used the 80-million price.

The integrated wing baseline confirmed about 10.32 m on all three FS-20E visual LODs, checked the pylons and showed canard vapor in flight. This wing evidence comes from the geometry-integrated build before the FQ-20A exit and price changes. The final FQ-20A results are in validation.json. Steam host/client acceptance for this release remains pending.

The FS-20E pilot panel now composites RADAR, STORES, NAV and ENGINE/SYSTEMS in a single 2172 × 1629 pixel render. EO/IR keeps the live sensor feed, and the rear station retains the native 1024 × 512 output. The previous display revision was checked offline for EO/IR, radar restoration, left and right bay counts, and metric and imperial readouts.

The preset correction was tested offline with LoadoutPresets 1.0.0 and the F-22E Strike Raptor 1.0.5. The previous DLL allowed FS-20E combined packages to enter other stations through preset import. The corrected DLL rejected them on the F-22E and in the FS-20E's standard inner bay. In the native spawn test the F-22E stayed empty at the incompatible station, and the FS-20E mounted the same package in Full internal bay.

# FS-20 Vortex Family 0.7.6.4

- **FS-20E flight controls.** Pitch blends from a rate command at low speed into a mass-adjusted G command as dynamic pressure rises. Matched filtering helps settle sustained pulls. Roll and sideslip measurements feed the yaw assistance, and pedal input takes priority immediately.
- **Landing gear and exhaust.** The wheels now spin and the nose wheel visibly steers. Revised exhaust liners and afterburner placement close gaps around the nozzles.

The flight-control model was inspired by the Vortex Family FCS 0.8.3 by duythinh2022-ui and adapted to the E's native game controls. The behavior build passed 20 offline player-control cases. In five paired runs, RMS sideslip fell by 10 to 43 percent. One inverted roll reversal was slower.

**Known issue.** Two of three maximum-load AI landing circuits broke the landing gear at touchdown. The third completed without damage. This prerelease covers the player FBW revision. Multiplayer remains experimental and requires matching packages on host and clients.

Use Nuclear Option 0.34.6 with BepInEx 5 and Blueprinter 2.1.1 or newer. Install the complete package with the game closed.

# 0.7.6.3 validation

The release derives from commit `4f0db4e`, the local FS-20E revision with the integrated cockpit, flight-control update, AI runway rollout fix and 155-million price. The behavior baseline passed 22 offline flight-control cases spanning slow and fast pulls, different fuel and stores, roll and yaw reversals, AUTO/MAN changes, gear transitions and a detached canard. The corrected AI held runway contact on its first touchdown with both the clean E and the 19.78 t full-fuel, full-bay E, and stopped without damage. The native catalog, purchase and sale all used 155 million.

These checks use the real game's offline runtime. The multiplayer tests below identify their separate historical builds.

# 0.7.6.2 validation

Offline bench: individual C efficiency at 50% doubled its calculated burn while the other seven aircraft retained their original rates. C, CHS and NA hook checks compared stationary contact and sliding contact. Multiplayer synchronization of fuel settings and carrier wire capture were not tested.

# 0.7.6.1 hangar regression

The collision fix passed all 25 full-bay presets and the empty control offline in shelter1 at 70% fuel. Each case checked the mounted count, part health and three wheel contacts after 100 physics steps. The sweep covers spawn only.

# FS-20 Vortex Family 0.7.6 validation

## Family integration

The local Nuclear Option 0.34.6 bench loaded a single family plugin. The FS-20 tile offered all eight aircraft. The FS-20E availability switch updated the selector, and the E and A both passed their hangar and spawn checks. The cockpit stations page displayed all nine E stations. The E bench also exercised its bay doors and presets, crew ejection and individual engine failure.

The integration baseline DLL (`0f4831e4c1434214d2a65f9114ce3be7459b84127b2d9c7803da101adb1a5dbe`) passed a private UDP session with one host and two separate clients on the same PC, including adoption of the host's E availability setting. This preceded the final 25-loadout addition. The final DLL is `148124c953ca8e395d41e6e7118d1bf2d415a4f6741805a35c1d805a7ecb50c6`: its full-bay checks ran offline, with 22 options applied in the hangar and three mission-restricted options counted through native preview. No repeated final-build network session or two-PC Steam acceptance is claimed. validation.json separates these identities.

## Historical 0.7.5.5 variant-options baseline

Behavioral baseline SHA256 `cffc8a2dd75c68e31e581faea154437797f1b67c59fa167297ab633405f19153` (the locally installed variant-options revision). Release 0.7.5.5 changes its version metadata and network version signature only; packaging verifies source scope and reproducible rebuilds separately. Passed 35,586 policy checks over all 128 subsets and 16,384 host/ACK combinations; 126 compatibility checks/two TCP loopbacks; 74 native Unity checks/12 in-memory Mirage packets. Covers BepInEx boolean settings/reload, native purchase/reservation/pre-spawn rejection and preserved owned resale, AI candidate filtering, native overlay subset/re-enable behavior and host-policy adoption/reset/tamper rejection. Native authentication in the wire fixture is an explicit fixture result, not a Steam login. No live F1 screenshot or new two-PC test was performed.

The native compatibility message now includes a bounded seven-bit host mask and uses protocol 3. Multiplayer settings are captured at session start. Existing definitions and indices remain registered even when disabled. Code-scope comparison retains all 20 embedded resources, 13 paint bundles and baseline flight/damage/price implementations. The following sections describe the earlier public 0.7.5 binary's damage validation, not a fresh repetition of those tests on this local revision.

## Inherited 0.7.5 damage baseline and scope

DLL SHA256: `21a0f2c5148fd2a3d8f926eda5189911248dbfaa494d1e913bfcafc3360a339f`. It is the same binary tested locally and installed for the project owner before this release preparation. This historical hash identifies the damage baseline, not the 0.7.5.5 release DLL. The release archive and its source-archive rebuild must match the new package SHA256 receipt. Preparation itself does not install, upload, create a remote draft or modify NOMM.

The AHS is derived from the completed A, retaining its runway policy, wings, engine, fuel and native controller. CHS is derived from the completed C, retaining carrier equipment. Both add two integrated horizontal stabilators, independent native owners, finite joints and three LODs. AHS costs 77 million and CHS 107 million.

## Executed local checks on the 0.7.5 damage baseline

- AHS: **628 checks**, **144 finite force conditions**. CHS: **592 checks**, **144 finite force conditions**, using NOAircraftTools/native game contracts in a private Unity fixture.
- Native `ApplyDamage`, proxy forwarding, `Repair`, PhysX cooking/raycast and `AeroPart.Detach` were called. Far native debris retains damaged geometry; near fragmentation hides skin, internals and owned hardware. Placeholder particle effects were suppressed in these inactive fixture clones. This is not a live impact/combat or RPC test.
- Three skin LODs, native paint registration, noncollapsed UVs/tangents, four prepared coats and three synthetic external native-atlas textures were checked. Repeated paint callbacks retained pixels/references without extra texture/material cache entries. Donor paint metadata and faction checks remain native. No actual Workshop download was performed in this delta.
- **708 geometry poses**, -22 to +22 degrees in 0.25-degree steps, including permanent internal members: no external intersections detected outside the buried root-attachment region (|x| >= 1.41 m). This is surface-intersection QA, not certification under flight loads.
- Actual standalone D3D11 client, production prefab geometry/materials/UVs, native AircraftSkin shader: **12 renders / 56 mask measurements**. Eight skin regions were sampled at 100/80/60/40/20/0/-50 HP. Openings grow monotonically and saturate between 0 and -50 HP. Native HDR post-processing is retained before SDR readback. Frozen visual copies demonstrate shader behavior, not a live aircraft surviving at 0 HP.
- The exact intact r4 skin, UVs, hull, pivots and hardware are preserved. Native masks reveal permanent spars/ribs; no pre-cut health-stage meshes or wound-specific collider arrays remain on the new HS surfaces. Damage mask holes retain conservative native collision and area until native detachment.
- The standalone client exposed HS JSON arrays missing under JsonUtility despite Editor acceptance. Both HS resource readers now use the existing Newtonsoft dependency, with validation and calibration values unchanged. The final standalone run registered AHS/CHS and exited with code 0.
- All 13 built-in paint bundles are unchanged. Existing A/B/C/T/NA assets are retained; no game/Unity assemblies, diagnostic DLLs, Blender scenes, local logs or personal paths belong in the player archive.

## Inherited behavior and limits

AHS's initial gain schedule and takeoff grid were checked in earlier local reduced models. AHS still uses native player/AI filtering and donor launch decisions; CHS's takeoff advisor remains uncalibrated. Neither is a complete combat/formations/landing AI acceptance. Gain scheduling does not clear trim/integrators, overwrite raw player axes or certify extra G tolerance.

The public 0.7.4 revision tested native Steam authentication, in-memory assembly fingerprints, remote A/C/T/NA spawns/paints/stores, T detachment and reconnect in server/client processes on **one PC**. Those are historical checks of 0.7.4, not tests of this 0.7.5 binary or the new HS variants over two PCs. Full flight/combat, Internet latency, broad mod compatibility, squadron performance and a new two-PC Steam session remain unverified.

`validation.json` records this scope. Release preparation adds source-rebuild, archive integrity/content and isolated installer checks; their counts are recorded separately in the local packaging receipt, not mixed into aircraft-physics coverage.
