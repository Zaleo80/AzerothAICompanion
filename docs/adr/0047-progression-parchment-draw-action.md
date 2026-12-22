# ADR 0047: Draw the progression route shown on the Navigation parchment

The Product Owner rejected the Navigation route selector and requested one Draw on map action for
the progression route described on that parchment. This supersedes ADR 0044's selector UI.

Navigation always presents progression directions, age, update indicator and research action.
While Next steps or Navigation is visible, the map presents the progression journey too; an independent Chat
selection cannot mask new progression paths beside their directions. Other tabs retain the Chat
selection, and Chat reply buttons still restore their own journeys. Tab changes remain local and
never restore historical geometry or initiate research. Its single **Draw on map**
button always restores progression through the existing local display controller. No hidden route
choice can redirect that action to Chat. Each Chat reply retains its own independent draw button.

The Product Owner subsequently requested a square pencil icon immediately to the right of the
research button. Both controls share their native frame, colours, interaction states and DPI-aware
square sizing. The pencil retains the accessible name and tooltip **Draw on map**; the extra footer
row is removed.

When newer current directions have no matching saved geometry, the draw action is unavailable;
it must not restore a different older journey underneath those directions. An empty parchment may
still explicitly restore its retained progression journey under ADR 0045. This narrows ADR 0045's
restoration behavior only when current verified text already describes a different route.

Existing route freshness, client/build matching, pathfinding, completed/previous-route handling
under ADR 0045, capture consent, histories and provider boundaries remain unchanged. Drawing does
not request inference, change next steps or complete gameplay interactions. No addon change is needed.

The native route-switching regression checks the absence of the selector, progression text and map
on opening Navigation after a Chat route, and repeated drawing with the actual buttons. It also
requires zero provider calls and unchanged progression advice and completion. Release build/tests
and portable dependency checks remain separate from actual gameplay and authenticated research.
