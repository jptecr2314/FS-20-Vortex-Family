# FS-20 Vortex Family 0.7.8.3

[Download 0.7.8.3](https://github.com/jptecr2314/FS-20-Vortex-Family/releases/download/fs20-v0.7.8.3/FS-20-Vortex-Family.zip) · [Release notes](RELEASE_NOTES.md) · [Test results](QA.md)

**0.7.8.3** fixes the black sky and white streaks that could appear when starting the FS-20E, FS-20EX or E/F-20G. Close the game completely before updating.

**Cockpit startup.** All ten added aircraft load their own JPTSA_OS profiles. The E, EX and G use synchronized three-screen checks. The E and EX display left and right thrust and afterburner status separately on the visor and 2D HUD. Conventional models no longer show VTOL indicators. The stock B retains its native displays.

**FS-20T rack clearance.** The four inner quad racks now clear the moving wheels in the tested gear cycle. Revised CinderSpear rail spacing and fin orientation also increase ground clearance. Disable the separate Escort Pod and AAM-98i packages, including their asset bundles.

**Cold Front compatibility.** Use Nuclear Option 0.35, Blueprinter 2.2.0 and BepInEx 5.4.23.6. Update the host and every client together.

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

## Requirements and installation

Requires Nuclear Option **0.35**, **BepInEx 5.4.23.6** and **Blueprinter 2.2.0**, supplied separately. Close the game before installing. For NOMM, update the existing family entry when the release is available in its catalog. For manual installation, copy the package's plugin contents into the existing VortexConventional plugin directory, preserving configuration and custom paints. Keep exactly one VortexConventional.dll. Keep backups outside BepInEx/plugins.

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

The ordered `build-spec.json` lists every compiled source and resource. The optional compiler restorer verifies the pinned Roslyn package; pass `-Compiler 'PATH_TO_CSC.EXE'` to use an existing compatible compiler. Game, Unity, BepInEx and Blueprinter assemblies are referenced from your local installation and are not distributed. The build output includes all required paint bundles. Historical authoring/test scripts can contain fixed local paths; read their prerequisites and never run them blindly against a player's installed game.

After building, run `python tools/package_release.py PATH_TO_OUTPUT` to create the NOMM ZIP. Add `--sources` from a clean Git checkout to archive the same source revision.

## Version history and attribution

The old 6.0.7 number was a numbering error. Users on that old line must explicitly select/reinstall a 0.x family version once; normal updates then advance through 0.7.5 and later 1.x releases. Old releases do not need to be deleted. GitHub availability and NOMM catalog approval are separate steps.

MIT applies to the author's contributions only. See LICENSE, THIRD_PARTY_NOTICES.md and AI_ASSISTANCE.md for dependencies, derived-content boundaries and AI assistance. The separate NO Manual Tailhook plugin is optional and is not bundled.
