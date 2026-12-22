# ADR 0075: Download artwork, instance maps and flight references

Status: Accepted by the Product Owner, 2026-12-05.

## Decision

The Product Owner requested updating world artwork, dungeon maps and the flight catalogue
from the component form without an EXE release. Supersede ADR 0073's release-only data
restriction for these three components. Codex, the addon, codecs and other software remain
release-managed. No application/helper/addon self-update is introduced.

Add Check/Fetch actions using the existing shared public-update busy gate, explicit manual
workflow, conditional download cache, timeout and cancellation. Do not expand automatic
startup checks to these additional sources. Merely opening the form is local. No AI,
game query, capture, input, opt-in change, event acknowledgement or retry loop is added.

World artwork uses the existing Undying zone/image sources and the attributed Efficient
Games replacement source. Discover published zone identities as bounded data, retain known
map IDs and POIs separately, and require the established 1002×668 world frame. Read the
replacement publisher's escaped image metadata as literal text, never executable code.

Instance maps use Forever Map's attributed atlas JSON assignment and image composites.
Parse only `window.ATLAS_INSTANCES = <JSON>;`, rejecting executable expressions/trailing
statements. Ignore non-dungeon/raid entries. Verify game-map identities/types against Wago
Map.csv for the imported game client. Use published floor crops and boss coordinates;
preserve the atlas's original Forever build, Blizzard/Exehn credit, floor labels and
unplaced encounter identities. These are private floor diagrams, never player coordinates,
native terrain or evidence that a boss is present/completed. Reuse matching stable floor
identities and deterministic source-based IDs for newly published floors.

Flight facts use Forever Quest Log's index/detail records, declared build and source/license
page plus Forever Map's named flight-master coordinates. Validate a complete bounded set,
same source build, factions, connections/fares and unambiguous coordinate matches. Preserve
class requirements from established public transport endpoints. Bare unnamed client-table
taxi records without an established service endpoint do not become public flight masters,
preserving the existing tower exclusion review. Public facts never establish character
learning or current discounted fares, change native flight topology or trigger research.
Old source builds still require exact-client fact verification in provider context.

Bundle pinned SkiaSharp/Windows native raster decoding with licenses in the self-contained
EXE. It is an image codec, not a browser/runtime/helper process. Bound source bytes, pixel
counts, dimensions, floor rectangles and output size. Decode static WebP/PNG/JPEG only and
normalize to validated JPEGs in background work. Never use downloaded scripts or require
Python, Node, browser codecs or separately installed image tools.

Stage independent complete generations for artwork, atlas and flight references beneath
the portable Data directory. Retain original source bodies in a non-executed source ZIP,
attribution/license information, URLs, source/target builds, retrieval timestamps and hashes.
Validate metadata, image hashes/decoding and corresponding source entries before atomic
pointer activation. Keep current/previous generations; corrupted current data falls back
to previous, then embedded starting data. Bound metadata, source counts, downloads, images,
archive inflation and retained download-cache bytes. Cancelled staging is safely reclaimed.
Data/source readers capture immutable snapshots; existing map bitmaps remain usable.

Availability receipts remain separate from reference/observation evidence. Unchanged content
keeps the existing generation and dates. Update live catalogues, menus, floor selectors,
markers and provider reference facts locally after activation and load valid caches on
restart. Do not relabel publisher data with the observed game build: show unspecified
world artwork applicability and the atlas/flight publisher's declared older build honestly.

## Validation

Generated raster/fake HTTP tests cover each category's Check/Fetch path, fixed world frames,
escaped publisher metadata, non-instance atlas entries, floor crops/boss facts, unknown
taxi-service exclusion, source builds, unchanged checks, current/previous corruption fallback,
restart loading, failures and unchanged character evidence. Native WebP decoding is part of
the published dependency smoke. Separate live public-source checks validate actual publisher
formats in temporary data. Full Release tests remain fake-provider/offline; no authenticated
research or in-game smoke is implied. Preserve the executable lease and staged deployment.
