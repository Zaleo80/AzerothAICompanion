# ADR 0099: Character flight discovery indicators on the map

Date: 2026-12-15. Status: requested by the Product Owner.

Show each displayed flight point's learning state directly on its existing gryphon marker:
a red exclamation badge for confirmed unlearned, a grey question badge for unknown, and an
unbadged gryphon for confirmed learned. Hover text and Selected POI use the same local evidence.

Project the selected character's existing merged travel observations onto public/reference and
exported flight markers by stable flight ID. Names, proximity, reference availability and missing
observations never establish access. Passive false discovery flags remain unknown; retained
TaxiWindow/TaxiQuote learned evidence is permanent and takes precedence over later missing or
contradictory discovery flags, including taxi-window observations. Existing compatible
build migration applies only to confirmed learning, retaining original timestamps and source builds.

The projection is local and immutable. Public coordinates, citations, original observations, map
filters and character isolation are preserved. Refresh the indicator when character evidence changes,
including details for an already selected pin. No AI request, public download, new collection,
game interaction or inference trigger is added. The existing travel merge retains confirmed access
instead of allowing a newer contradictory flag to revoke it.

Validation uses generated character observations, the existing map renderer and fake/native UI
fixtures. Cover all three states, passive flags, learned-proof precedence, build compatibility,
character isolation, unchanged evidence and local map refresh after learning.
