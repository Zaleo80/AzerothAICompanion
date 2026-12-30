# 0143. Balance automatic selection by request

Extends ADR 0137. Read the eligible account catalog before use and retain
available manual choices. No model names, subscription tiers, price table
or fixed context windows determine automatic routing. The old settings
migration remains separate from selection.

Use the highest compatible version for assessment, onboarding, navigation,
Chat routes, images and questions about a selected step. Prefer an
unversioned provider default when version comparison is unavailable.
For routine text Chat, bank Chat and explicit map search prefer catalog
descriptions for everyday tasks, then efficiency, then speed. Exclude
described legacy choices from that preference. Require low effort when
efforts are listed. Fall back to the planning choice when hints are absent.
Descriptions are heuristics. Neither speed nor version proves a price.

A rejected structured response from the routine model escalates subsequent
automatic requests for that client build and activity to the planning model
for this sign-in session. Clear on sign-in. A late reply cannot affect a new
session. Never replay a turn, infer rejection from legitimate missing
evidence alone, change constraints or save an automatic choice as manual.
Debug records the actual model and selection reason. No background inference.

## Adapt to observed results

Use the catalog choices above on a cold start. Keep at most eight applied
samples per connection, client build, task, image/objective/setup mode and
model in memory. For advice, compare within the effective weighted profile
and distinguish routine quest updates from full reassessments using the
worker's existing task classification. Keep the two measurements separate
even if the available model and effort are the same. Include manual
selections. Discard history on sign-in.
Only the final applied host result can contribute a successful sample.
Superseded work, cancellations and transport failures provide no positive
feedback. Structured rejection disqualifies an alternative for the session.

An advice request with one completed repair can contribute one sample when
both turns used the same observed model and reasoning effort. Take quality
from the draft the host applied and count the time and usage of both turns.
Treat aggregate usage as unknown when either turn has no reported usage.
Exclude repaired requests without an attributable draft and merged navigation
results from this comparison.

Require three samples for each side of a comparison. Do not select an
alternative with unresolved or empty task results, an incomplete domain
review, unaccounted advice steps or incomplete expected route coverage.
Compare each measured dimension independently including research,
reviewed and selected domains, goal links, shared and secondary benefits,
combined actions, route matches, linked Chat steps and pins. None of the
means may decline. These are structural checks, not a factuality guarantee.
Do not change prompts, evidence validation, plan ownership or pacing.

For advice, count different covered active goals, quest phases and verified
locations instead of rewarding extra step divisions. Every published action
still needs validated accounting and every travel action needs its expected
locations in the advice view. The host checks these on the committed plan,
excluding player-added steps. Count a location once per map, position and
quest phase regardless of repeated actions or alternate map artwork. A draft
still pending presentation supplies no successful comparison sample.
Measure newly published Quest, Profession, Gear and Inventory advice separately.
A panel counts when the applied response explicitly supplied its displayed text.
An empty update that leaves earlier panel content visible supplies no panel evidence.

Use the existing usage monitor only. Ignore missing, expired, unrelated
and older-than-two-minute windows. At 80% reported usage prefer explicit
efficiency descriptions for a cold routine task. Keep the planning default.
For measured alternatives require at least a 10% relative improvement in
the weighted mean duration and total token ratios (70/30 normally, 25/75
under pressure). Under pressure require measured non-increasing volume.
Otherwise missing token data contributes a neutral ratio. Counts include
cached input and do not estimate credit prices or account debits.
Do not issue probes. A stable catalog with one observed model may offer
no comparison. Debug records sample count, quota, baseline and score.
