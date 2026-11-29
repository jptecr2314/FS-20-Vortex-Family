# FS-20 Vortex Family 0.7.5

- Adds **FS-20AHS**, an A-derived runway aircraft with integrated, all-moving horizontal stabilators, for **77 million**.
- Adds **FS-20CHS**, the C-derived carrier-capable counterpart, for **107 million**.
- New tails retain independently damageable native owners, finite breakable joints, three LODs and native detachment. Existing A/B/C/T/NA variants remain available in the same family selector.
- AHS/CHS reuse their donor's paints and native skin UV charts, including compatible donor/B Workshop metadata. New surfaces use the existing damage masks and native AircraftSkin health response, exposing permanent internal spars and ribs. No extra paint atlas or texture pack is required.
- AHS includes an initial native-controller gain schedule and its own takeoff-advisor force grid. Player axes, native trim, protection limits and the A donor's launch/AI decisions are retained; this is not a completed combat/landing AI calibration.
- Corrects the HS geometry and AHS calibration readers for the standalone game. Existing validation stays active; malformed resources are rejected.

All 13 existing built-in paint bundles, the 240 kg A/C wingtip policy, stores MFD and 0.7.4 multiplayer-admission fixes are retained. Damage-mask openings are visual: they do not cut collision hulls or remove aerodynamic area at the impact point. Native detachment removes the part's aerodynamic effectiveness.

Requires Nuclear Option **0.34.6**, BepInEx 5 and Blueprinter **2.1.1 or newer**, installed separately. Install the complete package with the game closed and retain BuiltinPaints beside the DLL. Use the same complete family package and compatible game/weapon mods on the host and every client. Mixed family versions and unmodded servers are unsupported.

This is a prepared experimental prerelease. Local checks cover native damage/repair/detachment calls, paint/UV/LOD contracts, force samples, motion clearance and the actual game's damage shader. Full flight/combat and a new two-PC Steam test of AHS/CHS remain unverified. See QA.md for the distinction between current checks and inherited 0.7.4 network evidence.
