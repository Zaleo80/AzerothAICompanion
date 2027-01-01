# Gameplay model verification

Local development review • 1 January 2027

[Assessment design](adr/0152-gameplay-assessment.md) · [Character interests](adr/0153-character-interests.md) · [Edition coverage](gameplay-catalog.md)

## Comparison point

The starting branch was `codex/gradual-play-trends` at `b1f4c85` with local work for ADRs 0149–0151.
The commit alone cannot reproduce those changes. An existing Release test run on this workspace
finished with 3,441 passes in 13 min 41 s. Its executable had already been built when this work
started. Use this as a reference run only. There was no separate frozen copy of every uncommitted
file, historical request payload or historic SQLite page count.

The original 19 responsibilities are recorded in `GameplayCatalog.LegacyKeys`. Their consumers are:

| Responsibility | Consumer and compatibility check |
| --- | --- |
| Review and evidence | `AssessmentContract`, `AdviceCoverage`, `GameplayAssessment`, `ChatGptAdvisor`. Keep the old format reader and require complete grouped reviews for v2. |
| Candidate and cost | `StrategicOrchestrator`, `StrategicOpportunities`, `StrategicValidation`, `StrategicResponseFormat`, `GameplayCandidates`. Check identifiers, proof, eligibility and shared resources. |
| Session selection | `AdventureChoice`, `SessionMenu`, `ObservationEngine`. Keep the first choice, assess independent work and preserve the historical fallback. |
| Player intent | `GoalPreferences`, `PlayerObjectives`, `GameplayProgression`, `GameplayInterests`, `ActivityPreferences`, `PlayTrends`. Keep goal balance and behavioural evidence separate. |
| Saved advice, Chat and maps | `PlanLinks`, `CompactAdviceContext`, `TravelAdvice`, `ResearchMapPins`. Retain the same itinerary and distinguish selected work, passive benefits and private questions. |
| Quality and diagnostics | `TurnLinks`, `SelectionHistory`, `ModelComparison`, `LlmDebugForm`. Separate legacy and current totals and count each canonical domain once per turn. |

## Controlled cases

The [candidate fixtures](../tests/AzerothAICompanion.Tests/GameplayCandidateTests.cs) use distinct
client identities, fixed times, two goals and a limited supply of money. The following expectations
apply independently to each edition. Reviewable means there is enough evidence for comparison.
The assessment still checks the specific activity and the player’s readiness.

| Change to the fixture | Expected result |
| --- | --- |
| A dungeon and a raid with party evidence | Two reviewable activities under G04. |
| Add a hard raid exclusion | One dungeon remains. A broad PvE exclusion leaves neither. |
| Remove party observations with raids still excluded | The dungeon is conditional. No group or access is inferred. |
| Use an expired source, mismatched build, missing client or opposite edition | No compatible retained lead. |
| Two equally beneficial options with a narrower positive interest | The preferred option comes first. The original weights stay intact. |
| Repeat an action and claim the same reward in a second action | Two unique actions, 120 known seconds, 25 known copper with the other cost unknown. A subsequent claim of 350 after 300 adds 50. |
| Shorten the session to 75 seconds | The two actions no longer fit together. One still fits. |
| Reduce confidence and leave part of the cost unknown | Confidence and uncertainty survive comparison. No hypothetical reward is credited to inventory. |
| Prioritize learning a role over a collection reward | The qualitative milestone can win without recording progress. |
| Remove all weighted goals | A compatible activity can remain visible with no linked goals or weighted benefit. |

The marginal comparison is diagnostic. The original production score remains in place. Explicit
avoidances affect ordering and positive interests break ties. Broader changes to scoring need a
review of disagreements. Unsolicited discovery, account-wide planning and assignment to another
character remain deferred.

## Verification matrix

The suite names below refer to [the public tests](../tests/AzerothAICompanion.Tests).

