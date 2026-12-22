# ADR 0081: Observed instance map following and sourced Chat floor markers

## Decision

On 2026-12-06 the Product Owner reported a missing player marker and map following in
dungeons/raids, and asked why explicit Chat could not mark a dungeon quest object. Extend
the existing local map presentation and Chat annotation pipeline for instance floors.
This supersedes ADR 0065's unconditional player-marker exclusion and ADR 0078's
explanation-only use of private floor positions, within the following boundaries.

Retain the public atlas's explicit `uiMapID` alongside each private display floor ID.
When following, a supported observed UiMap identity selects that exact floor, even when
coordinates are unavailable. Manual browsing disables following as before; Show player map
restores it. A newer outdoor location overrides retained instance progression metadata,
and newer instance identity invalidates incompatible older floor observations.
Physical instance identity alone still cannot establish a floor, wing or position.

Only supported, unrestricted coordinates on the exact sourced floor frame can draw the
player. Never reinterpret outdoor, private-display-ID or other-floor coordinates. The
normal visual cache freshness, character matching and observation ordering remain in
force. The map footer reports unavailable instance-floor position instead of claiming
a saved player position is displayed. The documented `C_Map.GetPlayerMapPosition`
restriction in instances can prevent a marker; this change adds no alternative collection
method or workaround. The addon and capture consent are unchanged.

Older validated atlas generations already retain the original literal JSON assignment
in `sources.zip`. Recover missing UiMap metadata once per immutable generation from that
bounded, hash-checked snapshot. Match the exact physical instance, source page, artwork
and floor label. Execute no downloaded code and fetch nothing. Original manifests,
hashes, source builds, timestamps, current/previous generations and artwork remain intact.
Unknown, missing or ambiguous mappings do not establish player positions.

Explicit Chat may return existing structured `mapPins` with an exact private floor map ID
and sourced normalized floor coordinates. Use read-only map/instance lookups and observed
web research with matching citations; retain applicability and uncertainty. Render these
annotations alongside public boss references on their own floor. Keep character isolation,
seven-day maximum evidence lifetime, eligibility and source/category filters. A sourced
approximate area is allowed under existing Area geometry rules; prose room directions
alone do not establish coordinates, and a nearby boss is not the object's position.
Unresolved positions remain unmarked without a false success claim.

Floor annotations never become outdoor coordinates, terrain, route networks, learned
access or quest/boss completion. Reject private display IDs in manual journey networks.
Browsing, rendering, following, filtering and local metadata recovery never request AI,
acknowledge gameplay events, change plans/consent, install an addon or operate the game.
No quest-specific recommendation or location rule is introduced.

## Validation

Use fake public sources, temporary character data and synthetic visual packets to exercise
actual native floor controls, marker hit testing, manual browsing, Show player map,
high-rate movement, missing coordinates and returning outdoors. Verify legacy snapshot
recovery leaves original evidence intact without HTTP. Check floor/character/expiry/filter
isolation for Chat markers and preserve existing advice/Chat/navigation regression checks.
Build, tests and published dependency smoke are separate from an in-game smoke test and
authenticated live research; neither live check is implied by synthetic tests.

API reference: [C_Map.GetPlayerMapPosition](https://warcraft.wiki.gg/wiki/API:C_Map.GetPlayerMapPosition).
