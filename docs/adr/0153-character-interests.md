# 0153. Capture character interests in the existing onboarding analysis

The Product Owner authorized adapting onboarding to interpret one description
and attach an interest weight or avoidance to relevant gameplay domains. This
extends ADRs 0088–0091 and 0149–0151. Both editions use one workflow.

## Describe and review

Keep the six stages. The existing private `strategy_propose_goals` call can
stage goals and a separate list of interests together. The same setup request
can handle a description containing only interests. Keep the existing identity
claims for every previously reviewed goal. A recommendation, suggested goal
or completed activity cannot establish an explicit interest.

Each proposed preference carries an exact quote from the submitted description
and one valid domain, element or activity path. A condition must be an exact
excerpt from that quote. The catalog supplies allowed paths to both the schema
and host validation. A valid path identifies a topic, never whether a character
can perform it. The model interprets the player's meaning. The host checks
structure, scope and literal evidence. An exact quote alone cannot prove that
the interpretation is correct.

The optional editor inside Your goals shows the interpreted topics. Adjust
the level, refine the condition or remove a preference locally. Preserve the
original quote alongside a manual change. Retain removed entries privately
so repeating the same interpretation cannot silently restore them. A later
description can add new preferences without clearing omitted ones. Reject
stale results. Any edited levels and conditions stay in the draft until Done.
Cancel discards them. Balance remains limited to personal goals. Reopening an
unchanged current profile does not request a new analysis.

## Planning

Interest weights are independent across topics. Use 1 for some interest, 2
for enjoyment and 3 for a favourite. Show these as words. The separate value
−1 means the player prefers to avoid the activity. It follows the existing
optional-tip rules. Preserve old free-text avoidances and explicit hard limits.
Omission is unknown. A neutral correction withdraws a preference.

Use the closest applicable match. A preference for one activity does not
become a preference about all its siblings. Walk element ancestry for broader
defaults. Conditional statements require contextual interpretation in the
existing assessment. Do not assign their weight to an entire domain locally.
Keep explicit, scoped Chat corrections ahead of inferred behaviour. Preserve
duration and expiry. Never add parent and child weights together, rebalance
goals from a stated interest or use interests to establish access or progress.

Character interests remain local to the selected character even when inheriting
a shared balance. The compact assessment context includes active interests
and conditions without their original quotes or removed entries. The same
request-owned preference lookup can page through them. No additional inference
trigger, retry or new tool is introduced.

## Compatibility and recovery

Profiles with no interests retain their previous JSON representation.
Existing goals, locks, exclusions and archived plans need no conversion.
The first saved list adds an optional field to the existing profile. Preserve
unrecognized historical paths but leave them out of active planning.

SQLite stores a format-1 recovery copy in `character_interests`, keyed by the
edition-specific character ID and bound to the exact remaining preferences.
The character record, the copy and any matching shared profile edit are
written in one transaction. Explicit reset clears the copy. A stale preference
editor cannot replace a newer interest-bearing profile.

Older binaries cannot interpret the new field and may omit it when saving.
Recover a missing list only if the previous copy still matches the complete
profile with interests omitted. If an old binary changed the profile or reset
the character, the changed profile takes precedence. Recovery cannot be
guaranteed in that case. A subsequent current save without interests clears
the unmatched copy. Keep the installation's data backup before downgrading.
This recovery mechanism concerns SQLite character interests only. Legacy
JSON imports retain their source files.
