# ADR 0090: Reconcile goals by intended outcome

On 2026-12-08 the Product Owner reported that onboarding repeated intentions under different wording.
The original wizard and setup response each appended candidates; only exact IDs/titles prevented rows
from being duplicated. Literal title matching cannot identify equivalent desired outcomes.

Use the existing explicit private setup request for semantic interpretation. The model returns one
complete canonical goal set, identifying every equivalent current goal ID via equivalentIds. One row
represents one intended outcome. Related but distinct ambitions remain separate; preparatory actions
can belong within a goal description. Complementary ideas must contribute a distinct outcome. There
is no fixed game vocabulary, keyword/synonym list, similarity threshold or additional inference trigger.

The host validates a disjoint, complete partition of known identities across bounded tool calls. Unknown
IDs, overlapping groups, missing current goals, crossing hard-exclusion/session boundaries, combining
removed and included goals, incompatible weight locks or conflicting linked objectives reject the
private result. New candidates still obey source-quote/origin checks. The host—not the model—keeps
stable canonical IDs, combines original shares, preserves compatible locks and source wording,
remaps focus/hierarchy, and retires stale weight proposals. Weight totals remain exact. Independent
hard settings and unrelated hard constraints remain unchanged.

Both response assembly and the wizard replace the reviewed list with the canonical private result.
They do not append it again. A versioned one-time review ensures existing profiles receive this fix;
unchanged profiles already reviewed with this contract reuse their current goals and weights. Manual
add/remove remains local. Only Done persists. Existing source-following alias objectives become paused
through the ordinary source-retirement reconciliation after final save; history and game evidence are
not deleted, and independent edited objectives retain their lifecycle.

Retain source snapshots in ReconciledFrom as historical wording, not additional intentions. Preference
history keeps the earlier weighted rows. Tests use synthetic provider claims, native wizard controls,
private completion and final-save/objective reconciliation. Live semantic quality remains a separate
model acceptance check. No addon, capture, game input, consent or automatic-event behavior changes.
