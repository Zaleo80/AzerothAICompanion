# ADR 0057: Compact quest-change delivery

## Authorization

On 2026-12-02 the Product Owner authorized a compact quest-change bundle so quest
information reaches Windows before larger context updates, retaining existing validation
and the fifteen-second quest quiet period.

## Transport

Quest acceptance, objective completion/reopening, removal and turn-in use the existing
supported collectors and journal. Before traversing or compressing unrelated context, the
budgeted visual worker prepares a schema-5 `quest-change` delta containing the current
quest-log section and cumulative quest events since its exact complete baseline. It does
not include the potentially large completed-quest archive, inventory, map or other sections.
Related rewards, levels and other observations remain in the complete schema-3 delta.

The compact transfer takes the next changes-channel page. Subsequent pages alternate with
the complete delta, so neither transfer starves the other. A transfer finishes its current
pass before adopting a newer compact bundle. Bundles repeat to recover missed pages.
The independent event notice and uninterrupted, three-pass recovery channel remain in place.
No additional grid, display rate, capture area or inbound channel is introduced.

Existing frame checksums, identity matching, bounded assembly/decompression, source freshness,
schema validation and exact complete-baseline hash/export/session matching apply. A compact
bundle cannot discover a character. If it arrives before its baseline, recovery delivers
the baseline first; a repeated compact bundle can then update the established session.
Older receivers reject schema 5 while still receiving the complete schema-3 delta.

## Local import and assessment coherence

Only the validated assembler marks an in-memory export as a partial quest update; the marker
cannot be supplied through ordinary export JSON. The existing import gate merges its quest
section and deduplicated quest events into the current session. It preserves unrelated
observations, map, telemetry, last complete export ID/time and complete collector revision.
The import timestamp records the actual receipt. Supported quest-phase confirmations can
update the local checklist immediately; manual checks remain separate from observations.

Windows persists the partial bundle's required context revision separately. Until a complete
import reaches that revision, assessment remains context-pending even if the event notice
was missed or Windows restarts. Older full imports cannot undo the early quest update.
Complete context deduplicates already received quest events and includes related changes.
A new complete session resets the partial barrier; partial bundles cannot change sessions.
Historical navigation and independent Chat route projections retain their existing boundaries.

The existing fifteen-second quiet period for quest lifecycle bursts, three-second settling
for other priority events, pacing, hourly budget, consent, request serialization and successful
event acknowledgement rules are unchanged. Importing the compact bundle never requests AI.
No supported API collection, game input, gameplay advice branch or provider behavior changes.

## Verification

Generated Lua, packet and temporary-SQLite regressions cover all five quest event kinds,
quest-first worker publication and page scheduling, complete-delta/recovery progress,
multi-page recovery, exact baseline and identity requirements, replay/schema rejection,
preserving newer non-quest observations, local checklist completion, restart persistence,
full-context readiness and the unchanged quest quiet period. These checks use no screen
capture, real credentials or paid requests. In-game transmission latency and authenticated
live research remain separate checks.

Automated verification passed: pinned helper preparation, Release build with zero warnings
or errors, and all 768 tests. Build/test used `-p:BaseOutputPath=bin-quest-priority/` because
the default Release executable was running and locked. No deployment or live check was run.

Loading this behavior requires the updated Windows application and an explicitly authorized
addon package update followed by a player-controlled reload/login. Implementation alone does
not install the addon, replace the running executable or change any consent setting.
