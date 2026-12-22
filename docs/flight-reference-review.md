# Public flight reference review

Reviewed 1 December 2026 for WoW:Forever 1.60.1. The source flight-table build remains
70938; this review does not certify that complete older-build catalogue for observed
build 71139. Existing planning-context build and age verification requirements remain.

Eastern Plaguelands has two ordinary public flight-master references at Light's Hope
Chapel: Alliance Khaelyn Steelwing (71.7, 49.6) and Horde Georgia (70.4, 47.6).
[MetaBot's current Forever zone page](https://metabot.gg/en/wow-forever/zones/eastern-plaguelands)
lists exactly those two locations.
[Wowhead's Forever travel guide](https://www.wowhead.com/forever/guide/flight-points-zeppelins-and-ships),
marked patch 1.60.1 and updated 30 November 2026, independently lists these flight
masters, with slightly rounded coordinates (71.8, 49.6 and 70.6, 47.6).
The existing faction filter shows one of the two for a selected character.

The old catalogue also promoted TaxiNodes 84–87 (Plaguewood, Northpass, Eastwall and
Crown Guard towers) to neutral public flight points. The
[source tower record](https://foreverquestlog.com/flight-paths/84/) describes zero-cost
tower connections from client tables, records no flight master and explicitly leaves
Forever applicability unconfirmed. The
[raw zone reference](https://undying.app/zones/eastern-plaguelands) also exposes those
TaxiNodes. Their presence in a client table is insufficient evidence of ordinary
public flight-master service. They are removed from the flight catalogue, including
their public connection facts. This does not claim that every possible special-purpose
taxi mechanic is absent.

The separately reviewed flight catalogue is the sole source of bundled public flight
markers. Map rendering always replaces raw flight rows, even when the reviewed
catalogue has no entries for a map. Asset preparation skips raw flight rows so a future
map-source refresh cannot reintroduce them. Supported game observations and sourced
research retain their existing separate paths; nothing grants learned character access
or initiates research because a map is opened. No game-specific recommendation branch,
game input, transport channel or deployment boundary changes are introduced.

Regression coverage checks both factions' visible chapel marker and coordinates,
the provider's zone reference payload, and a synthetic map with only an unreviewed
taxi row to cover the empty-catalogue fallback.
