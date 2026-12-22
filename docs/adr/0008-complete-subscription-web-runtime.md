# ADR 0008: Complete official runtime for subscription web research

Accepted 2026-11-29. Refines the packaged helper boundary in ADR 0006.

## Evidence

ChatGPT subscription inference worked, but a live check returned no search events and stated
web lookup was unavailable. The selected model's official catalogue reports responses-lite and
code-mode-only tools. The initial portable package embedded the app-server but omitted its
companion codex-code-mode-host.exe, and explicitly disabled code mode. The host's availability
check suppresses the tool environment when that executable is absent.

## Decision

Embed both unmodified, version-matched official executables from Codex v0.172.0, verifying their
upstream SHA-256 digests during preparation and each extracted resource before reuse. Extract the
companion even when an earlier app-server executable is already cached. No user installation or
external Node/runtime is required. The official helper now owns its own tool-runtime child process.

Enable code-mode orchestration and standalone web search, explicitly selecting the standalone
search provider. Keep shell, browser/computer operation, apps, MCP integrations and delegation
disabled. Use only the official helper's authenticated search implementation; never extract tokens,
call undocumented endpoints directly or switch to paid API billing.

Count observed web-search completion events separately from model-provided source URLs. The
manual live verification command succeeds only with an observed search and source citations.
Fake-provider automated tests make no inference calls. A separate live subscription check after
the fix observed a real search and cited https://worldofwarcraft.blizzard.com/ without sending
character context.

## Primary references

- https://github.com/openai/codex/releases/tag/rust-v0.172.0
- https://github.com/openai/codex/blob/rust-v0.172.0/codex-rs/core/src/code_mode_host.rs
- https://github.com/openai/codex/blob/rust-v0.172.0/codex-rs/core/src/tools/spec_plan.rs
- https://github.com/openai/codex/blob/rust-v0.172.0/codex-rs/core/src/model_search.rs
- https://learn.chatgpt.com/docs/app-server
