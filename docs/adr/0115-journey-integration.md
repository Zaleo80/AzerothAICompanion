# ADR 0115 — Whole-journey integration

Release E, phases 11–12, requested on 18 December 2026.

Character → Advanced settings → Progression overview presents one character's phase,
active priorities, world progress, resource commitments, skills, Legacy and individual
objectives. The main map and advice tabs stay as they are.

Journey labels in Objectives describe intent. Use Alternate character for a new class,
faction or storyline, Account ambition for a wider goal and Support another character
for a contribution. Each objective, original statement, preference, plan and observation
still belongs to the character that recorded it. AccountLegacy requires a positive Legacy
completion flag visible to this character. LegacyChallenge requires personal credit.
An observed journal unlock alone makes no claim of personal acquisition or eligibility.

Compare locally is an optional read-only view. Choose a second imported character and
press Compare. Enter an optional item ID to see separately dated stock and learned
recipes with that output. Review recorded skill lines, copper and collection entries
side by side in separate sections. Each section retains its observed build and dates.
Comparing two imports does not establish common account membership, current availability,
tradability or transfer. Comparison is transient. No secondary character data is added
to a provider request or used to satisfy another character's requirements. No account
synchronization, balance merging, game input or automatic request is introduced.

All planning domains share the existing schema, validation, cost and time constraints
and weighted contribution evaluator. One opportunity can advance multiple active
goals. Each contribution is unique by goal. Inactive objectives and reserved resources
remain protected. Finished and abandoned objective summaries retain identity and
lifecycle. Full evidence remains local and accessible by existing bounded request-owned
lookups. Historical rows stay separate from current needs.

Regression checks cover single-character use, explicit comparisons, history isolation,
account versus personal completion, both phases, weighted contributions, published
dependencies and matching provider/validator domain enums. In-game API delivery and
authenticated search require separate checks.
