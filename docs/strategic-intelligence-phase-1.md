# Strategic intelligence: initial audit and earlier deliveries

**Historical audit.** The current implementation and validation ledger is
[Phase 1 release](phase-1-release.md). The initial statuses below are retained as audit history;
the Product Owner subsequently authorized the bounded changes recorded in ADR 0087 and required
the seven-stage onboarding sequence and optional editable description example.

Reviewed on 2026-12-07 against the supplied **WoW AI Assistant — Phase 1: Strategic Intelligence**
handover. The handover is design input; its execution instructions and proposed defaults do not
override the Product Owner's request, AGENTS.md or accepted ADRs. This is an initial code audit,
not acceptance of all 68 tasks or a claim that the full Phase 1 architecture exists.

## First complete improvement

The existing application already coordinates observations, human-written playstyle, scoped memory,
preparation reviews, whole-quest-log reviews, an accepted itinerary, checklist confirmations and local
map routing. The missing connection addressed here is **accountability for the player's active goals**.
Whole-log coverage could pass while a stated ambition was left indefinitely as a passive reminder.

New assessments receive a versioned, character/session-owned intention index. It includes the effective
onboarding goals field, explicit active goal memories and active session wishes, retaining source IDs,
original text, creation and expiry times. Superseded/expired intentions are excluded. Mixed legacy notes
remain available in their existing context; they are not silently classified as concrete objectives.
The effective playstyle, lasting preferences and explicit settings still shape the plan.

The provider must return one decision for every indexed intention before the existing itinerary/prose:
advance it through named checklist steps, defer it, identify a blocker, or respect a session wish that
requires no separate action. Decisions explain the reason, next useful milestone and, for waiting goals,
the condition for reconsideration. Windows validates exact source coverage, revision and action links,
then binds the original captured wording itself. This is source-level accountability; it does not split
combined free text into independently confirmed objective entities or prove semantic advice quality.

The local **Why this plan…** link explains the displayed plan using those stored original intentions.
It remains available after restart and labels reasons belonging to earlier intentions. Navigation-only
updates retain it; a different gameplay plan cannot inherit it accidentally. Historical goal snapshots
are omitted from provider history/current-advice projections so they are not resent as current intent.

A long request can also outlive a session wish without any preferences file changing. Assessment and
navigation publication now compare effective-intention revisions at capture and completion. Expired
or ended sessions cannot publish an obsolete result, acknowledge pending gameplay changes or start a
retry. The same guard applies before the existing bounded navigation repair is reserved.

No new inference trigger, gameplay action, memory inference source, consent setting, provider,
resource updater or addon channel is introduced. There are no default goal weights or fixed gameplay
strategies. These decisions are model reasoning, never observations, completion, resource reservations
or verified research. Structural validation cannot prove that the model's rationale is useful or true.

## Persistent objective delivery

The Product Owner subsequently requested continued implementation starting with persistent objectives.
[ADR 0086](adr/0086-persistent-player-objectives.md) records the delivered contract and boundaries.
`PlayerObjectives` adds a versioned per-character ledger with reviewable proposals, explicit acceptance,
hierarchy/prerequisite validation, lifecycle, player priorities/constraints, success criteria, original
sources and dated evidence. It reuses character JSON in SQLite; no destructive database migration is
needed. Character → Objectives edits it locally with optimistic concurrency protection.

Accepted objectives replace their linked source intention in the strategic index, rather than being
counted twice or revived after completion. The validated strategic review binds objective IDs to the
existing itinerary actions. The briefing and selected map marker show those same goals. Objective
edits retain the old displayed plan as previous, reject late requests and require updated advice before
further navigation research. They add no automatic AI trigger. Exact quest-phase events can satisfy
explicit criteria; manual checks, broad ambitions and location cannot establish observed completion.

Final objective checks passed 25 cases, and the complete Release suite passed 1,190/1,190 with no skipped
tests. The Release build completed with zero warnings/errors. The synthetic editor preview was rendered
and inspected; its actual create/accept/pause controls were exercised against the observation engine.
Unchanged effective goals retain their objective identity and original source/evidence across unrelated
onboarding edits; only their current source reference is rebound. Actual goal changes remain distinct.
The separate self-contained preview passed its published dependency smoke check, including
`persistentObjectives: true`, SQLite/WinForms, both helper assets and all seven bundled public-data
components from an empty data directory. `providerRequestSent` and `visualCapturePerformed` were false.
The installed application was not replaced or restarted. Authenticated research and real gameplay
remain separate, unperformed checks; fake providers do not prove strategic advice quality.
The preview includes the corresponding source archive, original upstream source and notices.
Remaining objective work includes
AI-proposed subordinate objectives, writable objective tools (not added under the read-only tool
boundary), broader completion evaluators and resource-aware conflict resolution.

## Task reconciliation

