# ADR 0106 — Retain world facts by kind within the exact game build

The player authorized longer validity for stable knowledge, including the 17
shared findings already stored. This replaces the one-day and seven-day timers
in ADR 0104 and the expiry preservation rule in ADR 0105 for this migration.

Use the typed relation and subject from the existing contract. Calculate the
deadline from the original research timestamp in UTC.

| Kind | Days |
| --- | ---: |
| Requirements, pickup and hand-in links, unlocks, teaching | 180 |
| Quest details, drops and rewards | 90 |
| Spell values and other mechanics | 30 |

These are maximum ages. The exact Forever version and build must still match.
The new policy does not widen eligibility, change ownership or authorize
research. Changing build or reaching the deadline creates no inference work.
Keep volatile observations, location pins, item references and route evidence
under their existing independent policies.

In one SQLite transaction, validate the original identity, scope, timestamps
and legacy expiry, retain originalExpiresAt, update both copies of the deadline
and record completion. Skip expired, malformed and future-dated findings.
Reading, restarting, switching character and reusing a fact never reset its age.

## Early retirement on positive game evidence

The player also authorizes retiring obsolete findings before the deadline.
On accepted local imports, compare only structured claims with newer evidence
for the same client and entity. A fresh quest acceptance, active quest and
contemporaneous lower character level can disprove a recorded pickup minimum
when the other restrictions match. A changed fixed ingredient on the same
profession, recipe and output can disprove the earlier requirement. Require
complete, unambiguous single-item slots, unchanged slot count and a positive
replacement. Missing, stale, filtered or alternative recipes alone prove
nothing. Do not interpret free-form mechanics or rewrite character progress.

Record supersededAt separately. Withhold the claim from subsequent knowledge
views, including the corresponding public relation and its older private
explanations. Preserve original evidence until normal expiry. No inference is
scheduled by this work. The next request can use current observations and
obtain new cited evidence if needed.
