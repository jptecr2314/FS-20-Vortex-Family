# FS-20 Vortex Family 0.7.9.3

Pre-release · Nuclear Option 0.35.2 · BepInEx 5.4.23.6 · Blueprinter 2.2.0

## Fly as a crew

Two people can now fly the **FS-20E Strike Vortex**, **FS-20EX** or **E/F-20G** together. The pilot flies the aircraft. The weapons systems officer (WSO) has a separate view, radar controls, target designation, guided weapons and countermeasures.

* **Start together.** Select the same team and two-seat variant. Choose Pilot and WSO in the aircraft selector. The pilot launches the sortie. For a solo flight, keep Pilot selected.
* **Join in flight.** The pilot selects **F9 → Open rear seat**. A teammate without an aircraft selects **F9 → Find a rear seat**. The pilot can keep flying while the other player joins or leaves.
* **Fly with AI.** In single player, choose WSO and press **Fly** at a compatible base. An AI pilot takes off from the hangar.
* **Work from the back seat.** The rear cockpit uses the front panel's geometry, bezels, switches and glass. Its upper display keeps the tactical picture and designation visible. Hold **Alt** to select a tab on either lower display, or use the mapped MFD controls. Choose **FLT** for flight data, **TAC** for tracks, **STRS** for stores or **SYS** for engine and electrical indications. In multiplayer the pilot supplies RPM, thrust, fire warnings and charge. Stale readings clear after 1.5 seconds.
* **Manage the station.** Press **F9** for systems and weapons. **Focus MFDs** returns to the displays. **Leave aircraft** releases the seat. **Eject** starts the escape sequence. The menu key is configurable.

## Refuel in a turn

An AI tanker starts a gradual orbit as fuel begins flowing. It can start earlier near a map edge or after a long approach. The orbit stays anchored to the map, and AI receivers follow the tanker's bank and relative motion. If you're receiving fuel, watch the bank cue on the HUD. **BANK L 12°** means the tanker is banking twelve degrees left. Match its turn and speed, and keep the probe in the basket. Player tankers keep manual control.

## Update from 0.7.9.1

Download **FS-20-Vortex-Family.zip** and close the game. Replace the complete **BepInEx/plugins/VortexConventional** folder with the one from the archive. Keep a backup outside the plugin tree. Disable any separate FS20Buddy prototype. The rear station and refueling system are included in the family plugin. No additional crew mod is required.

Use the same package on the host and every client. The host checks the family version and definitions. For a refused connection, compare the host and client plugin lists and check the host's BepInEx/LogOutput.log. Multiplayer remains experimental. Local tests on one PC cannot confirm behavior between two independent Steam accounts or on high-latency connections.

## Buddy refueling

**Probe alignment on the MFD.** With an assigned partner inside 400 m, the radar window switches to AAR RX (receiving) or AAR TX (supplying). Target and landing video take priority. The radar view returns when service ends. No extra key is required.

Once both systems are extended, the center marks the basket and the diamond shows the probe tip as seen facing forward. Steer the tip toward the center. The numbers give its lateral and vertical offsets in meters. Beyond the one-meter ring a chevron points to the tip. GAP shows the remaining distance and positive M/S means closing. Amber calls for a correction. Wait for CONNECTED and the increasing kilogram count to confirm transfer.

**As a receiver**, fly a family aircraft with the gear up. Open the native radial menu and hold **REFUEL** for 0.4 seconds. Center the stick, point to **Request Refueling** and release. If you released on REFUEL, reopen the wheel within five seconds. **Cancel Request** leaves the queue. **Disconnect** ends transfer. **Extend Probe** is optional. **Retract Probe** also cancels an active approach. The F1 shortcut is unbound on fresh profiles. Existing custom bindings are kept. Follow the reported bearing, range, altitude and ground speed. Move behind the tanker and line up with the hose under its left wing. The probe opens on your right. Approach from behind with less than 3 m/s relative speed. The close-in readout gives the direction to move, remaining distance and closure. Once connected, move forward another meter or two at walking pace to put some slack in the reel, then match the tanker’s speed. Fall back gently to disconnect. The pilot retains control. In single-player, a player aircraft already in position behind a free tanker can also join without using the shortcut.

**As a tanker**, equip Buddy refueling on the inner wing pylons. The two stores carry up to 650 kg each. The cannon stays available. Fly straight above 500 m AGL at about 160 m/s, gear up. Use **REFUEL → Available for Refueling** to accept a join. Select **Deploy Hose** to trail the left drogue. Once it is fully out and the receiver is assigned, hold level and select **Clear for Contact**. The HUD shows receiver range and fuel delivered. **Breakaway** directs the receiver away and reels in. **End Service** also closes the station. The BUDDY trigger can still toggle the hose. Avoid banking, sudden speed changes or descending into terrain. The store cannot pump below 35% of usable tank capacity. The maximum transfer rate is 12 kg/s.

**AI dispatch** uses the mission's own AI launch opportunities. A request or an unengaged AI receiver with 16–38% fuel can trigger a sortie. An existing tanker is preferred. A new one requires a free AI slot, an eligible friendly base and aircraft above the faction reserve. There is no free spawn. Free Flight with no AI launch budget needs a preplaced tanker or a player-operated pod. Missions with scripted takeoffs and missions without native dispatch may require manual placement. In F1, AI dispatch and AI receivers can be disabled separately.

An AI tanker climbs, joins the track, assigns one receiver at a time and extends the hose once steady. Its target speed is 160 m/s and its nominal orbit radius is 10.5 km. Leave room to turn. A tanker already too close to a boundary may still overshoot it. Priority accounts for fuel, waiting time, player requests and distance. Aircraft with comparable needs prefer nearby tankers so they can stay in formation. A receiving AI aims for 82% fuel, then exits to the left. A low donor reserve, long idle period, launch or approach timeout, missed basket, high relative speed, damage or threat may interrupt service. Monitor fuel and divert before an unsafe wait. Automatic flight uses the game autopilot and a limited acceleration assist on the receiving AI during formation. No automatic flight assistance is applied to a player by this feature.

Waiting AI aircraft stage to the right and above the tanker when one is available. The thresholds are gameplay tuning. Network support is experimental. The stock B and ten added models can carry the pod. Physical fit, flight handling, pilot proficiency, weather, traffic and map boundaries still vary. Use matching versions on the server and all clients. The private network bench uses two processes on a single PC. Expect more movement over high-latency links.