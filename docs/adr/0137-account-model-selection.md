# 0137. Select ChatGPT models from the current account

This supersedes the fixed defaults in ADR 0040. Advice and Chat share one choice.
Navigation keeps its own choice. Both default to Automatic. Migrate the former bundled
pair once and preserve other explicit choices. An unavailable preference falls back
to Automatic for the current catalog. Never send a saved model ID without checking it.

Use the official Codex session for both games. Read all visible model pages after
sign-in, on account checks and before use. Require provider web search and exclude
hidden models, models without text input and explicit search exclusions. Rank GPT
major and minor versions numerically, then prefer the Codex default and catalog
order. Unversioned names follow versioned ones. No release timestamp is assumed.

The pinned app-server reports web search for the provider. Its model list has no
per-model search guarantee. Keep standalone search enabled and require observed
search completion and citations for verification. Discovery sends no inference
request. If a failed turn reports modelNotFound, exclude the model for the session
until the next login. Never replay that turn automatically or clear prior uncertainty.
