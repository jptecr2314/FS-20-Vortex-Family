# FS-20 Vortex Family 0.7.6.4

- **FS-20E flight controls.** Pitch blends from a rate command at low speed into a mass-adjusted G command as dynamic pressure rises. Matched filtering helps settle sustained pulls. Roll and sideslip measurements feed the yaw assistance, and pedal input takes priority immediately.
- **Landing gear and exhaust.** The wheels now spin and the nose wheel visibly steers. Revised exhaust liners and afterburner placement close gaps around the nozzles.

The flight-control model was inspired by the Vortex Family FCS 0.8.3 by duythinh2022-ui and adapted to the E's native game controls. The behavior build passed 20 offline player-control cases. In five paired runs, RMS sideslip fell by 10 to 43 percent. One inverted roll reversal was slower.

**Known issue.** Two of three maximum-load AI landing circuits broke the landing gear at touchdown. The third completed without damage. This prerelease covers the player FBW revision. Multiplayer remains experimental and requires matching packages on host and clients.

Use Nuclear Option 0.34.6 with BepInEx 5 and Blueprinter 2.1.1 or newer. Install the complete package with the game closed.
