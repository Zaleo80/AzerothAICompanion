# ADR 0019: General item names, native hover details and Forever links

Accepted 2026-11-30. The Product Owner requested a general solution for all referenced items, including materials, crafted items and equipment, rather than substitutions for a few example IDs.

## Decision

Create a reusable local item catalog from supported imported equipment, carried items, bank links, recipe item metadata and dated public references. Preserve full observed instance names/tooltips, including random suffixes and enchants. Do not infer that a recipe name is its output item's name. There is no hardcoded item-name list. Unknown item/reagent IDs render as unidentified materials until resolved.

The existing Windows worker can preload metadata for items mentioned in current advice/conversation, including the outputs and reagents of mentioned learned recipes. It uses Wowhead's public tooltip metadata endpoint with Forever dataset `dataEnv=16` and English locale. The mapping is established by Wowhead's own widget script, which maps CLASSICPLUS=16 to the Forever path. Sources: https://www.wowhead.com/forever/tooltips and https://wow.zamimg.com/widgets/power.js, inspected 30 November 2026.

This is a public-reference HTTP lookup separate from provider inference, authenticated search and game observation. Requests contain only item IDs and dataset/locale parameters, without account data, coordinates, credentials or player context. Responses are size-bounded, parsed as data, and cached in embedded SQLite for seven days under the exact observed client version/build. The endpoint does not report the game's exact build; the reference is not proof of instance stats or ownership. Current observed instance details override base-item references. Failures, undiscovered/unknown items, redirects, challenges and rate limits remain unavailable with a bounded retry delay; there is no Retail/Classic fallback or access-control bypass.

Only normal app lifetime owns this worker; closing the window cancels lookups. Hover itself performs no HTTP, AI or game access. Native Rich Edit names are highlighted and linked, with native owner-drawn hover cards. A click opens a constructed HTTPS Wowhead Forever item URL in the user's browser. No website JavaScript, HTML rendering engine or web embedding is introduced. HTML fragments received as metadata are converted to bounded plain text before native drawing; scripts/styles are discarded.

Provider instructions require names instead of raw reagent numbers and use sourced Forever item links when available. The existing researched-reference cache can retain named links only after observed research and matching citation provenance. Reference-only updates use the engine's existing state gate and do not change strategic versions, import/export/assessment timestamps, pending events or in-flight baselines.

## Validation

The subsequent quest/name presentation request uses the same native interaction surface for `[Item Name]` and `[Quest Name]`. Quest titles come from the imported log, retained objective plan or an explicit named Forever quest link. A citation-backed quest page is preferred when mapped to the observed quest ID; otherwise a Wowhead Forever quest URL is constructed from that ID. Hover uses the local observed objectives and turn-in status. Formatting is idempotent and preserves code, counts and persisted reply text. This adds no network lookup, gameplay action or provider request.

Tests use generated item IDs, fake HTTP responses, temporary databases and fake browser handlers. They cover arbitrary IDs, named/plural item mentions, full instance variants, unavailable details, source/build/expiry isolation, response limits/backoff, native hit testing, click destinations, hover rendering and state preservation. Public endpoint checks and authenticated provider/in-game checks are reported separately.
