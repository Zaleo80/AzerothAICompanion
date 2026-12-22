# ADR 0053: Native local routing, travel fact research and next-step checklists

Status: Accepted by the Product Owner, 2026-12-02.

## Decision

Use the public Shortest Path Forever network as a local Windows routing reference.
Pin commit `06c540a994c72d355e9caf27f7054fb67c7e37fa` and its source archive SHA-256.
Import its Forever 1.60.1 build 71139 native collision grid, directed floor links and
hierarchical entrances for Eastern Kingdoms, Kalimdor and Zephras Isle. The runtime
is native C#; Lua and Python are build-time conversion inputs only. No game files,
memory, network traffic or input are accessed by routing.

Use build 71139 public UiMapAssignment frames for projection. Exclude build 70938
road-preference cells, Classic InFlight measurements and older spawn/schedule facts.
Import current-build taxi endpoints/connections, with unknown fares and estimated
durations, never character discovery. Preserve observed unlocks, actual fare quotes,
faction, cooldowns and the shared spending reserve. Fresh sourced transport facts
can augment the graph. Exact-build terrain is static until the client changes;
researched destination/transport facts retain their original expiry and provenance.

The immutable destination order comes from current advice and grounded quest phases.
The local solver supplies both plotted path segments and directions/transport details.
Directed cells and explicit floor links are refined before plotting; no smoothing
through untested walls, inferred road connectors or cliff shortcuts are introduced.
Sub-cell approaches are explicitly unmapped, do not draw geometry and never establish
arrival. A terrain route is not an enemy-safety assessment. Searches run outside the UI
thread with cancellation, bounded caches and no provider calls. Refresh uses the current
observation locally. Saved observations can start planning; they cannot confirm arrival.

For the bundled build, inference researches missing destination or transport facts only.
Neither missing terrain coverage nor movement, map browsing, route refresh, expiry alone
or a failed local search authorizes provider work. Keep the existing new-advice ticket,
automatic opt-in, pacing, budget, source verification and immutable request boundaries.
Disable the road-geometry repair pass for native routing. Source missing facts through
the normal verified research channel; do not ask a model to reproduce the bundled network.

Remove the Navigation tab. Preserve the existing map/parchment/Chat layout. The map's
top-right refresh button recalculates and selects progression locally; its tooltip carries
the selected solver's directions and fares. Chat journeys remain independent and locally
drawable. Explicit missing-travel-fact research remains in the Assistant menu.
When an assessment is pending, automatic display still hides previous geometry. Explicit
local refresh may reconstruct and draw that same retained itinerary from current permitted
observations and still-applicable sources, labelled Previous route. This permission expires
when its character, assessment or advice changes. Drawing cannot complete a stop.

Each character chooses a maximum of 1–10 main next steps, default 5. This supersedes
ADR 0030's fixed maximum of five. Include the preference in full and incremental advice
requests and enforce the captured limit before accepting a result.

Journey-grounding refinement authorized by the Product Owner, 2026-12-04: gameplay
assessment grounds every selected physical stage, including preparation, meeting/access
points, objectives and conditional return/delivery. Selected dungeon grouping advice
includes a sourced outdoor entrance/access pin before local routing; a guide link alone
does not identify a map destination. Review useful supported later stages within the
configured capacity instead of retaining a plan truncated at group formation. This is
general context-driven reasoning, with no named quest/dungeon recommendation branches.
Shared destination matching, map numbering and local planning use each action's explicit
quest ID/phase so an objective and its hand-in do not both select every pin for that quest.
Keep future returns conditional on all requirements and retain current observation,
eligibility, source, completion and request boundaries. Unresolved locations alone still
cannot create navigation work; terrain and directions continue to use the local solver.

Next steps are a checklist. Persist confirmations separately from advice and game facts,
scoped to character and exact plan text. An identical assessment preserves confirmations.
A new plan cannot inherit old completion. Auto-confirm only when every grounded quest
phase is supported by subsequent observations: accepted for Pickup, completed objectives
for Objective, and an observed turn-in event for TurnIn. Compound or non-quest actions
without complete machine-verifiable criteria require manual confirmation. Never infer
completion from disappearance, plotted travel, saved arrival or a model's assertion.
Manual checking/unchecking never alters observations, sends game input or requests AI.
Observed completion cannot be undone by changing the checklist.

Confirmation criteria bind every numbered action to its supported quest IDs/phases in
the assessment result, including same-map actions and conditional follow-up pickups.
They describe intent, never evidence of completion. Re-evaluate unfinished persisted
checks when grounded criteria arrive; retain their original creation time and manual
confirmations. Conjunctions or incidental safety cautions never establish a manual-only
action. Every step remains manually checkable; additional interactions without complete
observed criteria still require that confirmation. Existing advice can rebind literal
quest/NPC references from its own pins, retained quest identities and observed acceptance;
an unresolved reference must not be silently omitted from a compound action's criteria.

## Licensing and delivery

Shortest Path Forever is GPL-3.0-or-later. Distribute this application and the derived
navigation data under GPL-3.0-or-later, preserve the complete upstream license/notices,
identify the conversion changes and provide corresponding application source, converter
scripts, pinned upstream source archive and build instructions beside the portable release.
Independent bundled components retain their own licenses. The About dialog thanks Cillian
Berragan and the Shortest Path Forever contributors and links their project.

Preparation and builds verify the client key, source pin, source archive hash and all
asset hashes. Publish to staging, smoke-test the published native reader and UI, verify
the installed executable is closed, replace atomically and restart with the existing
executable lease. Preserve user data, credentials and every capture/import/advice opt-in.

## Verification

Use generated directed/floor terrain fixtures and fake providers for regressions. Test
real bundled map transforms and walkable paths, route-shape/direction agreement, absent
road-research requests, per-character limits, persisted manual confirmations and observed
phase completion. Published smoke checks exercise the bundled reader without capture or
provider work. Authenticated research and an in-game smoke test are separate checks.