| Check | Evidence | Limit |
| --- | --- | --- |
| T01 Taxonomy | GameplayCatalogTests and GameplayAssessmentTests cover identity, ancestry, original aliases, groups and support checks. | Changing a historic ID would need a new reader. |
| T02 Editions | GameplayCandidateTests, RetailSeparationTests and collector checks cover edition, missing client, change of build, restart and unsupported observations. | Fixtures cannot verify a running client. |
| T03 Timing | GameplayCatalogTests and GameplayCandidateTests cover planned, expired, unknown, scheduled and stale evidence. | A historical listing alone never proves current access. Check region and occurrence at assessment time. |
| T04 Eligibility | GameplayCandidateTests and PhaseOneStrategyTests cover group evidence, preparation, session limits, access and funds. | A party roster cannot prove willingness or successful entry. |
| T05 Activities | GameplayAssessmentTests, AssessmentContractTests and GameplayCandidateTests cover same-domain choices, repeated work, dependencies, shared outcomes and costs. | Independent mode and cycle IDs require supporting data. |
| T06 Goals | GameplayProgressionTests and GameplayAssessmentTests cover achievement, habit, aspiration and one shared objective with an inactive first goal. | Each character owns its own evidence. |
| T07 Preferences | GameplayInterestTests, ActivityPreferenceTests and PlayTrendTests cover levels, conditions, corrections, adaptation and exclusions. | Interpreting ambiguous language requires review by the player. |
| T08 Onboarding | CharacterOnboardingTests, PhaseOneIntegrationTests and GameplayInterestTests cover the example description, interest-only text, editing, cancellation, reanalysis and Done. | Fake responses prove the host contract. Language quality needs a separate signed-in trial. |
| T09 Recovery | GameplayInterestTests and SQLite integration tests cover old JSON, repeated saves, cancellation, resets, conflicting edits and older writers. | A changed profile from an older writer takes precedence. Downgrading is not guaranteed. |
| T10 Requests | Scheduling, Chat, navigation and assessment regressions cover existing triggers and retention. The grouped response fixture uses a single fake turn. | No inference is performed by candidate projection, editing or local map display. |
| T11 Presentation | ModelComparisonTests, NextStepChecklistTests and the map and WinForms regressions check a shared plan, independent benefits, observed confirmation and the absence of an advice status row. | Synthetic map evidence cannot establish route quality in game. |
| T12 Cost and contracts | RequestBudgetTests, AssessmentContractTests, GameplayCandidateTests and the protocol harness cover compact size, schema validation and bounded anonymous ranking. | The private engine and real provider latency require separate checks. |

## Local results

The public `./scripts/Test-Contributor.ps1` run completed on Windows with .NET 10.
All three collector API checks and 31 build storage checks passed. The Release build had
zero warnings and errors. All 3,498 tests passed with none skipped. The runner reported
13 min 37 s of test execution. The public synthetic protocol harness also passed.

After that build, two additional pilot cases and test-only size reporting were verified
with a focused Release run. All 26 cases passed, including 24 also present in the full run.
This covers 3,500 distinct test cases across the two runs. No product code changed between them.

The two-option pilot used one priced step, an independent alternative for the same activity
type and a synthetic cited location. The map lost its pin when evidence was withheld. Opening
the menu and preparing an alternative request left the accepted state unchanged. A subsequent
observed quest turn-in confirmed the step, with the original profile, choices and single charge
intact after SQLite reload. This local sequence issued zero provider calls, lookup bytes or
correction requests. The separate grouped wire tests used one fake advice turn per edition.

| Pilot | Strategy without candidate field | Same strategy with two leads | Profile before interests | Profile with two interests |
| --- | ---: | ---: | ---: | ---: |
| Forever | 6,136 | 7,122 | 869 | 1,219 |
| Retail | 6,138 | 7,124 | 869 | 1,219 |

Values are serialized UTF-8 bytes. The two leads cost 986 bytes with zero omissions. The
profile grew by 350 bytes. This isolates those fields on identical synthetic inputs. It does
not measure SQLite pages, the recovery copy, or the entire change against a previous binary.

