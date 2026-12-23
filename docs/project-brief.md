# AzerothAICompanion product brief

*Your journey. Your goals. Your AI companion.*

The Product Owner extended scope on 2026-12-22 to cover the current live Retail and
Forever clients in one character selector. Keep observations and progression separate
per game and character. See [ADR 0128](adr/0128-retail-and-forever.md).

## Main product goal

Confirmed by the Product Owner on 2026-12-02. This is the main goal against which product
decisions, implementation priorities and acceptance should be assessed.

AzerothAICompanion is a Windows application that guides the player throughout their journey in
**WoW:Forever and World of Warcraft Retail**, using their **ChatGPT subscription** for AI assistance. It is intended for a
second screen beside the game. The player remains free to follow the guidance, take a detour,
change their priorities or do something else.

The application is **AzerothAICompanion** and the add-on is **AzerothAICompanion — Collector**.
The tagline confirmed on 2026-12-08 remains unchanged. New installations use the product name for
the executable, collector, SavedVariables and database. Upgrades retain access to existing
authentication profiles, collector data and local history.

The player describes their playstyle, goals and preferences in ordinary human language during
character initialization, or later in Chat. Clear stated preferences and goals can acquire scoped
memory automatically; **Keep as goals / character notes** explicitly retains the original text.
Those saved descriptions remain persistent context for that character. Advice combines the
known character observations, saved playstyle and preferences, and applicable researched evidence
to recommend useful next steps.

One accepted structured itinerary connects progression advice, checklist criteria and sourced
map destinations. Conditions and dependencies describe planning, not observed completion.
Each new assessment accounts for the effective onboarding goals, explicit active goal memories
and session wishes: connect them to useful steps or explain a deferral/blocker and reconsideration
condition. The local **Why this plan…** view retains the displayed plan's original goals and reasons.
These are planning decisions, not observed progress or permanent preference changes.
Character → **Objectives** keeps chosen ambitions as persistent, reviewable entities with priorities,
constraints, prerequisites, lifecycle and success criteria. Existing explicit goals become proposals;
the player accepts them. Accepted objectives link to the same itinerary steps used by advice and
selected map markers. Manual completion remains separate from observed quest-phase proof. Objective
edits stay local and apply to the next authorized assessment. See [ADR 0086](adr/0086-persistent-player-objectives.md).
Consider useful primary and secondary professions according to the player's goals and journey;
brief optional opportunities belong beside relevant steps. Fishing has no special priority,
compulsory detour or dedicated advice section. See ADR 0076.

[Release E](adr/0115-journey-integration.md) adds a consolidated Progression overview
under Character → Advanced settings, optional local character comparisons and separate
account and personal Legacy objectives. [Release D](adr/0114-activities-and-session-planning.md)
adds Activity and readiness in Objectives and Activities & session in Gameplay profile.
Use these for encounter goals, time budgets, commitments, PvP, practice and recurring work.

[Release C](adr/0113-craftsmanship-and-collections.md) adds Crafting & economy and
Collections to Gameplay profile. Configure independent skill, recipe, production, savings,
upkeep, quest, faction, Legacy and collection goals in Objectives. Select Partial catalogue
when all known entries could still leave part of the ambition unresolved.

[Release B](adr/0112-development-and-exploration.md) adds two pages under Character →
Advanced settings → Gameplay profile. Development review shows worn items, gear targets,
changes since assessment, skills, talents, visible spells, stable pets and mounts.
Exploration shows visits and eligible flight coverage. In Objectives, edit the existing
goal and add a FlightNetwork criterion with a blank target to finish a weighted flight
ambition. Save and accept the proposal. For a separate new ambition use Track eligible
flight points. General exploration stays independent of that network.

Release A adds automatic Levelling and EndGame context, per-goal timing and a derived
planning balance. Character → Advanced settings → Gameplay profile → Progression
shows the current phase and priorities. Saved importance and locks survive completion.
In Preferences, select a goal on Your goals to set when it applies. Both phases remain
the default for older goals. Choose the finite maximum-level option only when reaching
the cap itself satisfies the goal. Ordinary levelling interests pause there.

