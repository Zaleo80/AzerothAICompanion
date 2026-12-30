# ADR 0056: Learned flights remain eligible without fare quotes

Accepted by the Product Owner, 2026-12-02.

Estimate amendment, 2026-12-26. Use a planning range of 1–5 silver for each unquoted
flight connection with both endpoints confirmed learned for the selected character.
Add the ranges to the known subtotal and label the result as estimated. Compare it with
the available budget for guidance. Estimates never block an otherwise eligible flight,
confirm affordability, replace an actual quote or establish learned access.

[ADR 0060](0060-map-anchored-travel-context.md) originally limited map-anchored travel
directions to known prices. The estimate amendment also allows a clearly labelled range
for the selected unquoted flights. The sentinel, subtotal, access and routing rules remain.

A missing fare must not cause the local solver to skip an otherwise usable taxi/flight.
Let learned flights compete on estimated door-to-door time even when their directional
fare is unknown. This supersedes the earlier requirement to omit unknown-fare flights
from the selected route. Preserve exact-client sourced connections, both learned endpoint
requirements, faction/class restrictions and all other eligibility checks.

Keep the edge's costCopper at -1 and show the estimate separately from observed fares.
If any selected leg has an unknown fare, the confirmed journey total is also -1, with a separate
known-cost subtotal. Do not call the flight free or the complete journey confirmed
affordable. The budget check sums only known nonnegative fares: unknown sentinels must
never subtract from the subtotal or subsidize later paid legs. Known fares still respect
the carried-money/spending ceiling and shared reserve. A new applicable quote replaces
the unknown amount and causes the existing local revision/replan to enforce its price.

This is a routing policy change, not new access evidence or a provider-work trigger.
Missing fares alone do not request research or inference. Preserve the existing policy
for other unknown-cost transport modes. Optional incidental detours cannot introduce an
additional unknown-fare connection or claim a new unknown fare is cost-neutral.

Use the same selected legs for geometry and directions. Verify unknown/zero balances,
learned access, known quote updates and cumulative multi-stop budget behavior with fake
observations, plus a native bundled-network route. Build/test and published dependency
smoke checks remain required before atomic replacement of the closed executable.
