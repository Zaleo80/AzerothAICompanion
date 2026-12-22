# Quest interaction map positions

Version 0.7.17 reconciles sourced quest interaction pins with the supported game quest
map observations. A unique observed Point for the same quest ID, phase and UI map
supplies the local position for a researched TurnIn or Pickup point. The researched
identity, action number, details and citation remain available. The displayed source
and notes identify the game position and observation time and retain the original
researched coordinates. Stored research and historical receipts are unchanged.

The map displays the reconciled researched point instead of an additional exported
copy of that quest/phase at the same position. Different quests and phases remain
distinct. Local native routing uses the same observed position, including when a
saved navigation graph still contains an older destination. This does not mark
arrival, complete a checklist or establish quest completion.

Objective hints cannot relocate researched search areas or spawn locations. Conflicting
game positions, different quests/phases/maps, unavailable layers and ineligible quest
phases cannot relocate a pin. No transforms between game versions or map layouts are
guessed. Provider instructions require coordinate applicability to the exact UI map
layout, in addition to quest/NPC identity and citation provenance.

Reconciliation is a local projection of the retained current map observation. It does
not replace the research or scheduling destination key, renew evidence, request
inference or change capture/import consent. Explicit Chat annotation ownership remains
independent of the progression plan. No addon installation or game reload is required.

Version 0.7.44 gives overlapping point interactions one visible quest symbol, with a turn-in preferred
over a pickup or generic objective. Their distinct source records and phases remain
unchanged. Selection and hover use the same visible representative. Route geometry is
drawn beneath POIs; a colliding destination X uses a short leader to its actual sourced
endpoint, and a route-start ring is omitted when it would obscure a POI.

A retained pickup is hidden after an observed turn-in or a supported historical completion
flag for that quest. Absence from the active log alone does not establish a fresh offer.
A newer observed game-map pickup can establish availability again. These checks also
exclude obsolete pickup stops from saved navigation graphs. Historical flags remain
eligibility evidence and do not become observed manual turn-ins or checklist completion.
