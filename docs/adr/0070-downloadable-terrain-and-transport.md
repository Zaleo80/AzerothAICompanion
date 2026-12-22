# ADR 0070: Download terrain and transport through the public-map update action

Status: Accepted by the Product Owner, 2026-12-05.

## Decision

Extend the existing action to **Map → Update maps and POIs from public sources…**. The
Product Owner explicitly requested terrain and transport updates without a new EXE.
This supersedes ADR 0069's display-only scope, while preserving ADR 0068's nonblocking
version policy. Bundled data remains the offline bootstrap and recovery fallback.

Resolve the current public Shortest Path Forever commit once, then download its immutable
source archive. Read generated literal transport tables and packed terrain format 4 /
indexed graph 1 using bounded managed parsers. Never run downloaded Lua, Python, shell
or generator code. The portable product keeps its existing runtime/dependency boundary.
Retrieve current Wago UiMap/UiMapAssignment records and existing public zone POIs through
the same explicit action. Neither downloads nor local solving request AI or game access.

Reconstruct the native collision tiles and directed graph with the same semantics as
the pinned build-time importer: retain dry surfaces, heights and directed floor links;
exclude drop shortcuts and old road preferences. Import directed flight and passenger
connections, their published boarding positions, factions and class restrictions. Keep
unknown flight fares unknown, require observed learned flights, revalidate eligible fixed
portal pairs near their opposite thresholds, and retain the existing sourced retired-service
exclusion. Unknown transport condition fields cannot become unconditional access.
Cruise/boarding allowances remain estimates; do not import historical Classic timetables.

Stage a complete generation under the portable Data directory. Retain the immutable
source archive, GPL license/notices, exact source revision/build, URLs, download timestamps
and SHA-256 receipts, including current map CSVs. Validate every converted tile, endpoint,
directed connection and POI plus cross-file integrity before atomically replacing one
generation pointer. Failure or cancellation leaves the prior pointer/data usable. Startup
validates the current generation, tries the previous generation on corruption, then uses
the bundled fallback. Reclaim obsolete generations only within the owned cache directories,
preserving current/previous and any reader still holding an older file open.

Use the downloaded data in both the native solver and public marker/destination lookup.
A local search captures one immutable dataset; activation cannot replace terrain beneath
an in-flight search. Include the dataset revision in local search keys so new calculations
use the new references. Preserve previous-route, completion, privacy and observation rules;
updates never grant unlocks, acknowledge events or manufacture fresh gameplay evidence.
New artwork and unsupported future source schemas may still require an app update.

## Transport marker correction

The Product Owner reported two boat symbols at one departure. A route's dry boarding
approach and a public dock marker may have different sourced coordinates. Carry the
explicit endpoint POI identity into its map caption; when that POI is visible, anchor
the caption/highlight to it and omit the extra route icon. Keep the actual walking path
and boarding geometry intact. Do not merge unrelated nearby stops by distance/name.
Filtered/absent POIs can still have a route-owned symbol and caption.

## Validation

Fake HTTP with the pinned public archive verifies every converted collision/graph tile
against the existing bundle byte-for-byte, complete-cache reuse, faction restrictions,
failed-update retention and corruption fallback. Modified literal fixtures verify that
new directed connections and class restrictions are imported without compiled entries.
Separate UI regressions cover identity-based icon reuse and click selection. Real public
downloads are a development source-format check, separate from in-game and authenticated
research checks. Preserve the staged publish, dependency smoke and executable lease.
