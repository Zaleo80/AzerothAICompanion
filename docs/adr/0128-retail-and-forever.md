# 0128. Use one character selector for Retail and Forever

Accepted scope on 2026-12-22 following the Product Owner's implementation request.
The two supported products are live WoW:Forever and live World of Warcraft Retail.
Classic, PTR and beta are outside this scope. This extends the original single-game
brief. Existing collection, consent, request pacing and game input boundaries remain.

## Connection and identity

Keep one active game directory and account export. Remember the last configured pair
for each product. Explicit character selection can restore a matching connection.
Automatic detection uses the existing capture boundary once per second. Inspect
only visible, non-minimized WoW windows and executable paths. Prefer the foreground
game and retain the current connection on ambiguity. Switch only to a supported
installation with the collector present. Respect configured folders and account
files. Keep automatic choices in memory and clear prior visual state on a switch.
A window does not establish a character identity or generate a gameplay event.
The first setup and add-character flow remain the way to enroll characters. Install
the collector separately, with confirmation, in each game. Check the product marker
and emit the correct embedded TOC for the target. Retail requires the live folder,
product wow, Mainline project, version 12.1.7 and interface 120107. Record the observed
build separately. Review future interface changes against the APIs before enabling them.

Keep existing Forever keys. The Retail collector prefixes the raw GUID with
`Retail:` before it looks up its SavedVariables entry, hashes a visual frame or
emits a batch. Keep the unmodified GUID as character evidence. Validate the product,
GUID and client when reconstructing a Retail observation. Bind visual baselines to the
active connection. Existing SQLite records remain addressable without a migration.
A local comparison can show both profiles. No transfer of goals, inventory, bank
access, flight unlocks, chat, quest credit or map progress follows from a matching
GUID, realm, name or numerical game ID. Cross-game comparisons do not infer shared
account ownership. No simultaneous multi-window receiver is provided.

## References and evidence

Select references, map hierarchy, lookup records, prompts and Wowhead namespaces
from the character product. The anonymous public-data channel is independent of
ChatGPT sign-in. A reference refresh cannot create an advice request. Keep the
observed client key separate from the source build and edition.

- The offline Retail archive includes 11 Wago Tools tables for 12.1.7.71586 and
  Mapzeroth Modern at ac3786e076f24b30cb0216fbc79935124c3a2fc2. See
  [sources](../retail-data-sources.md) and [notices](../../THIRD-PARTY-NOTICES.md).
  The preparation script keeps original inputs, hashes, dates and license text.
  Parse selected literal fields only. Never run downloaded code.
- Validate archives before activation and retain the prior generation. Check the
  observed DB2 build, upstream commit and catch feed metadata once at startup for
  Retail. Fetch detected changes through the skippable update flow. Retain the
  manual diagnostics and fetch actions. Unknown revisions stay unknown.
- The atlas covers map names, a hierarchy, public points, taxi references, transport
  endpoints and encounter locations. Only join journal positions with an unambiguous
  matching game map and instance type. Use a private display ID for each floor.
  A public endpoint, visibility condition or base fare cannot establish access,
  completion or the amount charged to the current player.
- Keep optional artwork separate from the database. Only request a map with a
  unique area association and an unphased art reference. Validate the returned
  original JPEG and preserve its digest. For a 1000–1024 pixel wide community frame
  within three pixels of the 3:2 aspect ratio, resample the entire image to 1002 by 668 without
    cropping. Also accept the specific 1022 × 668 community JPEG frame, preserving
    both edges. For missing overview images, display cached zone images in their
    unambiguous Retail hierarchy rectangles. These rectangles select maps and
    do not establish terrain or zone borders. Keep unplaced continent and zone
    links separate from geographic hit testing. The explicit bulk operation groups identical URLs and fetches each
  missing source at most once. Keep the image cache local to the installation
  and use a labeled schematic where artwork is unavailable. A single-floor
  instance needs a unique area, a full frame and one unphased art reference.
  Never infer floor suffixes for a multi-floor instance. The image
  publisher's exact build is unknown. A community image needs in-game alignment
  verification before it can establish positional accuracy.
- Local place search includes static area landmarks with full-frame coordinates.
  Require a matching area or a nearby corroborating endpoint with the same place
  name on a single zone. Keep conditional event locations out of this index.
  Public dock references do not imply a usable transport or a learned flight.
- Retail lacks a verified walkable terrain dataset. Leave native walking routes
  unavailable and retain sourced destinations and conditional travel guidance.
  Do not substitute Forever geometry or fishing statistics. The observed Retail
  catch feed was empty. Reject empty generations and offer manual collection.

## Verification and release

Run scripts/Build.ps1 with the .NET 10 SDK. Tests exercise matching raw GUIDs,
two SQLite profiles, Lua login, temporary installation folders, mixed-client
rejection, switching map views, learned flights, real archived data and simulated
revision checks. The published dependency smoke check also requires the Retail atlas.

Before external distribution, review third-party redistribution rights. Separately
verify an authorized installation in each live client, saved export after reload,
visual updates, product switching, artwork alignment, instance floor changes and
authenticated research with observed citations. Automated tests use fixtures and
are independent of these checks.
