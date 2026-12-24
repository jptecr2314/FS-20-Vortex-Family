# FS-20 Vortex Family 0.8

**Nuclear Option 0.35.4 · Multiplayer inventory, tactical map and AI bay fixes**

If you disconnect after firing two missiles and dropping both tanks, what should you see when you come back? The same two empty rails, the same flare count and an E/F-20G without its tanks. This update brings the client back in step with the server during a sortie and after reconnecting.

### Weapons and countermeasures

- The server now sends the state of individual missile rails and flare dispensers to authenticated observers. A client that missed a launch can clear the spent rail without firing a second missile.
- The game handles rearming. A reconnect keeps spent rails empty until the aircraft actually rearms.
- On the **E/F-20G**, jettisoned tanks stay off the aircraft. Their fuel capacity, mass, drag and radar contribution are removed along with the visible tanks.

### Tactical map and MFD

Opening the map during a multiplayer scene change could leave it half open, with the grid and mission clock updating before the network was ready. The game now ignores that early request. Press the map key again once the mission has loaded. This also applies when rejoining a session.

### AI and the combined bay

The **FS-20E, FS-20EX and E/F-20G** now share the payload mass evenly between both halves of the combined bay, including when the game simplifies aircraft physics. Previously, an AI aircraft carrying twelve CinderSpears could lose control on the fifth launch. The full discharge test finished with both sides at equal mass.

### Updating from 0.7.9.4

1. Close Nuclear Option. Download **FS-20-Vortex-Family.zip** from the release assets. The source archive is for developers.
2. Replace the entire **BepInEx/plugins/VortexConventional** folder. Store backups outside the plugins directory. Leave standalone Buddy, Escort Pod and AAM-98i plugins disabled.
3. Use **BepInEx 5.4.23.6** and one copy of **Blueprinter 2.2.0 or later**. The test setup used Blueprinter 2.2.2. Update the host and all clients together, with matching game, family and Blueprinter versions.

**Multiplayer remains experimental.** Tests used a private dedicated Steam server and a client on one computer. Independent accounts, high latency and third-party mod combinations remain unverified.

[Flight and network checks](https://github.com/jptecr2314/FS-20-Vortex-Family/blob/fs20-v0.8/QA.md) · [Changes since 0.7.9.4](https://github.com/jptecr2314/FS-20-Vortex-Family/compare/fs20-v0.7.9.4...fs20-v0.8) · [Development credits](https://github.com/jptecr2314/FS-20-Vortex-Family/blob/fs20-v0.8/AI_ASSISTANCE.md) · [Third-party notices](https://github.com/jptecr2314/FS-20-Vortex-Family/blob/fs20-v0.8/THIRD_PARTY_NOTICES.md)
