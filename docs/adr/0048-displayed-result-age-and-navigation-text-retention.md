# ADR 0048: Displayed result age and navigation text retention

## Decision

The Product Owner requested that Next steps and Navigation measure Last update from the moment
completed content is displayed, rather than from the start of processing or its research timestamp.
Both papers record publication time locally per character and completed result in the current view.
When the view restores advice from before it opened, use the saved assessment time or the local
plan update time for a fallback. Saved navigation still starts aging on first display.
Polling, imports, pending work,
failed requests, retained-content labels and tab/character switches do not restart that timer.
A new completed assessment restarts its timer even when its text matches the previous assessment.
Empty navigation has no completed displayed update. Research, assessment and observation timestamps
remain unchanged for provenance, source expiry, scheduling and recovery.

Previous navigation prose remains readable, labelled previous, until replacement directions are
available. This supersedes ADR 0045's automatic hiding of previous prose while replacement work is
pending. Its geometry still requires explicit Draw on map restoration. Completed travel continues
to clear directions and geometry, and retained routes cannot complete current stops. Current verified
directions can replace historical prose independently of map coverage. Advice retention, research
triggers, consent, provider boundaries and route evidence are unchanged.

Reaching the endpoint of retained historical geometry cannot clear the retained prose while a
replacement is pending. Arrival hiding applies to current journeys; historical geometry has no
authority to complete the pending journey. Explicit completed stops still clear the completed trip.

## Validation

Fake-clock native UI regressions cover delayed publication, retained content, failed refreshes,
identical completed advice, repeated navigation updates and tab/character changes. Local map tests
check readable previous prose with explicit geometry restoration. Existing completion and arrival
regressions continue to check clearing completed journeys. Build/tests do not constitute an in-game
smoke test or authenticated live research.
