# ADR 0003: Acknowledged context and explicit provider uncertainty

Status: Accepted for the first increment, 2026-11-29.

Provider update: [ADR 0004](0004-chatgpt-account-authentication.md) supersedes the historical API-key/Responses-API implementation below. The current bridge uses ChatGPT account OAuth through the official Codex app-server; successful acknowledgement and local persistence rules remain applicable.

## Decision

Keep authoritative local character context independently of the provider conversation. Export a full snapshot initially or for recovery, then whole-section replacements for changed sections; absence means unchanged. Never use JSON null as a deletion patch. Unavailable sections explicitly replace older observations so stale data cannot appear current.

The addon freezes a batch and starts a separate pending queue. Only a matching imported receipt advances its baseline. A single bridge coordinator serializes updates, checks session/base versions and caches 64 successful receipts with payload fingerprints. Reusing a batch ID with different content fails. Older uncached same-session updates fail version checks. Quest lifecycle events are retained; state events preserve original and latest values.

Persist an uncertainty marker before contacting OpenAI. Persist the complete new context and receipt before returning an acknowledgement. An ambiguous provider/network failure or process crash leaves the marker in place and requires explicit recovery. A definite HTTP client rejection clears the marker but never acknowledges context. Only rate-limit rejections are retried, at most twice after the initial attempt, respecting bounded Retry-After delays. Exactly-once provider billing across crashes cannot be guaranteed.

Use the Responses API with `web_search`, preserve source annotations, and include exact client version and player preferences in reasoning instructions. Deltas use the last successful provider response ID. Every eight requests, rebuild provider context from the authoritative snapshot plus the last eight question/answer turns. This bounds retained transcript; it is not semantic long-term summarization. Provider history may still be billed as input. Model choice is explicitly configured rather than silently selecting a cost/access tier.

## Consequences

Players can recover context using `/ai refresh` without losing unacknowledged lifecycle events. An uncertain paid request additionally needs bridge recovery. Receipts report their context version and timestamp so advice from older context remains identifiable. A raw observed event means exactly what the API reported: `QUEST_REMOVED` is not assumed to mean abandonment, and historical completed flags are not fabricated turn-in events.

## Sources

- [OpenAI Responses quickstart](https://developers.openai.com/api/docs/quickstart)
- [OpenAI web search](https://developers.openai.com/api/docs/guides/tools-web-search)
