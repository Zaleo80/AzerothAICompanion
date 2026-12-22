# ADR 0072: Retain learned flight points across compatible patches

Status: Accepted by the Product Owner, 2026-12-05.

## Decision

An exact-build travel-cache key discarded already confirmed character flight points after
the Forever client changed from build 71139 to 71309. Reload/logout correctly persisted the
emptied cache, leaving advice to recommend a conditional flight-point pickup again. The
Product Owner requested retaining learned flight points across compatible game patches.

Within WoW:Forever, valid three-part versions with the same major/minor version and valid
positive numeric builds are compatible for confirmed character flight unlocks. A patch or
build change retains only learned access established by a manually opened flight window or
actual flight quote. Passive map hints, unknown/undiscovered states and unverified legacy
false flags do not migrate into learned access. A major/minor change, unsupported flavor or
invalid client identity does not reuse unlocks. Public reference compatibility remains a
separate policy; this does not broaden research, terrain or transport provenance rules.

Apply retention in both the addon per-character SavedVariables travel cache and Windows
per-character SQLite state. Migrate existing records using their enclosing original client
key. Store each learned observation's original source client/build separately from the active
cache key, preserving its original observation time and evidence kind until an actual new
observation replaces it. Repeated patches, reloads and restarts do not renew evidence. Keep
the existing bounds and character isolation. Do not recover unlocks from unrelated characters
or model prose. A cache already cleared by an older release cannot reconstruct missing proof.

Prices remain exact-build, directional, dated observations. Discard retained quotes when
the exact client key changes, while preserving their established unlock proof independently.
Reject incoming quotes tagged with another source build. Newly collected quotes use the
current build and existing discount/context/expiry rules. Include the exact client key in
the price-context fingerprint. Provider travel context exposes the retained unlock provenance;
existing advice instructions already omit confirmed learned pickups.

There are no new game API queries, inbound addon channels, capture/import opt-ins, inference
requests, retries or gameplay event triggers. Addon installation remains an explicitly
authorized package-maintenance action. Executable publishing retains staging, dependency
smoke validation and the process-lifetime executable lease.

## Validation

Generated Lua fixtures cover legacy-cache migration, patch/build changes, original timestamps
and source keys, reload serialization, incompatible/invalid clients, discarded fares and
character isolation without opening game UI. Windows tests cover the same evidence boundaries,
quote-only legacy proof, SQLite save/load across successive patches, provider context and
current-build replacement quotes. Full Release build/test and published dependency smoke
checks are separate from an in-game smoke test or authenticated live research.
