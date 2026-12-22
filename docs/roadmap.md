# Product roadmap

The [product brief](project-brief.md) defines the goal: personalized help throughout the
player's WoW:Forever journey, with concise text and matching automatically plotted travel
and key events on a second screen. The latest accepted ADRs define implemented scope;
this roadmap does not authorize new architecture or request triggers.

## Accepted architecture work

[ADR 0129](adr/0129-open-companion-native-aot-engine.md) defines the open
companion and private Native AOT engine. The [migration plan](ai-engine-migration.md)
tracks implementation and release checks separately.

## Proposed next milestone

[A first adventure without developer help](companion-beta.md) defines the continuity
tests, player study and distribution checks for a proposed private beta.

## Established scope

The application already includes the portable Windows shell, ChatGPT subscription OAuth,
SQLite persistence, independent Chat, scoped player memory and human-written onboarding,
supported context collectors, always-enabled Windows visual import with player-controlled
addon display, event-driven advice,
next-step checklists, native routing and public map/component updates. Inventory, retained
bank/recipes, travel/access and trainer/merchant/auction observations are implemented with
partial/unavailable coverage; they are not future collector MVP promises.

API providers, a Windows service, the old addon advice UI, inbound messages, personal pins,
a separate Navigation tab and manual character spending caps are retired. Explicit Chat can
show permitted fenced code with local copying under ADR 0064; there is no executable or
inbound script channel. Supported gameplay remains the latest WoW:Forever retail client.

## Implemented audit recommendations

These are recommendations from the [application audit](application-audit-2026-12-05.md)
authorized by the Product Owner and implemented in 0.7.37 under
[ADR 0076](adr/0076-structured-journey-and-local-review.md).

1. Added journey-level acceptance cases for personalized advice, quest phase changes,
   preparation, transport, changed goals, logout/restart and independent Chat. Measure whether
   useful advice, checklist criteria and map guidance agree, including honest missing coverage.
2. Introduced one explicit structured itinerary for progression presentation and routing.
   Reduce reliance on matching names and numbered prose while preserving existing source,
   condition, completion and Chat boundaries.
3. Added a local review of effective player memory: original wording, scope, source, supersession
   and expiry, with explicit corrections/retirement and no AI call on editing.
4. Consolidated request, context-readiness and map-coverage status so a player can understand a
   stalled journey and find the existing manual action without diagnostic prose in advice.
5. Added a reproducible synthetic history benchmark and bounded persistence, UI refresh,
   route solve and provider-input timing diagnostics. The baseline identifies whole-character
   serialization allocation as the next storage optimization target; no speculative storage
   migration drops or renews evidence.

Fishing catch samples are a separate manually updatable public resource under
[ADR 0077](adr/0077-updatable-public-fishing-catch-reference.md), with partial coverage and
honest source-build/sample limits. Fishing is considered alongside other professions and
does not receive a dedicated advice section.

## Next validation priorities

The [Phase 1 strategic-intelligence reconciliation](strategic-intelligence-phase-1.md) maps the
new handover against existing implementations and policy boundaries. Its first delivery makes
active goals and session wishes accountable to the shared itinerary, with a local explanation
and rejection of late results after session intentions expire. The next delivery adds
[persistent player objectives](adr/0086-persistent-player-objectives.md), local lifecycle controls,
prerequisites and goal links shared by briefing steps and map details. Weighted goals, independent
recommendation lifecycles, resource reservations and behavioral preference adaptation remain separate work.

Sample real journeys with authenticated research and in-game observations. Record useful
destination coverage, text/map contradictions, premature reminders, avoidable detours and
research attempts per useful plan. Use those results to choose coverage work. Compare storage
allocation and UI/solve timings on representative retained characters before designing a
separate append-only event store or reducing request context. No automatic frequency increase
or evidence deletion is authorized by these measurements.

Broader public coverage should follow observed journey failures and verified sources. More
markers, more frequent inference or additional provider choices are not success measures.

## Acceptance checks

Release build/tests and a staged self-contained dependency smoke check are required.
Separately verify the installed addon in the current client, a new complete SavedVariables
baseline and opted-in visual deltas, actual sign-in callbacks and a genuinely researched reply
with observed search completion and citations. Verify the paired text/map journey and character
switch/restart behavior. Test the portable package on clean Windows without external runtimes.
Fake-provider tests establish handling and boundaries, not the usefulness of live model advice.
