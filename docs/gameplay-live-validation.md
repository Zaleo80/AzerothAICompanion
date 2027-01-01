# Gameplay validation with saved observations and signed-in models

1 January 2027 · [Per-combination results](gameplay-live-validation.csv) · [Original register](gameplay-gap-audit.csv) · [Earlier automated checks](gameplay-verification.md)

## Initial run

**Decision — keep the new model in validation.** Both onboarding drafts and both Chat
answers succeeded. Only two of four full advice requests produced an applicable plan.
The failures occurred in different validators after several minutes of model work.
This sample identifies failure modes. It is too small to estimate a production success rate.

## What ran

Both installed builds matched their respective exports and catalog keys. The clients
were closed. The exports dated 25 December came from collector 0.9.6 and lacked the
new activities.gameplay payload. No installation, game input or live capture took place.

A local .NET 10 harness imported one real export per edition into an isolated in-memory
ObservationEngine. Baseline runs restored the matching preferences, objectives, player
memory and navigation options from read-only storage. Previous advice and conversation
history were omitted. The scenario runs started from a fresh description. The harness
used the managed Core and Bridge components, the locally available pinned worker and
the signed-in subscription advisor. Changes stayed in test state. Raw diagnostics
remain private. No player profile, installed executable or addon was updated.

Eight requests ran in pairs. Auto selection used gpt-6.2-sol for Chat and
gpt-6.3-astra for the other requests. Times are rounded model diagnostic durations,
including tool work. Search and lookup counts are logged operations. The citations
column counts sources returned with successful receipts after observed web research.
Rejected proposals had no accepted receipt.

| Edition and test | Result | Seconds | Searches | Local lookups | Citations |
| --- | --- | ---: | ---: | ---: | ---: |
| Forever onboarding | Valid draft | 29 | 0 | 1 | — |
| Retail onboarding | Valid draft | 29 | 0 | 1 | — |
| Forever Chat | Applied | 29 | 2 | 2 | 5 |
| Retail Chat | Applied | 31 | 3 | 1 | 4 |
| Forever saved preferences | Rejected | 515 | 51 | 37 | — |
| Retail saved preferences | Four steps | 309 | 32 | 41 | 18 |
| Forever new preferences | Two steps | 373 | 26 | 35 | 20 |
| Retail new preferences | Rejected | 265 | 24 | 31 | — |

## What the saved profiles establish

The [CSV](gameplay-live-validation.csv) joins GameplayEvidence.Outcomes to all 78
original fixture IDs by exact edition, version, build and element. Two Forever
profiles covered 41 rows each and three Retail profiles covered 37 each, giving
193 profile checks. A separate Forever bank character produced zero candidates.

Intent, Observed, ManualCredit and ObservedCredit count profiles with that signal
before the LLM runs. Mechanic and Eligibility are evidence states in those profiles.
Unknown leaves the question open. A zero in Intent says nothing about preferences
still expressed only in prose. The five ordinary profiles produced 91 to 170
candidates each across the entire catalog.

| Edition | Baseline findings for the 78 rows |
| --- | --- |
| Forever 1.60.1.71619 | Both profiles supplied specialization and collection observations plus Legacy achievement credit. Two modes were excluded and two concepts held. |
| Retail 12.1.7.71586 | All three profiles supplied collection observations. Supply crates stayed on hold. |

Four distinct combinations had observations or recorded credit. None had anchored
eligibility in the saved strategy. The register also includes 25 intent routes,
19 research routes and 18 new collector probes. Fresh input is needed for those
checks. The eight requests sampled this behavior across editions. They do not
constitute 78 live gameplay trials.

## Advice quality

**Onboarding.** Both models received the same single Dutch description of a relaxed
solo session. Both preserved the wording and extracted the same seven weights.
One nearby quest had +3, toys and personal achievements +2 each, an open Darkmoon
Faire +1, and rated arenas, rated battlegrounds and duels −1 each. The absolute
duel prohibition also survived separately. The expired group appointment disappeared.
Forever combined the two rated preferences into one suggestion. Retail split them.

