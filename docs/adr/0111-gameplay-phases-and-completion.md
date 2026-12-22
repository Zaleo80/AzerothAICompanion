# ADR 0111 — Gameplay phases and completed objectives

Accepted by the Product Owner for Release A, 18 December 2026.

## Decision

Use two planning contexts, Levelling and EndGame. The Forever collector reports an
optional maximumLevel with the character. It checks the effective level limit against
the expansion and personal limits and omits the result for known trial restrictions,
disagreements, errors or missing APIs. Windows requires a supported client, usable
character section and consistent positive levels. A missing limit leaves phase-specific
work unresolved. No XP ratio, level constant, quest band or equipment score determines
the phase. See the [Forever game rules helper](https://github.com/Gethe/wow-ui-source/blob/d3c9f5a2632e742b0314bd01ac547abf30d4b8f5/Interface/AddOns/Blizzard_SharedXML/GameRulesUtil.lua).

Onboarding analysis can distinguish general, levelling, end-game and finite level-cap
ambitions in its existing request. The player can correct them before Done. Old goals
default to Both. Never parse saved titles to assign timing. Keep original statements,
hard constraints, rejections and the saved relative balance. Keep phase timing through
review and history. Reconciliation may not collapse goals of conflicting saved phases.

## Planning

Project the currently applicable goals into a separate 10,000-point budget. Allocate
integer remainders in stable original order. Preserve a zero budget if no active goal
has a positive weight. Locks are exact in the saved balance. Scaling affects only the
current projection. Inactive focus cannot boost a candidate. Pending prerequisites can
still merit preparation. Changes in eligibility cannot justify adapting inactive weights.

Use the same phase and objective applicability in the intent index, ranking, provider
context, recommendation reconciliation and navigation context. Keep the unfiltered
stated intention list for source reconciliation. A phase transition must never retire
the player's original source as superseded. The phase participates in immutable intent
identity. A late reply cannot replace advice for a different phase.

## Completion and evidence

Extend the existing objective ledger rather than deriving completion from model prose.
Accepted criteria can use observed level or cap, gold, inventory, equipment, skill rank,
spell, talent rank, learned recipe, learned flight, standing or personal Legacy credit.
Preserve existing quest event proof and manual confirmation semantics. Require applicable
post-acceptance evidence for automatic completion. A single skill threshold never proves
all recipes or an absolute profession maximum. A collection needs every selected member
confirmed. Larger collections can use child objectives. Global catalogue coverage, boss
history and lockout-specific schedules remain later domain work.

Preserve a completed cycle's original definition and proof when reopened. A higher
verified cap, a confirmed maintenance shortfall or a player-defined interval can make
work relevant again on import. Repetition uses elapsed hours from completion, independent
of server resets. No timer dispatches AI. A player can reopen completed work locally.
A new ambition needs existing player intent or the existing proposal and acceptance flow.

## Boundaries

Keep the existing SavedVariables anchor, visual deltas, character isolation and
request scheduling. The optional cap update refreshes observation data only. No
new inference trigger, screen capture path, addon input, external catalogue, provider
adapter or game action is introduced. Existing installations are unchanged by source
builds. Collector 0.6.40 requires normal authorized addon installation to expose its
new fields. UI reload or logout is still needed for a new SavedVariables export.
