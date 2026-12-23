## Shared logic and game-specific inputs

Follow [ADR 0134](../docs/adr/0134-shared-logic-edition-data.md) across the entire
companion, collector and Intelligence.exe. Implement each workflow once in its
owning component. Resolve game edition, version and build at the boundary.
Isolate sources, artifacts, API adapters, caches and capability descriptions.
Never substitute one game's data for the other. Preserve local user data.
Test both editions, switches and missing or mismatched inputs.

Keep event processing, batching, normalized observations and the outward protocol
shared. Isolate client API differences in capability adapters. An unavailable or
restricted field stays unknown. Do not send commands to the game.
