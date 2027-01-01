# 0154. Separate player intent, public mechanics, eligibility and credit

Local implementation for Product Owner review, 1 January 2027. Extends ADRs 0090–0092,
0129, 0134 and 0152–0153. The [original gap register](../gameplay-gap-audit.csv)
is the test baseline. The [source review](../gameplay-gap-audit.md) records the meaning
and rejection example for each ID. The [catalog](../gameplay-catalog.md) contains the totals.

## Decision

Keep all 114 element IDs under the existing 14 domains in both editions. Resolve the
edition, version and build from captured context. Each audited element has one primary
verification route. A character can have intent without the mechanic being available.
A supported mechanic can be inaccessible. Participation, personal completion, account
credit and manual confirmation have different meanings.

| First verification route | Forever | Retail | Effect |
| --- | ---: | ---: | --- |
| Player intent | 13 | 12 | Use scoped statements, goals and corrections. Preserve conditional wording and avoidances. |
| Existing observations | 7 | 4 | Link compatible records to a particular target and observation time. |
| Public research | 11 | 8 | Require current sourced content and a captured private prerequisite for typed opportunities. |
| API observation | 6 | 12 | Export bounded facts from supported public reads under activities. |
| Hold | 2 | 1 | Preserve intent. Defer selection pending proof of the specific implementation. |
| Exclude | 2 | 0 | Suppress the reviewed mode on the negative evidence for that revision. |

The reviewed Forever build excludes rated arenas and rated battlegrounds. A changed
build on this version puts those modes on hold for renewed review. Ordinary battlegrounds
and rank progression remain independent. Forever campaigns and pet battles, and Retail
profession supply crates, are on hold. Story chains, companions and PvP supply objectives
retain their own meanings. A review of these decisions requires fresh edition-specific
evidence. None of these decisions deletes old goals, evidence or history.

## Evidence flow

1. Keep the existing single description and automatic analysis. Read exact element and
   activity links, active scoped objectives and current Chat statements. Respect expiry,
   supersession, conditions and character boundaries. A learned pattern cannot create an
   invitation, a friendship, a mastery level or a personal prohibition. A community event
   needs a linked player objective with a current start and end. Keep open-ended ambitions
   in review until the occurrence is known.
2. Reuse an unstaged configuration and optional active spec group, learned recipes and
   spells, quests and public requirements, faction and carried inputs, journals, personal
   Legacy credit, match events and timed runs. One eligible quest objective and one
   compatible NPC requirement can justify further review when the API omits target IDs.
   Multiple possible matches stay ambiguous. Never equate a recipe with a customer,
   a writ with a crate or a timed run with a personal record.
3. Attach compact gameplay evidence during the existing advice assessment. Send at most
   twelve representative signals and count omissions. Limit relevant public leads to 3,500
   UTF-8 bytes and the two exact client keys. Publisher builds remain unknown. Preserve the
   local immutable lookup for observation details. The provider may research a new target
   during this turn. No coverage gap, API read or diagnostic starts inference.
4. For the 19 research elements, require a sourced content ID, phase, private requirement,
   section, observation timestamp, relative field path and the exact integer or boolean
   value. Reuse the existing host binding of observed search, consulted citations,
   edition, hash and expiry. Reject an absent, changed or stale anchor. Events and
   seasons require the observed region and a current interval in UTC Unix seconds.
   Cap research expiry at the earlier of the occurrence end and seven days. Check known
   travel and activity time through the selected step. Reuse never extends the original
   evidence. The model still evaluates the meaning of the source and whether the
   observation supports the proposed prerequisite. Structural validation cannot prove
   those semantic judgments.
5. Apply restrictions to focus topics, review decisions, candidates, ranking, supporting
   work, commit and session choices. Match research choices by work identity. Preserve
   old untyped advice for compatibility without inferring an element from display prose.
   Keep the existing correction limits and the previous guidance on failed validation.

## Collector and host

The optional `activities.gameplay` object records its client key and observation time.
The host checks both against the enclosing snapshot. The raw extension remains local.
The existing read-only `observations` dataset exposes typed records in category
`Gameplay`. No new setting, database migration, game command or event priority is needed.

- Shared probes read guild membership, independent duel notifications, zone PvP state,
  up to 19 equipped appearance sources and 24 filtered toy entries. No private participant
  names, mail, calendar contents or roster details are collected by these probes.
- Forever reads up to 32 visible currency rows. Retail keeps its separate currency
  section and reads actual War Mode, current match and bracket details, personal rating
  by season, battle presence, six tracked achievements with up to six criteria each,
  and up to five loaded orders with six supplied reagent rows each.
- Match end evidence comes from the same existing event. Never infer a victory or
  borrow a previous match's bracket. Achievement criteria and account completion
  cannot establish personal credit without explicit evidence. An open order can expire.
  Neither a closed window nor missing, filtered or restricted data proves absence.

## Verification and release boundary

`GameplayGapTests` reconciles each CSV identity and each edition total. `GameplaySignalTests`
covers intent and reuse. `GameplayResearchTests` checks source leads and `GameplayResearchGateTests`
checks research binding. `GameplayProbeTests` exercises the collector with MoonSharp.
`GameplayProjectionTests` checks its host projection. `AssessmentContractTests` sends synthetic
examples through the existing provider interface. Debug comparison records separate
dimensions for intent, public evidence, prerequisite anchors, observations, manual credit
and observed credit. These diagnostics cannot mutate the accepted plan or player data.

Before claiming live support, repeat the positive and negative checks in the CSV in the
corresponding game clients. Verify loaded, restricted and missing reads, change build and
switch editions, then check an authorized signed-in advice turn with observed search and
consulted sources. Record actual client identities and outcomes separately. The offline
fixtures cannot establish live API availability, provider behaviour or current game access.
