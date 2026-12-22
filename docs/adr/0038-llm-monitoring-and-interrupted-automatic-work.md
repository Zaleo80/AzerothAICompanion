# ADR 0038: LLM monitoring and interrupted automatic work

## Decision

The Product Owner reported that a reload appeared to do nothing, asked why interrupted work
could not continue, and requested Help → Debug with LLM communication for monitoring.
Read-only inspection confirmed that the reload and complete context had been imported. A
persisted assessment intent from an earlier desktop shutdown prevented automatic work, while
the idle compact footer hid its recovery status.

Existing automatic-advice consent now permits a new attempt for still-required background
work after a 120-second backoff. This is a new captured-context inference, not a claim that a
cancelled provider turn resumes or that the earlier attempt consumed no allowance. It requires
an existing supported pending event or authorized changed-advice navigation ticket. The worker
retains freshness and capture/import gates; inference retains exact-context readiness, blocked
snapshot checks, minimum pacing and the persisted 20 automatic attempts/hour/character budget.
No routine import, movement, expiry or missing evidence creates authorization. Disabling automatic
advice prevents automatic retries. Manual Chat is not replayed automatically.

The uncertain old batch remains persisted until the replacement request's intent is atomically
saved. Its identity, work kind and retry timestamp are retained in a bounded 64-entry interrupted
history. Pending events and the last successful baseline remain intact until successful captured
completion. Manual recovery remains available. The footer exposes idle interruptions and retry
waiting, while healthy in-flight intent does not falsely require recovery or spin another title.

Help → Debug opens one owned native monitoring window. Provider callbacks record inference
instructions, actual request payloads, correlated accepted turns, observed completed search
items, provider response text, usage, final normalized outcomes and sanitized errors. The record
includes provider/model, character, request identity, activity, timestamp and stage. Both subscription
and explicitly selected API providers use the same local store. OAuth/account/login methods and
HTTP headers are outside the monitoring hooks; no OAuth credentials are inspected or copied.
API-key headers are never logged, known key values are redacted, and persistence also removes
credential-shaped fields, private reasoning and transient captured Chat location snapshots,
including those inside serialized input strings. Failed HTTP response bodies are not retained.

Debug history is separate from conversations and ordinary operational logs. It resides in the
existing embedded SQLite database and retains at most 500 entries/32 MB, with explicit truncation
after one million characters in an entry. Monitoring writes cannot reject an otherwise valid AI
request. Opening, filtering, copying or refreshing the monitor never invokes a provider. Earlier
builds' request bodies cannot be reconstructed; startup records identify unresolved legacy intents.

## Map numbering correction

The Product Owner also reported map marker 4 despite fewer visible next steps. Map numbers had
used the independent retained quest candidate list's ordinal positions. They now use matching
current numbered main actions only. Other eligible quest markers remain visible without a main
step number. The retained objective plan is not reprioritized and no research is requested.

## Validation

Use fake RPC/HTTP providers, temporary SQLite data and generated native UI rendering. Cover exact
payload correlation, observed search/response monitoring, secret/reasoning/transient-location
exclusion, bounded persistence, Help-menu activation, automatic retry backoff/budget/history,
idle warning versus active work, and visible-action marker numbering. Report real provider and
in-game observations separately. Deployment preserves settings, authentication references, data
and all opt-ins, and replaces only a verified closed executable after a staged smoke check.
