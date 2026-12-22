# ADR 0040: Task models and compact navigation research

Provider update, 2026-12-04: [ADR 0061](0061-chatgpt-subscription-only.md) supersedes
the optional API-provider portions of this decision. ChatGPT subscription sign-in is the only connection.

## Decision

The Product Owner authorized separate advice/Chat and navigation model settings, defaulting to
GPT-6.1 Terra and GPT-6.2 Sol respectively. Existing OpenAI subscription/API settings migrate once
to these defaults; subsequent explicit choices persist. Character profiles share these application
settings. Gemini stays explicitly selected with its existing model for both tasks; OpenAI model IDs
must never be sent to Google or cause an automatic provider/billing switch. Consent is preserved.

Routine advice grounds destinations but does not request road geometry or transport itineraries,
avoiding duplicate navigation research on Terra.

Navigation research uses Medium effort and an isolated complete request rather than carrying an
advice conversation into another model. The same geometry, access, affordability, exact-build and
citation rules remain required. Navigation has a four-field output contract: text, navigationAdvice,
sources and navigationNetwork. Unrelated panel strings, pins and objective selection are not generated.
Parsing adapts this compact contract into the existing recommendation path without replacing advice.

Navigation input retains supported observations, goals, preferences, captured next steps, objective
roles/phases, sourced destination pins, travel budget/access/cooldowns and cached network/flight
provenance. It omits conversation history and item reference catalogues. Preparation panel text is retained once
as spending/stop constraints because no separate complete structured commitment ledger exists.
Shared road/access instructions are reused without the broad assessment instructions and without
repeating them in two instruction fields. Bidirectional road edges avoid duplicated shape arrays;
road bends, endpoints and alternatives must never be truncated to meet a token target.

Existing local route calculation, coverage reuse, cross-map gating, event pacing and opt-ins remain.
No automatic escalation, retry, extra search pass, new provider or billing fallback is introduced.

## Validation

Fake-provider regressions verify model routing, Medium effort, compact context/schema, instruction
boundaries and plan preservation. Temporary-settings tests verify migration and later overrides.
Build, tests and published dependency smoke checks are separate from authenticated research and
in-game validation. No real credentials or paid requests are used by automated tests.
