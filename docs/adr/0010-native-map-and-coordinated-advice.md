# ADR 0010: Native maps and a shared categorized assessment

Provider update, 2026-12-04: [ADR 0061](0061-chatgpt-subscription-only.md) supersedes
the optional API-provider portions of this decision. ChatGPT subscription sign-in is the only connection.

The Product Owner lifted the earlier map deferral and requested a WoW-style second-screen map with relevant POIs, exported position and facing, separate Quests/Professions/Gear panels, brief general chat and one coherent plan across travel, leveling, professions, dungeons, class requirements, finances and upcoming events.

Use WinForms drawing and embedded JPEG/JSON assets, without a browser engine or runtime downloads. The public Undying reference catalog provides 48 Forever maps and 784 landmark/flight/dungeon reference POIs. Asset preparation is a development step; original game artwork belongs to Blizzard. Preserve source metadata and approximate-area notices. The catalog is not a live resource database. Unknown map artwork displays an explicit fallback, not another zone's art.

Supported C_Map, C_AreaPoiInfo, C_QuestLog and C_TaxiMap APIs export isolated local map observations. SQLite persists those separately from strategic sections. Position/facing require valid normalized coordinates and the exact matching UI map ID. Facing uses radians counterclockwise from north. Export/import freshness stays visible. Map interactions and map/telemetry-only updates never trigger inference.

One immutable provider assessment returns concise general text, three advice sections, citations, optional researched map pins and optional diagnostic/macro suggestions. Empty panel strings preserve existing advice; explicit replacements convey invalidation/uncertainty. Advice and pins survive restarts. Provider grounding is separate from map rendering; pins require an observed search and matching citation URL. General/categorized text interprets findings instead of routine link dumps; source links remain available through an explicit Sources action. API-key providers keep their existing grounded transports; their categorized JSON is requested in instructions and validated without assuming model-specific structured-output/tool combinations.

Require observed professions for corresponding layers. Gathering nodes also require known eligibility and trivial-skill thresholds: hide below required rank or unknown metadata, orange while gains are possible, yellow at the node threshold or the player's training cap. Apply sourced faction/class/level restrictions; hide unscoped reference flights until faction is known. Profession areas may be shown as clearly labelled area references, never exact spawn claims. All plans share priorities, route, timing and one affordable budget; useful exceptions need reasons.

Validation covers all embedded image hashes/dimensions, projection/inverse/zoom/pan, cardinal facing, invalid/cross-map data, offline rendering, pin persistence, relevance/skill boundaries and local-only map imports. Fake-provider contracts and separately authorized live subscription checks are distinct. Fresh actual in-game coordinates/facing and POI loading remain separate smoke checks.
