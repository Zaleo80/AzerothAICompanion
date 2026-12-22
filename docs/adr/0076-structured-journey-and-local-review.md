# ADR 0076: Shared structured journey and local review

Status: Accepted by the Product Owner, 2026-12-05.

## Decision

The Product Owner authorized the audit recommendations, beginning with journey acceptance
tests and one itinerary shared by advice, checklists and maps, followed by build, test and safe
deployment. Implement structured progression actions with stable IDs, consecutive numbers,
text, quest-phase requirements, manual confirmation criteria, explicit destination keys,
earlier dependencies, future conditions and optional opportunities. An action can explicitly
require no physical destination; an unresolved location cannot be represented as non-travel.

Provider text and checklist fields must agree with the structured authority. Derive action
numbering, checklist identities, destination selection and solver inputs from it. Locally stamp
accepted navigation with the captured semantic itinerary fingerprint; identical prose cannot
authorize old stop bindings after their intent changes. Harmless rewording preserves completion
for the same semantic journey. Physical facts still require the existing dated, owned evidence.
Dependencies and conditions are planning, never completion observations. Optional activities
cannot become required destinations, budget reservations or confirmation criteria. Explicit
Chat retains its independent journey and cannot replace progression intent.

Old saves and provider replies without the new structure use one conservative legacy projection.
Keep the remaining name matching only for that compatibility path. A navigation-only response
preserves the accepted itinerary; an explicit clear removes it. A new legacy result does not
silently inherit prior typed bindings merely because its prose happens to match.

Consider useful primary and secondary professions according to goals, observed skills,
requirements, safety, timing and researched value. Fishing receives no greater priority or
fixed advice section. Short conditional opportunities appear beside relevant steps, only for
confirmed required skills. A player-seen suitable pool or safe wait ashore can be useful;
reference data cannot establish pool presence, waiting time, safe access or guaranteed loot.
Boarding takes precedence. No profession-specific recommendation algorithm is introduced.

Add Character → Player memory for local review of original wording, scope, source, supersession
and expiry. Preview the resulting effective context before an explicit Save. Corrections and
retirement use the validated memory ledger with a stale-review fingerprint guard. Preserve
original profile/notes and history. No inference, settings change, event acknowledgement,
observation, completion or plan edit follows from this action.

Show compact operational hints beside the map for recovery, context, request budget, disabled
routing and incomplete destinations/local paths. Gameplay advice remains free of diagnostic
prose. Add bounded in-memory aggregate timings for persistence, map refresh, local solve and
provider input construction. Store no player text or credentials in these measurements.

## Acceptance

Replay preparation, objective confirmation, conditional return, separate Chat, local goal
correction, logout, login and SQLite restart with fake providers. Test rewording, character
isolation, expired evidence, changed bindings, partial guidance and disabled routing. Exercise
actual local review buttons and inline profession rendering. Existing transport, shared budget,
OAuth callback, request ownership and event pacing tests remain required. Profile synthetic
histories without real credentials. Real gameplay and authenticated research are separate checks.

No inference triggers, startup polling, addon changes, consent changes or inbound game channel
are added. Use the existing staged portable smoke check, executable lease and atomic replacement.

## Whole-journey reasoning refinement, 2026-12-06

The Product Owner emphasized useful, playstyle-driven advice from the available context/tools:
review other quests' objective progress along a chosen trip instead of stopping at one objective.
Require a private structured journey review before itinerary/prose in new assessment schemas.
Cover every known active quest with a primary/opportunity/deferred/abandon decision and reason,
bind selected decisions to numbered actions, and explain the useful later stages considered and
the reason for ending the checklist. Preserve this as historical model reasoning only; it creates
no observation, completion, research provenance or automatic retry. Keep legacy saved results
readable. Validate present reviews against the immutable captured log and explicit quest roles;
incomplete or contradictory reviews retain pending changes under existing failure handling.

Full and incremental inputs carry the same review policy and compact current quest index, with
original section status/time, every observed objective's identity/text/counters and exact lookup IDs.
Do not reduce multi-part quests to their first item counter; missing progress stays unknown.
Complete requirements, inventory,
recipes and applicable references remain available through bounded request-owned data tools;
do not resend broad reference payloads. Research missing acquisition/overlap/return facts in the
same authorized assessment. Ground useful later stages conditionally rather than assuming offers,
acceptance, readiness or completion. Do not prescribe a minimum step count or a farming schedule.

Use the existing inline opportunity representation for useful ordinary quest progress as well
as professions. Ordinary quest loot has no profession gate (requiredSkillId 0). State the useful
action, quest, remaining need when established, and practical condition beside the relevant
step. A brief useful stop can fit relaxed efficient play without becoming mandatory farming.
Keep optional progress out of primary confirmation criteria and return prerequisites; it creates
no mandatory destination or route change. Reference areas do not prove current creature/resource
presence, drops, proximity, access or safety. No named creature, quest or profession branch is added.

Regression coverage uses synthetic quests and fake providers for snapshot/delta lookups, frozen
evidence, whole-log/role/action validation, persistence, pending-event retention, and profession-free
optional rendering. Authenticated research and real in-game advice quality remain separate checks.

