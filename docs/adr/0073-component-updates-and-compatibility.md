# ADR 0073: Component updates and compatibility under About

Status: Accepted by the Product Owner, 2026-12-05.

## Decision

The Product Owner requested a form under About showing the game's build, the build
compatibility and sources of external components, update availability, and a per-component
update/fetch action for public knowledge. Add **Help → About → Updates & compatibility**.
Close About when opening the modeless window so the map remains usable during checks.

Maintenance correction in 0.7.38: compose each availability cell's complete text before
assignment and skip unchanged UI properties. The former short-text/append sequence collapsed
and expanded checked rows on every 500 ms refresh, causing flicker and scroll jumps. Buffer
the table/scroll surface, wrap only when column widths change, and read check receipts once
per local refresh. Idle refresh cannot change text, row bounds, scroll position or receipts.
The form now explains that only the original three groups check once at startup and the
other component buttons remain explicit actions; this repair does not broaden network polling.
The subsequent clarification in ADR 0079 replaces that startup split with cheap revision
checks for every public component, manual content collection and dismissible update notices.

Show the selected character's imported game flavor/version/build and observed collector
version. Read existing context only; opening or refreshing this window performs no game
query, capture, import, provider request or network check. Missing game information disables
public check/fetch actions until supported context becomes available.

Expose independently checkable source groups: terrain and transport (Shortest Path Forever),
map coordinates/client tables (Wago UiMap, UiMapAssignment, TaxiPathNode and AreaTrigger),
and zone POIs (the configured Undying zone pages). Check each group using the existing
bounded conditional-download client, comparing immutable revisions or content hashes.
Show unknown/unavailable status honestly. A successful check that detects a change exposes
**Fetch update** for that row. When no comparable downloaded baseline exists, distinguish
available public data from a proven newer revision. Checks never activate a generation.

Fetching uses ADR 0070's complete terrain/transport/POI generation and validation before
atomic activation. Related files update together even when initiated from one row; no
partial public dataset may replace the active set. Share the existing Map action/startup
busy gate, timeout and shutdown cancellation. Closing the Updates window cancels its own
pending work. Failures retain working references and appear in local status without an
automatic retry loop. Existing once-per-launch behavior is unchanged.

Persist bounded availability receipts separately, keyed to component, observed client and
the installed component's revision/hash. Invalidate displayed availability when either the
client or installed data changes. Preserve original source versions, retrieval dates and
character observation timestamps on unchanged checks. An availability receipt is neither
research nor character unlock evidence. Failure to save status cannot invalidate map data.

Show the actual active terrain source build separately from Wago table target builds and
zone-page applicability. Undying pages do not declare a game build; do not claim exact-build
verification merely because they were fetched for that client. Retain the nonblocking
public-map compatibility policy of ADR 0068 and the separate private-evidence rules.

List bundled world artwork, instance atlas, flight seed catalogue, official Codex app-server
and code-mode-host, private LibDeflate, .NET and SQLite with their sources and versions.
Identify components without a game-build dependency. These are application-release components;
their upstream availability is not checked and their action is disabled. This does not add
arbitrary downloads, execute upstream content, update the helper/addon/application, change
opt-ins or broaden the public-source allowlist. Source links open only on player activation.

## Validation

Fake HTTP covers per-group request scope, content/revision changes, persistent availability,
client/generation invalidation, failed checks and unchanged character evidence. Existing
managed-import integration verifies detection without activation and an explicit component
fetch publishing a complete generation. STA regressions exercise About's actual button,
Check-to-Fetch transitions, shared busy disabling, missing game context and close cancellation.
The published dependency smoke includes the native Updates form and generated preview.
Full Release tests, public-source checks, in-game smoke and authenticated research are
reported separately. Deployment retains staging and the executable lease.