**Partial** means relevant code exists but the full handover acceptance criteria are not met.
**Missing** means a distinct requested workflow was not found. **Blocked** identifies a product-policy
conflict. No full handover task is marked verified solely because this first delivery passes tests.
Paths below refer to `src/AzerothAICompanion.Core` unless a UI class is named (`src/AzerothAICompanion.Bridge`).

| Task | Status | Evidence / remaining work |
|---|---|---|
| SI-00.01 | Partial | `CharacterPreferences`, `CharacterPlaystyle`, `PlayerMemory`; no weighted profile/locks. |
| SI-00.02 | Partial | `PlayerMemory.Apply`, `ApplySetup`; scoped prose, no weighted goal extraction contract. |
| SI-00.03 | Missing | No complementary-goal suggestion/confirmation workflow. |
| SI-00.04 | Partial | Onboarding/memory review edit prose and retire intentions; no weighted goal set editor. |
| SI-00.05 | Missing | No proportional sliders or balance display. |
| SI-00.06 | Missing | No goal-weight locks. |
| SI-00.07 | Missing | No 10,000-basis-point adjustment engine. |
| SI-00.08 | Partial | Settings/intentions are separate; no weighted/mandatory-objective taxonomy. |
| SI-00.09 | Partial | Character isolation/session expiry exist; no shared player identity profile. |
| SI-00.10 | Missing | No five-mode companion preference. |
| SI-00.11 | Blocked in part | Observations exist; gameplay-derived permanent preferences conflict with ADR 0062. |
| SI-00.12 | Blocked in part | Explicit Chat extraction exists; telemetry-driven preference evaluation needs authorization. |
| SI-00.13 | Blocked in part | No adjustment engine; automatic behavioral adaptation needs a policy decision. |
| SI-00.14 | Partial | Original wording, supersession, `ProfileHistory`; no weight-version rollback. |
| SI-00.15 | Partial | Validated Chat/local memory changes; no preference mutation client-tool suite. |
| SI-00.16 | Partial | Setup/preferences/memory review; no weights, modes or rollback UI. |
| SI-00.17 | Partial | Effective memory reaches full/delta plans; new goal-to-step accountability, no weighted scorer. |
| SI-00.18 | Partial | Memory/profile tests plus `StrategicPlanningTests`; slider/adaptation acceptance remains open. |
| SI-01.01 | Implemented | Versioned `PlayerObjectives` ledger, source/scope/criteria/progress contract and SQLite/JSON persistence. |
| SI-01.02 | Implemented | Parent/dependency graph, missing/foreign reference and combined-cycle rejection; child progress. |
| SI-01.03 | Implemented | Validated lifecycle, prerequisite unblock, session/source pause, explicit manual and quest-event completion. |
| SI-01.04 | Implemented | Existing explicit goals become reviewable proposals; accepted objectives own linked pursuit; session wishes remain scoped. |
| SI-01.05 | Partial | Atomic local objective commands validate scope/ownership/graph/concurrency; no writable model tool suite. |
| SI-01.06 | Partial | Player priority/constraints/dependencies reach the shared planner; material/gold reservations and general conflict service remain. |
| SI-01.07 | Implemented | Native objective editor, progress/source inspection, restart persistence and stale edit/result rejection. |
| SI-02.01 | Partial | Roles/playstyle/equipment sets exist; no desired-development profile. |
| SI-02.02 | Partial | `CharacterPreparation`/conditional itinerary stages; no persistent milestone lifecycle. |
| SI-02.03 | Partial | Researched lookahead exists; no structured general capability forecast. |
| SI-02.04 | Partial | `GearAdvice` and separate desired roles; no multi-role retention/reservation entity. |
| SI-02.05 | Partial | Travel spending reserves exist; no shared item/material reservation ledger. |
| SI-02.06 | Partial | Journey lookahead/milestones are reasoning; no persistent development roadmap. |
| SI-02.07 | Missing | No development/forecast/reservation mutation tools. |
| SI-03.01 | Partial | Captured state/data tools/new intention revision; no full proposed strategic aggregate. |
| SI-03.02 | Partial | `ItineraryOpportunity` supports optional work; no general domain opportunity provider. |
| SI-03.03 | Partial | Quest/pin/route deduplication; no shared opportunity aggregator. |
| SI-03.04 | Partial | Contextual LLM priorities plus deterministic eligibility/budget gates; no weighted scorer. |
| SI-03.05 | Partial | Native routing and inline opportunities; no general geographical opportunity clusterer. |
| SI-03.06 | Partial | Action dependencies/conditional stages; no objective/milestone graph planner. |
| SI-03.07 | Partial | Lookahead and next milestones; no independently persisted horizon plans. |
| SI-03.08 | Partial | Event settling/pacing and `AutomaticRefresh`; no new outcome-based inference trigger authorized. |
| SI-03.09 | Partial | Stale-input rejection/route retention; effective session expiry now rejects late results too. |
| SI-03.10 | Partial | Structured itinerary, confirmation scope, persistence; no multi-horizon plan contract. |
| SI-04.01 | Partial | Advice/itinerary/checklist identity; no independent recommendation entity. |
| SI-04.02 | Partial | Manual/observed checklist states; no full recommendation lifecycle. |
| SI-04.03 | Partial | Source/eligibility/itinerary validation plus exact goal-review validation. |
| SI-04.04 | Partial | Route/marker/checklist reconciliation; no general recommendation supersession manager. |
| SI-04.05 | Partial | Paths/pins/manual checks/objective questions; no recommendation defer/dismiss actions. |
| SI-04.06 | Partial | Advice/checklist restoration; no first-class recommendation reconciliation. |
| SI-04.07 | Partial | New goal reasons/milestones; alternatives and timing remain unstructured. |
| SI-05.01 | Partial | `PriorityScheduling` readiness/blocking; no confidence-bearing context classifier. |
| SI-05.02 | Missing | No separate general severity/urgency recommendation model. |
| SI-05.03 | Partial | Consent/readiness/deferral gates; no recommendation intervention engine. |
| SI-05.04 | Partial | Persisted attempts/cooldowns/budgets; no notification-level budget model. |
| SI-05.05 | Partial | One itinerary/combined advice; no separate notification batching service. |
| SI-05.06 | Missing | No five-mode companion/session-mute policy. |
| SI-05.07 | Blocked in part | Depends on modes and resolution of the ADR 0062 behavioral-inference conflict. |
| SI-05.08 | Partial | Guidance/LLM diagnostics; no recommendation present/defer/suppress decision log. |
| SI-06.01 | Partial | Quest-phase/manual confirmations; no general multi-domain measurable outcome contract. |
| SI-06.02 | Partial | Captured/assessed sections retained; no recommendation-owned minimal outcome baseline. |
| SI-06.03 | Partial | Event deduplication/quest correlation; no general recommendation-outcome correlator. |
| SI-06.04 | Partial | Observed/manual completion distinct; no full outcome/causality classification. |
| SI-06.05 | Missing | No reservation-aware unintended-consequence evaluator. |
| SI-06.06 | Partial | Quest/checklist reconciliation; no cross-domain objective/milestone progress service. |
| SI-06.07 | Blocked in part | Explicit memory works; permanent preferences inferred from outcomes need authorization. |
| SI-06.08 | Partial | Runtime/token diagnostics; no complete acceptance/outcome/churn diagnostic model. |
| INT-01 | Partial | Existing orchestrator/new intention-to-plan-to-explanation path; full proposed loop absent. |
| INT-02 | Partial | Existing concurrency/replay tests plus expiry/provenance coverage; full new architecture absent. |
| INT-03 | Partial | Automated checks are separate from authenticated research/gameplay acceptance. |

