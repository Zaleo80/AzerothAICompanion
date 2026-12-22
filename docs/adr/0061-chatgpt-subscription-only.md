# ADR 0061: ChatGPT subscription only

Accepted by the Product Owner, 2026-12-04.

## Decision

The Product Owner requested ChatGPT subscription sign-in only and removal of every other provider
option and the code behind it. This supersedes optional OpenAI API/Gemini provider authorization
in ADR 0006 and the provider-specific extensions in ADRs 0010, 0040 and 0049.

Keep the bundled official Codex app-server and code-mode host, managed OAuth callback, required
OS keyring, account-type check before inference and observed-search/citation validation. The
helper owns token storage and refresh. No custom OAuth, credential copying, Claude integration
or API billing fallback is introduced.

Remove the provider selector, API-key field, billing confirmation, API HTTP adapters, DPAPI key
store and their provider-only tests. Advice/Chat and navigation retain independent model settings,
serialized background work and separate manual Chat histories. The runtime selects only between
these ChatGPT models; it no longer switches authentication providers. Keep API-key environment
scrubbing and the rejection of non-ChatGPT helper accounts as protective subscription boundaries.

## Migration and retained data

Read the legacy `authentication` setting only during migration, then omit it from saved settings.
A retired/unknown provider selection resets both models to the existing subscription defaults
once; already configured ChatGPT model choices remain intact. Preserve every automatic-advice,
visual capture and context-import opt-in, game paths, data paths and authentication profile
references. Migration does not sign in, request AI or create work. Subscription requests still
require successful ChatGPT account metadata from the official helper.

Keep existing character observations, pending events, preferences, goals, chats, research and
historic token/debug records. Historical provider identifiers remain readable as evidence, not
selectable providers. Previously saved protected API-key files are never opened, decrypted or
rewritten; the app no longer contains code to use them.

## Validation

Prepare pinned bundled assets, build and run the complete Release test suite. Regression tests
cover retired selections with old and current settings versions, preservation of independent
ChatGPT model choices and consent, absence of provider/key controls, and the actual sign-in and
account buttons with fake OAuth/browser handlers. Tests make no paid requests or screen captures.
Report any authenticated live research and in-game smoke test separately; neither follows from
successful unit tests. Deployment remains subject to the existing staging and executable lease.

Validation completed on 2026-12-04: bundled assets prepared; Release build succeeded with zero warnings/errors; all 866 tests passed with no skips. No authenticated live research, in-game smoke test or deployment was performed.
