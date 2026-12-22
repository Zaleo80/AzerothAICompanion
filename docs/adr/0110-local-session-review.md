# ADR 0110 — Local session review

The player requested that an idle visit to an inn or a bank character produce
no automatic requests. This supersedes the logout trigger and the unconditional
reload trigger in ADRs 0034 and 0074, and automatic navigation after logout in
ADR 0050. Explicit player requests remain available.

The collector already distinguishes login and confirmed UI reload. Keep the
one-way protocol and its priority notices for prompt context delivery. The
final disk snapshot alone cannot distinguish a logout from the first half of a
reload. Never expire a timer into an inference request. Stop automatic dispatch
and automatic navigation repair while unloaded. A turn already sent may finish.

Login restores the saved plan. Retain the journal and pending events without
acknowledging them. Earlier events and old navigation or checklist tickets do
not start work merely because the player returned. A new qualifying event can
carry the accumulated context with the next authorized assessment.

On a confirmed reload, evaluate the new snapshot once. Preserve ordinary major
event handling and local checklist and equipment progress. With no pending
gameplay trigger, check for a missing baseline, changed planning inputs, a
depleted checklist, client changes or material character, quest and build
changes. Ignore routine bag, currency, position, partial counter and timestamp
changes. Persist the eligible reload sequence so polling cannot promote an
unchanged reload later. Keep request budgets, quiet periods, readiness checks,
pending event ownership and failed-batch suppression.
