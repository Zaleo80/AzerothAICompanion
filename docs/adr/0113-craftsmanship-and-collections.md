# ADR 0113 — Craftsmanship, economy and collections

Release C, phases 6 and 7, requested by the Product Owner on 18 December 2026.

## Scope and evidence

Use existing accepted objectives, session boundaries, observation timestamps, reservations and
preference projection. A goal can finish without removing its original intention or modifying
another ambition. The character's level phase does not determine profession, story or collection
completion. Observed unlocks require positive evidence on the applicable character and build.
Retain existing quest event criteria for fresh pickups, objectives and turn-ins.

Open **Character → Advanced settings → Objectives**. Choose a criterion in the confirmation
column, enter its target, save and accept. A list can use comma-separated IDs for QuestHistory,
Recipe, Mount, Companion, Title, CollectedItem or LegacyChallenge. Each entry receives its own
criterion and proof. Use up to 16 criteria per objective and group larger lists under a parent.
Use a manual criterion for a required decision or uncertain reward.

| Confirmation | Target | Minimum | Meaning |
| --- | --- | --- | --- |
| ProfessionMastery | Skill ID | Verified final rank | Player-specified finish line for skill development |
| Profession | Skill ID | Desired rank | Intermediate goal |
| Recipe | Recipe ID | 1 | Learned entry observed in the character's own profession |
| CraftStock | Output item ID | Desired quantity | Stock held in carried inventory, regardless of origin |
| Durability | Empty | 1–100 | Lowest reported durability percentage among worn items checked |
| Gold | Empty | Copper | Savings target |
| FreeSlots | Empty | Slots | Bag space |
| QuestHistory | Quest ID | 1 | Positive historical completion flag |
| ReputationStanding | Faction ID | Standing | Chosen standing, independently of maximum reputation |
| ReputationPoints | Faction ID | Positive points | Observed faction points |
| LegacyPerk | Node ID | Purchased ranks | Committed allocation |
| LegacyChallenge | Challenge ID | 1 | Personal achievement credit |
| Title | Title mask ID | 1 | Known title |
| Companion | Species ID | 1 | Observed pet journal ownership |
| CollectedItem | Item ID | 1 | Item observed in carried inventory since acceptance |

For a definite chosen list, leave **Partial catalogue** clear. Select it for broader ambitions
where the eligible list or coverage is uncertain. Even if every listed entry is confirmed the
goal then remains open. Review new entries and exclusions before clearing that flag. Criteria
edits archive prior evidence. Reopening retains earlier completed cycles. A manual confirmation
remains a player choice. Lists establish only the stated scope. A carried fish cannot prove a
personal catch. A journal species cannot prove acquisition by this character. A faction threshold
cannot prove receipt of a reward. Use separate criteria for those outcomes.

## Planning

**Gameplay profile → Crafting & economy** shows skill lines, training limits, observed recipes,
production scenarios, auction samples and estimated costs. A current training ceiling alone
cannot establish maximum skill. Enter an independently verified final target for mastery.
Use the existing research path to check the current client, specialization, training, sources,
reputation gates and alternative methods. Keep recipe collecting, production, commercial work,
gathering and upkeep separately selectable. A mastery goal must never imply any of them.

A CraftStock scenario uses unreserved carried stock, including intermediate goods, and the
observed minimum yield for whole batches. It spends shared materials once within that scenario.
Separate scenarios require reconciliation before planning a combined purchase. Expand only
unambiguous learned schematics. Stop at uncertain yields, cycles, excessive depth, alternative
ingredients, variable quantities or currency costs. Check bank availability, facilities and
cooldowns before action. Maintain enables a fresh confirmed shortfall to reopen a completed
stock or durability goal. A manual criterion can confirm personally crafting or supplying goods.

One-time and recurring expected expenses are estimates in copper. Enter only the amount beyond
existing reservations. Days zero means one-time. The recurring forecast prorates expenses to
30 days. It does not change the spending ledger, infer income or create a schedule.
Retain up to 512 dated listing samples per character in persisted state. Preserve each original
build, session and export. The request-owned observations lookup uses market/<item ID>/.
Only commodity unit asks support arithmetic. Item buyouts stay separate. Historical lowest
visible asks in the most recent sample cannot guarantee volume, liquidity, fees or sale proceeds.
Gross spread uses the desired shortfall and excludes surplus outputs. Suppress it when consumed
owned inputs would need valuation. No auction searches, transactions or gameplay actions are issued.

**Gameplay profile → Collections** shows named objectives, confirmed entries, remaining targets,
visible faction progress, Legacy criteria and perks, titles and journal species. Existing advice
assessments consider regional, optional, class, profession and instance chains, prerequisites,
exclusive branches, repeatability and non-XP benefits. Unknown eligibility requires review.
No complete global catalogue is assumed.

## Collector and validation

The outbound collector reads only available public values. Check the pinned Forever declarations
for [title masks](https://raw.githubusercontent.com/Gethe/wow-ui-source/d3c9f5a2632e742b0314bd01ac547abf30d4b8f5/Interface/AddOns/Blizzard_APIDocumentationGenerated/TitleDocumentation.lua),
[pet journal species](https://raw.githubusercontent.com/Gethe/wow-ui-source/d3c9f5a2632e742b0314bd01ac547abf30d4b8f5/Interface/AddOns/Blizzard_APIDocumentationGenerated/PetJournalInfoDocumentation.lua) and
[recipe yields](https://raw.githubusercontent.com/Gethe/wow-ui-source/d3c9f5a2632e742b0314bd01ac547abf30d4b8f5/Interface/AddOns/Blizzard_APIDocumentationGenerated/TradeSkillUITypesDocumentation.lua).
Closed windows retain dated observations. Positive recipe rows keep their own observation times.
No new provider request, inference event, account profile, software deployment or addon installation
is introduced. Automated checks use local fixtures. Test availability on the actual client and
authenticated research separately.
