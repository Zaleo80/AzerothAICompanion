# 0138. Bind assessment decisions to one itinerary

This extends ADRs 0092, 0120 and 0132. It changes the provider response
format for full and incremental assessments across both editions and all
models. The Intelligence worker protocol and saved advice format stay the same.

## One assessment

Evaluate every entry of StrategicOpportunities.Domains before choosing the
route. Each of the 19 domains has a required decision. An unavailable domain
uses null. A feasible domain without a weighted link uses an empty list.
Compare benefits across domains and share costs, time, travel, preparation,
reservations and inventory across the selected actions. The limit on displayed
steps does not limit the number of domains considered.

The provider writes each numbered action once, with its confirmation criteria
and selected strategic opportunity. Additional opportunities and alternatives
remain in strategy.opportunities. A nonempty plan returns [itinerary] in
nextSteps. Only [clear] can explicitly remove the plan. Required keys bind
goal and quest decisions to the captured IDs. The intent revision remains
mandatory. Windows projects the text, step numbers and checklist from the
actions before applying the existing validation. Never fill in missing
decisions, infer costs or treat planning as evidence of completion.

Original array responses remain readable with their existing checks. Retain
prior advice and pending events on failure. No model-specific branching,
extra inference, automatic retry or change to the request budget is introduced.

## Other requests

* Explicit map search asks only for sources and locations. Use the character's
  edition and build, observed search, matching citations, map eligibility
  and character restrictions. No Chat message, plan edit or route is required.
* Manual Chat includes explicit Chat routes. Memory, objective proposals and
  temporary focus tools run within eligible requests. The explicit web search
  diagnostic uses general Chat. Account, model and usage checks do not infer.
* Onboarding submits the current private draft and limits equivalence claims
  to its goal IDs. Only Done saves the draft.
* Preference adaptation uses captured evidence within existing requests.
  Recheck profile version, mode, evidence, locks and balance before applying.
  Never bind a reusable tool definition to a previous turn's profile.
* Navigation keeps its scoped research and single bounded repair policy.
  Local routing and map interaction do not initiate inference.
* Bank advice and bank Chat retain their separate inventory workflow.
  Debug identifies request types independently of model selection.

Test with synthetic requests and both client editions. Live model adherence,
verified web research and in-game behavior require separate checks.
