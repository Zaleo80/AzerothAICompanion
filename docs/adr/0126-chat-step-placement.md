# ADR 0126 — Offer feasible actions and place requested steps in context

The Product Owner authorized offering a useful, feasible action in character
Chat and choosing where it fits among Next steps. This replaces the mandatory
leading block of requests in ADR 0116. All other consent, completion,
research and character boundaries remain in effect.

A positive feasibility answer can offer to add one clear action. The offer
alone leaves the plan unchanged. An explicit acceptance in the current turn
can refer to the immediately preceding unambiguous offer. Use the existing
manual conversation, literal acceptance quote and structured edit pathway.
Do not create a separate inference request to offer or place a step.

Chat selects the insertion gap in the captured, numbered checklist using
the player's stated order, prerequisites, completed work, timing, budget and
route. The afterStep field is zero before the first action or the number
of an existing action. Validate against the original list for the entire
batch. Reject stale additions if the plan changed during the request.
Preserve the order of additions sharing one gap.

Persist the count of preceding suggestions and the order of requests.
Old requests default to zero preceding suggestions. Shorter replacement
plans clamp placement to the available suggestions. Cancelling one request
leaves the remaining requests on their own side of each suggestion.
Keep suggestion confirmation keys independent of display numbering. Use
the combined order for the checklist, map pins, route and strategic references.
The ten-request limit is independent of the suggestion limit.
