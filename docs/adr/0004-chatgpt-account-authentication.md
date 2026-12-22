# ADR 0004: ChatGPT account OAuth through the official Codex app-server

Status: Accepted, 2026-11-29. Supersedes the API-key and provider-authentication portions of ADRs 0001 and 0003.

## Context

The Product Owner requires use of an existing ChatGPT account through OAuth rather than separate API token billing. The initial API-key implementation did not satisfy that requirement. The official Codex client supports ChatGPT subscription authentication, an embeddable app-server, managed browser OAuth, web research and account-based usage limits.

## Decision

Use the installed official `codex app-server` over private redirected stdio. Initialize the documented JSON-RPC protocol, use `account/login/start` with `type=chatgpt` for browser sign-in, and let Codex own callbacks, token storage and refresh. Do not extract or copy the desktop client's tokens, call undocumented ChatGPT endpoints, embed another application's client secret, or treat generic Platform API access as covered by a ChatGPT subscription.

Use a dedicated `CODEX_HOME` under the private state directory (`codex-auth`). The user signs into the same ChatGPT account there. The separate profile avoids inheriting coding plugins, hooks, MCP servers or user configuration. The existing coding client's sign-in is left untouched. Account metadata is checked before each assessment; any authentication type other than `chatgpt` fails before inference. API-key environment overrides are removed from the child process. The API-key provider, credential entry and HTTP-provider dependency are removed; there is no fallback to API billing.

The advisor uses ephemeral provider conversations, a read-only workspace, disabled shell/computer/browser/app/delegation tools, and no approval handling. Web search remains enabled. Tool/approval requests unsupported by this client are rejected. OAuth URLs returned by the managed client must use recognized OpenAI HTTPS hosts before opening them. Account details, OAuth URLs, raw prompts and server diagnostics are not logged.

Reuse a matching in-memory provider conversation for section-level deltas. On process restart, missing provider context, a full refresh, or after eight assessments, rebuild context from the authoritative local snapshot and bounded recent conversation. Only validated completed turns produce recommendations and matching receipts. Existing batch deduplication, uncertainty markers and pending queues remain in force. Repeated attempts can consume plan allowance even though they do not use Platform API billing.

## Consequences

The official Codex CLI is now a runtime prerequisite. Browser sign-in must be completed interactively before running as a Windows Service. The service must use the same private profile and Windows account permissions. User plan/model availability and usage allowances still apply; this does not promise unlimited usage or change the user's subscription.

Current local protocol baseline: `codex-cli 0.171.0-alpha.13.2`, with schemas generated from that executable. Contract tests use a fake app-server and never make inference requests. A local metadata check confirmed ChatGPT authentication and availability of the selected model in the existing account; the bridge's separate OAuth profile requires its own browser sign-in. A live advice turn remains an explicit in-game test after sign-in.

## Sources

- [Official authentication documentation](https://learn.chatgpt.com/docs/auth): ChatGPT subscription access versus API usage-based authentication, managed OAuth and credential ownership.
- [Official app-server documentation](https://learn.chatgpt.com/docs/app-server): embeddable stdio JSON-RPC, managed ChatGPT browser login, account reads, turns and models.

## Usage attribution verification, 2026-12-04

Field testing did not show **WoW:Forever AI Agent** in ChatGPT usage analytics.
The existing initialization supplies `clientInfo.name=wow_ai_assistant`,
`clientInfo.title=WoW:Forever AI Agent` and `clientInfo.version=0.1.0`.
This establishes client metadata, not verified display in the account's usage screen.
In the pinned `rust-v0.172.0` helper, initialization discards `title` and uses `name`
for the originator and User-Agent suffix. An inherited
`CODEX_INTERNAL_ORIGINATOR_OVERRIDE` takes precedence over that originator.
The Windows app now removes that override from its child environment, so launching
from another Codex client cannot substitute the parent's originator. The parent
environment and dedicated keyring-backed authentication profile are unchanged.

The screenshot's feature categories and Top chats list do not identify which usage
belongs to this integration. Do not equate its Unknown category with this app,
promise retroactive attribution, or treat a supplied connection title as evidence
that the dashboard displays it. The advisor's threads remain ephemeral; do not
persist provider transcripts or change conversation boundaries just to populate a
usage listing. No live account analytics result has been verified for this correction.

OpenAI's separate Sign in with ChatGPT plan-usage registration describes a
user-defined agent and an `agent_name_hint` matching the app's originator. Its
documented app-server integration requires the host app to obtain, supply and
refresh OAuth tokens. That is a different authentication architecture from this
project's accepted Codex-owned credentials and refresh. It is not implemented or
implicitly authorized by a display-name correction. A future migration proposal
must resolve that boundary with the Product Owner and verify actual usage display.

Evidence checked against the pinned source and current official documentation:

- [Pinned initialization processor](https://github.com/openai/codex/blob/rust-v0.172.0/codex-rs/app-server/src/request_processors/initialize_processor.rs): title handling and originator initialization.
- [Pinned default HTTP client](https://github.com/openai/codex/blob/rust-v0.172.0/codex-rs/login/src/auth/default_client.rs): environment override precedence.
- [ChatGPT plan-usage registration overview](https://developers.openai.com/siwc/token-sharing-open-source): registered clients and agent hosts.
- [ChatGPT plan-usage app-server integration](https://developers.openai.com/siwc/token-sharing-open-source/codex-app-server): matching app identifiers and host-managed OAuth token renewal.

Regression coverage uses synthetic parent identities and restores the original
process environment. Build/tests do not use real credentials, paid requests or
game capture. Authenticated research, dashboard attribution and in-game smoke
testing remain separate checks.