**Chat.** The same twenty-minute solo question tested one immediate action and three
edition-sensitive alternatives. Forever chose Healing Light. The observed rank, free
point, cost and purchase flag agreed. Its wording generalized the 4% effect beyond
the three spells named in the tooltip. The [Forever PvP guide](https://www.wowhead.com/forever/guide/pvp-overview-ranking-rewards)
supports excluding rated arenas. The categorical pet battle answer exceeded the
catalog's hold. Retail correctly calculated seven rescues from 13 of 20 in the
[current quest area](https://warcraft.wiki.gg/wiki/Scared_Civilian). It preserved
uncertainty about pet readiness. A leaderboard is weak evidence for a specific
entry level. Source counts alone cannot settle eligibility.

**Retail saved preferences.** The neck swap matched bag, slot, item identities and
stats. Burden of Power was conditional on keeping the current build. Both rescue
progress and the remaining Gloomstress objective matched the quest log. Flight
discovery ranked first in the profile. The internal review deferred it because
access to the flight point was unconfirmed. The steps omitted that explanation.
All four steps linked to goals but omitted element and activity IDs. No new map
pins were returned. The wording assumes existing markers are usable.

**Forever new preferences.** Both steps used Quests / CompleteQuest. Four of ten
Young Panthers had been defeated. The remaining six, equipped two-handed mace,
conditional turn-in and two map pins fit the export and the
[Forever quest record](https://warcrafthub.com/forever/quest/190-panther-mastery).
The hunt and hand-in are close together. The plan did not establish the travel
time from Darkshire into Stranglethorn Vale. Both steps scored only against the
longer-term achievement goal. The session wish shaped the plan but is hard to
trace in the contribution scores.

**Controlled evidence.** The new-profile runs kept the real quest and equipment
data and added synthetic region, guild, duel-end and toy ownership records. Retail
also received account-only achievement credit and an expired order. The projected
evidence distinguished a duel ending from a win, ownership from usability and
account credit from personal progress. The expired order was absent. Both drafts
avoided duels, rated play and an unconfirmed event visit. Only the Forever draft
reached application. These injected records exercise downstream handling only.

## Rejections and next checks

1. **Forever saved preferences.** Replaying the exact identifier check in
   [GameplayAssessment](../src/AzerothAICompanion.Core/GameplayAssessment.cs)
   isolated one invalid selection out of seven. Healing Light paired the Talents
   review key with Specializations, whose key is CharacterDevelopment. The other
   six matched. Constrain the model to valid combinations from the catalog and
   retain strict validation. Include the failing field in local diagnostics.
2. **Retail new preferences.** The G01 Talents basis ended with an unfinished
   reference containing U+1D7E3. Its 160 Unicode scalar values occupied 161 UTF-16
   units. [AssessmentContract](../src/AzerothAICompanion.Core/AssessmentContract.cs)
   rejected it as an incomplete domain. Offline replay reproduced the failure.
   Replacing only the mathematical digit with an ASCII 1 in a copy cleared the
   expansion check. Full acceptance was not tested on that copy. Align the length
   rules, test both boundaries and separately check incomplete references.
3. **Latency and ranking.** First advice inputs measured 127,199 and 120,149 bytes
   for Forever and 89,933 and 91,399 for Retail, saved then new preferences.
   The rough estimates of 30,000 to 42,400 tokens exceeded the 10,000 soft target.
   The new gameplay evidence occupied under 2% of both baseline inputs. Measure
   quest planning, development, observations, journey rules and repeated lookups
   before reducing evidence. Repeat the two failed cases as isolated regressions.
   Check session constraints, travel and visible reasons for deferring top goals.

## Verification boundary

The Release Core build passed with no warnings or errors. The isolated harness
reported two assembly version unification warnings and completed under .NET 10.
The full build with the local worker stopped at the native worker publication
privacy check. The match needs separate investigation before packaging. No
package was approved or distributed. The earlier contributor run is documented
separately. This session did not rerun the full suite.

Fresh collector observations on both clients, automatic triggers, map rendering,
actual access, quest completion and real travel times remain unverified. No
automatic retry was made for either rejected plan.

## Follow-up after the contract changes

The [advice contract update](adr/0155-advice-catalog-selection.md) was tested
with the same exports, saved preferences, synthetic cases, model selection
and in-memory harness. The signed-in checks used a local .NET 10 Core build
with the already cached, hash-verified worker. No software was installed.
An initial integration error addressed the wrong branch of the session menu
schema and stopped four local preparations before a provider turn. The menu
binding was corrected before the four advice turns below. No automatic retry
or additional inference trigger was added.

Both onboarding descriptions were preserved. The seven weights matched the
first trial, with a separate absolute duel constraint. Both runs now returned
seven suggestions. The 31 and 46 second draft times are recorded for context.
There was no change to the onboarding time allowance or analysis depth.

Chat succeeded on both builds with observed research. Forever took 32 seconds
and returned four sources. The proposed Copper Rod matched the learned recipe,
hammer and one required bar out of six carried. The categorical pet battle
statement still went beyond the local hold. Retail took 39 seconds and returned
five sources. It computed seven remaining rescues and distinguished a collection
from a usable battle team.

### Full advice

Model diagnostic durations exclude local startup. Each paired sample uses one
previous and one new request. Timing includes generated output and tool work.
Counts in the last three columns refer to the new requests.

| Edition and profile | Input bytes before → after | Seconds before → after | Result | Searches | Lookups | Sources |
| --- | ---: | ---: | --- | ---: | ---: | ---: |
| Forever saved | 127,199 → 111,014 | 515 → 579 | Applied | 66 | 43 | 38 |
| Retail saved | 89,933 → 81,204 | 309 → 379 | Applied | 43 | 43 | 22 |
| Forever new | 120,149 → 104,148 | 373 → 421 | Applied | 33 | 29 | 27 |
| Retail new | 91,399 → 82,578 | 265 → 282 | Applied | 28 | 29 | 18 |

**Forever saved.** The previous mismatch disappeared. Healing Light expanded to
Talents / Talents / ChooseTalent. All nine activities across seven steps had
an element, an activity and positive goal links. The four dungeon quests,
six bars for the conditional belt craft, and remaining six panthers and four
tigers agreed with the export. Group recruitment and later access still require
confirmation. No travel or combat was performed.

**Retail saved.** All five steps now had an element and goal links. Two had
activity IDs. The other three used the bare element for a carried item swap
and two checks in the game UI. The itinerary included the leading flight
discovery goal. Both named flight points are criteria for
[Midnight Flight Master](https://www.wowhead.com/achievement%3D61859/midnight-flight-master).
The advice asked the player to inspect the achievement first. Reachability
in the current phase and personal credit remain unverified.

**Forever new.** The hunt and the conditional hand-in now have distinct
CompleteQuest and TurnInQuest activity IDs. Both link to the achievement goal.
The model kept one quest, deferred the tiger hunt and supplied three pins.
It avoided duels and an out-of-window event. The two destination sites are near
one another. The approach from Darkshire still lacks a measured duration.
Both action durations remained unknown.

**Retail new.** Replaying the original 160-code-point answer unchanged passed
review expansion. In the new turn, the gear comparison matched the item slot and
stat deltas. The local quest action matched the remaining count and the carried
flask described by [The Hour of Need](https://warcraft.wiki.gg/wiki/The_Hour_of_Need).
The two-step plan supported the objective. It did not include a separate hand-in.
The session wish appeared in the journey review and the enduring achievement
goal in the scores. No active event visit or duel was proposed.

### Interpretation

All eight signed-in requests completed, including four applicable advice plans
with observed research. The five stored profiles also reproduced all 193 checks
in the [78-row register](gameplay-live-validation.csv) without changes. Neither
export contained the new collector payload. The conditional availability of the
18 probe routes therefore remains unverified in a live client.

The four initial advice payloads shrank from 428,680 to 378,944 UTF-8 bytes
in total (11.6%). The shared work enum added roughly 2.0–2.4 kB per schema.
The estimated first text context including the contract decreased in all four
cases. Inputs still exceeded the soft target. Summed diagnostic time increased
from 1,462 to 1,662 seconds (13.7%). This sum compares individual requests
and differs from wall time because editions ran in parallel. Search operations
rose from 133 to 170, lookups stayed at 144, and generated output grew from
58,394 to 64,960 tokens. All four requests took longer. One run per condition
cannot separate the effects of the changes, model variance and service load.
There is no demonstrated latency improvement. These cold assessments also do
not measure an incremental in-game update on an existing conversation.

### Automated verification of the follow-up

The source-only contributor run with .NET SDK 10.0.405 built without warnings
or errors. All 3,664 tests passed in 13 minutes 38 seconds with none skipped.
The result file contained exactly one passing theory case for each of the 78
fixture IDs, all 12 collector probe tests, and the two projection cases covering
six Forever and twelve Retail paths. The collector release simulations, API
profiles, 31 storage checks and synthetic Intelligence protocol checks passed.
This run did not include worker packaging or resolve the earlier native worker
publication check.
