# Application audit and product alignment

Reviewed 5 December 2026 against the [product brief](project-brief.md) and accepted ADRs,
including ADR 0075 added to the checkout during the review. The product direction is coherent:
personal character context, actionable advice and corresponding map guidance already have
substantial implementation. The largest remaining opportunity is dependable agreement among
those outputs over a whole journey, with acceptance evidence of useful live advice.

## Scope and method

The audit inventoried application, addon, tests, development scripts and documentation; traced
production entry points and references; reviewed settings/migration, collection/import, event
scheduling, subscription research, persistence/memory, advice/checklists, map/routing, public
updates and portable delivery; and compared behavior with current decisions. This is a
cross-application code-path review and regression exercise, not a proof of every branch or
a new verification of every third-party/game fact. Pinned vendor assets were integrity-checked.

The checkout had no initial Git commit. A source comparison baseline was saved under
`.artifacts/application-audit-2026-12-05/before`. Concurrent ADR 0075 component-update changes
were preserved and included in validation; they are separate from the repairs below.
No installed addon, saved player data, authentication profile or opt-in was changed by the audit.

## Repaired findings

| Priority | Finding and consequence | Repair and regression evidence |
| --- | --- | --- |
| P1 | Native routing did not consistently honor disabled pathfinding. A local search could still run and publish geometry while the menu option was off. | Guarded the planner, research-needs check, asynchronous session and display. Disabling cancels pending native work and clears displayed/drawn projections while keeping sourced itineraries in character state. Tests exercise direct solving, cancellation and hiding a published route. |
| P1 | Progression pins could bypass research date/build checks. Raw retained advice pins and character research were combined without the eligibility checks already used by Chat annotations. | Plotting, native destinations, objective planning and research projections now require applicable character-owned, exact-client, bounded dated proof. Applied cited research retains its original timestamp locally. Unrelated advice cannot renew it; unsupported raw edits cannot override valid sourced coordinates. Historical identity remains separate for deduplication. |
| P2 | Native refresh preparation could queue navigation for unresolved destinations even though dispatch later refused it. This produced misleading pending work. | Cross-map classification now gates refresh preparation for both routing implementations. Expired, wrong-build, unowned and unproven pins cannot queue research. No new trigger or automatic retry was introduced. |
| P2 | Saving Settings with capture off cleared the independent context-import choice. Legacy settings without a defaults-version marker could overwrite an existing ChatGPT model selection. | Saved choices independently; preserved subscription selections regardless of the marker while still resetting retired providers once. Actual Save-button tests cover all capture/import combinations and migrations. |
| P2 | Unused addon advice/UI/batching code, a file inbox/desktop queue and a second request coordinator remained beside the active one-way collector and observation engine. Some tests validated only these retired implementations. | Removed the four unloaded Lua modules, file response/queue code, old coordinator, inbound reader/envelope, obsolete service script and unused route-message/citation helpers. Kept shared interfaces and necessary saved-data migration. Moved the offline rendering host into tests. Explicit addon updates back up and remove old package files. Active collector/engine tests continue to cover the real pipeline. |
| P2 | The removed personal-pin feature retained creation/read/delete APIs and recreated its table merely to empty it. Inert navigation reserve/access/cooldown/opportunity settings were still serialized. | Replaced the pin store with a narrow idempotent retirement migration. Removed unused navigation options; old JSON fields are ignored while enabled state and completed stops survive. Legacy-table tests seed SQL fixtures rather than shipping a retired feature to support tests. |
| P2 | CI directly published and uploaded an EXE without the established staged dependency smoke check or GPL corresponding-source package. | CI now uses the existing portable publish script and includes source and licensing artifacts. Hosted CI itself was not executed in this local checkout. |
| P2 | Concurrent native WinForms/RichEdit tests intermittently crashed the test host before assertions could finish. | Serialized test collections. A failed intermediate run reproduced the native crash; final validation uses the serialized suite. Routing fixtures now establish the dated evidence their scenarios depend on instead of relying on raw pins as proof. |
| P3 | The fallback navigation prompt still described steps 1–4, and `/ai stop` referred to the removed sharing setting. README/roadmap combined current functionality with incompatible historical release instructions. | Updated the prompt to the configured capacity, corrected the stop message, rewrote the current README/roadmap and preserved the complete previous README as historical release notes. |

Private pins with no remaining trustworthy proof are omitted from current plotting. Their advice
and historical records are retained; this does not schedule research. A later authorized assessment
or explicit refresh can obtain fresh evidence. Public reference maps/POIs and compatible learned
flight access retain their separate version rules.

## Functionality assessment

