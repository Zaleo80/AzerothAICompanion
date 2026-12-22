# ADR 0114 — Activities, outcomes and session planning

Release D covers phases 8–10. Requested 18 December 2026.

Use Character → Advanced settings → Objectives → Activity and readiness. Pick an activity
and record personal experience, social commitments, risk and preparation. Mark unknown
ratings explicitly. Estimate travel, preparation, group formation, activity and return in
minutes. Zero means no time required for a stage. Blank leaves the total uncertain.
Optional local dates describe the availability window. Apply to draft, save the objective
and accept it. Use independent objectives for access, quests, encounters, equipment,
recipes, learning and helping others. Manual confirmation remains available.

Character → Advanced settings → Gameplay profile → Activities & session shows readiness,
attempts and remaining windows. Set minutes from now and optional commitments for this
character. The limit expires with time or session end. Known action durations share one
budget. Refresh locally does not request advice. Use an existing assessment to reconsider
actual readiness, attunements, risks, difficulty and recovery against sourced requirements.
Prior failure does not establish cause, skill or preference. PvP exclusions still apply.

| Criterion | Target | Evidence |
| --- | --- | --- |
| Encounter | Encounter ID and difficulty ID, e.g. `15:2` | Successful ENCOUNTER_END |
| DungeonReward | Instance ID and difficulty ID, e.g. `42:2` | LFG_COMPLETION_REWARD in a party instance |
| Honor or HonorLevel | Blank with minimum | Observed value |
| PvPMatch | Blank | PVP_MATCH_COMPLETE without a personal win claim |

Use one criterion per encounter in a chosen list. Keep Partial catalogue selected when
full coverage is unresolved. A boss, a map visit, a saved lock and a dungeon completion
reward are different observations. No blanket raid clearance, loot eligibility or PvP rank
is inferred. Use manual criteria for unsupported results.

For an activity with a confirmed daily or weekly cadence select that reset instead of
elapsed repeat hours. Anchor the first upcoming reset to the original observation.
Reopen on a subsequent import when due, retaining the completed cycle. A missing clock
leaves the reset unknown. Use a dated availability window for player-confirmed cooldowns
or seasonal events. Loaded lock matches use exact name and difficulty and remain advisory.
No polling of raid data, calendar invitations, game input or timed AI work is introduced.

See the pinned Forever [reset clocks](https://raw.githubusercontent.com/Gethe/wow-ui-source/d3c9f5a2632e742b0314bd01ac547abf30d4b8f5/Interface/AddOns/Blizzard_APIDocumentationGenerated/DateAndTimeDocumentation.lua),
[Honor](https://raw.githubusercontent.com/Gethe/wow-ui-source/d3c9f5a2632e742b0314bd01ac547abf30d4b8f5/Interface/AddOns/Blizzard_APIDocumentationGenerated/UnitDocumentation.lua),
[match events](https://raw.githubusercontent.com/Gethe/wow-ui-source/d3c9f5a2632e742b0314bd01ac547abf30d4b8f5/Interface/AddOns/Blizzard_APIDocumentationGenerated/PvpInfoDocumentation.lua),
[raid UI](https://raw.githubusercontent.com/Gethe/wow-ui-source/d3c9f5a2632e742b0314bd01ac547abf30d4b8f5/Interface/AddOns/Blizzard_RaidFrame/Mainline/RaidFrame.lua)
and the [encounter event reference](https://warcraft.wiki.gg/wiki/ENCOUNTER_END).
Runtime delivery, restrictions and reset applicability require in-game checks.
The collector exports bounded observations only. Event kinds are outside priority scheduling.
