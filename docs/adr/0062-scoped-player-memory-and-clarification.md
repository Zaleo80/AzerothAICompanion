# ADR 0062: Scoped player memory and conversational clarification

## Decision

On 2026-12-04 the Product Owner authorized the companion to distinguish lasting player intentions
from incidental requests, retain temporary constraints and active goals with their own scope,
and correct its understanding during onboarding and later conversations.

Use the existing explicit Chat request and subscription provider. One general model policy
classifies player statements; no quest, class, profession or situation keyword strategies are
introduced. The existing request returns bounded structured memory changes alongside its answer.
No additional inference runs to classify, save, expire or display memory. Background assessments
and navigation can read effective intentions but cannot write player memory.

## Scope and provenance

- `durable`: a stated lasting preference or correction.
- `session`: a temporary constraint with an explicit deadline when supplied, capped at twelve
  hours and the current observed collector session. A supported session-ended observation also
  ends its influence. Reload/session changes can therefore expire a session constraint early.
- `goal`: an explicitly chosen ongoing objective, retained until the player changes, cancels or
  reports completing that intention. Game events alone never retire it or establish goal completion.
- Incidental questions remain Chat history without acquiring an ongoing memory entry.

SQLite character state owns the additive memory log, not a Markdown file. Each entry retains its
scope, original player message, exact source quote, request ID, creation time, optional deadline,
profile-field association and replacement references. Current provider projections contain only
effective intentions and their reference IDs; archived source messages are not supplied as active
memory. Replaced entries and original onboarding prose/legacy notes remain available in local
state for provenance. Expiry and retirement remove influence without deleting that history.
Manual profile saves archive the prior written profile. Onboarding clarification revisions and
their player/companion discussion are archived only with the final profile save, not on cancel.

The legacy explicit **Keep as goals / character notes** checkbox still saves the original text.
Automatic memory does not require that checkbox. A correction can supersede an identified legacy
note while preserving its raw text. When replacing a mixed note, the model must retain unrelated
intentions in the replacement. Existing databases default to an empty scoped-memory log; original
notes, conversations, profiles, observations and consent remain intact.

## Corrections and boundaries

The model must ask one focused question when persistence, duration or a material contradiction is
ambiguous. Proposed changes need an exact quote from the current player message and valid current
replacement references. Windows validates the complete change set before applying any of it,
limits entry sizes and counts, rejects unknown fields and cross-scope temporary replacements,
and checks that preferences, notes, memory and collector session did not change during the request.
A rejected change leaves the Chat reply readable and adds the actual local save outcome.

Profile corrections are effective overlays over the original human-written fields. They never
change explicit role/group/challenge/provider/capture settings, observations, source evidence,
quest completion, checklists or the current progression itinerary. A subsequent manual profile
save supersedes old field overlays and receives a monotonically newer profile timestamp. An
explicit guidance reset also clears the memory log. In-flight assessment results captured before
a memory edit cannot overwrite advice using stale player intentions. Saving or expiring memory
does not create automatic work; the next authorized request receives the effective context.

## Onboarding

Add an optional **Review with companion** conversation to the wizard's final review page.
The player can answer clarification questions and correct draft prose. Enter sends and Ctrl+Enter
inserts a newline. Proposed changes affect only known prose fields; hard settings remain exactly
as selected. The updated answers are visible in the review and remain editable through Back.

This explicitly supersedes ADR 0058's exclusion of provider-assisted interpretation for this optional
player-requested conversation. Ordinary wizard navigation and saving remain local. The draft and
its discussion stay private to the wizard until the player saves the profile. Cancelling leaves
live preferences, player memory, Chat/background histories, map annotations, advice and plans
unchanged. Provider requests still use the existing uncertainty marker and recovery boundary;
the draft is not replayed after restart. Research caching excludes draft conversations.

## Verification

Use fake providers, generated native controls, temporary SQLite stores and a fixed clock to verify
restart persistence, session expiry/logout, explicit goal retirement, raw-text preservation,
transactional validation, stale-edit rejection, background write exclusion, provider context/schema,
and actual onboarding review/clarification/save controls. Build and test in Release after preparing
the pinned helper assets. In-game collection and authenticated model memory classification remain
separate live acceptance checks; automated tests make no real AI requests.