| Product area | Assessment |
| --- | --- |
| Subscription connection | One supported subscription route, official helper/keyring, independent model settings and fake button/callback tests match the intended portable product. Keep environment-key scrubbing and rejected API accounts; these are protective boundaries, not obsolete provider support. |
| Character context and freedom | Original player writing, scoped memory, separate hard settings, immutable request capture and independent Chat support personalization without turning behavior into preferences. A user-facing view of effective inferred memory is the main usability gap. |
| Advice quality | Preparation, current class training, group readiness, rewards/follow-ups and a shared budget are addressed in general prompts and structured response checks. Prompt-delivery tests do not establish that a real model consistently supplies useful, timely advice. |
| Text and map agreement | The same solver provides paths and travel directions, with local progression, independent Chat journeys and sourced endpoints. Numbered prose/name matching still connects several representations of the intended plan, making coherence harder to guarantee. |
| Whole-journey continuity | Persistence, event ownership, logout continuation, reload/login distinction and retained results are well represented in code and tests. Long scenario acceptance and representative in-game checks remain necessary. |
| Reference coverage | Public generations are bounded, atomic, attributed and reusable offline. Coverage gaps and model research gaps are different failure classes. More source rows alone do not prove a more useful journey. |
| Maintainability and efficiency | Migration code and the sourced-graph fallback have real remaining roles and were retained. Large prompt/UI modules, repeated projections and whole-character JSON persistence deserve measured refactoring as histories grow. |

## Recommended next work

### 1 Establish journey acceptance before expanding features

Build replayable scenarios spanning setup, useful advice, mapped preparation/objectives/return,
normal detours, transport, observed quest phases, revised preferences, independent Chat and
logout/restart. Verify a concrete next action, its useful reason, grounded destination, prerequisite
order, shared affordability and permitted completion proof. Include missing-source cases where
the correct result is partial guidance. Preserve existing automatic triggers and budgets.

Use the fake-provider suite for deterministic contracts, then separately sample authenticated
research and real in-game journeys. Record destination coverage, contradictions, premature or
obsolete reminders, unnecessary detours and research attempts per useful plan. Define acceptance
with the Product Owner rather than counting prompts, markers or tests as product success.

### 2 Make one structured itinerary the progression authority

Represent stable actions, their intent, quest IDs/phases, conditions/dependencies, sourced physical
destinations and shared preparation/spending together. Derive prose, checklist criteria, map
numbering and solver inputs from that accepted representation. Today these relationships are
spread across `AdviceSections`, `ObjectivePlan`, pins, navigation stops and regex/name matching
in `MainAdvice`; rewording and compound actions therefore need many reconciliation paths.

Start with an internal projection and comparison tests before changing provider schemas or saved
state. Keep observations, manual confirmations, conditional future stages and explicit Chat journeys
separate. Require the same journey to survive harmless rewording, character switches and restart.
This is proposed architecture for Product Owner review, not an implemented schema replacement.

### 3 Give players a local view of effective memory

Show active durable wishes, session constraints and goals alongside original wording, source,
supersession and expiry. Allow explicit correction/retirement with a preview of the resulting
context. This would make natural-language personalization inspectable over months of play.
Editing must remain local and must not alter hard settings, observations or the active plan.

### 4 Explain stalled guidance through compact operational status

Connect the existing reception, context-readiness, advice/navigation work and local route status
so the player can identify the next available manual action. Distinguish incomplete context,
an uncertain AI attempt, unresolved destinations and missing native terrain. Keep technical
details in diagnostics and avoid routine caveats or coverage prose in gameplay advice.
Do not add inference merely because an indicator becomes stale or a path is missing.

### 5 Profile long-lived storage, refresh and prompt costs

Measure UI refresh time, serialization/allocation, local solve/cancellation latency, database
growth and request tokens on representative histories. Whole-character state includes growing
event history and is repeatedly loaded/saved; map refresh also builds several overlapping
evidence projections. Separate durable append-only evidence from small current projections
only after measuring, with migrations preserving deduplication, pending events, original proof
and uncertain requests. Retain one immutable public generation per search.

Consolidate repeated prompt policy and large UI responsibilities behind those contracts, and
test live advice quality before lowering context or reasoning effort. Do not solve cost/latency
by increasing automatic frequency, dropping necessary evidence or adding named gameplay branches.

## Validation and delivery

Baseline: pinned assets prepared; the original default Release build passed with zero warnings
and errors; all 981 baseline tests passed. Subsequent validation used `-p:BaseOutputPath=bin-audit/`
after the application was opened from the default build folder and its lease blocked replacement.
The running application was left open.

Final validation passed:

- `scripts/Prepare-BundledAssets.ps1`: pinned assets prepared and verified.
- `dotnet build AzerothAICompanion.sln -c Release -p:BaseOutputPath=bin-audit/`: zero warnings/errors.
- `dotnet test AzerothAICompanion.sln -c Release -p:BaseOutputPath=bin-audit/`: 984 passed, zero failed/skipped.
- Staged `win-x64` self-contained publish and actual `--smoke-test` process: passed, including
  SQLite, bundled helper/tool host, native map/image decoding, routing, WinForms, onboarding,
  embedded collector files and generated visual codecs. No capture or provider request ran.
- Corresponding-source ZIP created and inspected for application sources, required licenses,
  pinned upstream source and absence of retired implementations.

Test results are in `tests/AzerothAICompanion.Tests/TestResults/audit-final.trx`; the staged smoke report
is `.artifacts/application-audit-2026-12-05/published-smoke.json`. Automated checks use temporary
stores, fake providers/HTTP/game APIs and generated images.
In-game collection, authenticated live research, hosted CI and a clean Windows machine check
were not performed by this audit. No installed executable or addon was deployed.
