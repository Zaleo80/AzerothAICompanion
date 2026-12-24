# Talent and Legacy point advice (2026-11-30)

The progression collector reuses its trait reader for active class talents and the three Legacy trees.
The active specialization-group combat config is a guarded fallback when the class-talent active config
is absent. Currency observations exclude staged changes; allocated nodes and up to 64 purchasable
entries can include staged edits and are labeled accordingly. Shared tree currencies are compared by
config/currency identity, never summed. A bounded persisted baseline distinguishes newly earned points
from initial discovery, spending and refunds; unsupported observations do not erase that baseline.
Point/currency and rewarded achievement events refresh context and enter the existing Windows batch,
without an addon AI request or any point-spending API.

The Legacy challenge reader scans bounded public achievement categories and subsequent tiers without
changing UI filters. Only challenges with a positive observed Legacy currency reward are included,
with criteria and separate account/character completion flags. Coverage stays partial; missing data,
other rulesets and point eligibility require observation or exact-version research. Tree and challenge
failures are isolated. Advice prioritizes suitable rewards in the current area or level/skill band,
within the retained route, goals, risk and shared budget, and recommends manual point allocations.

Checked Blizzard UI contracts on the Forever branch:

- [Legacy constants](https://github.com/Gethe/wow-ui-source/blob/forever/Interface/AddOns/Blizzard_APIDocumentationGenerated/LegacyConstantsDocumentation.lua), [currency reads](https://github.com/Gethe/wow-ui-source/blob/forever/Interface/AddOns/Blizzard_LegacySystem/Blizzard_LegacySystemUtil.lua), and [challenge reward lookup](https://github.com/Gethe/wow-ui-source/blob/forever/Interface/AddOns/Blizzard_LegacySystem/Blizzard_LegacyAchievementOverrides.lua).
- [Shared traits declarations](https://github.com/Gethe/wow-ui-source/blob/forever/Interface/AddOns/Blizzard_APIDocumentationGenerated/SharedTraitsDocumentation.lua) for currencies, nodes, purchase eligibility and currency update events.
- [Forever class talent config selection](https://github.com/Gethe/wow-ui-source/blob/forever/Interface/AddOns/Blizzard_PlayerSpells/Camelot/ClassTalents/Blizzard_ClassTalentsFrame.lua) and [specialization declarations](https://github.com/Gethe/wow-ui-source/blob/forever/Interface/AddOns/Blizzard_APIDocumentationGenerated/SpecializationInfoDocumentation.lua).
- [Challenge category enumeration](https://github.com/Gethe/wow-ui-source/blob/forever/Interface/AddOns/Blizzard_LegacySystem/Blizzard_LegacyChallengeDetailPane.lua) and [achievement criteria fields](https://github.com/Gethe/wow-ui-source/blob/forever/Interface/AddOns/Blizzard_AchievementUI/Mainline/Blizzard_AchievementUI.lua).

Validation: pinned official helper assets prepared; Release build passed without warnings or errors.
All 237 tests passed with `dotnet test AzerothAICompanion.sln -c Release -- xUnit.ParallelizeTestCollections=false`.
The initial parallel run crashed in an existing WinForms RichTextBox rendering check; serialization
completed the whole suite. Point tests use fake Lua APIs, temporary state and a fake provider. No in-game point gain, real challenge
availability or authenticated live research was exercised. Loading the updated addon requires a manual
UI reload/login; exporting via SavedVariables still requires reload/logout. The optional visual context
channel retains its existing separate consents and complete-packet validation.

The separately staged self-contained executable passed its published dependency smoke check, including
SQLite, WinForms, bundled official helper/tool runtime, embedded addon files and generated visual
fixtures. No screen capture or provider request was performed. The installed executable and addon were
not replaced by this check.

# Single-pixel display verification (pending in-game checks)

Run separately on live Forever and Retail with matching collector and companion builds.
Record the game build, physical client width, UI scale, HDR setting and display rate.

1. At 1920 pixels or wider, check that the row touches both edges, occupies one physical pixel and passes clicks through. Compare fresh location samples **and** consecutive context page numbers against `/acc legacy` at the same rate. Compare elapsed time for complete transfers of equivalent size at two and five updates per second. A moving map marker alone does not establish context throughput.
2. Use `/acc stripe`, then `/acc unlock`. Drag to the middle, lock and test both edge commands. Verify reacquisition without restarting Windows. Cover part of the data and confirm damaged packets are rejected. Uncover the row and verify recovery.
3. Change UI scale and monitor DPI, and repeat with HDR where supported. At 3640 × 1920 test `/acc left` on a fully visible portrait edge and `/acc right` on a fully visible right edge. Check for six marker pixels and one physical column. Restore to 2560 × 1440 and verify horizontal fallback, then span again and verify the saved edge. With both dimensions below 1773 pixels verify the original display. If colour processing prevents decoding, verify that `/acc legacy` restores reception.
4. Switch characters and editions. Verify independent positions, rates, visibility and manual mode after a normal logout and login. With `/acc visual off`, neither display nor drag handle should remain visible.

# Visual display scaling check (2026-11-30, 0.6.10)

The installed addon displayed both strips, but the former Windows decoders rejected the current display scale. The location header occupied alternating three/four-pixel blocks; the dense context grid also used a fractional scale outside the former half-pixel candidates. Both decoders now derive bounded grid candidates from the three header blocks and validate the complete packet checksum. Freshness, character matching, consent and saved-position fallback are unchanged.

Automated validation: pinned official helper assets prepared; `dotnet build AzerothAICompanion.sln -c Release` passed with zero warnings/errors; `dotnet test AzerothAICompanion.sln -c Release` passed all 212 tests. Generated fixtures cover fractional location/context scales, location corruption and cropping, packet damage, replay, expiry and opt-in behavior. The staged single-file dependency smoke check passed without screen capture or provider requests.

Separate manual game check: with the existing capture opt-in enabled, the original decoder rejected three visible-region samples. The corrected decoder accepted fresh location packets and consecutive context pages from the same running client. After safe staged deployment and a fresh process, the map showed a one-second-old visual position instead of the older saved position. The complete context import subsequently recovered without a reload: the old-context footer cleared and local persistence updated. Actual walking after deployment still awaits the player's confirmation. These checks used only the existing narrow visible-region capture, retained no images and sent no diagnostic AI request. No addon installation, game input or reload was performed. Authenticated live research was not tested as part of this fix; other display/HDR configurations and Blizzard policy approval remain unverified.

# MVP update (2026-11-29)

ADR 0006 supersedes the old addon UI, two-way inbox and service instructions below. The deployed 0.2.0 collector is outbound only, with Windows-owned batching and preferences. All six installed files match the source. Automated collector/Lua tests pass; no in-game loading test or new schema 2 export has yet been observed. ChatGPT profile metadata currently reports signed out; real research remains unverified until browser sign-in and sharing consent.

# Forever compatibility baseline

Initial target, checked 2026-11-29: latest **locally installed** Forever `1.60.1.71139`. The installation's `.build.info` associates it with product `wowf`; its `_forever_/.flavor.info` also reports `wowf`. Two installed Forever addons independently declare `## Interface: 16001`; the addon uses that interface and `AllowLoadGameType: camelot`. Confirm `select(4, GetBuildInfo())` in the client before release. The actual version/build/date/interface are collected dynamically, never replaced by the baseline constants.

Runtime collection uses API presence checks, protected collector calls and guarded event registration. Unsupported, restricted or secret values result in an unavailable section. It does not try to inspect or bypass secret game values. Individual collector failures do not stop other collectors.

## Checked source contracts

These are Blizzard-generated declarations/source distributed through the Forever UI source mirror. They can drift from an installed patch; capability detection and an in-game smoke test remain necessary.

- [QuestLog declarations](https://github.com/Gethe/wow-ui-source/blob/forever/Interface/AddOns/Blizzard_APIDocumentationGenerated/QuestLogDocumentation.lua): `GetNumQuestLogEntries`, `GetInfo`, `GetQuestObjectives`, `GetAllCompletedQuestIDs`, `ReadyForTurnIn`, `IsComplete`; `QUEST_ACCEPTED` has a quest ID rather than an older Classic quest-log-index payload. `QUEST_TURNED_IN` reports an actual observed turn-in. `QUEST_COMPLETE` opens the completion interaction and is not counted as a turn-in. `QUEST_REMOVED` does not establish abandonment.
- [Item declarations](https://github.com/Gethe/wow-ui-source/blob/forever/Interface/AddOns/Blizzard_APIDocumentationGenerated/ItemDocumentation.lua): `C_Item.GetItemInfo`, `RequestLoadItemDataByID`, `ITEM_DATA_LOAD_RESULT` for asynchronous item information. Full item links are retained when available; enchantments and damage stats are not yet separately parsed.
- [Forever UI source](https://github.com/Gethe/wow-ui-source/tree/forever): native UI frame templates, character globals, supported login/location/equipment/quest interaction events. Event registration failures are diagnosed rather than assumed supported.

## Validation still needed inside the game

Additional progression API contracts checked against the same Forever UI source mirror:

- [C_SkillInfo](https://github.com/Gethe/wow-ui-source/blob/forever/Interface/AddOns/Blizzard_APIDocumentationGenerated/SkillInfoDocumentation.lua): visible skill rows, rank/cap/category fields and `SKILL_LINES_CHANGED`. Collapsed rows and recipes are not assumed available.
- [C_Reputation](https://github.com/Gethe/wow-ui-source/blob/forever/Interface/AddOns/Blizzard_APIDocumentationGenerated/ReputationInfoDocumentation.lua): visible faction rows, standing/threshold fields and `FACTION_STANDING_CHANGED`. Omitted factions are unknown.
- [Class talents](https://github.com/Gethe/wow-ui-source/blob/forever/Interface/AddOns/Blizzard_APIDocumentationGenerated/ClassTalentsDocumentation.lua) and [shared traits](https://github.com/Gethe/wow-ui-source/blob/forever/Interface/AddOns/Blizzard_APIDocumentationGenerated/SharedTraitsDocumentation.lua): active config, tree nodes, ranks, definitions and currencies. This adapter runs only when those APIs expose an active configuration; other talent systems remain unavailable. It never spends points. Staged changes are explicitly noted. `PLAYER_TALENT_UPDATE` and `TRAIT_CONFIG_UPDATED` refresh local context.

Load the addon with Lua error reporting enabled. Confirm Interface 16001, the actual `GetBuildInfo` result and each collector status. Verify empty equipment slots, uncached items, active/ready/historical quests and different classes/factions. Confirm moving/resizing/scaling and profile persistence. Open/close quest/NPC interactions, enter/leave combat, and verify automatic preparation is deferred. Export, reload, process a real request with consent, reload again and verify a matching receipt. Switch characters with pending batches and ensure no cross-character acknowledgement.

Automated Lua tests parse all addon files and execute batching/collector logic in MoonSharp. They are not an exact WoW Lua or UI runtime. No game-client smoke test, live API request or service installation has been performed as part of initialization.

## Forever character names (0.2.2)

Forever characters have first and family names. The collector now preserves both UnitName return components as firstName/familyName and captures GetUnitName's full display string when available. It never uses a realm as a surname. Windows shows fullName (or available name components for older exports), while GUIDs remain the persistence/conversation key. A new UI reload/export is required to obtain the surname missing from earlier snapshots.

API references: https://raw.githubusercontent.com/Gethe/wow-ui-source/forever/Interface/AddOns/Blizzard_APIDocumentationGenerated/UnitDocumentation.lua ; firsthand Forever compatibility report: https://github.com/ATTWoWAddon/AllTheThings/issues/2630 . The generated declarations retain generic unitServer terminology; the runtime meaning on Forever is the surname, as documented by the firsthand compatibility report and confirmed by the Product Owner.