In Objectives, add criteria, save and accept the objective. Enter a target ID for an
item, skill, spell, talent node, recipe, faction, Legacy challenge or flight (for example
`flight:6`). Level, MaximumLevel, Gold and FreeSlots need no target ID. Enter a minimum
level, rank, standing, quantity or amount in copper. Leave the minimum at one for
yes/no checks. Maintain reopens a satisfied stock, free-space, gold or standing target
on a verified shortfall. Alternatively set a repeat interval of 1–8,760 hours after
completion. The next applicable import evaluates it. Reopen preserves the previous
completion. See [ADR 0111](adr/0111-gameplay-phases-and-completion.md).

Phase 1 adds a mandatory sequential setup presentation: Describe, Quantify, Extend, Balance,
Companion behaviour, Adaptive intelligence, Review & finish. The description example is editable
inspiration selected by the player, never a prefilled profile. Structured suggestions remain private
and unselected until review. Character → Gameplay profile manages weighted/locked goals, shared or
character scope, temporary focus, modes/adaptation, history, development, reservations and recommendations.
Readiness and preference evolution remain separate. See [ADR 0087](adr/0087-phase-1-strategic-intelligence.md)
and the [Phase 1 implementation ledger](phase-1-release.md).

Character initialization uses a native wizard with optional human-written answers, visible
examples and the existing hard settings. It covers experience, story/leveling pace, separate solo
and group playstyles, PvE/PvP interests, immediate/later goals and other wishes, with a review before
saving. Preserve original writing per character and allow later editing. See
[ADR 0058](adr/0058-character-onboarding-and-context-reset.md).

The companion distinguishes lasting preferences, temporary session constraints, active goals and
incidental questions. It asks for clarification when scope or a correction is ambiguous and can
supersede outdated intentions while retaining their original wording and provenance. Optional
onboarding conversation updates a reviewable draft; the player saves the final answers. Memory
never establishes game progress or changes explicit application settings. See
[ADR 0062](adr/0062-scoped-player-memory-and-clarification.md).

Guidance spans the character's whole journey:

- Levelling and end-game progression.
- Professions, crafting and gathering.
- Discovering and learning flight points and other useful world, travel and progression elements.
- Class-specific development and capabilities, such as portal training for mages when applicable.
- Experiencing the story and lore, learning the game, or progressing as quickly as possible toward
  a chosen level or goal, according to the player's stated preferences.

Class spell-training advice appears when useful new spells become learnable, or shortly before
the immediately next level when observed XP establishes that the player is nearly there. Do not
keep distant unlocks, generic city-visit reminders or their spending reserves in the briefing.
Reassess and remove premature or already satisfied training notes during normal assessments;
routine XP updates do not request AI. Explicit Chat questions can still discuss future unlocks.

Each gameplay assessment explicitly reviews useful currently learnable class upgrades,
including missed earlier ranks, against current known spells, exact-client offerings and
the shared budget. Keep current preparation evidence available in follow-up deltas. Before
recommending group combat, assess the selected role's spells, equipment, resources and actual
encounter demands against the player's comfort preference. Sequence verified, affordable
preparation before another run; entry levels and quest bands alone do not prove readiness.
An unrelated/filtered trainer window is no evidence that upgrades are unavailable. Retained
private review findings are model reasoning, never observations or research provenance.

Spellbooks can retain multiple learned ranks. Compare every matching observed entry before
recommending an upgrade; a lower rank or a partial lookup does not establish the highest rank.
Positive evidence of the proposed or a verified higher rank satisfies that training even with
partial coverage. Public offerings do not prove a character needs them. For any class, a partial spellbook can support one
conditional Quests note per character and spell rank at a convenient trainer stop. Require a researched
current offering and verified eligibility. Suppress learned ranks, duplicate reminders, speculative
reserves and dedicated detours. Keep unresolved requirements private.

The same near-level timing applies to advance allocation advice for level-earned talent points.
When observed XP establishes that the immediately next level is close, research whether it grants
a point and recommend the specific next node, target rank and benefit for the player's playstyle,
roles and active goals, conditional on earning that point. All current points being spent must not
suppress this lookahead. Do not prescribe allocations several levels ahead or assume a point at
every level. Current unspent points and useful non-level earning opportunities remain separate.
The private preparation review explicitly covers talent allocation alongside training and activity
readiness, with current build/currency/staged-edit evidence retained on assessment deltas.
Visible advice includes talent/Legacy only for useful current action or verified timely preparation.
No-point balances, unverified future points and routine no-change findings stay in the private
review. Remove old status filler and clear an otherwise empty panel instead of repeating it.

