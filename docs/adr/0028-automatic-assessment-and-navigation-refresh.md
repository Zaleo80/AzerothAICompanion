# ADR 0028: Automatic assessment and navigation refresh

ADR 0033 supersedes independent stale-observation and missing/expired-coverage triggers: automatic
advice requires a major event; automatic navigation requires an actual main-step change after new
advice and a one-use coverage check. Explicit manual actions remain available.

ADR 0030 supersedes uniform timing for priority events and queued navigation: coherent-context
readiness, 3/15-second settling, 30-second pacing and a durable 20-attempt/hour/character budget apply.
Routine work retains 60/300/120 timing. Existing consent, blocking and uncertainty recovery remain.

## Decision

The Product Owner authorized automatic advice updates and navigation research when needed. The existing automatic-advice opt-in now covers these requests. No new provider, transport or credential path is introduced, and existing consent choices are preserved.

The Windows worker detects a stale briefing independently of the pending event list. It queues a gameplay assessment before navigation-only research. Once the assessment is current, missing, expired or incompatible reference coverage and uncovered advice destinations can queue the existing sourced navigation request. The coverage probe has no player position and stops before route projection or solving. Movement, local stop presentation, map navigation and layer settings never initiate research. Imports still persist observations without calling the provider.

Queued refresh work has persistent first/last pending timestamps. It uses the existing 60-second sliding/300-second maximum delay and 120-second automatic cooldown. Pending gameplay events take priority and retain their existing timing. The worker preserves recent-export, visual blocking, automatic-advice consent and single-request checks. Disabled pathfinding suppresses navigation research. Uncertain requests retain the reviewed recovery boundary; definite rejections retain retry delay.

A successful automatic research attempt records a fingerprint of its captured plan and resulting reference evidence. Partial results retain their gaps without repeatedly researching the same plan, including after restart. A changed assessment, relevant observation, goal, advice sequence or expired reference can make fresh work eligible. New observations arriving during research remain pending and are never marked assessed or researched by that older request. Research-only replies continue to preserve advice order, quest roles, pins, assessment timestamps and pending gameplay events. Search completion and citation validation use the existing providers and network reader; a successful request alone is not verified research.

Rendering remains local and does not enqueue or acknowledge requests. The navigation panel explains automatic refresh availability while retaining manual menu actions and the safe covered-prefix behavior from ADR 0027. No gameplay-specific strategies, game input automation, restricted observations or EULA workarounds are added.

## Hearthstone binding and hub changes

The Product Owner also requested proactive advice to change the Hearthstone bind when quest focus shifts to another hub. The shared gameplay assessment instructions compare observed binding, expected return trips, researched eligible innkeepers and the current journey before recommending a change. The reason, timing and any justified detour belong to the same plan and budget. This is general context-driven advice, including when map pathfinding is disabled; there are no fixed hub or quest rules. The player performs the binding manually. A proposed binding never becomes observed travel access, a new destination or a cooldown reset. Navigation-only research preserves the captured action sequence and cannot independently add a binding interaction.

## Validation

Fake-provider tests cover stale advice with no remaining events, assessment-before-research ordering, cooldown, batching, persistence, partial-result deduplication, changes arriving during research, failure/recovery, pathfinding-disabled suppression and position/display independence. Build and automated tests are separate from authenticated live research and in-game smoke testing.
