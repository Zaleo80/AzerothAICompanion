# ADR 0058: Human-written character onboarding and explicit context reset

ADR 0062 subsequently adds optional player-requested clarification of the onboarding draft and
scoped corrections from Chat; its draft/save and memory boundaries supersede the corresponding
exclusion of provider interpretation below. Ordinary wizard editing and saving remain local.

## Decision

On 2026-12-03 the Product Owner requested a new-character wizard with example text and human
writing alongside the hard settings. They also explicitly requested resetting their two characters
and onboarding them again because old context appeared to persist.

Use a native five-step wizard: experience and pace/story; separate solo/group intentions and roles;
PvE/PvP interests and immediate/later goals; practical limits and other wishes; exact review before
saving. Every written answer is optional. Examples are labels, never defaults or saved answers.
No fixed quest, class, profession or situation strategies are introduced. Players can use Back to
revise the review and revisit Character → Character setup later. Not now/Cancel saves nothing.
The app offers setup for an unconfigured character while its main window is active, once per app
session after deferral. It does not interrupt another owned dialog or request setup for General chat.

Persist the original writing in an additive immutable CharacterPreferences.Playstyle record per
character GUID. Existing saved notes remain separate and visible in the review. The existing
preferences dialog preserves the playstyle when editing hard settings. Missing legacy profiles stay
unspecified. Existing provider context projections carry the profile for Chat, assessments and
journey-scoped navigation; both providers receive shared interpretation instructions. No extra
provider request parses, summarizes or saves the writing. Limits are 4,000 characters per answer
and 20,000 total. A failed save keeps the wizard and its draft open. Windows stamps changed writing
at the actual preference save; existing notes retain their original timestamps. Providers reconcile
newer explicit intentions across both channels instead of assuming one channel always takes precedence.

Treat the writing as intentions, not observations, readiness, party availability or permission to
change settings. Respect firm exclusions, soft preferences, solo/group distinctions, story/spoiler
wishes and now/later goals. Ask a focused question when a material conflict with a hard setting
needs resolution. New explicit saved notes may refine older intentions. Temporary gameplay never
rewrites preferences. PvP interest does not itself enable disabled PvP.

## Authorized fresh start

Back up the local database before the specifically authorized two-character reset, with the app
closed. Clear selected characters' notes, profile/settings, both conversation histories, provider
continuation IDs, receipts, generated advice/plans/checklists/pins/journeys and character-owned
research cache entries. Preserve game observations, timestamps, gameplay history, pending events,
request uncertainty/backoff and hourly attempt budgets. Public shared item reference facts, map
view settings, authentication and all global consent settings remain intact. Archive any selected
characters' pending desktop questions so old requests cannot replay saved notes.

An explicit reset marks only those characters NeedsOnboarding. Automatic advice is paused for them
until the wizard is saved; retained pending gameplay events are not acknowledged by setup or reset.
Saving the wizard clears this local pause without making a provider request or changing global
automatic-advice or capture choices. Manual Chat and request-recovery boundaries remain intact.
Ordinary setup is not a reset and preserves all pre-existing notes and histories.

## Verification

Use fake providers and temporary stores for persistence, concurrent request isolation, legacy defaults,
independent roles, cancellation, examples, review/back navigation and the fresh-start boundary.
Render the native wizard from generated UI controls for layout review. Build/test in Release and
smoke-test a staged self-contained publish before replacing a closed executable. In-game collection
and authenticated live research remain separate from automated verification.
