# FS-20 Vortex Family 0.7.6.6

## FS-20E Strike Vortex

- Unifies RADAR, STORES, NAV and ENGINE/SYSTEMS on the FS-20E front display. The EO/IR feed remains live, and the rear display keeps its native output.
- Keeps FS-20E combined-bay weapon packs in the Full internal bay. Older LoadoutPresets saves leave incompatible slots empty, including on other aircraft.

The offline bench checked radar contacts, EO and IR, the switch between cockpit and exterior views, and separate left and right bay counts. The preset compatibility test used LoadoutPresets 1.0.0 with the F-22E Strike Raptor 1.0.5.

Download **FS-20-Vortex-Family.zip**. Requires Nuclear Option **0.34.6**, BepInEx **5** and Blueprinter **2.1.1 or newer**. Multiplayer is experimental and requires matching builds on host and clients.

# FS-20 Vortex Family 0.7.6.5

- **FQ-20A.** Uncrewed FS-20A with the original canopy and ejection seat. A 9.8 cm articulated optical housing sits on a short bracket fitted to the seat headrest.
- **Remote operation.** Positive and negative G leave the FQ-20A operator at full input authority and the cockpit view stays stable through load changes. Use the Eject command to disconnect and return to the map. It works during jamming and leaves the seat and canopy attached.
- **Jammed control link.** While airborne, strong radar jamming hands control to the game's native combat AI, including its normal target selection and weapon use. The operator keeps the cockpit view through the interrupted feed. Manual control returns after the interference subsides.
- **Leaving the aircraft.** Offline and host players can leave an intact FQ-20A in flight and let the native AI continue flying the same aircraft. A damaged aircraft is abandoned in flight.
- **Flight and damage.** Pitch uses a rate command independent of G load. Native airframe damage and part separation remain active. The FQ-20A costs 80 million and has its own F1 variant switch.
- **FS-20E wing update.** The Strike Vortex gains 0.50 m per side for a wingspan of about 10.32 m. The enlarged wings have matching aerodynamic surfaces, hinges and colliders. The inner pylons move outboard for landing gear clearance, and wing vapor follows the new tips, moving surfaces and canards.
- **FS-20E front MFD.** The target camera fills the tactical viewport and shows EO or IR. STORES has a front view of the Strike Vortex and individual bay readouts. Brighter stores and engine data, quieter NAV terrain, and radar altitude in the selected game units improve readability. RADAR, STORES, NAV and ENGINE/SYSTEMS share one front-panel render. The rear display keeps its native output, and EO/IR retains its live sensor feed.
- **Preset compatibility.** Combined bay packages are exclusive to the FS-20E's Full internal bay. Loading an older preset leaves an incompatible station empty and preserves the other selections.

The final DLL passed the offline FQ-20A checks for leaving in a hangar, leaving intact while jammed, and leaving with a damaged wing. The in-flight handoff was tested offline. Experimental multiplayer requires the same package on all peers. The FS-20E's heavy-load AI landing issue carries forward from 0.7.6.4.

Use Nuclear Option 0.34.6 with BepInEx 5 and Blueprinter 2.1.1 or newer. Install the complete ZIP with the game closed. See QA.md for the tested conditions.

# FS-20 Vortex Family 0.7.6.4

- **FS-20E flight controls.** Pitch blends from a rate command at low speed into a mass-adjusted G command as dynamic pressure rises. Matched filtering helps settle sustained pulls. Roll and sideslip measurements feed the yaw assistance, and pedal input takes priority immediately.
- **Landing gear and exhaust.** The wheels now spin and the nose wheel visibly steers. Revised exhaust liners and afterburner placement close gaps around the nozzles.

The flight-control model was inspired by the Vortex Family FCS 0.8.3 by duythinh2022-ui and adapted to the E's native game controls. The behavior build passed 20 offline player-control cases. In five paired runs, RMS sideslip fell by 10 to 43 percent. One inverted roll reversal was slower.

**Known issue.** Two of three maximum-load AI landing circuits broke the landing gear at touchdown. The third completed without damage. This prerelease covers the player FBW revision. Multiplayer remains experimental and requires matching packages on host and clients.

Use Nuclear Option 0.34.6 with BepInEx 5 and Blueprinter 2.1.1 or newer. Install the complete package with the game closed.
