# ADR 0034: Lifecycle advice and context recovery

ADR 0074 subsequently removes login as an advice trigger. UI reload and logout remain triggers;
the non-priority login marker only restores loaded lifecycle state.

## Decision

The Product Owner authorized advice updates on character login/loading, UI reload and logout,
in addition to ADR 0033's supported major gameplay events. This supersedes its lifecycle exclusion;
routine imports, movement and stale observations alone still cannot request advice. Automatic
advice remains a separate opt-in. Navigation still requires genuinely changed main next steps
after applied advice and first reuses available sourced coverage. At most five main steps remain.

The collector records `session_started` once on the first world entry after `PLAYER_LOGIN`,
including reload, when collection is enabled. Subsequent instance/loading-screen entries are
not new lifecycle triggers. Existing positive initial-login observations remain supported.
On `PLAYER_LOGOUT`, it appends a deduplicated `session_ended` marker to the last complete valid
in-world snapshot. It never recollects from cleared player APIs while unloading. Section,
telemetry and map observation timestamps remain original; export finalization time and collector
revision advance. A failed final serialization retains the previous export.

Windows imports these events through the existing deduplicated journal. Lifecycle and quest
bursts share fifteen seconds of quiet, allowing a quick reload's unload/load pair to coalesce
when its matching context arrives within that window. A later loading observation may need a
separate assessment; no hard single-request guarantee spans an arbitrarily long reload.
Existing thirty-second automatic pacing, hourly budget, consent, retry, uncertainty and
captured-event acknowledgement rules remain. A positive final unloaded snapshot can be assessed
without an active visual game window. It does not bypass complete-context, freshness, retry,
budget or uncertainty guards; a subsequent loading event restores normal visual readiness.

## Recovery correction

The live check on 2026-11-30 observed fresh location and quest event notices but incomplete
78–80 page recovery transfers. The importer correctly refused to infer from unmatched context.
The one-second receiver and one-second display cadence could miss pages around transitions;
two recovery passes did not reliably close the gaps before baseline replacement.

The opted-in receiver now polls every 250 milliseconds, serially, inside the existing small
visible-region capture boundary. Frames are transient and never stored or sent to a provider.
The addon repeats a recovery baseline three times, subject to the existing bounded source-age
limit, before replacement. The replacement forecast uses the dedicated recovery channel's
one-page-per-second cadence rather than the retired interleaved two-second estimate. Deltas
still require their exact complete baseline and priority notices still require matching events
and revisions. No timeout or missing-frame condition authorizes inference from partial data.
Occlusion, minimization, unavailable APIs or persistent corruption can still prevent reception;
SavedVariables remains the fallback. No gameplay input or inbound addon channel is added.

## Verification

Generated-frame tests reproduce equal-cadence transition loss and require every page to import
under the production polling cadence. Lua and fake-provider tests lose the same baseline page
on two passes with a replacement pending, recover it on the third pass, apply an already-received
delta and release only matching quest/level context for inference. Lifecycle tests cover reload
deduplication, quiet-window batching, restart/import deduplication and final snapshots preserving
valid money/equipment without querying unloading APIs. Existing provider, OAuth, navigation,
consent and provenance checks remain. Real game synchronization and authenticated research are
reported separately from fake-provider tests.

Deployment stages and smoke-checks the portable bundle, closes and verifies the target executable
lease, atomically replaces it and starts a fresh process. Settings, character data and opt-ins are
preserved. The updated collector loads only after the player's manual reload/login.
