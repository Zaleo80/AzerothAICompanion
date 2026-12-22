# ADR 0091: Completed reply rejection and request status

On 2026-12-08 the Product Owner asked why the map showed "Request paused" and requested
that the companion avoid requiring recovery. An inspected request had a recorded completed
provider reply with a nonempty itinerary and an empty strategic opportunity list. Local
plan validation correctly rejected it, but incorrectly left an uncertain-request marker.
The map also read that durable marker during healthy in-flight requests as a pause.

Distinguish a completed reply rejected by local protocol/plan validation from an unknown
provider outcome. Definite rejection clears only that request lane's uncertainty marker,
retains pending events and the previous accepted plan, and records the request ID and
validation reason in Debug. It never accepts a partial or invalid plan. Explicit requests
remain available without recovery review; automatic attempts retain context readiness,
event ownership, backoff, per-character controls and the existing hourly budget. Strengthen
the shared planning instructions to require opportunity coverage for every itinerary action.
Do not manufacture missing opportunities, costs, evidence or completion, or add repair calls.

The map receives the active worker's character and work kind. A healthy request displays
"Updating advice" or "Updating navigation". An interrupted request eligible for automatic
recovery shows retry pending; it does not direct the player to a manual recovery flow.
Status is read-only and cannot send requests or clear uncertainty. Actual provider
interruptions, cancellation and uncertain persistence failures retain their original markers.
No new inference trigger, retry budget, authentication, game-input or deployment boundary is added.

Regression coverage uses fake providers and temporary state to distinguish completed invalid
replies, in-flight work, interrupted transport, and failed persistence. Invalid replies retain
events and allow a subsequent explicit valid request without recovery. No authenticated live
research or in-game smoke test is included in these automated checks.