## Dependency order for remaining work

1. Select the handover additions to adopt. Gameplay-derived permanent preference changes conflict
   with ADR 0062. Preserve retail-only support; historical mechanics in examples are not facts.
   Do not silently adopt suggested automatic adaptation, companion or tuning defaults.
2. The persistent objective identities/lifecycle and local management slice is now implemented.
   Reuse its ownership, original sources, validated graph and itinerary bindings for subsequent work;
   do not introduce a second objective store or promote model reasoning into progress evidence.
3. If weighted goals are selected, test normalization/locks before UI/model proposals. If development
   planning is selected, define shared resource reservations before sell/spend conflict resolution.
   Neither requires behavioral inference.
4. Link opportunities, milestones and outcomes to those shared IDs; retain the existing orchestrator,
   immutable request view, routing and authorization boundaries.
5. Add intervention modes/outcome reconciliation, then replay all handover scenarios. Additional
   inference triggers require a Product Owner decision, not an inference from the proposed diagram.

## First delivery verification

Asset preparation passed for pinned helpers/navigation resources and all seven public components.
Baseline Release build passed with no warnings/errors; baseline tests passed 1,146/1,146. The first
19 targeted strategy tests passed: original-wording persistence, scope/correction/expiry, exact coverage,
malformed action references, missing provider review, in-flight expiry/session-end rejection and local
explanation rendering. Final `dotnet test AzerothAICompanion.sln -c Release` passed 1,165/1,165 with no skipped
tests. Release builds completed with zero warnings/errors.

A self-contained `win-x64` single-file preview was published to a separate staging directory. Its
`--smoke-test` report returned `success: true`, including SQLite, WinForms, both official helper assets,
local routing and all seven public reference components restored into an empty data directory.
`providerRequestSent` and `visualCapturePerformed` were both false. The bundled public reference client
remains `Forever/1.60.1/71309`; original terrain provenance remains `Forever/1.60.1/71139`.
Source snapshots/build labels were not relabelled to manufacture a match. The preview is accompanied
by the corresponding source archive and notices; it is not an installed/deployed release.

Authenticated research and in-game smoke testing have not been performed. Fake providers prove
contracts/request boundaries, not model advice quality. No installed application was replaced/restarted.