Chat is also an on-demand assistance channel. The player can ask for practical help, quest details,
explanations of objectives, or help finding difficult-to-locate items, enemies, NPCs and places.
They can ask for the closest relevant service, such as a suitable trainer, mailbox or inn, using
the supplied character and location context and researched access and travel evidence. Proximity
alone does not establish that a service is suitable or reachable.

Chat also supports broader questions and conversation, including gearing advice, class play,
dungeon preparation, dungeon and boss tactics, and story/lore explanations. Answers use the
character's context when relevant and current, version-applicable research when needed. General
conversation remains available without character context. Ordinary assistance does not require
the persistent checkbox; enabling it saves the player's text as ongoing character context.
Relevant findings can include sourced map markers or an independent requested journey with a
local draw action, while preserving the progression plan.

Generated textual replies use an in-world voice reflecting the character's supplied race, known
gender/pronouns and class/archetype/role, shaped by their human-described playstyle. Voice preserves
clear actions, exact game names and grounded facts. Missing identity details are not invented.
See [Character voice and Chat presentation](chat-presentation.md).

Advice should read as a thoughtful companion's connected plan, with reasons and trade-offs shaped
by this character's priorities. The compact numbered next steps support the map and checklist;
their configured maximum is a ceiling. Supporting Quests, Professions and Gear prose appears only
when it adds useful current detail. Clear obsolete reminders instead of filling every category.
Racial voice belongs in the advice sentences, rather than only a greeting.

On each authorized assessment, review all known active quests against the player's playstyle,
including useful progress along the selected journey. Use the local data tools and applicable
research to identify overlapping objective areas, remaining materials and predictable return or
follow-up stages. Recommend concrete useful opportunities beside the relevant step; a brief
stop can suit relaxed efficient play without becoming a compulsory farming trip. Keep optional
quest progress separate from the primary action's completion and return requirements. Record
the reasons for selection, opportunities, deferrals and the planning horizon privately; these
are model reasoning, never observations or research provenance. No named quest/creature rule,
fixed farming sequence, minimum step quota or movement-triggered assessment is introduced.

Forward planning starts from effective player memory and the player's stated playstyle. Connect
current work to useful upcoming milestones for active goals, explaining why the preparation matters,
when to change focus and which supported conditional stages follow. Keep meaningful story and
experience valuable on their own terms. A compact checklist must not reduce the planning horizon
to nearby XP work or leave an ongoing goal indefinitely as a passive reminder. Include useful
supported later stages within its capacity and a concise next milestone in supporting prose when
capacity or evidence limits it. Research level requirements and readiness separately; never prescribe
a fixed class, quest, creature, level or dungeon sequence. Manual Chat retains its separate behavior.

Review quests before they become poor uses of the player's time. Suggest abandoning outgrown
quests when researched remaining XP, effort and downstream value no longer serve the player's
goals. Preserve relevant dungeon preparation, class lore, attunements, story and worthwhile
upgrades; low XP alone does not establish that a chain is disposable. Research each stage's value.
On each authorized assessment, explicitly recommend abandoning a researched outgrown quest when it
has no further relevant class lore, dungeon connection or other remaining benefit for the player's
goals, rather than indefinitely deferring it or waiting for a full log. Name the quest and give a
short reason in Quests. For retained outgrown quests, explain what they lead to and the useful
preparation or reconsideration milestone. Unknown follow-ups remain unknown; neither acceptance
nor earlier retention proves future value. These remain recommendations for manual actions.

Look beyond the active log for meaningful class progression, weapon/gear/ability rewards and other
upcoming unlocks at relevant milestones and before leaving a hub. Research eligibility, prerequisites
and actual benefit from the character context. Suggest the next useful pickup/preparation in time,
without a fixed quest/class/dungeon schedule or assuming a level deadline. One selected milestone
must not obscure another timely opportunity. Named player examples guide this general reasoning;
they do not become special recommendation branches.

