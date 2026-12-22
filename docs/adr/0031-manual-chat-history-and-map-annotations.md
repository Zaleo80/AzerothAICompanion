# ADR 0031: Manual Chat history and independent map annotations

## Decision

The Product Owner clarified that Chat should be a context-aware manual conversation, with the
character, current location, next steps and travel plan supplied as background context. Internal
assessment/navigation prompts and acknowledgements must not appear as player Chat. A Chat-requested
trainer marker disappearing during navigation research exposed a second coupling: conditional service
markers previously required active-plan membership even when the player explicitly requested them.

ADR 0029's independent request lanes, event routing, captured context, location authorization,
uncertainty/recovery and cooldown/batching boundaries remain in force, subject to subsequent authorized
scheduling decisions. This correction completes separation at persistence, provider, rendering and
map-annotation boundaries. No new provider, transport, tool privilege, authentication flow, capture
or game input capability is added.

## Histories and provider context

`Conversation` now retains only manual question/reply pairs. `BackgroundConversation` separately retains
assessment/navigation pairs; each has its own bounded retention. New turns and receipts have explicit
request-purpose metadata. Schema-versioned migration recognizes only built-in legacy internal request
templates, moves their pairs out of Chat, preserves genuine manual turns and explicit purpose, and
invalidates legacy provider continuation IDs. Source JSON migration does not rewrite/delete original
files. Goals, preferences, assessment/export/import timestamps, pending events, consent and separate
uncertainty markers survive. Subsequent saves persist the separated state; restart is idempotent.

The native Chat renderer consumes manual history only. Background completions cannot append to or
evict it, including old mixed histories and empty manual histories. Saving a manual message as a
goal retains the actual user text rather than replacing it with an internal confirmation prompt.
Background acknowledgements remain available to the appropriate briefing/diagnostic surfaces.

Chat continues to use the same general context/research providers. It receives manual history, full
selected-character/class observations, authorized timestamped background location, saved goals,
preferences, current advice, retained objectives, shared travel budget and sourced navigation network.
These are context fields, not fabricated player messages. The Chat schema contains only text, sources,
map annotations and the existing reviewed diagnostic/macro suggestion fields. It contains no gameplay
panels, objective selections or navigation network; the parser also ignores unsolicited planning fields.
The Chat instruction contract does not inherit the assessment's instruction to generate numbered
actions or a journey. It keeps existing source, build, uncertainty and EULA/cheating/exploit restrictions.

Assessment/navigation provider conversations receive background history, never the manual Chat
transcript as planning turns. Saved goals remain explicit shared context. A request to mark a trainer
therefore cannot become an instruction for an unrelated navigation refresh to route to that trainer.
Map annotation capability is independent of the pathfinding setting; disabling route research does
not remove Chat's ability to point to a researched location.

## Independent map annotations

Each Chat marker retains exact-client/build identity, observed research/citation provenance and its
original research/expiry timestamps. A new searched marker updates its subject or adds another marker;
an unrelated reply or empty pin array preserves the existing overlay. Retention is bounded to 128
current annotations and seven days. Adding a different annotation never renews an older one.
Legacy flat Chat overlays retain their original dates during migration. A disappeared legacy marker
is recovered only when a retained manual reply/receipt with observed search and citations matches an
existing dated exact-build reference for that very pin. Unsupported or expired locations are not revived.

Chat location research no longer writes annotations into the shared planning-location cache. Map
display combines the independent Chat overlay with plan/reference pins; objective and navigation
selection use plan references only. Proven legacy Chat-only pins are excluded from implicit planning
unless the current advice explicitly owns that pin. Public item-reference research remains reusable.

An explicitly requested, fresh, sourced Chat service marker can be displayed without being a required
next step. This bypasses only the active-plan membership requirement: class/faction/level/profession,
gathering eligibility, source/expiry, per-character isolation, and saved source/category/search filters
still apply. Chat markers carry no numbered-step or route-destination flags. Work requests never clear
their storage. Named destination and quest-link presentation reads their retained citation provenance.

## Validation

Regression coverage includes legacy mixed-history migration and restart, explicit manual text matching
an internal template, independent history retention under repeated refreshes, native Chat rendering,
per-provider context/schema separation, minimal Chat replies, and map access with pathfinding disabled.
The native map test places a class-eligible Chat trainer marker, completes navigation research, sends
an unrelated manual question and reloads persistence; the marker remains visible and the journey is
unchanged. Tests also cover unchanged class/faction/profession restrictions, marker merging without
expiry renewal, cache isolation, and provenance-gated legacy recovery without an AI request.
All tests use fake providers and temporary/generated data. Published dependency smoke verification is
separate from authenticated live research and in-game validation; neither is implied by unit/UI tests.
