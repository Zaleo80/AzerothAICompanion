# ADR 0101 — Connect the current step to the player's ambitions

The player wants practical help for the current activity and a sense of where
it leads, grounded in the description they gave during onboarding.

The existing assessment returns two short display strings per itinerary action.
An empty tip or outlook omits the corresponding line. Older stored actions
default to empty strings. The notes must fit one line each, up to 240 characters,
and cannot introduce checklist controls. They carry no requirements, route
identity, progress, new evidence or new request authority. Private preparation
and journey reviews remain separate. Only the first unfinished action displays
its notes. Local objective counters use the matching quest IDs and observed
counts. Full goal reasoning remains available through Why this plan.

Looking ahead names the concrete benefit of the step in plain English, with
a little Warcraft attitude suited to the character. Aim for one sentence of
12 words or fewer. Keep conditions clear and omit unsupported payoffs. This
is a writing target so longer names and necessary qualifications stay intact.

Onboarding saves only on Done. Plan my first steps invokes the same explicit
update as the existing button. Neither login nor a preference edit sends a
gameplay request. Changes to the checklist and progress text stay local.

The automatic worker can revisit an already assessed, deferred presentation
without another import. When activity would otherwise be unknown, the same
character's unblocked context frame, at most three seconds old and no earlier
than the imported export, can inform presentation. It cannot replace missing
context, establish intent or override combat, interaction, death, instance,
mute, cooldown or budget checks. No location bytes enter the assessment.
Newly accepted plans replace previously deferred candidates. The displayed
source list follows the displayed assessment batch.
