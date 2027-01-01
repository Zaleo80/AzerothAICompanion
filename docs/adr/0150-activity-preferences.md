# 0150. Keep activities the player would rather avoid separate from goal weights

The Product Owner requested a character preference for activities that give
the player less enjoyment. A player can value the result of an activity
while usually preferring a different way to achieve it. This extends ADRs
0062, 0087 and 0149. Both editions use one workflow. The player can describe
any element, situation or condition in their own words.

## Stated intent

* Onboarding accepts a separate Avoidance entry through the existing private
  analysis and the Your goals editor. Keep the specific wording and require
  explicit evidence for analysis. Never generate complementary dislikes. Show the
  preference in the final review and save only on Done. Preserve it when
  inheriting weights from a shared profile.
* Chat uses the existing memory change with a bounded activityPreference
  value, a matching quote and the existing scope and replacement checks.
  Prefer and Avoid express higher and lower enjoyment. Neutral withdraws
  the preference. Keep the element and its conditions in the topic. A session correction
  expires with its scope. A later durable correction supersedes the earlier
  one for that element. Keep narrow conditions, exceptions and questions
  separate from a preference about an entire activity.
* Keep the original evidence. A preference does not consume any goal weight,
  alter locks, remove an objective, or convert an existing hard limit. Earlier
  hard constraints remain effective until the player changes them.

## Observed choices

Use explicit dismissals of available recommendations without a prerequisite
dependency and the choice of a different domain from a presented session
menu. Do not count silence, deferral, failure or a missing opportunity.
Ignore historical fallback menus. Count at most one vote per UTC day and
use the same 42-day window, 14-day half-life, three-day minimum and 48-hour
span as positive trends. A mixed day cannot support avoidance. Subtract
the decayed support for contrary choices and require at least 1.5 effective
days remaining. Keep each client's evidence separate.

Retain short examples of the activities chosen and passed over. Send up to
three recent distinct examples with a pattern for contextual interpretation.
Lower enjoyment of one element does not imply dislike of its whole domain.
Only use a domain-wide ordering shortcut for an explicit whole-domain name
or a broad signal without more specific examples. Keep mixed observations
out of automatic changes to a whole category's saved weight. Exact repeated
activity names can match an existing goal. The provider assesses specific
conditions and indirect benefits in the ordinary request.

Manual mode uses stated preferences only. Suggest displays tentative
patterns locally. Automatic can use a repeated pattern in subsequent
ordinary assessments. Explicit choices take precedence over behavioural
estimates. Show the source in Progression. A single exception cannot turn
a stated dislike into a new learned goal.

## Advice

Pass the resolved preferences through the existing strategic context.
Prefer eligible alternatives. Keep an avoided activity available for an
optional tip when applicable evidence establishes a particularly useful,
accessible benefit for another active goal. Explain the trade-off and the
best feasible alternative. Compare reward sources and intended uses across
domains in either direction. Verify applicability in the target activity and
account for uncertainty when a reward depends on a drop. Keep the default
itinerary focused on preferred
activities unless the player opts in. Do not demand a correction just to
schedule an avoided activity. Existing evidence, hard constraints, eligibility
and budgets still apply. No new request, collector capability or game input
is introduced.
