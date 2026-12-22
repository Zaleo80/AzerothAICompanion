# ADR 0016: Observed context, retained plans and priority visual deltas

The spending-limit preference described below was retired by
[ADR 0059](0059-remove-character-spending-limit.md). Legacy values are ignored and omitted from
saved/provider preferences. The other preferences and their persistence boundaries remain.

ADR 0030 adds independent recovery/change/event grids, collector revisions and persisted event notices.
It supersedes interleaving and uniform batching for production priority work; legacy decoding remains.

The Product Owner requested items 1–5 in sequence: richer observed context, a versioned knowledge cache, a persistent next-objective plan, structured character preferences and faster changed-context delivery. They additionally moved the composer into Chat only and requested scannable Markdown. The existing portable .NET/official OAuth helper boundary and all sharing/capture consent remain unchanged.

## 1. Additional observation coverage

Inventory retains the existing detailed gear collection and adds compact entries for all carried contents, including materials and consumables. Separate capability-checked collectors observe learned player spell-book entries/ranks, the visible own-profession recipe list and reagent/output information, character-bank contents, group class/level/role composition and the current instance. The Forever bank uses public C_Bank character-tab IDs; the legacy character-bank adapter is a guarded fallback. No API opens a window, changes a filter, crafts, equips or controls gameplay.

Recipes are positive learned observations merged across filtered lists and profession windows. Linked/guild/NPC recipe lists are rejected. Bank/recipe caches live in the per-character addon state with their actual observation timestamps. Closed windows return stale data, never empty or freshly measured data. These collectors are partial: flyouts/hidden spell ranks, omitted recipes, account/reagent banks, attunements and unobserved dungeon prerequisites are not certified. Collector failures remain isolated and explicit. Money, bags, gear and major skill/group events refresh context on the next tick; ordinary quantities/timers do not generate strategic events.

## 2. Sourced reference cache

SQLite research_locations stores public map findings only after observed web research and a source URL matching a citation in the same response. It retains source/title/notes, quest/geometry metadata, the exact observed Forever flavor/version/build, research date and a seven-day expiry. Other builds and expired entries are excluded. Personal pins and character-scoped findings are not shared into this cache. It is bounded to 2048 entries and 256 returned entries. Cache failures do not turn a successful provider reply into an uncertain request.

This first cache covers researched locations, not a comprehensive factual game database. Search completion and citation provenance do not prove a Classic fact is correct for Forever. Providers receive those limitations and must research conflicts/uncertainty. Local map filtering still applies class/faction/profession/active-quest restrictions.

## 3. Persistent objective plan

Character JSON in SQLite retains objective order, phase, sourced pin/map, reason and eligible services/gathering opportunities on that map. Suitable normal objectives and completed turn-ins are selected conservatively; unknown or too-hard solo objectives are excluded. Explicitly selected appropriate group objectives become group preparation, not instructions to solo. The provider can return an ordered active planQuestIds list to retain the shared player goal across all panels. Structured Solo and difficulty constraints still apply. The planner does not invent a walkable route or source coordinates.

Quest progress reconciles the plan locally on import without inference. Completion changes Objective to TurnIn; an objective destination is never reused as a guessed turn-in. Actual removal advances to remaining work. Unavailable quest data preserves uncertainty. Local position does not affect the strategic plan. The map numbers grounded destinations; the Next steps tab shows a compact retained order. All panels receive that same immutable captured plan. Cached reference locations can supply still-valid destinations.

## 4. Character preferences

Character → Preferences stores role, Solo/Group/Observed mode, optional +2/+3 challenge tolerance and spending limit per GUID. Session duration and profession priorities were subsequently removed at the Product Owner's request; older stored values are ignored and omitted from saved preferences and provider context. These are user goals, not observations or proof of party readiness/profession ownership. Preferences are saved under the observation gate, preserving concurrent imports and replies; in-flight requests retain their captured preferences. Saving does not call a provider or change authentication, sharing, automatic advice, capture or map-layer consent.

