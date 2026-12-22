# ADR 0100 — Character continuity across account switches

The player wants to switch between adventuring, banking and characters with
different goals during one evening. The account-wide export used by ADR 0067
could belong to the last character logged out. A returning character could send
location while its context sender rejected that other character's baseline.

Collector 0.6.38 records the owner of the last successful export. On a switch it
moves that exact string into the previous character's SavedVariables record
and selects the returning character's retained string before collection starts.
The primary export remains compatible. The secondary strings are limited to
seven characters and 4,000,000 unescaped bytes combined, within the existing
eight receiver slots. The 16 MB file limit still applies. Eviction removes
only the decoding copy. The retention timestamp never becomes evidence.

Windows reads only quoted strings and independently validates each payload.
Only the primary export takes the normal saved observation import path.
Secondary strings seed the assembler for known characters. Seeding alone
cannot trigger advice, restore old journal entries or refresh observations.
Existing identity, hash, session, revision and packet freshness checks remain.
An older installation has no secondary anchors. Each character needs its own
successful export and reload or logout before reliable switching is available.

Ordinary settling and pacing stay silent on the map, superseding ADR 0094's
routine footer detail. The worker and footer share the context age check.
Interrupted work points to the existing manual action with review. Unchanged
failed batches remain suppressed. No changes to character goals, inventory
ownership, gameplay triggers, request limits or addon installation consent.

Confirm actual SavedVariables serialization, frame reception and character
selection in a live A → B → A session before claiming field validation.
