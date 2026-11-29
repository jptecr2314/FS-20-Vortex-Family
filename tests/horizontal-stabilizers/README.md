# Horizontal stabilator validation

ReviewNativeSkin.cs.inc contains the native damage/repair/clone/detachment checks
used by the private Unity fixture. It is a partial fixture, not a standalone test
runner, and is excluded from build-spec.json. It requires the installed game,
NOAircraftTools, the fixture reflection helpers and a private validation scene.
QA.md and validation.json separate current checks from historical flight/network
evidence. Never include a diagnostic DLL in a player package.
