# FS-20 Vortex Family 0.7.5.5

## Selectable variants

With BepInEx Configuration Manager, open **F1 > FS-20 Vortex Family > Variants**. Enable any subset of A/AHS/B/C/CHS/T/NA, including only A and C. All start enabled. Disabled variants are excluded from new purchases/reservations and automatic AI candidate lists; existing owned, in-flight and mission-placed aircraft are preserved. Owned aircraft remain accessible to fly or sell. Other aircraft are unaffected.

Offline changes update the selector. In multiplayer, the **host's selection applies to everyone**, captured at session start; changes take effect in the next session. Client preferences remain saved for their own offline/host sessions. All definitions stay registered so saves/network IDs remain stable; these options do not unload the unused aircraft resources. Host and clients must use the same revision (updated compatibility protocol 3).

Version 0.7.5.5 adds selectable variants to 0.7.5. Local policy/native UI and in-memory Mirage checks passed; no live F1 capture or new two-PC Steam test was performed. The four-component version sorts after 0.7.5 and before 0.7.6 in NOMM.

Seven aircraft in one family and one selector: **A, AHS, the native B, C, CHS, T and NA**. Open the FS-20B tile to choose a variant. New AHS/CHS add integrated horizontal stabilators with native damage masks, internal structure and breakable attachments. See [release notes](RELEASE_NOTES.md) and [validation](QA.md).

| Variant | Configuration | Base price |
|---|---|---:|
| A | Runway aircraft, original wings and extra internal fuel | 75 million |
| AHS | A-derived runway aircraft with all-moving horizontal stabilators | 77 million |
| B | Original native VTOL aircraft | 90 million |
| C | Wider-wing conventional aircraft with arresting hook | 105 million |
| CHS | C-derived carrier-capable aircraft with horizontal stabilators | 107 million |
| T | Integrated-delta VTOL, articulated slats and separate wing damage sections | 125 million |
| NA | Night Attack aircraft with dedicated sensors | 150 million |

## Requirements and installation

Requires Nuclear Option **0.34.6**, **BepInEx 5** and **Blueprinter 2.1.1 or newer**, supplied separately. Close the game before installing. For NOMM, update the existing family entry when the release is available in its catalog. For manual installation, copy the package's plugin contents into the existing VortexConventional plugin directory, preserving configuration and custom paints. Keep exactly one VortexConventional.dll; backups belong outside BepInEx/plugins.

Optional `Install.ps1 -GamePath 'PATH_TO_NUCLEAR_OPTION'` validates the complete paint catalog and keeps rollback files. It reuses an existing family DLL directory, including NOMM's nested layout, and refuses ambiguous multiple copies. It does not launch or close the game. The canonical plugin/catalog ID remains `fs20vortexfamily`; the old standalone Shared Airframes plugin is superseded.

Keep all of **BuiltinPaints/** beside the DLL. The 13 compressed bundles and catalog are required; replacing only the DLL is insufficient for a fresh or incomplete installation. Optional A/T/NA coats load asynchronously and share native handles and renderer ownership. Existing `.fs20paint` packs keep their format and location. AHS/CHS use compatible existing donor paints; arbitrary Workshop markings are not guaranteed to align perfectly over new surfaces.

Faction stock sharing is optional in F1 > FS-20 Vortex Family > Inventory, with BepInEx Configuration Manager. Purchase, flight and resale keep each aircraft's exact identity and price. The A/C/NA/AHS takeoff advisor is an estimate, not a guaranteed launch or an AI rotation command. CHS has no falsely reused C force grid. Optional C/NA Penumbra rules remain under packaging/fs20-penumbra; their third-party catapult loader is not bundled.

## Experimental matching-install multiplayer

Host and every client need the **same complete package**, game version and compatible weapon mods. Mixed family builds and unmodded servers are unsupported. Native Steam/password/build authentication, host authority and native position/control/weapon/damage replication remain in use.

The 0.7.4 admission fixes are retained. That version's native server/client tests ran on one PC; those historical results are not a new AHS/CHS two-PC acceptance. New variants have local identity, damage and clone checks; real-flight combat, network latency and every third-party weapon remain outside this preparation's validation. See QA.md.

## Building the source

```powershell
./build.ps1 -GamePath 'PATH_TO_NUCLEAR_OPTION'
```

The ordered `build-spec.json` lists every compiled source and resource. The optional compiler restorer verifies the pinned Roslyn package; pass `-Compiler 'PATH_TO_CSC.EXE'` to use an existing compatible compiler. Game, Unity, BepInEx and Blueprinter assemblies are referenced from your local installation and are not distributed. The build output includes all required paint bundles. Historical authoring/test scripts can contain fixed local paths; read their prerequisites and never run them blindly against a player's installed game.

## Version history and attribution

The old 6.0.7 number was a numbering error. Users on that old line must explicitly select/reinstall a 0.x family version once; normal updates then advance through 0.7.5 and later 1.x releases. Old releases do not need to be deleted. GitHub availability and NOMM catalog approval are separate steps.

MIT applies to the author's contributions only. See LICENSE, THIRD_PARTY_NOTICES.md and AI_ASSISTANCE.md for dependencies, derived-content boundaries and AI assistance. The separate NO Manual Tailhook plugin is optional and is not bundled.
