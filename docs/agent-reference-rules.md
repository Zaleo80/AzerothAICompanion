# Additional project instructions for ADRs 0067 through 0079

Later decisions in the root AGENTS.md take precedence where they explicitly supersede these rules.

The Product Owner subsequently authorized ADR 0079: cheaply check the revision of every
supported public-data component once per executable launch. The original three components
were not an exhaustive list. Read bounded revision metadata only; never collect reference
content automatically. Open Updates & compatibility only for actionable availability or
revision changes, and let the player explicitly fetch or ignore until the next launch.
Unknown publisher revisions remain unknown. Preserve cached content, original evidence,
consent and one-attempt/no-retry boundaries. This supersedes ADR 0071's automatic content
fetch and ADRs 0075/0077's exclusion of newer public components from startup checks. Software,
helpers, codecs and addons remain application-release components without self-update.

The Product Owner subsequently authorized ADR 0078: existing authorized AI requests may use
bounded read-only local game-data tools for imported reference assets and selected-character
observations, including POIs, fishing samples and dungeon/raid bosses. Preserve original source
builds, hashes, timestamps, expiry, eligibility and character isolation in one immutable view per
request. Replace broad automatic reference payloads with a compact index and on-demand lookup.
Only allowlisted data functions may answer client tool calls; no arbitrary files/SQL/HTTP,
updates, capture, game interaction, new inference trigger or consent change. Map output remains
the existing validated structured marker/journey pipeline. Private instance floor metadata can
be queried without becoming outdoor coordinates, terrain or completion evidence.

The Product Owner subsequently authorized ADR 0075: world map artwork, dungeon/raid maps
and the public flight catalogue can be checked and fetched from Updates & compatibility
without an EXE release. Use bounded public source reads, a bundled raster decoder, validated
atomic local generations with previous/bundled fallbacks, and original source-build labels.
Read published atlas JavaScript only as a literal JSON assignment, never execute it. Retain
public source snapshots, attribution/licences, stable floor identities, faction/class limits,
and the distinction between public flight facts, learned unlocks and current game fares.
Opening the form or fetching these components never requests AI, changes opt-ins, updates
software/addons, or broadens automatic startup polling. This supersedes ADR 0073's
application-release-only restriction for these three data components only.

The Product Owner subsequently authorized ADR 0074: login restores the last SavedVariables
context and must not itself trigger AI advice or navigation research. Retain a non-priority
loaded lifecycle marker so an active character cannot be mistaken for a final logout snapshot.
Group roster changes and dungeon completion also do not trigger advice or navigation research;
retain their observations without promoting location to dungeon-completion evidence. Dungeon
quest changes use the ordinary quest triggers. UI reload, logout, other major gameplay events
and explicit manual actions retain their existing triggers, deduplication, context readiness,
consent and pacing boundaries.

The Product Owner subsequently authorized ADR 0073: add an Updates & compatibility window
under About with the observed game build, external component versions/source builds, source
links, compatibility and update availability. Give each supported public-data component a
separate check/fetch action using the bounded public updater and coherent atomic generation.
Keep availability-check timestamps separate from reference and character evidence. Bundled
software/artwork remain application-release components; this adds no executable/helper/addon
self-update, AI request, game interaction, automatic retry or consent change.

The Product Owner subsequently authorized ADR 0072: retain confirmed character flight-point
unlocks across compatible WoW:Forever patch/build changes within the same major/minor version.
Apply this in both the addon SavedVariables cache and Windows persistence, migrating existing
proof without renewing its original observation timestamp or source client/build. Preserve
character isolation; passive/unknown discovery flags do not become learned access. Fares remain
exact-build observations and are discarded across build changes. Major/minor, unsupported-flavor
or invalid client changes do not reuse unlocks. This creates no new AI trigger or consent change.

The Product Owner subsequently authorized ADR 0071: check the public resources managed by
the map updater automatically once per application launch, in the background after a
supported character's client information is available. Compare public source revisions and
content hashes, use bounded conditional downloads, and activate a validated generation only
when its source data changed. Keep cached maps/routing usable during checks and on failure;
show nonmodal status and retain the manual update action. Never turn polling, character
switching or a failed check into automatic retry loops. This authorizes public reference
downloads only, without AI requests, game/addon changes, executable/helper updates or changes
to capture/import/advice opt-ins. Unchanged checks do not renew reference/observation evidence.

The Product Owner subsequently authorized ADR 0070: extend the same explicit public-map
update action to terrain and directed transport connections, independently of EXE releases.
Read bounded, immutable public source as data using managed code; never execute downloaded
Lua/scripts or require external runtimes. Validate a coherent terrain/transport/POI generation
before atomic activation, retain the previous generation on failure, and keep one immutable
dataset per local search. Preserve source build/provenance, GPL licences/corresponding source,
faction/class/learned-access requirements and all existing consent/inference/event boundaries.
This supersedes ADR 0069's display-only update scope. Route captions reuse identified transport
POIs instead of drawing duplicate icons at their separate walking-approach coordinates.

The Product Owner subsequently authorized ADRs 0068 and 0069: client build/patch changes
must not disable public POIs, map transforms or native routing. Major/minor mismatches
show an informational map notice without blocking use. Preserve original source versions,
integrity, character eligibility and private research/observation boundaries. Add an explicit
Map menu action to download bounded, validated public transport-marker coordinates and
zone POIs into a reusable atomic local cache, retaining the previous data on failure and
the bundled offline starting catalogue. No AI, addon change or game interaction is involved.
POI downloads do not replace terrain, transport topology or character unlock evidence.

The Product Owner subsequently authorized ADR 0067: use the exact last logout or UI reload SavedVariables
as the fixed visual-context baseline. Send only changed sections/maps and events newer than that
file; do not periodically transmit its full context or historical journal again. Repeat cumulative
updates for missed frames. The saved file is a structural anchor, never renewed observation evidence;
fresh packet/source limits, identity/session/hash/revision checks and original timestamps remain.
Require a matching saved export before the new collector's context stream can start. Use pinned
private LibDeflate zlib level 1 with the existing cooperative time budget, bounded .NET decompression,
and preserve all capture/import/advice opt-ins. No inbound acknowledgements or forced reloads/writes.
