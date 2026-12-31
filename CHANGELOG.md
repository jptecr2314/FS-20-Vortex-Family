# FS-20 Vortex Family

## 0.8.4

- Separate aircraft registration, hangar grouping and shared inventory from optional display and equipment hooks.
- Keep model-specific AI steering for the FS-20NA and FS-20EX when another plugin targets an older autopilot signature.
- Route station checks, adapters and tank placement through one mount handler. Preserve the WSO map controls and hangar callbacks across failed patch rebuilds.
- Report catalog and subsystem status in the loader log. Refuse online sessions with incomplete required checks.

## 0.8.3

- Compare ordered aircraft components without counting unrelated cosmetic siblings. Report the first incompatible network entry to both peers. Distinguish remote closure from a confirmed mismatch.


## 0.8.2.9

- Restore missing Vortex entries when their aircraft definitions reach the hangar after the initial inventory snapshot. Existing stock and variant filters still apply.
- Update crew selection, rear displays, radar and NAV for the E, EX and G. Split personal damage credit between human crew members.

## 0.8.2.7

- Run FS-20 grouping at Harmony Priority.Last when the hangar inventory opens or refreshes. This improves compatibility with other inventory patches.

## 0.8.2.6

- Fixed a lost camera and unresponsive map after returning the FQ-20A to inventory. The next sortie can use the cockpit again.

## 0.8.2.5

- Fixed a multiplayer join failure when the server checked the weapon catalog before Pathfinder registered its loadout options.
- Kept the existing checks for incompatible installations. Update the host and all clients together.

## 0.8.2

- Added the FQ-20AN as a separate variant with Tactical Nuclear and Strategic Nuclear availability.
- Added a 10 kt GPO-10N and a 500 kt package that shows a single use across the HUD, MFD and weapon list.
- Added the cockpit countdown, conventional self-destruct on ejection, external camera and yield-specific effects.
- Gave the aircraft its own radiation badge on the selector tile and title.

## 0.8.1

- Included SR-116 Pathfinder 0.5.4 on compatible ARAD stations for single player.
- Fixed the Pathfinder carrier collision check for Nuclear Option 0.35.4.
- Smoothed Buddy hose contact and corrected tank capacity handling after external tanks are dropped.
- Added directional HUD corrections and signed closure in the selected speed unit.

## 0.8

- Updated missile, flare and external tank synchronization.
- Delayed early map requests during scene changes.
- Balanced combined bay loads across both sides on the E, EX and G.
