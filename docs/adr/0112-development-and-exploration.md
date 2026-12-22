# ADR 0112 — Development, equipment and exploration

Release B, phases 4 and 5, requested by the Product Owner on 18 December 2026.

## Character development and equipment

Use Release A's character-scoped objectives and derived planning balance. An accepted
objective may describe a role or build and the player's desired standard (Unspecified,
Comfortable, Prepared, Competitive, Optimized or Completionist). Standards describe
intent. They impose no universal thresholds. Use separate objectives for alternate
builds, skills and equipment sets. Keep qualitative choices manual. The player can
edit a linked proposal to keep its original preference identity and weight.

The Development review page exposes observed IDs. In Objectives use these criteria.

| Criterion | Target | Minimum |
| --- | --- | --- |
| Skill | Observed skill line ID | Rank |
| Spell | Learned spell ID | 1 |
| Talent | Committed talent node ID | Purchased ranks |
| PetLevel | Visible stable pet number | Level |
| Mount | Visible collected mount ID | 1 |
| SlotItem | Slot and item ID, e.g. `5:112` | 1 |
| SlotLevel | Equipment slot, 0 through 19 | Item level |
| SlotEnchant | Slot and enchant ID, e.g. `5:9` | 1 |
| EquipmentSet | Native equipment set ID, including zero | 1 |
| VisitMap | Observed map ID | 1 |
| VisitSubzone | Map ID and exact localized name, e.g. `10:Harbour` | 1 |
| FlightNetwork | Leave empty | 1 |

A worn item and its observed enchant must be in the requested slot. Cached base item
links cannot confirm that enchant. An outfit requires the native equipped flag. A set
bonus requires separate evidence. Missing rows, duplicate slots, pending item levels
and closed windows cannot confirm a loss. With Maintain enabled, a confirmed loss
of a slot or set requirement reopens the objective and archives the previous cycle.
Coexisting equipment requirements must hold together. Use separate objectives for
mutually exclusive outfits. Comparisons use the same client build and the last
assessed equipment. Only explicitly shared numeric stats produce deltas, up to eight
per changed slot. A higher number alone cannot determine suitability.

Use the existing research and preparation review on both full and incremental advice.
Assess encounter demands, role, proficiency, party, current capabilities, resources,
risk, cost, alternatives and useful lifetime. At maximum level, further levelling
cannot resolve a gap. A readiness assessment stays advisory. It never completes an
objective. Gear advice can surface relevant findings while internal preparation
notes remain private.

## Exploration

Record the first observed non-taxi presence for each map, zone and subzone on a
specific client build. Keep the original time, export, session and available map
artwork IDs. Limit retained visits to 8,192 per character. An accepted visit criterion
uses a qualifying observation since acceptance. A visit can be retained while other
locations are visited. The map history is available in the existing request-owned
observations lookup under `visit/`. It carries no coordinates. Missing history cannot
establish unexplored territory. Use independent manual criteria for landmarks,
entrances, secrets and other discoveries lacking an unambiguous supported signal.
A visible mount in the journal does not prove that the character can ride it here.

Flight completion is scoped to the current eligible public catalogue. Resolve faction
and class first. For the embedded fallback, supplement missing class restrictions
from the bundled transport endpoints by exact flight ID, preserving the two builds.
Travel evidence keeps compatible learned access across patches and treats passive
false discovery flags as unknown. Only positive taxi-window or quote evidence for
every eligible point can complete an accepted network criterion. Require a nonempty
catalogue and resolved eligibility. Keep original proof timestamps and client keys.
On import an expanded eligible set reopens an observed completion. Manual completion
stays under player control. Completed networks remain usable for routes. Unknown
access stays separate from confirmed unlearned points. A new network objective does
not silently replace a broader exploration goal.

## Collection and verification

Optional Forever APIs are guarded. Failed reads leave coverage incomplete. Consult
the pinned [map exploration](https://github.com/Gethe/wow-ui-source/blob/d3c9f5a2632e742b0314bd01ac547abf30d4b8f5/Interface/AddOns/Blizzard_APIDocumentationGenerated/MapExplorationDocumentation.lua),
[stable](https://github.com/Gethe/wow-ui-source/blob/d3c9f5a2632e742b0314bd01ac547abf30d4b8f5/Interface/AddOns/Blizzard_APIDocumentationGenerated/StableInfoDocumentation.lua)
and [mount journal](https://github.com/Gethe/wow-ui-source/blob/d3c9f5a2632e742b0314bd01ac547abf30d4b8f5/Interface/AddOns/Blizzard_APIDocumentationGenerated/MountJournalDocumentation.lua)
declarations. Collection remains outbound only. No added inference trigger, gameplay
input, installation or deployment. Automated tests use simulated observations.
Check API availability, event timing, taxi landings, stable access, worn links and
map transitions separately in game. Verify authenticated encounter research separately.