The unchanged representative inputs in `RequestBudgetTests` used a fake provider. The
following sizes are UTF-8 bytes for each part of the current turn. Tool definitions are
measured separately from lookup results. Test durations come from the earlier and current
full-run TRX reports. Each is a single sample subject to warm-up and concurrent load.

| Request and inventory count | Input | Response schema | Tool definitions | Earlier ms | Current ms |
| --- | ---: | ---: | ---: | ---: | ---: |
| Advice 0 | 13,166 | 56,582 | 11,724 | 19.62 | 15.53 |
| Advice 80 | 19,299 | 57,427 | 11,724 | 24.95 | 18.14 |
| Chat 0 | 7,191 | 7,604 | 11,719 | 14.86 | 12.76 |
| Chat 80 | 12,403 | 7,604 | 11,719 | 18.98 | 15.08 |
| Navigation 80 | 4,956 | 3,213 | 1,568 | 75.50 | 9.43 |

Both advice requests stayed below the variable input target. Chat with 80 items exceeded
its 12,000-byte soft target by 403 bytes. Chat excludes the candidate field. Keep the
required inventory facts and review this sample before changing compaction. The earlier
run did not record per-field sizes, so no change in total provider bytes can be inferred.
The times do not establish an improvement in actual provider speed.

## Evidence review for the 78 audited combinations

The local source-only contributor run after [ADR 0154](adr/0154-gameplay-evidence.md)
used .NET SDK 10.0.405. The Release build had zero warnings and errors.
All 3,658 tests passed in 13 min 14 s with none skipped. The three API profiles,
31 build storage checks, synthetic release checks and synthetic Intelligence
protocol checks also passed. No live upload took place.

The TRX report matched all 78 CSV fixture IDs exactly once in the matrix theory.
The following groups are included in the full total.

| Group | Passed | What the check establishes |
| --- | ---: | --- |
| GameplayGapTests | 88 | All 78 routes, the two complete register totals, isolation across switches, intent, holds, exclusions and player event timing |
| GameplaySignalTests | 11 | Explicit preferences, corrections, manual confirmation and reuse of scoped observations |
| GameplayResearchTests | 5 | Reference identities, scope, omission counts and bounded lookup leads |
| GameplayResearchGateTests | 29 | Source binding for all 19 cases, field values, windows, journey duration, regional checks, reuse and expiry |
| GameplayProbeTests | 12 | Lua collector on synthetic clients with loaded, missing, filtered, conflicting or restricted inputs |
| GameplayProjectionTests | 8 | All 18 observation paths, compact advice projection, immutable lookups and separation of account and personal credit |
| GameplayGapsUseOneExistingTurn | 2 | One synthetic advisor turn per edition with the same stated interests |

Both edition variants of the existing session menu and restart pilot passed after
correcting a regression that discarded generic topic labels when model evidence
expired. Timed research and its private prerequisite still require fresh validation.

The earlier request measurements above predate this change. Using the same fixtures,
the new advice input measured 13,528 bytes without inventory and 19,661 bytes with
80 items. Each increased by 362 bytes. The corresponding response schemas measured
59,975 and 60,820 bytes. Tool definitions stayed at 11,724 bytes. Both advice
requests remained within the soft input target. These samples do not bound a
character with a full set of signals and research leads. Chat and navigation byte
counts were unchanged, including the 403-byte Chat overage with 80 items.

## Activation review

At the original baseline 129 of the 228 combinations had a possible observation or source,
21 were incompatible or planned and 78 had no route. [ADR 0154](adr/0154-gameplay-evidence.md)
adds 73 conditional routes, two exclusions and three holds. See the [fixture register](gameplay-gap-audit.csv)
for the original IDs and negative checks. The source register does not grant live access or authorize an
automatic lookup. The existing advice tool ceilings remain 64 calls, 16 KiB per reply and
256 KiB combined, with 16 KiB reserved for source checks when applicable.

A release decision still needs real client checks for both editions, a signed-in research turn
with observed search completion and valid citations, and review of model adherence, context cost
and ranking disagreements. No installation, public upload, account access or game interaction
is part of this verification.
