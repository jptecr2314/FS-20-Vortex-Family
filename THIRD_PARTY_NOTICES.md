# Third-party dependencies and asset boundary

This distribution includes the author's plugin code, authored geometry/data and
prepared compressed paint resources. Some resources and runtime modifications
are derived from the installed Nuclear Option asset layout. The MIT license
covers the author's contributions; it does not grant ownership or additional
redistribution rights over Shockfront/Unity/third-party content. No ownership or
permission over those original assets is asserted.

Game/Unity assemblies, extracted reference scenes, Blender source references,
private screenshots/logs, BepInEx, Harmony, Blueprinter and compiler binaries
are excluded. Runtime donor meshes/materials and native damage textures are
resolved from the user's separately installed game.

The FS-20E visual resource contains its adapted airframe meshes, UV charts
and prepared texture tiles. It reuses native materials and livery data from
the installed game. Its cockpit resource also contains adapted panel geometry. The same asset and attribution terms apply to the E.

- Nuclear Option and its installed content: Shockfront Studios, original terms.
- Unity and Mirage assemblies: references from the user's installed game, not bundled.
- BepInEx 5: https://github.com/BepInEx/BepInEx (LGPL-2.1, upstream license).
- Harmony: https://github.com/pardeike/Harmony (MIT, upstream license).
- Blueprinter 2.1.1: nikkorap, https://github.com/nikkorap/NOBlueprinter-Releases.
  Required by the aircraft family; installed separately, not redistributed.
- Microsoft.Net.Compilers.Toolset 4.8.0: Microsoft/Roslyn (MIT), fetched separately
  from NuGet by the optional restore script and verified by SHA-256.

The unrelated NeutralQoL/MPL cargo code and other product modules in the private
workspace are deliberately not part of either FS-20 source export or package.
The plugin license applies only to its author's contributions. A future addition
of third-party assets/code requires its own provenance, license and permissions.
