# ADR 0069: Explicit public POI downloads and a reusable local cache

Status: Accepted by the Product Owner, 2026-12-05.

Subsequently extended to terrain and transport by [ADR 0070](0070-downloadable-terrain-and-transport.md).

## Decision

Add **Map → Update POIs from public sources…**. The player explicitly starts bounded
HTTPS downloads using the selected character's observed version/build. No AI request,
game capture, addon change or inbound game channel is involved. Keep a bundled offline
starting catalogue, then prefer validated downloaded data without rebuilding the EXE.

The first supported sources are Wago public UiMapAssignment, TaxiPathNode and AreaTrigger
CSV exports, and the existing Undying zone pages. Recalculate known fixed transport
marker coordinates using their retained source record IDs and current display frames.
Retain stable identities, original faction/class/access restrictions and explicit
destination links. Zone pages supply named places and dungeon/raid entrances. Skip
flight entries whose public coordinates alone cannot establish service eligibility.

This updates display POIs, not native terrain, schedules, flight unlocks or transport
topology. Do not construct new connections or grant portal access from names, proximity
or downloaded markers. The existing native solver still uses its sourced terrain and
boarding/landing geometry. Source parser/topology changes may still require an app update.

Downloads accept only the two supported HTTPS hosts, reject foreign redirects, bound
response sizes, parse data without executing page scripts and validate complete results.
Record each source URL, content SHA-256, retrieval time and the client used for the
request. Publish the cache atomically only after every requested source succeeds. Keep
the previous cache on failure/cancellation, and retain a previous-file backup on replacement.
Load the validated cache on restart and apply the existing character eligibility,
reference/category filters, ancestor projection and Selected POI destination actions.
The in-process trusted-reference flag is excluded from external JSON and restored only
after local cache validation. AI research cannot impersonate downloaded public POIs.

Use the portable Data directory; no credentials or private character observations enter
the public cache. Persist no provider work and change no settings, plans, event acknowledgements,
quest completion or opt-ins. Source freshness/provenance is distinct from observation evidence.

## Validation

Fake HTTP responses exercise current public CSV fixtures, zone-page extraction, retained
faction restrictions, exact destination links, cache persistence and failure retention.
Malformed CSV/HTML/cache inputs are rejected. Automated tests make no real network or
authenticated provider requests. Development source-format checks and published dependency
smoke checks are reported separately from an in-game or authenticated live research check.
