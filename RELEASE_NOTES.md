# FS-20 Vortex Family 0.8.4

This update addresses missing Vortex variants and separate hangar entries when plugins modify the same methods. The family keeps its AI guidance, WSO map controls and store checks on dedicated handlers. The inventory counter can fail independently of stock accounting.

If aircraft are missing, check the final **[FS-20] Compatibility report** in **BepInEx/LogOutput.log**. The report identifies incomplete systems and lists missing or duplicate aircraft keys. A critical failure stops multiplayer startup.

Use Nuclear Option 0.35.4, BepInEx 5.4.23.6 and one copy of Blueprinter 2.2.0 or later. Keep the complete family folder with BuiltinPaints and Pathfinder. Update the server and clients together. Leave Pathfinder unequipped in multiplayer.

In Nuclear Option 0.35.4, all 11 variants and the original B appeared in one hangar group and passed 96 selection checks. All 12 flew and fired their guns in controlled AI scenarios with and without simulated autopilot, mount and map conflicts.

Four private dedicated sessions on one PC covered the E, EX and G with simulated latency, WSO reconnection and rejection of incompatible weapon options. Multiplayer remains experimental. These tests did not cover every mod combination or separate PCs.

Normal encyclopedia navigation passed. Rapid cycling can log a physics exception, also observed without the family installed.

Jp.T
