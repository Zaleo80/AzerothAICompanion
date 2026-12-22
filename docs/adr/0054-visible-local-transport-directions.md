# ADR 0054: Always-visible local transport directions

Accepted by the Product Owner, 2026-12-02.

Display placement superseded by [ADR 0060](0060-map-anchored-travel-context.md), 2026-12-03:
the same transport context now appears as map-anchored callouts; the strip is removed.

The map must visibly explain a selected transport connection. A line ending at a flight
master and directions hidden behind refresh-button hover do not meet the navigation goal.

Add a wrapping travel strip above the map, independent of the selected sidebar tab.
Derive departure, chosen destination, fare and applicable wait from the first transport
leg of the same published route that supplies plotted geometry. Include a verified arrival
NPC/region when available. Support flights, boats, zeppelins, trams, portals and Hearthstone
through general presentation rules. Keep the Navigation tab removed.

Only display a travel strip when its route geometry is published. Preserve the Previous
route label for an explicitly restored itinerary. Route refresh, map browsing and display
updates remain local; they cannot request inference, discover transport access, alter advice
or complete stops. Replanning from new observations selects the next applicable transport.

Display-only identity facts retain separate client applicability, expiry and source provenance.
The player's explicit Ariena Stormfeather confirmation is a reference label, not a collected
game observation. Corroborating public Forever observations are recorded separately. Never
reuse old reference coordinates, fares or unlock assumptions merely to attach an NPC name.
