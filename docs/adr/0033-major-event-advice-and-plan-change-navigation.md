# ADR 0033: Major-event advice and plan-change-only navigation

## Decision

ADR 0034 subsequently adds login, UI reload and logout snapshot triggers and corrects missed-page recovery.
ADR 0074 subsequently removes login, group-roster and standalone dungeon-completion triggers;
dungeon quest changes retain the ordinary quest triggers.

The Product Owner requested separate exact active status labels, `Updating advice` and
`Updating navigation`, and automatic updates only for major observed gameplay events. They further
clarified that automatic navigation is needed only when main next steps actually change after new
advice. This supersedes ADR 0028's observation-staleness/coverage-only automatic triggers and ADR
0030's routine automatic-work fallback. Periodic collection/import remains local and does not infer.
Explicit Update advice and Research navigation actions remain available.

## Active status

The engine publishes the actual resolved work kind after capturing and validating the request. This
matters for automatic work: the bridge's generic assessment entry point can resolve to navigation.
The worker exposes that kind to the shared footer. Manual advice/navigation and automatic work use
the same exact separate labels; parallel explicit Chat retains its separate thinking indication.
Idle, queued, blocked, failed and context-pending states do not masquerade as active inference.

## Major-event scheduling and quest bursts

Only the existing generic major-event policy can authorize automatic advice. It covers observed
level changes, Legacy/talent point events, quest lifecycle/completion, equipment, learned abilities
and recipes, profession/reputation milestones, group/mount/Hearthstone changes and positively
observed dungeon completion. Routine bag changes, money/counter ticks, locations, imports and stale
presentation by themselves cannot start automatic advice. Their observations/events remain retained
for the next major or explicit assessment. No quest-, character-, class- or profession-specific
gameplay strategy is encoded.

Quest accepts, turn-ins and removals require fifteen seconds of quiet after the latest lifecycle
event. A level gain in the same burst waits with them. The generic fifteen-second maximum settling
window cannot force an assessment in the middle of continuous quest interactions. Existing NPC and
combat/transport blocking still apply. Other major events retain three-second settling/fifteen-second
maximum bursts. All work retains revision readiness, thirty-second automatic pacing, the durable
twenty-attempt/hour/character budget, serialization, retry delay and reviewed uncertainty recovery.

Dungeon completion uses a positively observed `LFG_COMPLETION_REWARD` while the supported
`GetInstanceInfo` observation identifies a party instance. Duplicate completion notices for the same
instance/difficulty within thirty seconds are suppressed. Event registration remains capability-
guarded; unavailable events do not establish coverage. No completion is inferred from a boss kill,
zone departure or group change, and no claim is made that every dungeon/mode emits this event.

The pinned client UI source used for this observation contract is commit
`d9c22e32cb240afb82bb2ecefbb78ef935333f59`, retained with the existing Forever reference research for
the observed 1.60.1/build 71139 client. Its [AlertFrames completion handler](https://github.com/Gethe/wow-ui-source/blob/d9c22e32cb240afb82bb2ecefbb78ef935333f59/Interface/AddOns/Blizzard_FrameXML/Mainline/AlertFrames.lua)
uses this explicit notification for dungeon completion. The
[Camelot override](https://github.com/Gethe/wow-ui-source/blob/d9c22e32cb240afb82bb2ecefbb78ef935333f59/Interface/AddOns/Blizzard_FrameXML/Camelot/AlertFrameSystemsOverride.lua)
does not redefine that handler. Runtime availability remains an observation, not a guarantee from
shared source alone. Tests use fake notifications; an actual dungeon-completion check is separate.

## Navigation after changed advice

A successfully applied new advice result compares ordered semantic destinations/quest phases using
the existing maximum-five main-action identity. A genuine change creates a persisted one-use
navigation-refresh ticket. Prose-only changes to grounded destinations do not. Chat and navigation-
only replies cannot create tickets, and rejected/superseded advice cannot authorize new routing.
For unresolved actions, compare their displayed intent without citation URLs. Replacing a source
link alone cannot create another ticket; the original linked advice and source provenance remain
stored unchanged. A changed unresolved destination label still counts as changed intent.

Windows checks valid sourced coverage locally. Complete coverage consumes the ticket without an AI
request; missing coverage can authorize one navigation request. The ticket is consumed after a
successful attempt even if coverage is partial. Definite failures retain retry timing; uncertain
results retain reviewed recovery. A ticket is guarded by its destination and captured goal identity and cannot be
used for unrelated changed steps. Reference expiry, new cached evidence, position changes, filter
changes or an old missing network cannot independently create another automatic navigation request.
Manual navigation remains available. New major events take priority over a queued route request;
navigation does not acknowledge gameplay events arriving during its request.

## Verification and deployment

Fake-provider/clock and native UI tests cover actual automatic work-kind resolution, separate footer
labels, idle hiding, no routine inference, quest/level burst coalescing, changed versus reworded
advice, one-use navigation work, failure/restart ownership, and positive dungeon-event deduplication.
Existing consent, provenance, immutable capture, map, OAuth button/callback and transport tests remain.
Published smoke uses generated fixtures with no actual capture or provider calls. In-game and
authenticated live-research checks are reported separately.

Publish to staging, smoke-test, close the destination normally, verify its executable lease is
released, atomically replace, restart, and preserve active settings and character data. The collector
update requires the player's manual reload/login for the new dungeon-completion observation. All
addon traffic remains outbound-only; no game input, scripts, AI replies or runtime command inbox is added.
