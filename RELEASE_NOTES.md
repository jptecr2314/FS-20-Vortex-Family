## FS-20 Vortex Family 0.7.8.3

**Fixes the black sky and white streaks that could appear when starting the FS-20E, FS-20EX or E/F-20G.** The HUD could stay visible while the outside world disappeared. Switching back to the stock FS-20B could leave the view broken for the rest of the session.

### What changed

The front MFD camera used a fixed 2172 × 1629 texture. On smaller screens, that could disrupt the render pass used for clouds. The display now fits inside the game window and keeps its 4:3 layout. Smaller windows use a smaller internal texture. The original maximum resolution remains available on larger displays.

The fix leaves the stock FS-20B, cloud settings, flight controls, weapons and loadouts unchanged.

### Updating

1. Close Nuclear Option completely. If the sky has already gone black, changing aircraft alone may leave the current session affected.
2. Download **FS-20-Vortex-Family.zip** and replace the previous family plugin folder in the same location. Keep only one copy installed. The versioned source ZIP is for developers.
3. Use **BepInEx 5.4.23.6** and **Blueprinter 2.2.0** on Nuclear Option 0.35 Cold Front. Keep the standalone Escort Pod and AAM-98i plugins and their bundles disabled. The family already includes them.
4. For multiplayer, update the host and all clients to the same version before joining.

### Verification

We reproduced the issue on 0.7.8.0 and 0.7.8.2. The corrected DLL completed 11 aircraft starts across three offline sessions on game build 27525286, with no matching render errors. Tests covered the outside view at 720p and 1080p, switching back to the stock B, and a separate EX HUD check at 900p.

This graphics update has not been retested in multiplayer, in VR or on a second GPU. See [test details](https://github.com/jptecr2314/FS-20-Vortex-Family/blob/fs20-v0.7.8.3/QA.md), [AI assistance](https://github.com/jptecr2314/FS-20-Vortex-Family/blob/fs20-v0.7.8.3/AI_ASSISTANCE.md) and [third-party notices](https://github.com/jptecr2314/FS-20-Vortex-Family/blob/fs20-v0.7.8.3/THIRD_PARTY_NOTICES.md).
