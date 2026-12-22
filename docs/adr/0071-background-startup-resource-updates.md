# ADR 0071: Background public-resource checks on application startup

Status: Accepted by the Product Owner, 2026-12-05.

## Decision

The Product Owner requested automatic startup updates when POIs, networking or other
external resource data changes. Extend ADR 0070's existing public-map updater with one
background check per process launch. Start after the map shell is shown and the selected
character has readable supported client/version/build information. If that context is
initially absent, wait locally for it; character changes, UI polling and failures never
create a second automatic attempt. Keep the explicit Map menu action for manual retry.

This covers the updater's public terrain, transport/flight endpoint topology, POIs, map
names and coordinate frames. It does not update application/helper/addon executables,
execute downloaded content or alter private research, observations, plans, event acknowledgements,
sign-in, capture, import or automatic-advice settings. Downloads never request AI.

Open the shell with its validated cached/bundled references. Compare the public SPF
commit, Wago table contents and known public zone-page contents with the active generation's
source receipts. Ignore build-query differences when the actual source bytes are identical.
If all content matches, retain the exact dataset and its original source timestamps.
Check status is distinct from updated/reference/observation timestamps. Missing validated
data or changed source content invokes the same complete, atomic generation update.

Use a dedicated unauthenticated public-download handler restricted to the updater's
known HTTPS endpoints. Persist bounded bodies with verified content hashes, ETag and
Last-Modified validators. Use conditional GETs, reuse validated 304 bodies and immutable
commit archives, and share responses within one check/update so unchanged resources are
not fetched twice. Do not treat cached bodies as successful current availability checks
after a network error. Retain at most 160 download index entries and two immutable archives,
pruning unreferenced cache objects without touching the active/previous map generations.

Keep the update action disabled during either manual or automatic work. An automatic
success/failure is nonmodal and visible in the Map menu; manual checks retain an explicit
result/error dialog. Shutdown cancels pending work. Existing atomic activation, previous
generation fallback, immutable per-search context, eligibility and nonblocking build
rules remain unchanged. Unsupported source formats keep the prior working data.

## Validation

Fake HTTP covers conditional 304 reuse, immutable archive reuse, content hash corruption,
offline failures, unchanged resources without archive downloads, patch-identical tables,
and a changed table under an unchanged SPF revision activating a new generation. Lifecycle
tests cover waiting for context, one attempt across concurrent calls/character switches,
a responsive shown map during a pending check, and nonmodal offline failure with retained
POIs. Tests do not contact providers or capture the game. Production public-source startup
and published dependency smoke checks are reported separately from in-game/authenticated research.
