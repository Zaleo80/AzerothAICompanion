# Journey, fishing references and component updates

This implements the Product Owner's follow-up to the
[application audit](application-audit-2026-12-05.md), including the clarified startup revision
policy. Decisions are recorded in ADRs [0076](adr/0076-structured-journey-and-local-review.md),
[0077](adr/0077-updatable-public-fishing-catch-reference.md) and
[0079](adr/0079-cheap-startup-revisions-and-manual-fetch.md). Concurrent
[ADR 0078](adr/0078-read-only-game-data-tools.md) work in the shared checkout is preserved
and included in the combined validation/package; it is a separate requested change.

## Implemented behavior

One structured progression itinerary binds stable actions, displayed next steps, quest-phase
confirmation criteria, physical destination keys, conditions and dependency order. Advice text
and checklist fields must agree with it. Native and sourced-graph routing use those bindings;
old numbered/name matching remains a conservative compatibility projection for older saves.
Harmless rewording preserves the same journey's manual confirmations, while changed intent
cannot reuse an old graph merely because its prose is identical. Observed progress, manual
confirmation, conditional future work and independent Chat remain separate.

Optional profession activities can appear briefly beside useful steps when supported by the
character's observed skills, goals and journey. Fishing receives the same consideration as
other professions. It has no standing priority, compulsory detour or dedicated advice section.
Suggestions during a safe wait ashore remain conditional and stop when boarding is needed.
Reference records cannot establish a visible pool or a guaranteed catch.

The Salty Bobber's public Forever JSON is an independently fetched fishing catalogue. A live
source read on 5 December parsed publisher date 3 December 2026, 751 catches, 35 named spots,
15 zones and 24 item identities. These are partial community samples, including non-fish loot;
the publisher supplies no exact build, coordinates, pool classifications or explicit reuse
licence. Keep original JSON, hashes, dates and attribution in each local generation. Unknown
map identities stay unplaced. Map → Fishing catch references searches fish/maps/spots and
opens known maps locally. No screenshots' generic loot or skill guarantees were imported.

Character → Player memory shows original wording, scope, source, supersession and expiry.
Local corrections/retirement require a readable effective-context preview and explicit Save,
with a stale-review guard. They do not edit application settings, observations, completion or
the active plan, and do not request AI. Compact map status provides existing manual actions
for recovery and incomplete guidance without adding diagnostic prose to gameplay advice.

## Startup checks, collection and flicker

Every public resource now receives one lightweight revision check per executable launch after
supported client information is available. Startup and manual Check read revision metadata
only: a small GitHub branch-reference record or HTTP HEAD publisher headers. They never fetch
the source tables, catch logs, artwork, atlas, zone/flight details or archives. Duplicate
headers are reused within the pass. There is no retry or character-switch/movement loop.

An actionable revision change or an uncollected fishing catalogue opens Updates & compatibility.
Ignore until next launch, or closing the window, dismisses that process's notice. A later
launch can offer the ignored update again. Fetch remains explicit and uses the existing
bounded, coherent atomic generation and previous/bundled fallback rules. Unknown or absent
publisher revisions remain unverified; they do not prove that the local content is current.
Publisher index headers can indicate publisher changes without proving every asset changed.
Software, helpers, codecs and addons remain release-managed.

The reported flicker was reproducible: a 500 ms UI refresh first assigned a one-line status,
then appended its timestamp/detail. The first three checked rows repeatedly collapsed and
expanded, repainting the table and moving the scroll area. Eight requested idle refreshes
plus timer ticks generated 108 unnecessary text changes in the failing regression. The fix
composes full text once, skips unchanged properties, reads receipts once per refresh, buffers
the table/scroll surface and wraps only when column widths change. The regression now has
zero idle text/size changes and stable row bounds and scroll position. Later component
Check/Fetch buttons are tested independently; receipt display never repeats their network work.

## Evidence and delivery

Journey replay covers preparation, observed objective completion, conditional return,
independent Chat, local goal correction, logout/login and SQLite restart. Additional tests
cover source expiry, disabled routing, changed bindings, character isolation, memory buttons,
inline profession rendering, atomic fishing generations, failed updates, metadata-only
checks, unavailable publishers and once-per-launch notification/dismissal. Fake HEAD
responses throw if their bodies are consumed. Automated tests use fake providers/HTTP and
temporary data; they do not use real credentials, capture the game or send paid AI requests.

The final 0.7.40 Release build passed with zero warnings/errors and all 1,030 combined tests
passed. Source inputs remained unchanged throughout that build and suite. The final published
dependency smoke check passed, including read-only data tools, memory/fishing UI, map rendering,
SQLite and bundled runtimes, without capture or a provider request.
Build/test, dependency smoke, source-package and deployment receipts are under
`.artifacts/journey-validation`, with Release test results in
`tests/AzerothAICompanion.Tests/TestResults/journey-revisions-final.trx`. The deployed executable
must match the staged SHA-256, with a retained rollback copy and preserved model/opt-in values.

Pinned official helper and reference assets were prepared and integrity-checked. A live public
metadata probe reached all seven resources without collecting their reference content. A live
fishing JSON parse is separate from the fake-HTTP tests. Initial native UI inspection confirmed
the deployed app version; Computer Use was stopped with Escape, and no further UI input was
sent. In-game collection, authenticated live research and a clean-Windows check were not
performed as part of this task. Rendering/dependency smoke does not substitute for those checks.

## What improves goal achievement next

Use representative real journeys to measure useful destination coverage, contradictions among
advice/checklists/maps, premature reminders, avoidable detours and research attempts per useful
plan. The deterministic contract is stronger; real gameplay and model-quality evidence remains
the next acceptance priority. Keep profession opportunities selective and evaluate their value
against the player's actual goals rather than measuring how often fishing appears.

Prefer publisher revision manifests or stable dataset version endpoints where available.
Headers from an index are a limited fallback; richer public catalogues need declared builds,
coordinates and sampling/provenance before they can support more precise guidance. Additional
records alone do not establish better advice.

The reproducible synthetic history probe measured approximately 100 ms and 26 MB allocated
per save/load pair at 20,000 retained events on this machine, with a 3.2 MB serialized character.
Help → Performance measurements now exposes bounded aggregate persistence, refresh, solve and
provider-input timings without retaining player text. Profile representative retained characters
before separating append-only evidence from current projections; preserve all pending events,
deduplication and original proof. Do not trade correctness for more frequent inference or
discard history merely to shrink storage.
