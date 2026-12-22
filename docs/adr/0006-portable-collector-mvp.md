# ADR 0006: Portable collector MVP

Provider update, 2026-12-04: [ADR 0061](0061-chatgpt-subscription-only.md) supersedes
the optional API-provider portions of this decision. ChatGPT subscription sign-in is the only connection.

Accepted 2026-11-29. Supersedes conflicting deployment, two-way transport, addon UI and API-exclusion decisions in ADRs 0001–0005.

The Product Owner requests a portable .NET 10 WinForms executable, an export-only collector, Windows-owned strategic logic and no per-position LLM calls. They subsequently authorized optional API-key providers for others, retained subscription OAuth for their own use, accepted the automatically bundled official helper, and explicitly deferred the map to finish the MVP.

## Decision

Publish a self-contained Windows x64 single-file WinExe, embedding native SQLite, all managed dependencies, the addon and official Codex app-server. The app uses Generic Host for its internal importer. There is no service or separately installed bridge. Native/runtime files may extract automatically. Official ChatGPT OAuth needs a child process: bundle its unmodified official app-server with Apache license/NOTICE, a pinned upstream digest and no separate user setup.

Use official managed OAuth with OS keyring credential storage. Never read or copy tokens; an existing private profile directory may be referenced. Account metadata is checked before inference. Optional OpenAI Responses/web_search and Gemini generateContent/search-grounding adapters require explicit provider selection, API billing acknowledgement and a provider-specific DPAPI key. Errors never cause route changes.

Use schema 2 full observation exports and a bounded, monotonic event journal without acknowledgements back into WoW. Preserve schema 1 full-export import for migration. Windows reads a safely parsed exported string, never executes Lua, and never writes game-owned data or addon inboxes. The active addon package loads only collectors and minimal export/diagnostics controls. Original source modules are retained for regression purposes outside that package.

Separate local authoritative observations from acknowledged provider baselines. Strip coordinates/facing/combat from strategic sections. Importing observations never contacts an LLM. Windows queues meaningful events, applies 60/300/120 timing, and defers automatic requests on blocked or stale exported evidence. Capture immutable state for inference; import newer observations concurrently and acknowledge only captured events after success. Persist uncertainty before contacting the provider; definite rejections allow later retry, while ambiguous outcomes require recovery.

SQLite persists complete character records transactionally. Migrate JSON state lazily and preserve original files. General chat uses its own conversation scope and needs no snapshot or game connection. User-supplied goals are stored as notes rather than measured game facts.

Record web-tool completion separately from source text. Enabling research is not proof that a given answer performed a search. Preserve source URLs and explicitly distinguish automated test validation from authenticated live validation.

## Consequences

No verified live outbound transport is available. SavedVariables export requires UI reload/logout; second-by-second in-game collection is historical once read by Windows. The maximum batching delay is measured after Windows receives events and can be extended by deferral, cooldown or failure. Journal retention is 10,000 major events; /ai status reports expiration. Some original collector domains remain incomplete.

A clean Windows machine without installed runtimes was not available for acceptance testing. Self-contained publish and executable smoke tests are separate evidence. In-game addon loading and authenticated advice require user interaction if the game is closed or the private profile is signed out.

## Sources

- https://learn.chatgpt.com/docs/app-server
- https://learn.chatgpt.com/docs/auth
- https://github.com/openai/codex/releases/tag/rust-v0.172.0
- https://developers.openai.com/api/docs/guides/tools-web-search
- https://ai.google.dev/api/generate-content
- https://ai.google.dev/gemini-api/docs/google-search
- https://github.com/Gethe/wow-ui-source/tree/forever
- https://www.lua.org/wshop08/lua-whitehead.pdf
