# ADR 0104 — Reuse cited findings across authorized requests

The player wants persistent research reuse with local selection, character
isolation and visible usage. Extend ordinary character Chat and progression
turns with bounded newFindings and reusedFacts arrays. No separate inference,
background search or knowledge maintenance job is scheduled. Setup, general
Chat, navigation research and game communication retain their existing scope.

## Evidence and isolation

Require the exact observed Forever client key, HTTPS source, matching top-level
citation and URL in completed search results for this turn. These checks link
the finding to research. They cannot independently establish that a model
interpreted the page correctly. Suppress unsupported findings without failing
the advice. Commit only after accepting the character reply. Never turn
uncited old prose, search failures or cached results into new evidence.

Store character findings in SQLite. Public projections contain only typed IDs,
relation, client, dates and the public source URL. Require an unconditional
relation and a Forever Wowhead URL matching the subject type and numeric ID.
No free-form detail, private location, decision, personal access or observation
is shared. Treat other sources and mechanics as character-only. Preserve
original source timestamps. Mechanics expire after a day and relationships
after a week. Identical current entries keep their original expiry. A build
change immediately excludes all incompatible rows. Existing item, route,
location and player memory stores retain their own evidence rules.

## Request and diagnostics

Select up to six current findings within 3,000 serialized bytes by quest and
item identity, unfinished steps, recent quest changes, explicit questions and
intent. Add relevant existing research pin IDs and bounded deferred or blocked
decisions only for an unchanged intent revision. Reconsider past decisions
against current observations. The read-only knowledge dataset exposes the
remaining captured facts within the existing local tool budgets.

Help → Debug → Knowledge shows available, preselected and looked-up facts,
distinct provider-reported reuse restricted to IDs actually supplied, completed
web tool actions, candidate findings and reported request tokens. Subtract the
previous cumulative usage for a continued thread. Unknown counts remain null.
Reported reuse is not proof of a search avoided. Compare similar real sessions
before drawing conclusions about subscription savings.
