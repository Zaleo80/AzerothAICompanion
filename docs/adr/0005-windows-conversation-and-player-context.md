# ADR 0005: Windows conversation and player-supplied handovers

Status: Accepted, 2026-11-29.

## Context

The second-screen window must support natural-language questions, follow-ups, steering and pasted handovers from other AI sessions. Retained context must remain distinct from observed game facts. The proxy may run as a Windows Service in a different session from the interactive window.

## Decision

Add a multiline composer and **Keep as character context** option to the Windows window. Normal questions are limited to 4,000 characters; retained context notes allow 20,000 characters each and 60,000 per character in total. Notes carry an identifier and creation time, remain local across bridge restarts, and are supplied to the model as player-provided context. They are never inserted into the game's observed sections. The model must flag conflicts and uncertainty rather than treat handovers as authoritative current game state.

Use a private atomic file queue within the configured state directory for Windows-to-proxy messages, preserving the same tray/service boundary without adding an HTTP server. Each request has its own durable reply; a latest-reply file supports window updates. The existing coordinator serializes game updates and desktop questions. Request fingerprints and cached receipts prevent duplicate successful inference on repeated delivery.

Windows chat requires a previously processed character export. It uses that snapshot's exact version and does not advance the addon's version or overwrite its response inbox. This prevents a Windows follow-up from invalidating the addon's next delta or replacing an acknowledgement that WoW has not imported yet. New game observations still require a WoW export and UI reload; desktop messages themselves do not require a reload.

Keep the latest eight conversation turns and the retained notes separately. A normal message may age out of the bounded conversation; selecting **Keep as character context** gives it explicit longer-lived status. Saved notes survive a rejected request and are deduplicated by request ID. Requests and replies remain private plaintext local files; the retention/management UI should be expanded before broad distribution.

## Advice policy

Use the player's goals and actual context to consider nearby PvE opportunities, version-supported achievements, profession resources, upcoming class/reputation milestones, talent choices, and dungeon/raid readiness. Respect travel, role, solo/group and resource preferences. PvP is disabled by default in the addon; disabled PvP excludes battlegrounds, PvP gear, PvP quests and PvP reputation routes. Unknown profession, talent, access or gathering-node data stays unknown.
