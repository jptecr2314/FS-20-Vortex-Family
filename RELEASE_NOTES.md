# FS-20 Vortex Family 0.8.2

**Nuclear Option 0.35.4** · Jp.T

The FQ-20AN is the only new aircraft in this update to 0.8.1.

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

## Install or update

Close Nuclear Option. In NOMM, select **FS-20 Vortex Family** and choose **Update** when offered. For manual installation, download **FS-20-Vortex-Family.zip** and replace the entire `BepInEx/plugins/VortexConventional` folder. Keep `BuiltinPaints` and `Pathfinder` inside it. Disable any standalone copy of Pathfinder.

If you already installed 0.8.3, select **0.8.2** explicitly or reinstall from the ZIP. An automatic update may skip a lower version number.

Requires **BepInEx 5.4.23.6** and **Blueprinter 2.2.0 or later**. Keep the same version of the family on the host and all clients. SR-116 Pathfinder 0.5.4 remains single-player only.

This pre-release was checked outside the game. The FQ-20AN had earlier offline mission tests. The final visual effects, badge and combined count still need confirmation in flight. Multiplayer has not been verified for 0.8.2.

AI assisted development and verification. See the included notices for details.
