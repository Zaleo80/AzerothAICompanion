# Phase 1 strategic intelligence — version 0.8.1

Implementation ledger for the Product Owner's complete-Phase-1 request, updated 2026-12-07.
The original handover is design input. ADRs 0088/0089 supersede the original presentation and three Windows flags. ADR 0087 records the explicitly authorized exceptions to
ADRs 0062/0078, the mandatory sequential onboarding and the unchanged gameplay/request boundaries.
The example progression diagram is illustrative: it is not a level-based preference curve.

## Product flow (simplified by ADR 0088)

1. **Describe:** one description with an optional editable example, never a default.
2. **Analyse:** automatically identify goals and complementary ideas in one private setup request,
   with a spinner. Failure offers explicit retry or manual entry; it never creates retry loops.
3. **Your goals:** initially included candidates; remove unwanted items or add manually. Internal types
   and character-only scope are hidden. Firm limits remain constraints independent of goal weights.
4. **Balance:** exact 100% budget and optional locks, retaining currently adjusted weights on reopening.
5. **Your companion:** combined behaviour/adaptation choices, initially Proactive and Automatic.
6. **Done:** review and the only save action. Original profile history, notes and settings are retained.

Character contains the selector, Preferences and Advanced settings. Advanced tools remain available in
one dialog. ChatGPT contains Settings / Sign in. Help contains Feedback, Bug report, GitHub Sponsors,
About and Debug. Both Help and About link to [GitHub Sponsors](https://github.com/sponsors/Zaleo80).
Feedback and Bug report open the corresponding public GitHub forms in the default browser.
The app sends no player data or logs. Users review and submit their own reports on GitHub.
ADR 0089 removes
the coordinate grid and enables the three Windows companion flags permanently without switches.

The ongoing Gameplay profile window exposes the same balance/selection controls, session focus/mute,
preference history with an actual recorded-version chart, restoration, development wishes, roadmap,
gear retention, resource reservations, recommendation feedback, proposals and diagnostics.

## Architecture and boundaries

The existing authorized provider request owns one immutable game-data and strategic view. Allowlisted
tools can read it or stage typed proposals. Thread/turn/call ownership, bounded arguments/results,
idempotent call IDs and cancellation apply to both tool families. Only a successful current response
may publish proposals; primary objective edits and new ambitions require player review. Setup tools
return only a private draft. Development/research proposals retain source hashes, original dates,
applicability and citations; cached content cannot be changed under an old source hash.

Shared player state is a versioned singleton in embedded SQLite. Character weights replace the shared
budget; hard constraints combine. Shared and selected-character writes use one transaction. Explicit
local edits use optimistic concurrency. Existing settings/opt-ins and unknown facts are preserved.
Session focus/wishes expire without rewriting lasting weights. History distinguishes player edits,
approved/rejected proposals and bounded adaptation, and restoration respects current locks.

Automatic adjustment requires the selected mode, confidence >= 0.8, at least three independent
available/non-prerequisite evidence sources across at least two sessions, including explicit feedback.
Every changed goal stays within 200 basis points by default, including redistribution. Large/ambiguous
changes remain proposals. Session boundaries, new unlocks, readiness and missing opportunities alone
cannot change importance. Explicit exclusions, locks, hard constraints and application settings cannot
be adapted. Preference maintenance never creates an AI request.

Seven domain adapters share the opportunity contract and deterministic ranking/constraint/resource
gates. The existing LLM interprets gameplay and trade-offs; no named class/quest/profession strategy
was added. Selected opportunities bind to the existing accepted itinerary, its goals and map keys.
Immediate/session/upcoming/long-term horizons and development milestones share those objectives.
Geographical groups use sourced map identities; the existing native solver chooses travel, without
inventing proximity or a second route authority. All selected actions share known gold/material costs.
Unknown fares/costs remain unknown. Accepted reserves protect resources even when their original
research expires; acceptance is intent, not renewed research. Legacy travel reserves migrate with
original provenance and can be explicitly released. Future-role gear findings remain separate from
current leveling suitability and cannot authorize selling reserved items.

Recommendations retain identity, lifecycle, rationale, alternatives, goals, expected results, severity,
priority and minimal original baselines. Presentation is separate from assessment. Deferred publication
keeps the previous advice/panels/map together; changed goals or substantive observations invalidate it.
Context, mode, mute, cooldown and hourly presentation budgets gate unsolicited output, batching one
plan's related steps. Explicit questions remain available. No extra inference trigger was added.

Quest, equipment, bag space, talent, recipe, learned-flight, gold and navigation result contracts are
supported. Positive learned observations do not make missing entries unlearned. Staged talents and
stale sections cannot establish new results. Quest evidence accumulates across imports and deduplicates
by original event identity. Navigation confirmation reuses the explicit local completion boundary;
no new coordinate-to-strategic inference or game completion is introduced. Manual completion remains
PlayerConfirmed. Observed success remains CausalityUnknown. Silence is unknown; explicit dismissal can
record NotFollowed. The explicit local failed-attempt action records Unsuccessful/PlayerConfirmed,
without checking the goal or fabricating a gameplay failure. Reserved-resource loss can coexist with a successful bag-space result without
claiming a sale or a cause. Objective criteria and milestones retain their separate evidence rules.

## Task ledger

Integrated means implemented in the existing application. Verification below is engineering evidence
from fake providers, synthetic observations, temporary persistence and native UI controls; it does not
claim real gameplay or authenticated model quality.

| Task | Status | Implementation / evidence |
|---|---|---|
| SI-00.01 | Integrated | `GoalPreferenceProfile`, exact integer weights, provenance and character persistence. |
| SI-00.02 | Integrated | Private literal-quote goal extraction through `strategy_propose_goals`; manual alternative. |
| SI-00.03 | Integrated | Automatic complementary ideas, initially included in the editable character-only list; Done confirms. |
| SI-00.04 | Integrated | Simple onboarding `GoalListEditor` add/remove; advanced selection retains types and provenance. |
| SI-00.05 | Integrated | `GoalBalanceEditor` sliders/numeric shares and exact total. |
| SI-00.06 | Integrated | Exact locks, including all-locked/single-goal edge cases. |
| SI-00.07 | Integrated | Largest-remainder allocation, stable ties; randomized integrity tests. |
| SI-00.08 | Integrated | Goal/objective/mandatory/constraint/session taxonomy; hard filtering before scores. |
| SI-00.09 | Integrated | Stable shared player identity, character budget replacement, expiring session focus. |
| SI-00.10 | Integrated | Five persisted modes in onboarding and ongoing profile UI. |
| SI-00.11 | Integrated | Contextual explicit-feedback/outcome/session evidence, availability/prerequisite distinctions. |
| SI-00.12 | Integrated | Existing requests evaluate bounded proposals against immutable known evidence IDs. |
| SI-00.13 | Integrated | Manual/suggest/automatic gates, caps, confidence, locks and multi-session evidence. |
| SI-00.14 | Integrated | Before/after history, reasons, evidence, approval/rejection and lock-aware restoration. |
| SI-00.15 | Integrated | Read/proposal/session tools, request ownership and local validated commands. |
| SI-00.16 | Integrated | Gameplay profile selection/balance/modes/history/chart/session controls. |
| SI-00.17 | Integrated | Effective planning profile and deterministic weighted ranking; different-profile replay. |
| SI-00.18 | Integrated | `PhaseOneStrategyTests`, onboarding/native controls, scope/history/adaptation regressions. |
| SI-01.01 | Integrated | Persistent versioned objective/source/criteria/progress ledger. |
| SI-01.02 | Integrated | Hierarchy/prerequisites, foreign/missing reference and combined cycle rejection. |
| SI-01.03 | Integrated | Validated lifecycle, unblock, source/session pause and distinct completion sources. |
| SI-01.04 | Integrated | Confirmed structured selection, source-linked acceptance, temporary wishes and legacy migration. |
| SI-01.05 | Integrated | Immutable read, validated edit/block/dependency/subordinate proposals, explicit acceptance. |
| SI-01.06 | Integrated | Mandatory/objective constraints, priorities and shared gold/item/gear reservations. |
| SI-01.07 | Integrated | Objectives editor, optimistic edits, restoration and stale-request rejection. |
| SI-02.01 | Integrated | Development profile uses observed character context plus desired roles/builds/ambitions. |
| SI-02.02 | Integrated | Sourced milestone prerequisites, cycle rejection and deterministic readiness assessment. |
| SI-02.03 | Integrated | Capability forecasts require applicable evidence; model-only readiness remains unknown. |
| SI-02.04 | Integrated | Six gear-retention classifications and future-role resource protection. |
| SI-02.05 | Integrated | Accepted/proposed reserves, deterministic carried/spendable quantities and route budgets. |
| SI-02.06 | Integrated | Persistent flexible roadmap, milestones, horizons and goal-result reconciliation. |
| SI-02.07 | Integrated | Bounded development/resource lookup/proposal tool and local profile/milestone/reserve commands. |
| SI-03.01 | Integrated | `StrategicOrchestrator.Context`, immutable sources, versions, uncertainty and profile scope. |
| SI-03.02 | Integrated | Seven domain adapters share `StrategicOpportunity`. |
| SI-03.03 | Integrated | Source-aware opportunity aggregation and stable deduplication. |
| SI-03.04 | Integrated | Deterministic constraint-first scoring, confidence/time/economic trade-offs and resource gates. |
| SI-03.05 | Integrated | Sourced map groups plus existing combined native routing; no invented proximity. |
| SI-03.06 | Integrated | Dependency ordering, cycle/block checks and shared budget selection. |
| SI-03.07 | Integrated | Four planning horizons trace to objectives and development milestones. |
| SI-03.08 | Integrated | Existing major-event/manual scheduler reused; outcome/local edits add no inference trigger. |
| SI-03.09 | Integrated | Stable identities, current-input guards and retained previous presentation. |
| SI-03.10 | Integrated | Versioned strategic plan projects the accepted itinerary rather than replacing it. |
| SI-04.01 | Integrated | First-class recommendation, goals/step/plan identity and typed expected results. |
| SI-04.02 | Integrated | Strict lifecycle, deferral, dismissal, expiry, invalidation and supersession. |
| SI-04.03 | Integrated | Source, goal, client, session, resource and itinerary validation before publication. |
| SI-04.04 | Integrated | Semantic action/criteria identity, duplicate suppression and invalidated-episode revalidation. |
| SI-04.05 | Integrated | Local destination display, accept/start/defer/dismiss/confirm and explicit failed-attempt controls. |
| SI-04.06 | Integrated | SQLite/JSON restoration and current-context reconciliation. |
| SI-04.07 | Integrated | Stored rationale, weighted alternatives, timing, goals and outcome inspection. |
| SI-05.01 | Integrated | Confidence-bearing combat/dead/instance/interaction/travel/world/logout/unknown classifier. |
| SI-05.02 | Integrated | Separate priority, severity/urgency and explicit-request treatment. |
| SI-05.03 | Integrated | Deterministic present/defer/suppress/discard policy. |
| SI-05.04 | Integrated | Persisted presentation cooldown/hourly budget separate from AI-attempt budgets. |
| SI-05.05 | Integrated | Related accepted-plan actions share a presentation batch. |
| SI-05.06 | Integrated | All modes, bounded session mute and explicit-request bypass. |
| SI-05.07 | Integrated | Shared adaptation service preserves explicit overrides and mode-independent weights. |
| SI-05.08 | Integrated | Deduplicated intervention decision/reason/context diagnostics. |
| SI-06.01 | Integrated | Eight outcome kinds, with navigation retaining the existing local/manual boundary. |
| SI-06.02 | Integrated | Relevant pre-action facts, hashes, original section dates and protected-resource baseline. |
| SI-06.03 | Integrated | Character/client/session/time correlation and cumulative idempotent proofs. |
| SI-06.04 | Integrated | Observed/manual/causal distinctions; no failure from silence or ordinary deviation. |
| SI-06.05 | Integrated | Item/gold reserve loss alongside intended results; no invented cause. |
| SI-06.06 | Integrated | Existing objective proof/checklist rules and linked milestone progress. |
| SI-06.07 | Integrated | Dated contextual outcomes feed bounded preference evaluation; no model retraining. |
| SI-06.08 | Integrated | Plans, duplicates, presentations, outcomes and unknown/rejected results; existing token/request diagnostics retained. |
| INT-01 | Integrated | Objective → opportunity → shared plan → recommendation → presentation → result replay. |
| INT-02 | Integrated | Scope/migration/restart/concurrency/cancellation/duplicate/out-of-order and UI tests. |
| INT-03 | Engineering verified | Full suite and clean-data published portable smoke passed. Live acceptance remains separate. |

## Acceptance evidence and remaining live checks

`PhaseOneStrategyTests` and `PhaseOneIntegrationTests` exercise normalization, scoping, different-profile
priorities, resources, dependencies, all modes, context deferral, outcome correlation, stale responses,
private setup extraction, tool ownership/idempotency/cancellation, source integrity, forecast uncertainty
and native control saves. Existing objective, routing, observation, provider/OAuth and pacing suites
remain required. The six wizard stages are rendered and inspected separately.

The fourteen handover scenarios map to these contracts: coordinated resource/route planning;
future-role gear protection; existing major-event unlock reassessment; dungeon deferral without failure;
SQLite restoration; reserved-item contradiction rejection; bounded contextual adaptation; incompatible
or unsupported source rejection; randomized exact sliders; all five modes; expiring session focus;
duplicate/out-of-order/slow-request replay; auditable restoration; and causally uncertain success.
Synthetic fixtures verify the application contract, not whether an LLM actually gives good live advice.

## Previous release verification: version 0.8.0

Historical verification for the earlier seven-stage build:

- Explicit public-reference preparation succeeded for all seven components, retaining original source
  builds/dates/hashes, followed by `scripts/Prepare-BundledAssets.ps1` verification.
- `dotnet build AzerothAICompanion.sln -c Release` succeeded. The final compilation had no code warnings/errors.
  An earlier compilation retried a transient OneDrive file lock successfully.
- `dotnet test AzerothAICompanion.sln -c Release` passed **1,243 / 1,243**, with zero failures/skips. The final
  run took 4 minutes 6 seconds; report: `phase1-0.8.0-final.trx`.
- Native UI previews of all seven stages and the ongoing profile were rendered and inspected. Tests
  exercise the real buttons, private-draft cancellation, selection confirmation and preserved modes.
- Self-contained `win-x64` publish succeeded in `artifacts/phase1-0.8.0`. Its standalone `--smoke-test`
  returned `success`, `strategicIntelligence`, `sequentialOnboarding`, `persistentObjectives`, SQLite,
  WinForms, local routing and bundled-reference checks all true, from an empty data directory.
- The smoke check sent no provider request and performed no visual capture. The bundle targets
  `Forever/1.60.1/71309`; original native terrain remains labelled `Forever/1.60.1/71139`.
- Executable SHA-256: `1a42f3d3be37033f7bdcfb49190f20e89a1e20a1b52be8444a3be4a9f4b252ab`.
  The adjacent checksum file is authoritative and is verified during packaging.
- The release includes GPL corresponding source, original upstream source, LICENSE and third-party
  notices. Bundled collector version is 0.6.36; no addon installation was performed.

Authenticated research and in-game smoke testing have not been performed. Synthetic tests do not
establish live advice quality. No separate deployment or automatic restart was performed; ordinary
workspace Release build outputs were refreshed after the owner closed the app. No credentials/player
state enter the source archive or public-reference bundle.


## Simplified release verification: version 0.8.1

- Explicitly prepared and validated all seven public components for Forever/1.60.1/71309, retaining
  original evidence, source snapshots, attribution and unknown publisher builds. The bundle archive
  SHA-256 is af9d28376511c0bec0db4a2e7ce5971718332d3ad4e9eacc0900b3f9c0c56f0f.
- Prepare-BundledAssets.ps1 verified pinned official helpers, codecs, addon assets and references.
- Release solution build succeeded with zero warnings/errors. An isolated artifacts path keeps the
  installed single-file output untouched until deployment.
- Release tests passed **1,246 / 1,246**, zero failures/skips, in 3 minutes 55 seconds. Report:
  artifacts/simplified-validation/results/simplified-final.trx. Providers and captures are fakes.
- All six native stage previews were rendered and inspected. Tests exercise one-field input,
  automatic explicit/complementary analysis, busy spinner, manual add/remove, exact balance, current
  weights/modes on reopening, legacy prose consolidation, cancellation/late results, failure without
  retry loops, private analysis without prose rewrites, final save and the requested menus.
- Self-contained win-x64 publish and standalone dependency/SQLite/WinForms/reference smoke passed
  in artifacts/simplified-0.8.1. sequentialOnboarding, strategicIntelligence and persistentObjectives
  are true. This check made no provider request or screen capture.
- Final staged executable SHA-256: 23dd0754862aff7a64b809743c85676e97bc9b876f1138a2d12655f95f4fac8b.
- The installed addon remains 0.6.36; all 11 installed files match the release source. No addon change
  is required for these Windows UI changes.
- Deployment retains the existing data/configuration paths and authentication profile reference.
  A private, hash-verified backup contains the database, settings, SavedVariables and previous EXE;
  it excludes authentication contents. Check the executable is closed immediately before atomic
  replacement, verify protected files are unchanged, then launch with the original --config path.

Authenticated goal analysis/research and an in-game smoke test remain separate player acceptance
checks. Synthetic tests validate application contracts, not actual LLM advice quality. Private state,
authentication contents and diagnostic backups are excluded from the release source/reference bundles.


### Final caption correction and installation status

The full 1,246-test run preceded the final caption-only correction. The subsequent affected guidance,
objectives, navigation, onboarding, menus, memory and per-character AI suites passed **131 / 131** in
12 seconds (chatgpt-menu-captions-final.trx). The final Release build had zero warnings/errors and its
republished standalone smoke check passed. All menu references now use ChatGPT, Preferences and
Advanced settings; removed Connection details is no longer offered in guidance hints.

The first simplified 0.8.1 executable (SHA-256 7504ff4b1cafb73d7d890c3d5df8e08dccd98e040362b845c2e93c5d540a1024)
is installed and running with the requested six stages, menus, always-enabled flags and removed grid.
The Product Owner stopped Computer Use with the physical Escape key during the final desktop check.
Desktop automation stopped; the final caption-only executable remains staged in artifacts/simplified-0.8.1
rather than replacing an open single-file bundle. Its source archive and checksum describe that final
staged executable. The installed archive/checksum still correspond to the running executable.

A read-only comparison after launch confirmed both characters' preferences, notes, memory, manual
conversations and profile history are preserved, as are SavedVariables. No further desktop actions or
forced shutdown were performed after Computer Use was stopped. Authenticated AI goal analysis and
in-game acceptance were left for the player.
