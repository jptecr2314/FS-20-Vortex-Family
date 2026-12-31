# Multiplayer regression tests

Protocol 7 keeps the 54-byte handshake on compatible joins. A rejected content check has up to four bounded comparison rounds. Phases 3, 4 and 5 use a two-byte size field followed by a 512-byte page, a 1 to 105 byte answer or a verdict of up to 104 bytes. The server never admits a player from this branch. Display labels are diagnostic only. Admission compares the complete content digest. A connection closed before an answer is inconclusive.

Compare the same ZIP on both ends, then add a differently named cosmetic child before a damage part on the client. The raw sibling index must change while the damage array stays ordered. Repeat with two weapon options swapped. Verify that the first case connects and the second case reports both keys without loading the map on the joining client.

Mirage sends AuthSuccess before invoking the server admission callback. Wait for native authentication on both ends before exchanging compatibility packets. When profiling slow machines, check that there are no signature scans between transport connection and ticket completion. Test a second connection after returning to the main menu.

`TestAssemblyFingerprint.cs` compiles alongside the production
`src/Multiplayer/Fs20AssemblyFingerprint.cs`. Supply two different managed DLLs
with the same assembly identity, a DLL with a different identity and a non-DLL
text file, then an exact copy of the first DLL under a path containing spaces and Unicode as the fifth argument. It reproduces `OpenRead(Assembly.Location)`
failing after an actual `Assembly.Load(byte[])`, verifies the loader-path
fallback, full-file hashing, path independence and actionable rejections.

`TestCompatibilityPolicy.cs` compiles alongside `Fs20Manifest.cs`, `Fs20VariantPolicy.cs` and `Fs20NetworkPolicy.cs` and
executes matching/mismatched TCP loopback exchanges, malformed packets,
native-authentication gating, acknowledgement/nonces and host-policy checks.
The native authentication result is a fixture input, not a Steam login.

`TestSurfacePolicy.cs` compiles alongside `Fs20SurfacePolicy.cs` and checks
bounded visual-packet serialization, invalid values and sequence ordering.

`NativeBench.cs` is the existing Unity editor/native Mirage fixture. Its
in-memory wire and explicit native-authentication fixture values are not a
two-installation Steam flight. Reusing that harness requires installing the
locally owned game references and the complete matching paint payload.

All these tests are local developer checks; they neither install the plugin
nor launch the user's game.

`NativeSteamBench.cs` and `MemoryFixturePlugin.cs` are separate private diagnostic plugins, excluded from build-spec.json. The native harness requires an isolated game copy, hidden server/client roles, output directory and memory-fixture path supplied through FS20_NET_* environment variables. It uses real Steam authentication and native weapon/damage APIs. Never include these diagnostic DLLs in a player package.