Recommend a suitable dungeon early enough to prepare and find or form a group during its useful
progression window. Explain when to assemble the group, the player's role and remaining preparation
from exact-client research, level, gear and preferences. Absence of an observed party does not
prevent suggesting a group; respect explicit solo-only choices and keep execution conditional on
appropriate readiness. Do not infer a missed dungeon window from quest level alone.

Before a selected dungeon run, research its associated quests and prerequisite chains beyond the
active log or the single goal that motivated the run. Recommend as many unfinished, eligible,
available pickups as the player's explicit constraints allow, including relevant class/faction
and earlier story stages. Verify completion, acceptance, prerequisites, branches and eligibility
against supported observations and applicable sources; partial history never proves availability.
Do not limit this preparation to exceptional rewards or high XP. Explain practical omissions,
such as travel, prerequisite effort, session constraints or conflicting branches, rather than
silently overlooking a quest. Keep repeatable eligibility separate from historical completion.

Put sourced pre-entry pickups before entry in the shared plan, respecting observed quest-log space,
the configured step capacity and one journey/budget. If preparation exceeds that capacity, retain
the preparation prefix and describe the remaining pickups and later entry timing in Quests instead
of routing past them. Quests offered inside or unlocked during the run remain conditional later
stages. The private preparation review records dungeon quest coverage and pickup/deferral reasons;
it creates no quest acceptance, completion, new inference trigger or manual Chat change.

When the quest log is full or heavily occupied, plan space for useful upcoming pickups and follow-ups
before they are blocked, especially for the selected dungeon quest bundle. Use the supported client's
reported occupancy and standard quest capacity, not a fixed occupied-slot threshold or a limit copied
from another game version. Headers and partial active lists are not complete occupancy evidence;
hidden/nonstandard quests can differ from standard capacity. Missing or inconsistent counts stay
unknown. Weigh useful turn-ins, completing worthwhile work and researched outgrown abandonment
candidates while preserving class/story/dungeon prerequisites and saved goals. Name the chosen
actions and reasons. Completing objectives or recommending abandonment does not itself free a slot.
Capacity bookkeeping alone adds no AI trigger or invalidation of the accepted journey.

Recommend reward selection only at imminent turn-ins with an actual choice between eligible
alternatives. Fixed/guaranteed rewards, automatic XP/money and a sole eligible item receive no
routine 'take this reward' instruction or sale-value ranking. For selectable rewards, recommend the useful character upgrade or other
goal-relevant choice with a reason. If none benefits the character, compare verified reward
quantities and vendor values and recommend the highest proceeds. An auction alternative requires
tradeability and applicable current market evidence supporting better realistic net value; bound
rewards cannot be auctioned. Research missing choices/stats/prices, keep uncertainty, and never
treat future rewards or unsold items as carried money.

Separately, proactively recommend eligible quest pickups whose researched rewards are exceptionally
beneficial for current needs or upcoming goals, including guaranteed rewards. Explain the benefit
and why starting now is worthwhile, accounting for prerequisites, effort, travel, costs and readiness.
Keep the pickup in the shared journey and avoid turning minor upgrades into unnecessary detours.

Selected dungeon grouping advice also identifies the sourced outdoor entrance or access approach
as a map destination during the gameplay assessment. A guide link or party-finding instruction alone
does not ground a journey. Apply the same destination grounding to every selected physical stage,
including preparation, objectives and conditional returns. Use the character's configured step
capacity for useful supported stages in prerequisite order, without filling a quota or stopping at
group formation. Keep grouping, quest objectives and hand-in confirmations distinct. Check all
remaining requirements before planning a quest's return; one dungeon item may be only part of it.

The same review applies to already accepted quests and rewards at later chain stages. Research the
payoff, remaining preparation and likely useful life against current gear and near-term alternatives
before retaining a generic group deferral. Recommend a concrete timely preparation/grouping action
while the benefit matters; distinguish execution difficulty from the chain's priority. For a player
who values class lore, the story is an independent benefit even after a gear reward is outclassed.
Keep this reasoning general and grounded, without fixed quest names, expiry levels or strategies.

