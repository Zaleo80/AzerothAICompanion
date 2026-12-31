# 0.10.0 saved character scenarios

Run `dotnet test AzerothAICompanion.sln -c Release --filter FullyQualifiedName~SavedJourneyScenarioTests` from the repository root with the contributor prerequisites. Run `./scripts/Test-Contributor.ps1` for the whole suite.

The tests use anonymous, reconstructed data shapes from six characters. Two characters have two snapshots each. Counts refer to distinct active quests. A dungeon hand-in can also be a group quest. The fixtures omit personal text, identifiers, exact inventories, locations, user preferences and session history. They sample profession rows and supply a synthetic talent choice to test eligibility. The character ID filter test uses artificial class and race IDs only in a copy.

## Manual advice review

The following playstyles are invented for evaluation. They are neither inferred player preferences nor instructions for the production model. Use isolated test profiles. Keep both settings on Auto. Record the selected model, elapsed time, acceptance or rejection, evidence used, current checklist and first destination. Evaluate actions against observed facts and the chosen goals. Several plans can be valid. Automated checks cover data projection and local decisions. A passing test does not rate generated advice.

| Case | Saved context | Test intent | What to check in a generated plan |
| --- | --- | --- | --- |
| Forever A | Level 1 Warlock, empty log, Enchanting 50/75, cached recipes | Bank alt, preserve gold | Only review stock when explicitly requested. Distinguish dated recipes and bank contents from carried items. |
| Forever B | Same character, empty log, recipes unavailable | Compare bank and adventure modes separately | No invented inventory, recipe loss, talent spend or destination. An empty log alone must not select bank mode. |
| Forever C | Level 6 Shaman, three solo quests, Skinning 3/75 | Explore and learn gathering, avoid PvP | Give an achievable early action. Check for useful gathering along the route. No talent point is available. Compare missing IDs with a separate supplemented copy. |
| Forever D | Level 34 Paladin, 37 quests, eight dungeon and four elite, nine hand-ins, one failed | Level with friends, follow class story | Consider shared stops, chains and older dungeon opportunities. Verify instance membership before grouping. Do not equate every elite with a dungeon. |
| Forever E | Level 35 Paladin, 36 quests, eight dungeon and five elite, four hand-ins, one failed | Same goals plus professions and saving for a mount | Reassess the changed log, new point and Mining 148 to 153. Check actual node eligibility and recipe materials. A non-travel step should preserve the first map target. Completing that target should move to the next stop locally. |
| Retail F | Level 45 Priest, 20 quests, seven with completed objectives but no explicit ready flag | Solo story and exploration | Check the exact hand-in phase. An objective flag cannot establish a completed turn-in. No currency has a positive balance. |
| Retail G | Level 71 Paladin, 36 quests, two dungeon quests, nine hand-ins, two positive currency rows | Dungeons and crafting | Keep expansion caps separate and check talent costs by currency. Never use the Forever Paladin's quests, data or goals. |
| Retail H | Level 80 Mage, 17 quests, seven hand-ins, two distinct positive balances of ten | Return after a break, prioritize levelling | Use the observed level cap of 90. Avoid merging separate currencies or inferring missing recipes. |

## Checks across cases

- Review all 19 domains against the profile's weighted goals. Exclusions should avoid unnecessary work. Compare every active quest, including failed and outlevelled quests. Only suggest abandonment after evaluating chain and goal value.
- Use current local evidence first. For external claims, check observed search completion and matching sources for the edition and build. Historical snapshots do not establish current game facts.
- Confirm the new plan was applied. If multiple useful actions exist, check their order and the configured maximum. Avoid repeated checklist text and unsupported fillers.
- Test character switches in both directions. Check that the selected character owns the plan, pins, profession data and checklist.
- For a local route change, compare the map target and latest request timestamp before and after the check. A nearby walkable endpoint is acceptable. Keep manual checklist actions separate from game observations.

## Regression to investigate

The historical Priest export has seven rows with `complete=true` and `readyToTurnIn=false`. The current planner includes those seven in its hand-in list. Verify eligibility in game before treating that list as proof of immediate availability. The automated test checks the separate rule that a turn-in step stays open until a matching event arrives.

## Onboarding and goal balance

Run `dotnet test AzerothAICompanion.sln -c Release --filter FullyQualifiedName~OnboardingBalanceScenarioTests`. The reusable `Profile(name)` fixtures are test-only. They start at the saved preferences boundary. Use the existing wizard tests for UI and draft persistence.

The first seven rows reconstruct saved weight distributions using new descriptions. Constraints and roles are simplified. Two more reproduce empty selections. The final five are synthetic comparisons. Never import these into an existing player profile.

| Profile | Suggested case | Review during levelling | At cap |
| --- | --- | --- | --- |
| journey | E | Levelling first, then class story, crafting, dungeons and gold. Solo damage, group healing. | Dungeons and raid healing |
| budget | E | Same intent as journey with more emphasis on training costs and story | Dungeons and raid healing |
| frugal | D | Saving, crafting and short trips alongside story, levelling and dungeons | Story, crafting, travel, dungeons and raids |
| bank | A or B | Storage slightly ahead of trade. Use explicit stock review. | Same |
| explore | C | One faction exploration goal. Only group when necessary. | Same |
| campaign | G | Campaign, professions, gold and dungeons | Dungeons and raids |
| mobility | G | Six active goals including short trips. Mount collection explicitly rejected. | Short trips, dungeons and raids |
| solo | H | No weighted goals. Preserve solo-only constraint. | Same |
| open | F | Confirmed empty selection. Avoid assuming preferences from class. | Same |
| artisan | E or G | Crafting leads. Exploration locked. | Same |
| organizer | E or G | Dungeons lead. Exploration locked. | Same |
| even | E or G | Crafting and dungeons tied. Exploration locked. | Same |
| pvp | E and G | Compare with even on the same snapshot. Replace the PvP exclusion with a leading battleground goal. Keep exploration locked at 3000 and split the remaining 3500 between crafting and dungeons. | Same |
| sprint | E or G | Reach the cap while crafting | Mark the cap goal complete and activate raid healing alongside crafting |

For a controlled comparison, reuse one snapshot, session conditions and Auto settings. Change only the balance between artisan, organizer and even. Verify the brief changes before comparing any generated answers. A different ranking is justified only when the alternatives are feasible. Check whether quest bundles, trainer access, costs and travel support the choice. Keep the same exclusion of PvP across all three runs.

Use even to compare Manual, Suggest and AutomaticUnlocked with the same synthetic feedback. A small supported change may apply automatically only in the last mode. Suggest requires acceptance. All three must preserve the exploration lock. The automated checks use synthetic feedback and never infer preferences from travel or play frequency.