## 5. Priority changed-context transfer

The visible strip retains its size and one-second capture. Full schema-2 snapshots and version-1 pages remain supported. Version-2 delta pages use the existing fixed 1064-byte frame: flag bit 2 indicates delta, bytes 31–34 carry the baseline transfer hash, byte 35 remains zero. Compressed delta schema 3 identifies the exact full baseline export/session/character and carries changed sections, removed section names, new events and explicit optional map/diagnostic replacements. Deltas are cumulative against an immutable full baseline, never chained against an unconfirmed delta.

Sender full, urgent and latest pending transfers are separate. Version 0.6.2 sends the first full cycle without interleaving: prioritizing unusable deltas before the receiver has its baseline delayed startup and recovery. After that cycle, changed-context pages and recovery baseline pages alternate. A baseline normally repeats for two complete cycles before replacement, recovering missed pages instead of discarding an incomplete receiver transfer. Large/aging baselines receive full priority; replacement may occur earlier when another cycle would approach the 360-second source bound. Full recovery snapshots are prepared every minute. A newly promoted baseline discards deltas for its predecessor; subsequent changes are rebuilt against the new baseline. Position-only updates do not prepare another transfer.

The receiver bounds concurrent incomplete streams to four, complete waiting deltas to four and full baselines to eight, with existing payload/decompression/age limits. It verifies every frame, full checksum, UTF-8, identity and final observation schema. A delta with a missing baseline waits for a complete matching baseline; it cannot partially import. A newer waiting delta may be applied when its baseline completes. Replay/older observations do not regress state. All accepted results use the existing importer, event journal and 60/300/120-second batching. No acknowledgement, reverse channel or new game input is introduced. Checksums are error detection, not sender authentication or policy approval.

## Presentation and verification

Character isolation correction (1 December 2026): researched locations, including their advice notes
and next-step flags, are scoped by character as well as exact client/build. The former build-only
location table is retained but never read into a character profile. Legacy saved research is restored
only when an applied, searched and cited receipt for that same character contains the exact marker;
its original research and expiry times remain unchanged. Other unowned entries are excluded from map,
planning and provider context. Goals, preferences, conversations, observations, pending events, budgets
and uncertainty retain their existing character ownership. Public item metadata and bundled reference
maps remain reusable reference facts. Character switches clear selected POI details and hover state,
restore only that character's chat draft and goal checkbox, and cannot deliver a pending UI result into
the newly selected conversation. None of these local operations requests inference or changes consent.

Product Owner clarification (2 December 2026): public travel connections and road geometry may be
shared between characters for the same verified game version/build, with their original sources and
expiry. Shared geography must not include character observations, advice, selected destinations,
itinerary stops, quest progress, recommended detours, goals, completion state, learned flight/portal
access, personal fare observations, money, hearthstone binds or cooldowns. Each character applies
their own eligibility, observed access and budget when planning over the common reference network.
The bundled public navigation reference channel remains shared; character research markers and
personal navigation plans remain isolated. Permission to share public geography does not authorize
copying a complete character navigation network, which also carries itinerary and planning fields.

The composer, saved-goal option and Send button are now exclusively inside Chat; map and other tabs recover that space. Native RichTextBox formatting supports short lists, bold, italic, headings and literal code; it does not host HTML or a browser engine. Both providers are instructed to use brief scannable Markdown and keep gameplay actions in their advisory panels.

Automated checks use fake APIs/providers, temporary SQLite and generated pixel fixtures. They cover timestamp preservation, filtered recipes, restricted APIs, build/expiry/citation cache isolation, plan phase advancement, selected group preparation, concurrent preference changes, native Markdown, missing/replayed/corrupt baselines, cross-language deltas and no coordinate-triggered inference. MoonSharp's ASCII string.byte differs from WoW byte strings; the binary regression explicitly emulates byte-preserving Lua semantics. An installed-game collector/delta latency check and authenticated research are separate from automated tests.
