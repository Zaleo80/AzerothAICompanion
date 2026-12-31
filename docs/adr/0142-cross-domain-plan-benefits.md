# 0142. Carry secondary benefits with accepted actions

This extends ADRs 0138–0141 for both editions and every model. No extra
inference, retry, worker protocol change or automatic game interaction.

## Assessment and acceptance

Compare complementary work across all reviewed domains, common resources,
prerequisites and travel before selecting actions. Distinct work at a stop
still requires its own supporting opportunity and incremental accounting.
Separate dependent actions keep their ordered dependencies.

An action can also have a secondary benefit without additional work.
The response schema uses relatedDomains to identify a domain and a goal.
Retain at most one annotation per secondary domain only when the goal
is active and positively weighted, the domain review assigns a positive
benefit to that goal, and a selected opportunity on that exact step makes
a positive contribution to the same goal. Ignore unsupported annotations.
The annotation never changes ranking, resource accounting, source validation,
completion, stops or the decision to accept the underlying plan.

## Shared use

Store retained annotations on the accepted plan step. Older plans default
to no annotations. Project them only through acceptedPlanLinks after matching
the current session, client, structured action and selected opportunity
identities and checking source validity and current goal eligibility.
Project the same step requirements, display numbers and prerequisites for
advice, Chat and navigation. Include dependencies from selected opportunities
on earlier steps. Chat route numbering stays independent. Navigation cannot
add stops or spend resources on a secondary benefit.

For already selected steps, sharedWith compares positive active goal
contributions, objective IDs, destination keys and quest ID plus phase.
These are references to displayed steps. They do not prove a connection
between locations or that the actions should be merged. They are excluded
from the secondary benefit and combined work counts.

Debug reports secondary benefits separately from combined work. Counts
for linked Chat and navigation refer to matching current plan steps. These
links show structural consistency and cannot prove that a model explained
the benefit correctly or that a player realized it.

## Compare before selecting

Before drafting the itinerary, use the same domain enum for both sides of
each proposed combination. Distinguish shared work, ordered work, a passive
benefit and deferral. Record the decisive constraint or saving in the
independent review. This comparison has no authority to create actions,
approve resources or establish evidence. The existing opportunity bindings,
budget, eligibility and source checks remain authoritative. Missing pair
metadata alone does not invalidate a supported plan.

For accepted multi-activity steps, project the current selected descriptions,
domains and objective IDs together into the same plan context for advice,
Chat and navigation. Never turn passive benefits into additional stops.
