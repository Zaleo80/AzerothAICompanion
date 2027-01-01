# 0152. Compare activities within a shared gameplay catalog

Local implementation for Product Owner review, 1 January 2027. This extends
ADRs 0129, 0134, 0138, 0142 and 0145–0148. It changes the provider's advice
response schema and retains Intelligence protocol v1. See the [catalog and
coverage register](../gameplay-catalog.md), [character interests](0153-character-interests.md)
and [local verification results](../gameplay-verification.md).

## Scope

Classify a playable feature by one primary element under one of 14 domains.
Activities describe actions. Actual targets come from the captured character,
a compatible record or an applicable source. A player goal can benefit from
several activities and one action can benefit several independent goals.
A tag, interest, public reference or provider proposal alone cannot establish
access, ownership, a completed objective or a new player goal.

Use one workflow in both editions. Keep character, session, client key,
revision, time and provenance with the local projection. An unsupported
observation remains unknown. Reject known edition conflicts and planned
mechanics. After an announced date, recheck actual availability. Never use a
calendar date by itself as proof. Preserve game-specific observation, data,
map, navigation, research and resource boundaries.

## Candidates and planning

On the existing assessment path, combine current stored opportunities with
compatible typed leads from observations, objectives and reference lookups.
This is a read-only projection. Preserve concrete phase, difficulty, cycle
and target identity when available. Collapse equivalent leads and retain
their evidence locally. The compact view rotates across elements and sends
up to twelve leads with a combined entry payload of at most 4096 UTF-8 bytes.
It reports omissions. Independent review, the full quest log and the existing
request-owned lookup tools remain available. New leads cannot cause a request.

Distinguish blocked work, conditional leads and items ready for comparison.
A missing group may allow preparation. An unconfirmed reward cannot fund
another activity. An explicit ban disqualifies work. A lower interest keeps
the existing narrow optional-tip treatment. Resolve the specific applicable
preference before broader defaults. Avoided work sorts behind comparable
alternatives and positive interests break score ties. Preserve the existing
score, accepted plan, timing, budget, prerequisite and correction rules.
No interest multiplier, forced min-maxing or automatic discovery is introduced.

Several goals can refer to the same explicit character objective. Reconcile
the existing identity before creating a generated objective. Assess whether
any linked goal is active and keep one set of completion evidence. Each goal
keeps its own type, progress policy and planning weight. Distinguish shared
work from a second activity at the same stop as in ADR 0142.

When Debug recording is active, compare the proposed, source-bound work and
its alternatives. Record the marginal contribution by goal, time, known costs,
uncertainty and blockers. The comparison groups repeated typed outcomes. When
no supported outcome identity exists, keep separate work separate. The diagnostic
has no authority to alter a plan, approve spending or confirm an outcome.

## Provider contract and persistence

- Bind version 2 of the session review to the immutable request. Require all
  14 domain groups and a support group with Inventory and Maintenance. Use
  23 independent review keys. The first 19 keep their previous meaning.
  Lifestyle, Events, Challenges and remaining PvE work gain separate reviews.
  Check relevant finer elements from the compact leads and explicit interests.
  Keep evidence and goal scores on the owning review. Do not copy benefits
  between elements.
- Validate group membership and required keys, then project the same supplied
  decisions to the established flat evidence and plan validators. Reject a
  missing decision instead of inventing one. Preserve the independent Gear
  panel, exclusions, group preparation, source positions and correction budget.
  Original arrays and prior compact responses keep their original readers.
  A 19-key assessment cannot satisfy the current 23-key requirement.
- Retain the activity and element on opportunities where known. Old records
  without these fields retain their serialized identity. Validate the parent
  relationship for newly supplied identifiers. Original source checks, hashes,
  expiry and reservations still apply before committing selected steps.
- Session alternatives supply a work identity and an individual value for
  each goal in the same order. Only positive links supported by the review
  and the current planning profile can reach the ranker. Keep the primary
  itinerary first. Retain different options within one domain. Collapse
  duplicates by work identity and label. Historical menus with no work ID
  use their retained labels.
- Debug separates complete old and current review counts. Aggregate current
  selections once per canonical domain per turn. Keep independent activity
  and support counters available. Only full current coverage qualifies for
  automatic advice model comparison.

Windows keeps ownership of the captured data and validates the model response.
The worker still receives only bounded preparation flags or anonymous numeric
alternative rows. No new tool group, automatic retry, software installation,
game input, account-wide objective scope or additional inference is involved.
The advice panel retains its existing controls and has no status row.

## Compatibility and operational limits

Use additive storage and preserve original records on load. A previous client
can lack support for new review keys, identifiers and preference fields.
Do not assume it can open a plan created with new activities. Preserve the
data directory and all later edits when testing a downgrade. Never replace
player data with a synthetic database. For rejected work retain prior advice,
unacknowledged events and evidence under the existing recovery rules.

Tests cover grouped and legacy formats, compact identity binding, old and new
menus, shared objectives, repeated outcomes, hard limits, preference corrections,
edition switches, SQLite interruption and profile recovery. Run the contributor
checks with the public synthetic harness. Actual model adherence, signed-in
research, client API behaviour and route quality require separate evidence.
