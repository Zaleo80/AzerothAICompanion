# 0149. Learn gradual character preferences from repeated play

The Product Owner authorized adding goals from repeated behaviour and moving
unlocked weights without requiring feedback clicks. This extends ADR 0087 for
local learning only. Its provider proposal gates still apply independently.
Manual mode leaves the profile alone. Suggest shows inactive trends. Automatic
makes them secondary goals for the next ordinary assessment and lets matching
active character weights change. No extra inference, addon messages or game
inputs are involved.

## Evidence and relevance

Windows stores a bounded daily summary alongside the existing character history.
Require a matching character and exact client. Start a fresh summary when the
build changes. Do not replay old, unscoped events on first import. Count a domain
once per UTC day, regardless of bursts, exports, reloads or source count.
Use turn-ins, observed skill gains and recipes, newly visited places, collected
mounts, confirmed dungeon rewards, finished matches, supported Legacy challenges
and explicit choices of an alternative activity. Exclude known prerequisite
quest steps. These observations cannot establish enjoyment, risk tolerance,
independence, hours spent in a profession or rejection of other advice.

Initial tuning requires three days spanning at least 48 hours. Each day starts
at eight relevance points, halves every 14 days and expires after 42 days.
Hide scores below 12 and cap at 100. Show the sources and day count in
Progression. The median of qualifying login spans is context only. A reload
can end the span, and idle time is unknown.

## Balance

Learned goals can appear and disappear independently of the player's saved
goal list. They are never fabricated player statements, permanent objectives,
completion evidence or additional spend from the fixed 10,000-point budget.
They break ties between eligible opportunities. Use existing intent where it
matches and respect exclusions. Link to a saved weight only by an exact title
or an unambiguous current opportunity contribution. Avoid keyword heuristics.
Leave the shared profile, locks, zero or rejected goals and inactive goals alone.

On a fresh strategic event, adjust once per observed UTC play day. Transfer
up to 300 basis points between unlocked goals. A 20% share can move to
17% or 23%. This limit is independent of the provider proposal cap.
Delayed imports use the event day. Idle days never
accumulate adjustment capacity. Transfer points in pairs toward the original balance plus a
relative offset of eight basis points per relevance point. Keep the sum exact,
retain positive weights and enforce the saved relative limit. As signals fade,
return toward the reference balance on subsequent play. Preserve the reference,
applied weights, relevance, version and time locally. Respect intervening edits
as a new baseline. Never initiate requests to update these values.
