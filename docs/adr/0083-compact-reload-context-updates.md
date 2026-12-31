# ADR 0083: Compact reload context updates

## Problem and scope

On 2026-12-06 the Product Owner reported a reload showing “Event received; context pending”
and six context pages despite just writing SavedVariables. The requested behavior remains
ADR 0067: the exact last logout or UI reload file supplies complete context, only subsequent changes
cross the pixel strip, and location/facing are independent.

A read-only comparison found identical quest membership/progress in a different quest-log
order. Travel observation clocks also changed. A temporary equipment-tooltip effect had a
countdown and later expired. The former section-level delta resent entire quest/equipment
sections for these differences. A reload lifecycle event is recorded after the saved file;
its validated update must still arrive before that new event can authorize assessment.

## Decision

Use schema-8 `saved-delta` packets against the same exact-byte file hash, character, session,
export ID and increasing collector revision. They retain cumulative new events, changed/removed
sections and optional changed map data. Within an existing section, select bounded property
replacements/removals when their encoding is smaller than the full changed section. Array
indices refer to the exact saved array; changes to array length/type replace that value.
Each packet reconstructs from the file independently of every earlier pixel packet.

Compare quest facts independently of log order and emit collected quests in stable ID order.
Observation timestamps alone do not constitute changed facts. Hearthstone current-time and
remaining-time fields are clock readings; its original ready-at time, availability, binding
and actual cooldown changes remain facts. Compare without these clocks, while preserving
all original timestamps in the baseline and transmitted values. Unchanged sections retain
the file's observation times. Real tooltip changes remain observations, without treating them
as new gameplay events or adding timer-specific gameplay rules.

Saved mode sends complete cumulative updates only. It does not publish partial quest/section
updates that could advance the complete-context barrier before unrelated sections arrive.
The small event notice remains independent, but never republishes priority journal entries
already contained in the file or creates a barrier before the worker validates that baseline.
New post-save reload/quest events still require their matching complete revision and history.

Windows accepts patches only in schema 8 with a registered saved-file anchor. Bound each
section to 1,024 operations, each packet to 4,096 operations/100 sections, and each path to
32 components of at most 200 characters. Paths are confined to one section's status,
observation time, data or diagnostic. Reject conflicting full replacements/removals,
duplicate paths, missing parents, invalid/noncanonical array indices and array deletions.
Clone before applying and run normal full-export validation before importing. Keep existing
compressed/decompressed byte limits, freshness, complete assembly and character isolation.
Schema-7 saved deltas and legacy full/partial channels remain readable.

## Boundaries and verification

This changes encoding/granularity within the existing outbound collector. No new AI trigger,
game interaction, acknowledgement, automatic reload, file write, capture API or consent change
is introduced. Coordinates/facing remain absent from strategic updates and expire independently
on the location channel. Map data remains a local display layer.

Generated Lua/packet regressions cover a large saved snapshot with reordered quests, one changed
tooltip and observation-clock updates in one small complete page; unchanged evidence times;
file/delta arrival order; cumulative recovery and return to baseline; invalid patch paths and
bounds; no repeated historical notices; and cooperative worker operation. Existing lifecycle,
priority, consent, corruption and missing-page tests remain required. Actual saved-export replay
is read-only and reported separately from automated fixtures. In-game reception and authenticated
research are separate checks, never implied by fixture success.

Windows 0.7.43 and collector 0.6.33 are a matched package. Stage and smoke-test before installing;
do not replace a running executable. Addon installation still requires explicit authorization
and a player-controlled reload to activate it. Existing settings and private data remain local.
