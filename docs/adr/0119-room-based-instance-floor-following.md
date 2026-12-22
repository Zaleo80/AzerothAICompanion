# ADR 0119 — Room-based instance floor following

The Product Owner authorized local floor estimates for all dungeons and raids
when the exact floor is unknown. This supersedes the restriction on using
room names for floor selection in ADR 0082.

Prefer a supported unique minimap or map identity. Otherwise, within the
confirmed instance, compare the latest associated subzone with floor titles
and then room labels. Ignore case, punctuation, spacing and a leading English
article “the”. Keep an equally ranked diagram if already displayed, then
prefer the lowest floor number and stable ID. A missing or unmatched room
leaves the existing selection and fallback rules in place.

The supplemental labels in `vendor/maps/instance-rooms.json` were reviewed
against the bundled Forever Map diagrams (Blizzard / Exehn, source build
1.60.1.70938, InstanceAtlas generation 384dd9af46fb4133b0e9fc253ac30785).
The game map ID and artwork SHA-256 bind each row to the public manifest in
`vendor/public-references/bundle.zip`. A fallback hash identifies corresponding
artwork in `vendor/maps/instance-catalog.json` where reviewed. The manifests
retain original source links, dates and build information. Changed artwork
uses the active floor titles until additional labels are reviewed.

Estimates are marked “Likely floor” and affect only the map display while
following or returning to the player. Manual browsing remains independent.
No inferred coordinates, arrival, progress, provider work, downloads or
collector changes result from this lookup.
