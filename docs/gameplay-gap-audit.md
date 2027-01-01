# How to cover the 78 open gameplay combinations

Research snapshot • 1 January 2027 • [Filterable evidence and test register](gameplay-gap-audit.csv)

**Recommendation.** Keep the 14 gameplay domains. Separate what the player wants, whether the
activity exists in this edition, whether the selected character can do it now and what happened.
A single coverage flag currently combines several of these questions.

The original register assigned
`Unverified` when neither a section nor a reference has been mapped to an element and the element
is not already blocked. It did not inspect the player's goals, existing evidence for related
elements or the live client. The rows below preserve that baseline. For the implementation
see [ADR 0154](adr/0154-gameplay-evidence.md) and the [updated register](gameplay-catalog.md#coverage-after-the-gap-review).

## Reconciliation

The compiled register was enumerated at 2027-01-01 00:00 UTC for both project pins.
All 78 original fixture IDs are represented exactly once in the CSV. There are 44 distinct
elements. Of these, 34 affect both clients, seven only Forever and three only Retail.
G07 has no open row under this definition. This does not certify all gear advice.

| First step | Forever | Retail | Total | What it can establish |
| --- | ---: | ---: | ---: | --- |
| I · Player intent | 13 | 12 | 25 | The intended outcome, preference or self-imposed rule. Use the existing description, explicit Chat and optional manual confirmation. |
| U · Reuse data | 7 | 4 | 11 | A specific fact already collected. Link its exact meaning and evidence to the element. |
| S · Public research | 11 | 8 | 19 | A compatible public fact, target, prerequisite or active window. Verify private eligibility separately. |
| A · API probe | 6 | 12 | 18 | A narrowly defined fact missing from the current payload. Test supported reads first. |
| H · Hold | 2 | 1 | 3 | Insufficient evidence for the named implementation. Preserve the player's ambition and avoid asserting availability. |
| X · Exclude | 2 | 0 | 2 | Edition-specific negative evidence. Suppress only the unsupported mode and review after a relevant update. |
| **Total** | **41** | **37** | **78** | One first step per row. Several sources can contribute to one assessment. |

## Key decisions

- **PvP.** [The Forever PvP guide](https://www.wowhead.com/forever/guide/pvp-overview-ranking-rewards) explicitly rules out rated arenas and
  rated battlegrounds while documenting regular PvP, rank points and seasonal quests.
  [Midnight season 2](https://www.wowhead.com/guide/collections/midnight-pvp-rewards-season-2) documents both rated modes. Both pinned API archives
  contain the rated-mode symbols. This is a concrete counterexample to treating declarations
  as feature support. Make exclusions edition- and revision-specific. Preserve the modes in player history.
- **Supply crates.** The [Forever supply guide](https://www.wowhead.com/forever/guide/durotar-supply-and-logistics-reputation-professions) distinguishes delivery crates
  from reputation writs. Blizzard describes [Retail War Supply Crates](https://news.blizzard.com/en-gb/article/24266320/hotfixes-april-17-2026) in a PvP
  context. The Retail evidence does not establish a G06 trade delivery. Use a separate typed
  activity if that PvP objective is supported. Preserve the original ID and history.
- **Campaigns.** Forever has [documented stories and quests](https://news.blizzard.com/en-us/article/24315820/world-of-warcraft-forever-now-live). Model their
  dependencies as quest chains unless an independent campaign or chapter identity is verified.
  Do not convert an arbitrary quest count into campaign progress.
- **Collections.** [Forever Legacy](https://news.blizzard.com/en-us/article/24307383/get-to-know-the-world-of-warcraft-forever-legacy-system) exposes a specific kind of achievement-like
  credit. Count one underlying challenge once even if two goals value it. Distinguish that from
  [Retail Warband credit](https://news.blizzard.com/en-us/article/24115313/get-the-band-together-for-warbands). Forever [appearance rules](https://news.blizzard.com/en-gb/article/24303313/world-of-warcraft-forever-deep-dive-panel-recap) and
  [Midnight outfit slots](https://news.blizzard.com/en-us/article/24223776/get-a-glow-up-with-transmog-updates-in-midnight) require separate evidence. A companion in a journal does not
  establish a native battle system. For Retail check the individual [pet and activity](https://www.wowhead.com/guide/collections/midnight-battle-pets-locations-sources).
- **Player intent.** A self-imposed rule or social goal is already actionable as intent. Respect it in
  the current character or session. Never infer friendship, mastery, willingness or a personal restriction
  from telemetry. No extra questionnaire is needed.

## All open elements

A dash means the original register did not flag this edition for this element. It does not
assert support. Codes refer to the first-step table. Source keys link to the register below.
The CSV also gives the activity ID, full client key and a negative test for every row.


### G01 · Character development

| Element | Forever | Retail |
| --- | --- | --- |
| Alts | **I** Use a character-local alt goal and the selected character's level and skills. Keep shared credit separate. [F10](https://news.blizzard.com/en-us/article/24307383/get-to-know-the-world-of-warcraft-forever-legacy-system) | **I** Use the selected character and explicit alt goals. Treat Warband credit separately. [R5](https://news.blizzard.com/en-us/article/24115313/get-the-band-together-for-warbands) |
| Mastery | **I** Use the stated role and intended milestone. Let encounter evidence describe practice and ask for self-assessment only when needed. | **I** Same approach with Retail evidence. |
| Specializations | **U** Use talents and the active spec group for the observed build. Check dual-spec unlock separately. No inferred Retail spec ID. [F2](https://www.wowhead.com/forever/news/dual-spec-costs-50-gold-at-level-40-unlock-secondary-talent-tree-383835?page=2) | — |

### G02 · World exploration

| Element | Forever | Retail |
| --- | --- | --- |
| RareCreatures | **S** Match NPC ID, zone and phase against Forever sources. Use a quest objective or player confirmation for personal credit. [F15](https://www.wowhead.com/forever/guide/the-wow-forever-completionists-guide-quests-zones-rares-lore-35389) | **S** Check the current rare, phase and reset. Optional C_VignetteInfo can corroborate visibility when available. [R7](https://www.wowhead.com/guide/midnight/eversong-woods-rares-treasures-locations-tips-rewards) |
| Secrets | **S** Research a specific secret and its steps. Match quest history or known items, respecting spoiler preferences. [F14](https://www.wowhead.com/forever/guide/dawn-waker-secret-walkthrough) | **S** Verify the specific puzzle and current availability, then check its own supported quest or item evidence. [R10](https://www.wowhead.com/guide/collections/wow-secret-finding-discord-guides) |
| Treasures | **S** Verify the object, quest phase and whether this is repeatable loot or a unique chest. Use evidence tied to that object. [F16](https://www.wowhead.com/forever/object=629472/admirals-treasure-chest) | **S** Check the object, prerequisite, reset and any verified quest flag or achievement criterion. [R7](https://www.wowhead.com/guide/midnight/eversong-woods-rares-treasures-locations-tips-rewards) |

### G03 · Questing and storytelling

| Element | Forever | Retail |
| --- | --- | --- |
| Campaigns | **H** Keep documented story arcs under QuestChains or RegionalStories until a distinct Forever campaign identity is established. [F1](https://news.blizzard.com/en-us/article/24315820/world-of-warcraft-forever-now-live) [F15](https://www.wowhead.com/forever/guide/the-wow-forever-completionists-guide-quests-zones-rares-lore-35389) | — |
| Lore | **S** Join observed quest IDs and history to sourced Forever story arcs. Support an explicit lore goal. [F1](https://news.blizzard.com/en-us/article/24315820/world-of-warcraft-forever-now-live) [F15](https://www.wowhead.com/forever/guide/the-wow-forever-completionists-guide-quests-zones-rares-lore-35389) | — |

### G04 · PvE

| Element | Forever | Retail |
| --- | --- | --- |
| Elites | **S** Verify NPC classification, level, group needs and location against the exact quest and build. [F15](https://www.wowhead.com/forever/guide/the-wow-forever-completionists-guide-quests-zones-rares-lore-35389) | **S** Check actual NPC classification and phase. A current unrestricted UnitClassification is optional corroboration. [R7](https://www.wowhead.com/guide/midnight/eversong-woods-rares-treasures-locations-tips-rewards) |
| Outdoor | **U** Use matching active quest objectives, phase and target evidence to propose open-world combat. [F15](https://www.wowhead.com/forever/guide/the-wow-forever-completionists-guide-quests-zones-rares-lore-35389) | **U** Use quests and worldQuests with matching public target facts. Verify hunt access separately. [R15](https://news.blizzard.com/en-us/article/24225580/hunt-or-be-hunted-with-the-prey-system-in-midnight) |

### G05 · PvP

| Element | Forever | Retail |
| --- | --- | --- |
| Battlegrounds | — | **A** Capture C_PvP.IsBattleground and a matching instance or bracket during the match. Associate the existing end event by occurrence. [R1](https://news.blizzard.com/en-us/article/24223778/take-up-arms-with-midnights-pvp-updates) |
| Duels | **A** Probe DUEL_REQUESTED and DUEL_FINISHED without storing names. Require confirmed personal participation or manual evidence. | **A** Use the same bounded events. Keep a separate achievement criterion for a verified win where available. [R14](https://www.wowhead.com/achievement=1157/duel-icious) |
| PvP | — | **U** Use activities and match_finished with a matching client and time. Scope the result to participation. [R1](https://news.blizzard.com/en-us/article/24223778/take-up-arms-with-midnights-pvp-updates) |
| PvPRanks | — | **A** Read current season, mode, bracket and personal rating together. Verify the applicable title or reward threshold. [R2](https://www.wowhead.com/guide/collections/midnight-pvp-rewards-season-2) |
| RatedArenas | **X** Suppress this mode for the documented Forever ruleset. Recheck after a relevant content update. [F6](https://www.wowhead.com/forever/guide/pvp-overview-ranking-rewards) | **A** Capture C_PvP.IsRatedArena and the bracket during play. Separate Solo Shuffle, team sizes and season. [R2](https://www.wowhead.com/guide/collections/midnight-pvp-rewards-season-2) |
| RatedBattlegrounds | **X** Suppress this mode for the documented Forever ruleset. Preserve ordinary battlegrounds and ranks. [F6](https://www.wowhead.com/forever/guide/pvp-overview-ranking-rewards) | **A** Probe C_PvP.IsRatedBattleground and IsRatedSoloRBG separately. Bind end evidence to the same bracket and occurrence. [R2](https://www.wowhead.com/guide/collections/midnight-pvp-rewards-season-2) |
| WorldPvP | **A** Verify ruleset and zone. Probe C_PvP.GetZonePVPInfo and public player flag state if supported. [F6](https://www.wowhead.com/forever/guide/pvp-overview-ranking-rewards) [F7](https://news.blizzard.com/en-us/article/24302070/choose-your-ruleset-in-world-of-warcraft-forever) | **A** Verify zone and objective. Probe C_PvP.IsWarModeActive separately from desired mode. [R1](https://news.blizzard.com/en-us/article/24223778/take-up-arms-with-midnights-pvp-updates) |

### G06 · Professions and tradeskills

| Element | Forever | Retail |
| --- | --- | --- |
| ProfessionSpecializations | **U** Match known spells, completed branch quests or exclusive learned recipes to a sourced profession branch. [F3](https://www.wowhead.com/forever/guide/professions/engineering-overview-trainer-locations-recipes) | — |
| SupplyCrates | **U** Match exact carried crate, required items, applicable faction, recipes and turn-in source. Track writs and currency separately. [F4](https://www.wowhead.com/forever/guide/durotar-supply-and-logistics-reputation-professions) [F5](https://www.wowhead.com/forever/guide/azeroth-commerce-authority-reputation-professions) | **H** Keep the G06 trade delivery inactive until independently sourced. Model PvP War Supply Crates under WorldPvP only if appropriate. [R3](https://news.blizzard.com/en-gb/article/24266320/hotfixes-april-17-2026) |

### G08 · Reputation and progression

| Element | Forever | Retail |
| --- | --- | --- |
| SeasonalProgress | **S** Use identified seasonal PvP quests, their history and sourced season boundaries. Verify the specific cap and reset per occurrence. [F6](https://www.wowhead.com/forever/guide/pvp-overview-ranking-rewards) [F18](https://www.wowhead.com/forever/guide/phase-one-overview-features-rewards) | — |

### G09 · Collecting and completionism

| Element | Forever | Retail |
| --- | --- | --- |
| Achievements | **U** Link only corresponding Legacy challenges with the same stable identity and reward. Keep earnedByMe separate from account completion. [F10](https://news.blizzard.com/en-us/article/24307383/get-to-know-the-world-of-warcraft-forever-legacy-system) [F17](https://www.wowhead.com/forever/guide/legacy-system-overview-rewards) | **A** Read bounded target IDs via GetAchievementInfo and GetAchievementCriteriaInfo. Separate Warband completion from personal evidence. [R5](https://news.blizzard.com/en-us/article/24115313/get-the-band-together-for-warbands) |
| Appearances | **A** Probe C_TransmogCollection.GetSourceInfo on a known source and map to the visual ID with verified collection scope. [F9](https://news.blizzard.com/en-gb/article/24303313/world-of-warcraft-forever-deep-dive-panel-recap) | **A** Distinguish source ID, collected appearance, Warband scope and character use. Verify collection data is loaded. [R4](https://news.blizzard.com/en-us/article/24223776/get-a-glow-up-with-transmog-updates-in-midnight) [R5](https://news.blizzard.com/en-us/article/24115313/get-the-band-together-for-warbands) |
| Collections | **U** Project mounts, titles, companions and identified items by supported category. Keep Legacy rewards scoped. [F10](https://news.blizzard.com/en-us/article/24307383/get-to-know-the-world-of-warcraft-forever-legacy-system) | **U** Use the same typed collection facts with Warband or character ownership recorded where known. [R5](https://news.blizzard.com/en-us/article/24115313/get-the-band-together-for-warbands) |
| PetBattles | **H** Hold native battles until a live Forever feature and actual battle are established. Keep companion collecting separate. | **A** Verify an accessible battle and eligible species. Probe C_PetBattles.IsInBattle for participation. Verify outcomes separately. [R6](https://www.wowhead.com/guide/collections/midnight-battle-pets-locations-sources) |
| Toys | **A** Check identified Legacy reward items using a supported PlayerHasToy result where available. Fall back to explicit reward evidence. [F10](https://news.blizzard.com/en-us/article/24307383/get-to-know-the-world-of-warcraft-forever-legacy-system) | **A** Probe PlayerHasToy with an identified item and loaded collection. Verify use restrictions separately. |
| Transmog | **S** Check Forever appearance rules, eligible slots, item type, access and cost. Use the player's outfit goal. [F9](https://news.blizzard.com/en-gb/article/24303313/world-of-warcraft-forever-deep-dive-panel-recap) | **S** Check Midnight outfit slots, appearance eligibility, changes and cost. Keep outfit state separate from gear. [R4](https://news.blizzard.com/en-us/article/24223776/get-a-glow-up-with-transmog-updates-in-midnight) |

### G10 · Economy and trading

| Element | Forever | Retail |
| --- | --- | --- |
| CraftingServices | **U** Use the player's stated service, learned recipe, actual inputs and known costs. Verify any customer arrangement with the player. [F3](https://www.wowhead.com/forever/guide/professions/engineering-overview-trainer-locations-recipes) | **A** Use recipes first. For concrete orders probe C_CraftingOrders.GetCrafterOrders on an already loaded view with type, expiry and requirements. [R12](https://www.wowhead.com/guide/professions/patron-work-orders) |
| Currencies | **A** Extend the existing currency projection to verified Forever currency IDs using C_CurrencyInfo. Keep merchant costs, items and account points separate. [F6](https://www.wowhead.com/forever/guide/pvp-overview-ranking-rewards) [F11](https://www.wowhead.com/forever/guide/darkmoon-faire-event-overview-guide) | — |
| Mail | **I** Prepare a player-requested mailing task from inventory and explicit instructions. Verify restrictions and use manual confirmation for delivery. | **I** Same approach with Retail evidence. |
| Trading | **I** Use an explicit trade goal, carried items, reservations and confirmed terms. Verify trade restrictions and let the player confirm execution. | **I** Same approach with Retail evidence. |

### G11 · Social and community

| Element | Forever | Retail |
| --- | --- | --- |
| Friendship | **I** Use statements about playing with friends, time and availability. Apply compatible grouping restrictions. [F8](https://news.blizzard.com/en-us/article/24315280/new-players-starter-guide-welcome-to-world-of-warcraft-forever) | **I** Use the player's statement and current session availability. Recheck eligibility for the specific activity. |
| Guilds | **A** Probe IsInGuild for membership only. Verify ruleset, faction and player intent separately. [F8](https://news.blizzard.com/en-us/article/24315280/new-players-starter-guide-welcome-to-world-of-warcraft-forever) | **A** Probe IsInGuild and check current guild eligibility independently. Avoid carrying over Forever rules. |
| Mentoring | **I** Use a stated mentoring goal, role, mutually suitable activity and optional manual milestone. | **I** Same approach with Retail evidence. |
| Social | **I** Use explicit social goals with party as context for present group membership only. [F8](https://news.blizzard.com/en-us/article/24315280/new-players-starter-guide-welcome-to-world-of-warcraft-forever) | **I** Use explicit social goals. A party or neighborhood is optional context only. [R11](https://news.blizzard.com/en-us/article/24244457/come-home-to-azeroth-with-housing-in-midnight) |

### G12 · Lifestyle and creativity

| Element | Forever | Retail |
| --- | --- | --- |
| Creativity | **I** Use the stated theme and supported context such as an outfit. Let the player judge the result. [F9](https://news.blizzard.com/en-gb/article/24303313/world-of-warcraft-forever-deep-dive-panel-recap) | **I** Use the player's creative brief for an outfit or home. Verify individual appearance or decor requirements separately. [R4](https://news.blizzard.com/en-us/article/24223776/get-a-glow-up-with-transmog-updates-in-midnight) [R11](https://news.blizzard.com/en-us/article/24244457/come-home-to-azeroth-with-housing-in-midnight) |
| Roleplay | **I** Use explicit scene, theme and time constraints. Check the ruleset if relevant. [F7](https://news.blizzard.com/en-us/article/24302070/choose-your-ruleset-in-world-of-warcraft-forever) | **I** Use the stated scene and session constraints, with access verified for the proposed setting. |

### G13 · Events and special activities

| Element | Forever | Retail |
| --- | --- | --- |
| CommunityEvents | **I** Use an explicit invitation or player-provided plan with date and time zone. Expire it with the event. | **I** Same approach with Retail evidence. |
| Competitions | **S** Check the named contest, eligibility, start and end against the regional schedule and quest evidence. [F13](https://www.wowhead.com/forever/event=301/stranglethorn-fishing-extravaganza) | **S** Use old contest references only for discovery. Verify a current occurrence and rules from the Retail calendar or a current source. [R13](https://worldofwarcraft.blizzard.com/en-gb/news/10057897/stranglethorn-fishing-extravagan) |
| DarkmoonFaire | **S** Resolve the Forever occurrence and rotating location. Check event quests, tickets and actual regional dates. [F11](https://www.wowhead.com/forever/guide/darkmoon-faire-event-overview-guide) | **S** Resolve the Retail occurrence, entry route and eligible activities with its own calendar and reset. [R9](https://www.wowhead.com/guide/world-events/recurring/darkmoon-faire-guide) |
| Holidays | **S** Use the Forever section of a dated announcement and confirm regional timing and matching event quests. [F12](https://news.blizzard.com/en-us/article/24315750/the-festive-feast-of-winter-veil-fun-has-begun) | — |
| WorldEvents | **S** Check a named event against a live announcement and region. Match quest IDs and an actual time window. [F18](https://www.wowhead.com/forever/guide/phase-one-overview-features-rewards) | **S** Cross-check active event identity and time against supported worldQuests or public area POIs. Keep each occurrence distinct. [R8](https://www.wowhead.com/guide/midnight/world-and-zone-events-locations-rewards) |

### G14 · Challenges and alternative playstyles

| Element | Forever | Retail |
| --- | --- | --- |
| ChallengeRuns | **I** Record the player's rules separately from any sourced Legacy challenge. Use a scoped milestone. [F10](https://news.blizzard.com/en-us/article/24307383/get-to-know-the-world-of-warcraft-forever-legacy-system) | **I** Use the player's rules and matching run record as context. Check separate achievements only for their own criteria. |
| Speedruns | **I** Capture the chosen course, timing rules, start and finish. Keep manual time unless all boundaries are evidenced. | **U** For Mythic+ only use matching mythicPlus.completedThisWeek rows with map, level, season and durationSec. Other runs remain manual. |
| VoluntaryRules | **I** Respect explicit self-imposed conditions as scoped hard rules only when stated as such. Keep opt-outs and softer preferences distinct. | **I** Same approach with Retail evidence. |

## What is already present

| Existing implementation | Evidence and limits |
| --- | --- |
| [Activity and group observations](../addon/AzerothAICompanion_Collector/ContextCollectors.lua) | Honor, reset clocks and loaded instance locks, observed party size, roles and levels. Partial journals give positive pet species and titles. Recipes, merchant costs and carried reagents can support preparation. |
| [Collector events](../addon/AzerothAICompanion_Collector/CollectorCore.lua) and [host checks](../src/AzerothAICompanion.Core/ActivityReview.cs) | A matching PVP_MATCH_COMPLETE feeds match_finished with duration. No bracket, rating or win is established. |
| [Progression collector](../addon/AzerothAICompanion_Collector/ProgressionCollectors.lua) | Active trait configuration when available. Legacy only includes challenges linked to the Legacy trait currency. The collector distinguishes completed from earnedByMe. |
| [Retail collector](../addon/AzerothAICompanion_Collector/RetailCollectors.lua) | Current supported campaign, world quest, seasonal, profession, currency and weekly Mythic+ fields. Do not copy the Retail input adapter into Forever. |
| [Progress evidence](../src/AzerothAICompanion.Core/ProgressionEvidence.cs) and [candidate projection](../src/AzerothAICompanion.Core/GameplayCandidates.cs) | Some criteria already have confirmation logic. A new review lead still needs compatible source, target, phase and eligibility. A candidate is never completion evidence. |
| [Explicit interests](../src/AzerothAICompanion.Core/GameplayInterests.cs) and [player memory](../src/AzerothAICompanion.Core/PlayerMemory.cs) | Keep original wording, scope, conditions and corrections. Only a stated prohibition can create a hard constraint. A social or creative interest alone cannot create a goal. |

## API evidence and live probe design

I checked archive digests against [the pinned API checker](../scripts/Test-WowApi.ps1) and searched
the generated declarations and Blizzard UI source as text. No game code was executed.
The profiles were [Forever 1.60.1 build 71619](https://github.com/Gethe/wow-ui-source/tree/2b3f09328bec9bc7ccc08aa3a15090d0307d86ac/Interface/AddOns/Blizzard_APIDocumentationGenerated)
and [Retail 12.1.7 build 71586](https://github.com/Gethe/wow-ui-source/tree/1b7e7107d1f403ecbffa334516e711861f8eb15e/Interface/AddOns/Blizzard_APIDocumentationGenerated).
They are project test profiles. No installed client version is inferred.

| Probe | Static evidence in both archives | Positive case and rejection boundary |
| --- | --- | --- |
| PvP and duels | PvpInfoDocumentation, DuelInfoDocumentation | Observe mode while active, then associate a valid end with that occurrence. Reject a stale mode, unknown result, different queue or unsupported ruleset. |
| Guild | PlayerScriptDocumentation, IsInGuild | Only a public boolean for the current player. Missing or restricted data stays unknown. |
| Economy | CurrencyInfoDocumentation, CraftingOrderUIDocumentation | Validate ID and loaded quantity or order type and expiry. Reject stale, filtered or unowned data as proof of availability. |
| Collections | TransmogItemsDocumentation, PetJournalInfoDocumentation. Blizzard UI references PlayerHasToy, GetAchievementInfo and C_PetBattles.IsInBattle. | Test one known source, ownership scope and one inaccessible or filtered target. Some UI paths may never load for the edition. |
| Events and targets | CalendarDocumentation, AreaPoiInfoDocumentation, VignetteInfoDocumentation and UnitDocumentation | Prefer public event types, region, occurrence ID and time window. Check a current match, an expired occurrence and a different phase. A missing marker says nothing about a spawn. |

For a future collector test, let the player open any required window. Read only loaded,
unrestricted values. Use an unavailable or partial result when a read cannot be made. Avoid
names, whispers, guild rosters, mail content, friends lists and private invitations. New fields
must not trigger inference. Never send input to the game.

## Recommended sequence

1. **Apply the two exclusions and quarantine the three unresolved mappings.** Keep stable IDs.
   Review the Forever PvP exclusion against current release evidence on every relevant update.
2. **Connect the 25 intent and 11 reuse rows.** Extend the register to identify intent, existing
   criteria and observation paths independently. Retain the source and uncertainty of each fact.
   Reuse existing goal and session workflows. Test late corrections and false completion.
3. **Register the 19 research cases.** Resolve one compatible content ID, source, applicable
   phase, time window and any personal prerequisites in an already authorized turn. The model
   may interpret intent and locate evidence. Require observed search and citations for new
   public facts. No automatic calls for missing coverage. Reject any answer that fills a private
   gap from a public guide. Preserve the existing advice and correction limits.
4. **Probe the 18 adapter cases in shared families.** Start with PvP and collections, then
   economy, guild membership and duels. Introduce a collector change only when the supported
   read improves a concrete decision. Test both editions, a switch back, a changed build,
   missing and restricted input, and contradictory evidence for each family.
5. **Measure outcomes by question.** Track intent understood, public mechanic supported,
   character eligibility known and completion observed separately. Keep manual and observed
   credit distinct. An intentional exclusion is a successful decision. A static API match is
   insufficient to mark a case playable.

## Validation scope

Research included public Blizzard and Wowhead material, exact local register enumeration,
collector and host code inspection and static checks of both pinned archives. No separate
authenticated Companion model call or in-game smoke test was performed. The built-in
`--verify-chat` checks the Blizzard website without a character and cannot establish these
gameplay facts. A future model test should use synthetic edition-matched snapshots and require
different results for the same rated-PvP goal, separate supply-crate meanings, account-only
achievement credit and an expired event. A model assertion alone cannot verify client behavior.

### Public source index

These are research leads checked on the review date. Publisher builds are unknown. Historical
sources establish context only. Verify each claim against the selected edition and current build
before using it in a recommendation. No source establishes a specific player's private state.

- [F1 · Blizzard · Forever launch, zones and quests](https://news.blizzard.com/en-us/article/24315820/world-of-warcraft-forever-now-live)
- [F2 · Wowhead · Forever dual spec](https://www.wowhead.com/forever/news/dual-spec-costs-50-gold-at-level-40-unlock-secondary-talent-tree-383835?page=2)
- [F3 · Wowhead · Forever engineering branches](https://www.wowhead.com/forever/guide/professions/engineering-overview-trainer-locations-recipes)
- [F4 · Wowhead · Horde supplies and writs](https://www.wowhead.com/forever/guide/durotar-supply-and-logistics-reputation-professions)
- [F5 · Wowhead · Alliance supplies and writs](https://www.wowhead.com/forever/guide/azeroth-commerce-authority-reputation-professions)
- [F6 · Wowhead · Forever PvP, rank points, seasonal quests and unsupported rated modes](https://www.wowhead.com/forever/guide/pvp-overview-ranking-rewards)
- [F7 · Blizzard · Forever rulesets](https://news.blizzard.com/en-us/article/24302070/choose-your-ruleset-in-world-of-warcraft-forever)
- [F8 · Blizzard · Forever grouping and guilds](https://news.blizzard.com/en-us/article/24315280/new-players-starter-guide-welcome-to-world-of-warcraft-forever)
- [F9 · Blizzard · Forever transmog and appearance rules](https://news.blizzard.com/en-gb/article/24303313/world-of-warcraft-forever-deep-dive-panel-recap)
- [F10 · Blizzard · Legacy challenges, alts and toy rewards](https://news.blizzard.com/en-us/article/24307383/get-to-know-the-world-of-warcraft-forever-legacy-system)
- [F11 · Wowhead · Forever faire, location and currency](https://www.wowhead.com/forever/guide/darkmoon-faire-event-overview-guide)
- [F12 · Blizzard · Winter Veil, separate Forever section](https://news.blizzard.com/en-us/article/24315750/the-festive-feast-of-winter-veil-fun-has-begun)
- [F13 · Wowhead · Forever competition record, verify occurrence](https://www.wowhead.com/forever/event=301/stranglethorn-fishing-extravaganza)
- [F14 · Wowhead · Forever secret with public steps](https://www.wowhead.com/forever/guide/dawn-waker-secret-walkthrough)
- [F15 · Wowhead · Forever quests, lore and rare elites](https://www.wowhead.com/forever/guide/the-wow-forever-completionists-guide-quests-zones-rares-lore-35389)
- [F16 · Wowhead · Forever chest record, verify phase](https://www.wowhead.com/forever/object=629472/admirals-treasure-chest)
- [F17 · Wowhead · Forever Legacy scope](https://www.wowhead.com/forever/guide/legacy-system-overview-rewards)
- [F18 · Wowhead · Forever phase overview, verify current dates](https://www.wowhead.com/forever/guide/phase-one-overview-features-rewards)
- [R1 · Blizzard · Midnight battlegrounds and world PvP](https://news.blizzard.com/en-us/article/24223778/take-up-arms-with-midnights-pvp-updates)
- [R2 · Wowhead · rated modes and rewards in Midnight season 2](https://www.wowhead.com/guide/collections/midnight-pvp-rewards-season-2)
- [R3 · Blizzard · War Supply Crates under PvP](https://news.blizzard.com/en-gb/article/24266320/hotfixes-april-17-2026)
- [R4 · Blizzard · Midnight outfits and slots](https://news.blizzard.com/en-us/article/24223776/get-a-glow-up-with-transmog-updates-in-midnight)
- [R5 · Blizzard · Warband and character credit design](https://news.blizzard.com/en-us/article/24115313/get-the-band-together-for-warbands)
- [R6 · Wowhead · Midnight pet collection and battles](https://www.wowhead.com/guide/collections/midnight-battle-pets-locations-sources)
- [R7 · Wowhead · Midnight rare creatures and treasures](https://www.wowhead.com/guide/midnight/eversong-woods-rares-treasures-locations-tips-rewards)
- [R8 · Wowhead · Midnight world and zone events](https://www.wowhead.com/guide/midnight/world-and-zone-events-locations-rewards)
- [R9 · Wowhead · Retail faire and activities](https://www.wowhead.com/guide/world-events/recurring/darkmoon-faire-guide)
- [R10 · Wowhead · Retail secret guides, check current access](https://www.wowhead.com/guide/collections/wow-secret-finding-discord-guides)
- [R11 · Blizzard · Midnight housing and neighborhoods](https://news.blizzard.com/en-us/article/24244457/come-home-to-azeroth-with-housing-in-midnight)
- [R12 · Wowhead · order types and requirements, verify current rules](https://www.wowhead.com/guide/professions/patron-work-orders)
- [R13 · Blizzard · historical competition, verify current calendar](https://worldofwarcraft.blizzard.com/en-gb/news/10057897/stranglethorn-fishing-extravagan)
- [R14 · Wowhead · duel achievement, check current criteria](https://www.wowhead.com/achievement=1157/duel-icious)
- [R15 · Blizzard · Midnight outdoor hunts](https://news.blizzard.com/en-us/article/24225580/hunt-or-be-hunted-with-the-prey-system-in-midnight)
