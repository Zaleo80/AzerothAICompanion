# ADR 0002: Bidirectional file proxy at UI reload boundaries

Status: Accepted initial transport following Product Owner direction, 2026-11-29.

## Context

The Product Owner requested a Windows process/service that detects addon file changes and communicates in both directions. WoW does not expose general addon filesystem/network access. SavedVariables writes are buffered until logout or UI reload; addon source files load on login or UI reload. A file watcher cannot make this a live channel.

## Decision

The addon writes a JSON string to account-wide `AzerothAICompanionExport`. WoW serializes it into its owned SavedVariables file. The proxy watches a configured path, verifies stable reads, and parses only the exported quoted string. It never evaluates Lua and never writes to SavedVariables.

Replies are JSON data in a safely delimited Lua long string assigned by a pre-existing, TOC-listed `BridgeInbox.lua`. The bridge replaces only this dedicated file atomically. The addon imports it at login or UI reload and acknowledges only matching schema/character/session/batch/snapshot identifiers. Errors retain the batch. Unmatched replies are ignored.

Only one character is active in the configured WoW account's export file at a time. Character queues and acknowledged baselines are isolated in SavedVariables; bridge state is isolated by character ID. The inbox is the latest reply for this installation, not a live multi-client bus. Multiple game processes/accounts must not share this configured proxy.

## Consequences

Two reloads may be needed: one to persist a request and a later one to load its reply. No automatic reload, input injection, process-memory reading or fabricated connection indicator is used. Session identifiers persist across reloads so acknowledgements can match; they represent synchronization sessions rather than each login. Only actual initial login triggers a new session assessment, avoiding reload-triggered request loops.

Automatic batching prepares data locally; it does not force WoW to persist it. Continuous in-session synchronization remains an open feasibility/product decision. Prefer this honest limitation to a nonfunctional claim of seamless real-time communication.

## Evidence

- James Whitehead II, [WoW Lua workshop](https://www.lua.org/wshop08/lua-whitehead.pdf), pages 8–9: no general file I/O and reload-based persistence/file loading. This is historical sandbox evidence, not a contemporary Forever compatibility guarantee.
- [Forever UI source mirror](https://github.com/Gethe/wow-ui-source/tree/forever) for current API/event contracts. Local client build evidence and unverified areas are recorded in `docs/compatibility.md`.
