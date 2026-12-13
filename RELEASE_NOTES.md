# FS-20 Vortex Family 0.7.7.8

**Wing vapor now builds, moves and clears across all ten mod variants.** Pull into a turn and watch the mist form alongside the canopy, spread over the wing roots and thin out as the aircraft unloads. Roll through the turn and the two sides can look different. The stock FS-20B keeps its original effects.

## What changes in flight

- **A, AHS and FQ-20A** now use the same surface-based condensation model as the rest of the family. The forward streams follow the sides of the nose, leaving the center clear.
- **C and CHS** carry the cloud across the wider wing, including the slats and moving trailing edges. The **AHS and CHS** also have separate mist on each horizontal stabilator. The tails can stay clear while the wings are covered.
- **T and NA** use the shape of their delta wings to keep the cloud continuous across adjoining sections. On the NA and EX, mist follows the upper leaves of the split controls as they open.
- **E, EX and E/F-20G** respond to the angle of each canard relative to the local airflow. One side can clear before the other during a roll.

The effect uses aerodynamic loads, local airflow and an estimate of how quickly droplets form and evaporate. As a surface takes damage or breaks away, its mist changes or disappears. Detail fades with distance to limit the cost of watching a large formation. This update changes the visual effects and leaves flight tuning, prices and loadouts alone.

## Adjusting the effect

With BepInEx Configuration Manager, open **F1 > FS-20 Vortex Family > Vapor > Assumed relative humidity percent**. The default is **85%**. Try a lower value for drier air and less condensation. Nuclear Option does not supply a local humidity measurement, so this setting provides the estimate. Your existing setting carries over.

## Installing and playing together

Download **FS-20-Vortex-Family.zip** for the playable mod. Close Nuclear Option before updating. Keep a single installation of the family. If you use NOMM, update the existing entry when the catalog lists **0.7.7.8**.

Requires Nuclear Option **0.34.6**, BepInEx 5 and Blueprinter **2.1.1 or newer**. The host and every client should update together and use matching builds. This version retains the multiplayer join fix from 0.7.7.7.

The local flight tests included all ten mod variants flying together, with the original B checked separately. This revision has not been tested between two PCs. See [QA.md](https://github.com/jptecr2314/FS-20-Vortex-Family/blob/fs20-v0.7.7.8/QA.md) for details.

The versioned source ZIP is for developers. **SHA256SUMS.txt** covers both downloads.
