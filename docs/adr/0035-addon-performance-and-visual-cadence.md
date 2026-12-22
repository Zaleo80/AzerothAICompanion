# ADR 0035: Addon performance and automatic visual cadence

## Authorization and observations

The Product Owner requested the addon performance fix while retaining its functionality, then
authorized `/ai fps:1` through `/ai fps:5`, automatic EXE synchronization where possible, and
deployment of both components for testing. The reported comparison was 25 FPS with the addon
and 43 FPS with only the addon disabled; stopping the EXE did not remove the frame skips.
Those observations isolate the addon as a strong suspect but do not measure each Lua hotspot.

## Performance changes

The one-second SavedVariables export reuses JSON fragments of validated immutable sections,
map observations and a frozen outbound event journal. Only replaced observations are encoded
again. Fresh telemetry, export IDs and revisions continue to advance. New or restricted data
still goes through normal validation, and a failed export retains the last complete export.
Fragments are weakly keyed and never used for mutable preferences or arbitrary tables.

Frequent supported events coalesce before collection and refresh their dependent collectors.
Untouched sections retain their original observation timestamps, data and uncertainty. Major
events without a narrower dependency set retain the full-collection path. Complete collection
still runs at least once per minute independently of frequent partial refreshes. Skill and
reputation bursts compare retained observations once per collection and preserve milestone events.
Existing collectors, supported API checks and stale bank/recipe behavior remain in use.

Visual changes compress a delta without first compressing and discarding a complete snapshot.
Recovery snapshots retain their existing separate refresh and three-pass recovery behavior.
Visual JSON traversal, compression and baseline copying run as resumable Lua work with a target
one-millisecond budget per game frame and an operation bound. Checkpoints run outside collector
`pcall` boundaries. This is cooperative scheduling, not a hard frame-time guarantee: a single
native call, string operation or collector can still take longer. Collection itself remains
synchronous. Cells are written only when their encoded color changes; blank channels are cleared
once. All channel headers, checksums, baseline matching and revision barriers remain enforced.

Queued jobs capture their revision key and immutable event view when queued. Newer pending work
may coalesce, but retained journal events are not discarded, and older work cannot replace a
newer priority notice. Cancellation or failure permits retry instead of leaving a false ready state.

## Transport extension and consent

The selected integer rate is saved per character as `visualUpdatesPerSecond`; absent or invalid
saved values use 1. The command does not enable collection or visual display. Rates affect only
position samples and page cycling. They do not accelerate full collection, snapshot serialization,
automatic advice, navigation research, pacing or budgets. Delayed game frames do not cause catch-up
export bursts. Recovery replacement forecasts account for the selected rate.

The rate uses checksum-covered reserved metadata: byte 31 in the 36-byte location packet and
byte 35 in the context header (zero-based). Zero retains the legacy 1 Hz encoding; valid rates
are 1 through 5. Header colors and payload geometry are unchanged. Invalid rate bytes are rejected.
Old receivers reject faster-rate packets, so the matched EXE and addon must be updated together.
The new receiver also accepts old zero-rate packets as 1 Hz.

This explicitly supersedes ADR 0034's fixed 250 ms polling for user-selected faster rates.
The receiver takes four serial samples per display interval: 250 ms at 1 Hz down to 50 ms at
5 Hz. It learns the rate only from fresh checksum-validated packets matching one known character,
including context pages when position is unavailable. It falls back after three seconds without
fresh rate evidence, and resets when capture is disabled. After four missing samples it occasionally shortens a
sample interval by ten percent so a 4 Hz display cannot remain phase-locked to 250 ms transition
gaps before its rate can be decoded. It caches only validated grid geometry
to avoid repeated full-region searches; every packet still validates its header and checksum.
Scale changes and corrupt samples fall back to discovery. No pixels or decoded positions are
persisted. Capture-disabled ticks perform no capture or game-process enumeration.

The map uses a separate lightweight marker update at the received rate. Its one-second refresh
still owns advice panels, local POI filtering and navigation presentation. The three-second
position expiry and timestamped saved fallback remain unchanged. No EXE speed setting or inbound
game channel is necessary. All existing opt-ins, player-controlled actions and provider boundaries
remain; movement and display-rate changes never request AI.

## Verification

Generated Lua data and bitmap tests cover fragment reuse, fresh positions, new journal events,
restricted-data failure, partial refreshes, milestone bursts, independent full refreshes, delta-only
compression, resumable preparation, and unchanged-cell writes. Rate tests cover all five settings,
unchanged opt-ins, independent collection/export cadence, Lua/Windows byte agreement, malformed rate
metadata, automatic polling, expiry/consent reset, generated multi-page recovery, and map updates
without state/panel reloads. Full build/test and published dependency smoke results are reported with
deployment. Actual in-game FPS improvement and authenticated research are separate live checks;
the automated tests use no screen capture, real provider credentials or paid requests.
