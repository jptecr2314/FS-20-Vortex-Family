# FS-20 Vortex Family 0.7.8.1

## From ignition to takeoff

Advance the throttle or switch on ignition in a parked aircraft. All ten added variants now run the stock FS-20's startup sounds, equipment checks and helmet sequence. The MFD loads the aircraft's own profile under `JPTSA_OS` with the `.jprfl` extension. The original FS-20B keeps its own startup and instruments.

On the **FS-20E, FS-20EX and E/F-20G**, the wide display shows a rotating airframe and live system checks while the lower screens track engine spool-up and compass alignment. The displays come online with the visor. This update also restores custom instrument pages that could disappear in Cold Front.

## Two engines on the E and EX

- Read left and right thrust independently beside the throttle. Each column has ten dry-thrust segments and three afterburner segments. The visor and panoramic panel run the same startup sweep.
- Identify a failed engine by side. A sustained thrust imbalance during a fault adds **ASYM**. Commanded differential thrust alone leaves the alert off.
- Short scales show the direction and magnitude of angle of attack and G load alongside the original numbers, peak G and stall cues. Both 3D and 2D HUDs are supported. Flight controls, engine ratings and thrust vectoring are unchanged.

## Correct indicators for each aircraft

Conventional variants no longer show a stuck **NOZZLE 0** or hover indicators in the startup list, helmet or 2D HUD. The FS-20T retains its VTOL instruments and displays the actual swivel angle in both HUD modes.

## FS-20T wheel and runway clearance

The inner quad racks for MMR-S3, AAM-36 Scimitar, AAM-29 Scythe and AAM-98i CinderSpear now have separate mounting positions. The T's main wheels have room to travel while the adjacent middle stations remain usable.

On each CinderSpear rack, the two lower rails move 65 mm outward and the lower missiles rotate 45 degrees. The game now caches the corrected rail positions for rearming. This raises the lowest fin by about 95 mm. Payload counts, weapon IDs, masses and suspension travel stay the same. The lowest clearance measured on a firm touchdown was **77 mm**. Take care on uneven ground.

## Installation and multiplayer

Use **Nuclear Option 0.35**, **BepInEx 5.4.23.6** and **Blueprinter 2.2.0**. Update the host and every client together.

- **NOMM** users can update the existing FS-20 Vortex Family entry when 0.7.8.1 appears in the catalog.
- **Manual installation** uses `FS-20-Vortex-Family.zip`. Close the game, update the existing VortexConventional folder with all bundled files and keep one copy of the DLL. Preserve custom paints and configuration. The source ZIP is for developers.
- The family includes CinderSpear and the E/F-20G escort equipment. Disable the old standalone packages, including their separate bundles. Leave the native jamming pod in place.

## Checks and limits

All ten variants and the stock B completed ground startup. The E and EX flight checks included differential power, positive and negative G and a simulated left engine failure. A Steam client connected and reconnected to a private dedicated server on the same PC. All ten variants replicated on both passes. Separate PCs and a second player operating the rear seat remain unverified.

See the [test notes](https://github.com/jptecr2314/FS-20-Vortex-Family/blob/fs20-v0.7.8.1/QA.md) for the measurements and scope.
