# ADR 0127 — Active quest markers on instance floors

The Product Owner authorized marking quest bosses, ordinary enemies, search
areas, object interactions, item-use locations and hand-ins inside dungeons
and raids. Extend ADR 0081's private floor annotations to existing gameplay
assessments. No additional inference, polling, game interaction or addon
change is involved.

Use the existing research and citation pipeline. The immutable local lookup
supplies the private display ID, floor key, placed boss keys and reviewed
room keys. Each key includes an artwork hash prefix. An assessment uses
the existing map pin key field to bind one target to its reference.
The relationship between an active quest and that target must be researched.
A boss binding resolves to its atlas position. A room binding resolves to
the approximate polygon from ADR 0125. Its anchor is for the icon only.
Other points and areas require applicable, independently sourced floor geometry.
Never use an unrelated boss as an object location.

The displayed projection checks character ownership, source build eligibility,
evidence lifetime, map, artwork, active quest phase, restrictions and filters.
Retain the original evidence. A failed or removed quest hides these pins.
Readiness replaces objective visibility with eligible hand-ins. Individual
remaining targets depend on the latest researched assessment. Selecting a
marker opens the local details. The gold ring distinguishes quest targets
from ordinary bosses. The pulsing room outline remains separate.

Exclude private map IDs from assessment destination binding, itinerary
identity and route networks. A floor objective does not establish access,
arrival, a spawn, quest progress, a completed encounter or a player location.
Existing independent Chat annotations retain their own lifecycle.
