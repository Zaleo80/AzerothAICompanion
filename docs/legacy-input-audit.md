# Legacy input audit

The audit follows each value from entry through storage and provider use. An old name alone does
not make a field disposable. The relevant decisions are ADRs 0062, 0088–0092 and 0117.

| Area | Cleanup | Compatibility and verification |
|---|---|---|
| Preferences | Removed the setup conversation, prose correction path, alternate suggestion append path and empty revision-list save callback. | Done uses the character preferences save path. See CharacterOnboardingTests and PlayerMemoryTests. |
| Saved profiles | Removed description snapshots, weight and settings revisions, the history chart, restore and undo commands, and historical lookup results. | A numeric version still protects against stale edits. Old profileHistory and goalPreferences.history fields are ignored on read and omitted on save. See PhaseOneStrategyTests and PlayerMemoryTests. |
| Goal analysis | Sends the current description, constraints and goal identities with timing, provenance, status, balance and objective links once. Only the goal proposal tool is advertised. The final response contains text. | Host validation still requires a complete identity partition, original player wording for explicit interpretations and compatible locks. See GoalReconciliationTests and PhaseOneIntegrationTests. |
| Chat, assessment and navigation | Removed setup correction instructions, blank playstyle answers, empty memory references, local onboarding flags, review version and description hash from provider projections. | Nonempty older fields still supply player intent and support explicit Chat corrections. Structured selection, hard limits and original timestamps remain relevant. See PlayerMemoryTests and CharacterVoiceTests. |
| Windows settings | Retired serialized companion switches and model migration marker. Known old keys trigger a rewrite on load. | Runtime receiver guards remain available for isolated tests. Retired provider selection still triggers one-time model migration. See ModelSettingsTests, ScriptRemovalTests and VisualLocationTests. |
| Map | Removed the unused grid flag and hidden filter text from the saved model. | Existing SQLite JSON loads with unknown fields ignored. The next normal save omits both keys. Active map search, categories, sources, follow mode, map ID, window layout and mute remain independent. See MapViewSettingsTests and ActiveCharacterTests. |
| Addon | New characters collect locally with the visible strip at 2 FPS. Removed instructions to enable these options manually. | Explicit stop, display and speed choices persist. The first UI reload or logout still provides the required saved baseline. |

The Product Owner's current-only profile decision supersedes earlier profile revision retention.
This does not change observation evidence, Chat memory provenance or the source wording of current
reconciled goals. A field-test backup is separate from application persistence. The former shared
role remains a read-only migration input. Per-character roles, group mode and difficulty limits
still affect planning. Character-specific AI control, model choices and authentication profile
paths remain active settings.

On first launch the guided setup opens automatically. The application checks local registry
and conventional installation paths for the Forever executable and a matching flavor marker.
The user can change the selected installation under Advanced settings. Installation still
requires confirmation. The guide offers to open Battle.net and shows how to enter `/acc update` or `/accupdate`
after login. The worker discovers the first export and respects an explicitly selected account
path. On import the waiting page closes and the character can enter Preferences directly.
Describe includes an optional bank alt chosen from imported names or typed manually. Cancelling
leaves the draft unsaved. PortableRegressionTests, FileProxyTests, CharacterOnboardingTests
and VisualRateTests cover this flow.
