# FS-20 Vortex Family 0.7.9.4

**Multiplayer compatibility and Buddy pod previews** · Nuclear Option 0.35.3 · BepInEx 5.4.23.6 · Blueprinter 2.2.0 or later

[Download the game package](https://github.com/jptecr2314/FS-20-Vortex-Family/releases/download/fs20-v0.7.9.4/FS-20-Vortex-Family.zip) · [Installation and controls](https://github.com/jptecr2314/FS-20-Vortex-Family/blob/fs20-v0.7.9.4/README.md) · [Checksums](https://github.com/jptecr2314/FS-20-Vortex-Family/releases/download/fs20-v0.7.9.4/SHA256SUMS.txt)

### Keep your local display tools when flying with friends

Previously, one extra BepInEx plugin on a client could prevent a friend from joining, even if it only changed the local interface. The FS-20 multiplayer check now lets players use different display tools when they leave shared game content and network components unchanged.

**Update the host and all clients together.** Everyone needs the same game build, FS-20 Family package and Blueprinter DLL. Keep your aircraft, weapons and simulation mods in sync. A plugin that adds loadout options or changes an aircraft can still make the session incompatible. Some changes to simulation behavior are invisible to a catalog check.

The game still handles Steam authentication, passwords and build checks. The family then compares shared definitions, including weapon order, seat layouts and network components. A player on 0.7.9.3 cannot join a 0.7.9.4 host. If the connection stops during the family check, compare the versions and check the host's `BepInEx/LogOutput.log`.

### Preview the tanker before launch

Choose **Inner wing pylons → Buddy refueling** in the Mission Editor. Both pods now appear on the aircraft, with the hose housing on the left. Clear the station to remove both. Save and fly the mission to activate the tanks and hose.

### Check a manual installation

With the runtime ZIP extracted, open PowerShell in that folder and run the following command with your game path.

```powershell
.\Install.ps1 -GamePath "C:\Path\To\Nuclear Option" -CheckOnly
```

The check reads the installed files without changing them. It checks the loader versions, duplicate family DLLs, paint catalog and 13 bundles, and compares the installed family DLL against the extracted package. Keep backups outside the plugins folder.

### What we tested

* A client with an extra local test plugin joined a private Steam server, disconnected and rejoined. All ten family variants replicated on both entries. An older family client received a mismatch notice.
* The ten variants and the original FS-20B kept their Buddy loadouts through an editor save, reload and launch. In a separate network mission, all eleven AI tanker and receiver pairs transferred fuel.
* The network tests used Blueprinter 2.2.0. Separate offline runs with 2.2.0 and 2.2.2 checked registration, mission loading, canopy transparency and wing vapor.

**Multiplayer remains experimental.** The server and client ran on one PC. Independent Steam accounts, high latency and every third-party plugin combination remain unverified.

[Changes since 0.7.9.3](https://github.com/jptecr2314/FS-20-Vortex-Family/compare/fs20-v0.7.9.3...fs20-v0.7.9.4) · [Development credits](https://github.com/jptecr2314/FS-20-Vortex-Family/blob/fs20-v0.7.9.4/AI_ASSISTANCE.md) · [Third-party notices](https://github.com/jptecr2314/FS-20-Vortex-Family/blob/fs20-v0.7.9.4/THIRD_PARTY_NOTICES.md)
