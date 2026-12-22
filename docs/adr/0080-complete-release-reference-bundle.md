# ADR 0080: Complete public references in each portable release

Status: Accepted by the Product Owner, 2026-12-06.

## Decision

A player installing the latest EXE and bundled AddOn must not need an initial external-resource
fetch to obtain the supported reference features. Prepare all seven public-data components as
part of release authoring: terrain/transport, client map tables, zone POIs, world artwork,
dungeon/raid atlas, flight catalogue and fishing catch samples. Embed a validated, pinned
snapshot in the portable EXE. This supersedes ADR 0077's absence of bundled fishing data and
the assumption that development-machine downloads are sufficient release contents.

Release preparation explicitly reads the bounded public sources through the existing managed
updaters. Preserve their original source builds, hashes, retrieval/publication dates, source
snapshots, attribution and licence statements. The release target build and preparation time
are packaging metadata, not renewed reference or character evidence. An unspecified publisher
build remains unspecified. Fishing remains partial factual community samples, with no claimed
permissive licence, guaranteed rates, skill thresholds or invented coordinates.

Extract only allowlisted, integrity-checked public bundle members to a separate local release
directory. Choose the most recently collected valid generation per component between that
release snapshot and the player's explicit downloads, preferring local data on equal dates.
Keep current/previous download pointers and source evidence intact. Corrupt downloaded data
falls back to its valid previous generation or the release snapshot. Never package settings,
characters, credentials, consent, request histories or private research.

ADRs 0078/0079 remain in force: startup performs one cheap revision-only check, never automatic
content collection or inference. Explicit Fetch remains useful for changes after the release.
Unknown revisions remain unknown. Software, helpers, codecs and addons have no self-update.
No change to observation, opt-in, request, player-control or addon installation boundaries.

## Release validation

Run Prepare-PublicReferenceBundle.ps1 explicitly with the supported observed release client
key. It starts from the previous bundle, or an explicitly supplied public-generation directory
when bootstrapping. It rechecks current public source
content once without retries, fetches changed generations and validates the complete snapshot.
When a publisher removes a source (HTTP 404 or 410), release preparation reports the
unavailable asset and keeps its previously validated snapshot. A changed terrain generation
can retain the entire prior zone catalogue only when it covers all requested maps and
source URLs. This preserves the original zone build, timestamps and hashes. The refreshed
transport points and tables retain separate evidence. Missing required data or invalid
content still prevents publication.
Normal builds and publishing verify the pinned archive offline; they fail for missing or damaged
bundles or snapshots prepared for a different application version. Prepare-BundledAssets.ps1
verifies this release input alongside pinned helper assets.

Automated tests use the bundled snapshot and generated/fake updates without network traffic.
The published dependency smoke check loads an empty temporary data directory, requires all
seven public components and renders bundled maps. Public source preparation is reported
separately from tests; it is not authenticated AI research or an in-game smoke test.