## Active quest retention refinement, 2026-12-06

The Product Owner requested clear abandonment advice for quests that no longer serve the current
level and do not lead to worthwhile further class lore or a dungeon. During each already authorized
assessment, explicitly evaluate every known active quest's current-level or later-goal value in
the existing journey review. Research downstream stages before treating a chain as disposable;
unknown follow-ups stay unknown. A group tag or earlier selection alone does not justify retention.
Recommend abandoning researched outgrown quests without relevant remaining value, naming each
quest and the reason in Quests and abandonQuestIds rather than indefinitely deferring it. Preserve
other benefits for the player's stated goals and sensible nearby completion alternatives. Explain
the purpose and useful preparation/reconsideration milestone for retained outgrown quests in
player-visible advice. No fixed quest/level rule, automatic abandonment, extra request trigger,
observation/completion change, consent change or navigation boundary change is introduced.

## Memory-led forward planning refinement, 2026-12-06

The Product Owner clarified that advice should look beyond short-term progression according to
the saved playstyle and active player-memory goals. Reason back from the desired experience through
researched remaining dependencies before choosing current work. Story/experience has independent
value when requested. Explain how current preparation serves that goal, when to change focus and
which supported conditional stages follow; a passive reminder under unrelated XP tasks is insufficient.
Research actual eligibility and readiness separately, and reconsider generic group deferrals with
a concrete preparation action or condition. No named quest, class, creature or level sequence is added.

Use the existing journey review, structured itinerary and panels. Keep useful later stages within
the configured checklist capacity and the next milestone in concise supporting prose when capacity
or evidence limits the list. Retain original level/XP evidence in the compact preparation projection
on assessment deltas; missing XP remains unknown. The narrow timing rule for advance spell-training
reminders also applies to level-earned talent allocations: only the immediately next level when
observed XP establishes that it is close. Research the point award and eligible node/rank, then give
the conditional next choice even when current points are spent, with a reason shaped by memory,
playstyle and roles. No distant build schedule is introduced. This timing does not limit story/quest
planning, currently spendable points or useful non-level earning opportunities.

Require a private talentAllocation finding alongside classTraining and activityReadiness in new
preparation reviews, and keep original talent/Legacy evidence available on assessment deltas.
Old saved reviews remain readable without inventing a missing finding. No manual Chat prompt, memory edit,
inference trigger, completion rule, consent or navigation boundary changes.

## Dungeon quest pickup preparation

Before entering a selected dungeon, the Product Owner wants advice to collect as many unfinished,
eligible, available associated quests as practical for the player's constraints. Research the
applicable dungeon quest listings and linked prerequisite chains beyond the current log or one
selected class/story goal. Reconcile historical completion, active quests, prerequisites, branches
and character restrictions without treating missing/partial history as eligibility. Low XP or a
modest reward alone does not justify overlooking a quest that fits this run and the player's goals.

Require dungeonQuests in new private preparation reviews, recording coverage, selected pickups and
specific omission/deferral reasons. Old saved reviews remain readable without inventing a finding.
Use the existing request-owned observation tools for original completion evidence on deltas.
Ground pre-entry pickup stops before entry in the shared itinerary; preserve the preparation
prefix if configured capacity limits it, with remaining preparation/timing in Quests. Inside-only
and later-unlocked quests remain conditional stages. Distinguish quest prerequisites from dungeon
entry requirements. No fixed quest/dungeon catalogue, automatic acceptance/abandonment, new request
trigger, manual Chat change, consent change or navigation boundary change is introduced.

## Quest-log space in forward planning, 2026-12-07

The Product Owner emphasized making room when the log is heavily occupied and requested verification
of its limit. The current [Forever quest-log reference](https://warcraft.wiki.gg/wiki/Quest_Log)
documents a standard limit of 40. Do not bake that public value,
an assumed older limit or a fixed occupied-slot threshold into gameplay recommendations.

The read-only quest collector now preserves the reported numQuests from GetNumQuestLogEntries and
the standard capacity from GetMaxNumQuestsCanAccept. The latter is distinct from GetMaxNumQuests,
which includes hidden/nonstandard quests. These supported signatures are documented in the
[Forever API source at e52e9b10](https://github.com/Gethe/wow-ui-source/blob/e52e9b10ac9a55e7e3a7956f407da0872bf8a922/Interface/AddOns/Blizzard_APIDocumentationGenerated/QuestLogDocumentation.lua).
Keep absent, invalid or restricted values unknown without losing otherwise valid quest observations.
Carry these original facts and their section timestamp in the compact quest-planning input on full
and incremental assessments. Do not equate headers, an incomplete active list or hidden entries with
standard free slots, or manufacture a free-slot count from inconsistent evidence.

During existing assessments, compare room with selected pickups and likely useful follow-ups,
especially the dungeon quest bundle. Recommend useful turn-ins/completion or researched low-value
abandonment candidates before pickups, with concrete reasons shaped by memory and the shared journey.
Log pressure alone does not erase story/class/dungeon value. Keep slot release conditional on actual
manual turn-in/abandonment. Capacity bookkeeping alone does not invalidate the accepted itinerary or
create inference work. No automatic quest action, new trigger or consent change is introduced.
