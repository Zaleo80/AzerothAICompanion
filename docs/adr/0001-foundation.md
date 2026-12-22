# ADR 0001: Minimal native addon and Windows bridge

Status: Accepted for the first increment, 2026-11-29.

Authentication update: [ADR 0004](0004-chatgpt-account-authentication.md) replaces API-key authentication with the official Codex-managed ChatGPT account OAuth flow.

## Context

The primary experience belongs inside World of Warcraft. The product requires independent collectors, reliable incremental context, secure credentials and researched advice. The workspace initially contains no application code.

## Decision

Use Lua for the native addon and .NET 10/C# for the Windows bridge. One dependency-free Core project owns contracts, synchronization, persistence and the testable provider client. One Windows executable composes these services through dependency injection and runs either with a minimal tray or Windows Service lifetime. One test project exercises the C# and Lua contracts.

Version-specific collector payloads use JSON objects inside typed, versioned envelopes. This avoids pretending all WoW variants expose the same data. Missing and unavailable sections are explicit. Add collector-specific records when their client contracts are sufficiently established.

Persist atomic per-character JSON files rather than introducing a database. Preserve complete observed event history separately from the bounded recent conversation. No deterministic WoW recommendation engine or game knowledge database is introduced.

## Consequences

Following Product Owner direction, include an optional read-only Windows advice form on a second screen. Tray mode supplies advice directly; service mode supports a separate `--advice` viewer that reads generated responses in the interactive user session. It performs no provider calls and does not compete with the service. The addon remains the primary experience; the Windows form makes advice immediately readable without waiting for the import reload.

The first increment is a functional transport/advice foundation, not the full product. JSON history can grow over long use; a storage migration or archival strategy should precede broad distribution. Source code and documentation remain English; UI strings are centralized and official gameplay names stay unchanged. The repository's software license and public distribution are Product Owner decisions still to be made.
