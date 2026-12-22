# ADR 0086: Persistent player objectives

On 2026-12-07 the Product Owner requested continued Phase 1 implementation, starting with
persistent objectives so advice, panels and map work together around goals and playstyle.

## Decision

Keep the existing modular application, observation engine, scoped memory, structured itinerary,
validated sourced map markers and native routing. Add a character-owned, versioned objective
ledger to the existing SQLite character state; legacy JSON/SQLite characters default to an empty
ledger without changing their settings, histories, consent, request uncertainty or observations.
The quest-oriented `ObjectivePlan` remains an observation/display projection, not the new ledger.

An objective has a stable ID, owner, character/session scope, definition, free-text category, priority, constraints,
parent, prerequisites, completion criteria, lifecycle, original source, revisions and timestamps.
Proposed objectives need explicit acceptance. Accepted objectives become Active when prerequisites
are completed, otherwise Blocked. Active work can be paused, blocked, completed or abandoned.
Paused work can resume while its source/session remains valid. Completed/abandoned records remain
history. Parent completion waits for non-abandoned child objectives; explicit prerequisites still
require completion even if a prerequisite is abandoned. Reject missing/cross-character references,
duplicate source bindings and cycles across both dependency and parent-completion edges.

Existing explicit goal memories and the effective onboarding goals field migrate deterministically
to reviewable proposals, preserving original text, quotes and original/unknown source dates.
Do not split combined free text into invented ambitions, classify mixed notes as objectives,
accept a proposal automatically or convert temporary memory into permanent goals. Existing written
wishes continue shaping advice while proposal review is pending. Proposal IDs are stable across
restart; source/definition ownership is validated before persistence. Capacity limits never silently
delete existing objectives or player memory; goals beyond the proposal capacity remain ordinary
explicit planning intentions until reviewed separately.

Once accepted, an objective's lifecycle governs pursuit of its linked source intention. Its source
memory remains intact as provenance; a completed/paused/abandoned goal must not be revived from that
old text. If a linked source is superseded or retired, pause the accepted objective for review,
retaining its original definition/evidence. An explicit local Resume confirms the reviewed definition
as a current player choice independently of the retired source, while retaining that original source
and evidence. Unchanged effective goals keep the same objective when another onboarding field is saved: update
only the current source reference, retaining the original wording, date, lifecycle and evidence.
Actual goal-text changes still create a proposal and pause the superseded source-bound objective.
Session objectives expire with their collector session, capped at twelve hours, without rewriting lasting goals. No shared cross-character player profile
or behavioral preference inference is added.

## Progress and evidence

Qualitative criteria and broad ambitions remain unconfirmed until the player explicitly marks the
objective complete. Manual checklist checks never complete objectives or establish game progress.
The player can instead define exact quest-phase criteria (pickup, objectives complete, turn-in).
Only newly admitted, deduplicated matching events after acceptance can supply automatic proof,
bound to the acceptance client key. Retain the original client, session, event time, export ID and
event-content hash. Old events, quest presence, removal, map position, party changes and dungeon
location/completion do not substitute for these criteria. An outcome is not evidence advice caused it.

All automatic criteria and relevant children must be supported before observed completion. Manual
child completion cannot be promoted into an observed parent outcome. Criteria edits archive earlier
proof with its earlier criterion instead of relabelling or renewing it. Evidence from a different
client remains unconfirmed for automatic tracking; manual completion remains separately available.
Broader inventory/gear/skill outcome correlation and development milestones remain future work.

## One shared plan and local editing

Character → Objectives provides local creation, editing, proposal acceptance, hierarchy/prerequisites,
priority/constraints, criteria, pause/resume, blocking, completion, abandonment and source/progress
inspection. Commands validate a captured edit token, character ownership and the entire graph
atomically. Edits reset provider continuation but neither request inference nor acknowledge pending
gameplay events. Request-disabled characters can still manage objectives locally.

Full and incremental assessments receive the same objective context alongside effective playstyle
and memory. Original Chat messages/quotes remain in local provenance; planning receives compact source
IDs, dates and hashes so incidental questions are not reintroduced as itinerary instructions. Keep a
bounded recent local action journal and retain original source text and archived criterion evidence.
Active/blocked accepted objectives join the existing strategic intention index. Windows
derives objective IDs for itinerary actions from the validated goal-to-step decisions; provider IDs
cannot create objective bindings. All panels and selected markers read these links from that one
accepted itinerary. The displayed plan retains original goal names/reasons after edits, labelled
previous until a new authorized assessment publishes a coherent replacement. Current objective
progress does not rewrite historical advice, source facts or checklist confirmation requirements.

Objective changes reject late assessment/navigation results and prevent navigation research for a
superseded plan before sending a request. Previously published in-memory routes retain the existing
previous-guidance/local-progress boundaries. No new automatic assessment, retry or navigation ticket
is created by objective edits, progress, expiry, map activity or status inspection.

The objective context is read-only for Chat/model replies and game-data tools. Lifecycle changes use
local player controls. New explicit Chat goals retain existing scoped-memory extraction and may
become reviewable proposals. No writable client tool, AI subordinate-objective creation, external
runtime, game/addon channel, credential access, consent change or preference adaptation is added.

## Validation

Use fake providers, synthetic observations and temporary SQLite stores. Cover deterministic proposal
migration, original wording, lifecycle/graph failures, ownership, restart, source supersession, session
expiry, exact-build event proof, replay, criteria archives, manual/observed separation, immutable
in-flight context, late-result rejection, full/delta context and identical itinerary/map bindings.
Exercise the native objective controls and render a synthetic UI preview. The published dependency
smoke check also restores a synthetic accepted objective and creates the objective editor, with no
provider request or game capture. Report authenticated research and real gameplay separately.
