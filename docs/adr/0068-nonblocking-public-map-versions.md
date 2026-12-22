# ADR 0068: Keep public maps and routing available across client updates

Status: Accepted by the Product Owner, 2026-12-05.

## Decision

The Product Owner explicitly rejected hiding fixed POIs or disabling pathfinding after
every client build. This supersedes exact-build applicability gates for bundled public
map/instance transforms, public transport references and native terrain only. Preserve
their real source build, archive hashes, licences and integrity checks. Continued use
does not claim that a newer build has been verified.

For supported Forever clients with readable version information, keep public map and
native routing functions available across builds and patch changes. A different major
or minor version shows an informational notice on the map. The notice never disables
POIs, map links, transport access checks or local solving. No research or inference is
requested because a version changes or the notice appears.

This does not renew dated observations, private research or fare quotes, infer learned
flights, waive faction/class/quest access, invent missing terrain, or change completion,
consent and event boundaries. Research ownership and expiry remain separate. Transient
native route graphs use the selected character's current client key, while all original
public source identities remain unchanged. Other game flavours remain unsupported.

## Evidence and validation

Build 71309 with enabled Boat/reference filters lost its boat markers because public
references and native routing were gated on build 71139. The separately downloaded
UiMap, UiMapAssignment, TaxiPathNode and AreaTrigger tables were byte-identical across
these builds. Regression tests cover later builds, patch changes and minor changes;
they require both retained functionality and the appropriate informational notice.