Before a selected imminent turn-in, research and consider the useful immediate follow-up or branch
in the same assessment, including whether to accept it before leaving the hub and how its next
objective fits the journey. Keep future stages conditional on the prerequisite turn-in and actual
offer/acceptance. Research and planning never establish quest completion or acceptance. Preserve
distinct sourced quest IDs/phases and existing future-route boundaries without new request triggers.
This includes the next hand-in after currently selected objectives that are not complete yet:
consider their return/delivery and worthwhile conditional follow-up before choosing onward travel.

Selected POI should explain the concrete interaction and exact quest name at a quest-giver or
prerequisite stop, with its relation to the planned chain and conditional follow-ups. Pickup/turn-in
interactions remain distinct from later group combat. The panel exposes the existing source, useful
consulted quest/NPC/guide links from pin notes, and a Wowhead quest page for an established quest ID.
Links open on explicit activation only; selection and display remain local and never request AI.
Put the primary external-reference icon immediately after the POI title; keep additional
references in the scrollable content rather than a small bottom-corner link. Explain why the
marker is visible for this character now, its relationship to the current plan or explicit Chat
request, and its progression purpose when supported by existing advice and applicable research.
Use the actual quest objectives/progress and preserve useful factual requirements, including
faction/class/access and group distinctions. Refresh selected details locally as observations
change. Generic exported marker descriptions and quest-level screening are not a substitute
for this context; do not invent rewards, prerequisites, priorities or story connections.

**The key output is text advice paired with automatically plotted travel and key events on the
map for visual guidance.** Text and map guidance describe the same intended journey, priorities,
timing and affordable budget. The map is a core part of the guidance experience and acceptance.
Selected travel connections are labelled directly on the map at their sourced departure and
arrival endpoints. The map shows which flight/transport destination to select without requiring
the former strip above it. Known fares are shown; unknown fares are omitted from visible directions
while remaining unknown in route/budget evidence. See [ADR 0060](adr/0060-map-anchored-travel-context.md).
Independent incidental Chat journeys remain separate from the progression plan and can be drawn
again through their reply actions; the progression route can likewise be restored locally.

This states the intended product outcome, not a declaration that every capability has passed
end-to-end validation. Existing ADRs define the supported observations, evidence requirements,
automatic advice triggers, route research scope, display/restoration behavior and consent boundaries.
Missing facts or route geometry must not be invented to make the output appear complete.

## Implementation and operating boundaries

AzerothAICompanion is a personal, version-aware World of Warcraft companion. A lightweight Lua addon observes context, major events and coordinates. A portable native Windows application owns conversation, preferences, persistence, synchronization, research and advice. GPT provides strategic help with quest order, professions, gear, lore, travel and future preparation according to player goals.

The final deployment is one self-contained .NET 10 WinForms AzerothAICompanion.exe and its embedded optional addon. The official subscription OAuth helper extracts automatically and runs privately; users install no development tools or separate runtime. ChatGPT subscription sign-in is the only supported AI connection. The Product Owner removed all other provider options and their implementation on 2026-12-04; see [ADR 0061](adr/0061-chatgpt-subscription-only.md). There is no API billing fallback.

Every release also embeds the validated public reference snapshots required for its supported
features. A fresh installation needs no initial resource fetch. Later public-data updates remain
explicit, with only bounded revision metadata checked at startup. See ADR 0080.

The MVP uses proven reload/logout SavedVariables export in one direction. It never claims live tracking. Coordinates remain separate and never call an LLM. Windows strategic batching uses 60s sliding, 300s maximum delay and 120s cooldown after observations arrive, with stale/combat/NPC deferral and failure-safe pending queues.

General chat is available without game context. Saved preferences and handovers are player notes, clearly distinct from collected facts. Unavailable collectors must report unavailable. No gameplay automation, memory access, injection, packet inspection or bypasses are permitted.

The Product Owner subsequently authorized the native map, POI overlays, last-exported position/facing, coherent categorized advice, profession relevance/skill-up colouring, and a WoW-inspired theme. See ADRs 0010/0011 and README for current acceptance boundaries. No live transport or bot was authorized.

Scripts / Macros and the inbound diagnostic exception were removed by the Product Owner in ADR 0032.
Explicit Chat may subsequently provide permitted scripts/macros as fenced text with a local
**Copy code** action under [ADR 0064](adr/0064-chat-code-blocks-and-clipboard-copy.md).
The application never executes, stages or sends those snippets into WoW.
