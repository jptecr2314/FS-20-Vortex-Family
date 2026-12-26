# FS-20 Vortex Family 0.8.1

**SR-116 Pathfinder and Buddy refueling** · Nuclear Option 0.35.4 · By Jp.T

## Scout ahead with the SR-116

The family now includes **SR-116 Pathfinder 0.5.4**. In single player, equip it on an ARAD-116-compatible station, select a target and fire. The carrier flies toward the position recorded at launch and releases a parachute-borne sensor. Watch the tactical map for contacts as it descends.

- Pathfinder sits alongside the original ARAD-116 option. Existing Pathfinder loadouts keep their weapon key.
- Fixed a collision check that could fail repeatedly in Nuclear Option 0.35.4 while the carrier was in flight.
- Pathfinder is experimental and **single-player only**. Disable the standalone Pathfinder before using this package.

## Read the approach at a glance

- The Buddy HUD tells you which way to move. The MFD shows where the probe tip is relative to the basket. If the diamond is right of center, the HUD calls for a move to the left.
- Closure follows your speed setting in **km/h or kt**, with one decimal place. Positive means closing, negative means falling behind.
- The hose settles into contact more gradually. Fuel transfer accounts for the tanks still attached, including the E/F-20G's optional external tanks.

## Updating from 0.8

Close the game. Use **Update** on the existing FS-20 Vortex Family entry in NOMM when available. For manual installation, replace the entire `VortexConventional` folder with the one from **FS-20-Vortex-Family.zip**. Keep both `BuiltinPaints` and `Pathfinder`. The optional PowerShell installer now includes Pathfinder in its backup, copy and verification steps.

Requires **BepInEx 5.4.23.6** and **Blueprinter 2.2.0 or later**. Multiplayer remains experimental and was not verified for this release.

AI assisted development and verification. See the included notices for details.
