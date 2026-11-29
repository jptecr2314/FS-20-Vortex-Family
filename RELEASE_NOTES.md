# FS-20 Vortex Family 0.7.5.5

Adds selectable variants in **F1 > FS-20 Vortex Family > Variants**, with BepInEx Configuration Manager installed separately.

- Enable any combination of A, AHS, B, C, CHS, T and NA, including A/C only. All are enabled by default.
- Disabled variants are excluded from new purchases, reservations and automatic AI choices. Already owned, in-flight and mission-placed aircraft remain available; owned aircraft can still be flown or sold.
- In multiplayer, the host's selection applies to everyone and is captured when the session starts. Changes apply to the next session; clients retain their own saved preferences.
- Definitions remain registered to preserve save and network IDs. Disabling a variant does not unload its resources.

All 0.7.5 aircraft, native AHS/CHS damage and detachment, prices, flight controls, stores, MFD and 13 paint bundles are retained. Install the complete package with the game closed. Requires Nuclear Option **0.34.6**, BepInEx 5 and Blueprinter **2.1.1 or newer**, installed separately.

**Multiplayer requires this same revision on the host and every client** (compatibility protocol 3), plus compatible game/weapon mods. Local verification covers all 128 variant subsets, host policy/ACK combinations, native purchase/AI/selector paths and in-memory Mirage packets. A new two-PC Steam session and live F1 visual test remain unverified. See QA.md for inherited flight/damage limits.

NOMM accepts the four-component version: **0.7.5 < 0.7.5.5 < 0.7.6**. The existing catalog ID, `fs20-v` release prefix and `FS-20-Vortex-Family.zip` asset name are retained.
