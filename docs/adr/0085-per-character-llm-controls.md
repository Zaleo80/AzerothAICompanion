# ADR 0085: Per-character LLM request controls

On 2026-12-07 the Product Owner requested a way to disable LLM calls for an individual
character, such as a bank alt.

Persist `LlmRequestsEnabled` in the existing character preferences. It defaults to true
when absent, preserving existing behavior and independent global automatic-advice and
visual opt-ins. The player changes it in Character → Preferences. It is an explicit
application setting; inferred memory and model output cannot change it.

When false, reject every request for that character at the shared observation-engine
boundary before saving a note, reserving an attempt or contacting the provider. This
covers explicit Chat (including images/objective questions), setup clarification,
manual/automatic assessments, navigation research, recovery retries and bounded repairs.
Exclude the character from automatic scheduling and leave queued work intact. Persist
the change before canceling both active request lanes for that character. An already
sent request cannot be recalled; cancellation retains its original uncertainty and pending
events and prevents a late result from acknowledging observations or replacing content.
For an accepted subscription turn with a known ID, send one best-effort `turn/interrupt`
with that thread/turn pair and an independent five-second timeout; never retry or stop the
shared helper used by other characters. Preserve uncertainty if interruption fails or
acceptance was interrupted before the turn ID arrived. The request contract is verified
against the pinned official [rust-v0.172.0 TurnInterruptParams schema](https://raw.githubusercontent.com/openai/codex/rust-v0.172.0/codex-rs/app-server-protocol/schema/json/v2/TurnInterruptParams.json).

Disable request controls and show the reason in the companion status. Skip automatic
setup prompts for disabled characters; manual local setup remains available. Keep local
imports, map display, native routing, checklists, saved advice/history, reference-data
updates and capture/import choices intact. Never classify bank alts from gameplay or
apply this choice to another character or General chat.

Re-enabling does not directly request inference, acknowledge pending events, clear
uncertainty or reset request budgets/timestamps. Existing automatic-advice consent and
ordinary readiness, trigger, pacing, budget and recovery checks continue to apply.

Regression coverage uses fake providers and temporary stores for migration/persistence,
character isolation, every request type, automatic readiness, in-flight cancellation,
late responses and request-control behavior. In-game collection and authenticated
research remain separate checks.
