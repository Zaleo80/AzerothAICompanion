# Advice grounding audit (2026-12-01)

## Flight-point advice

Read-only inspection of the local character database and recorded advice requests matched the
reported Lakeshire recommendation. The retained Lakeshire row has `undiscovered: null` and
`evidence: MapHint`. Confirmed access to other flight points does not make the partial learned-flight
list exhaustive. The supplied context therefore does not establish that Lakeshire is unlearned.
No observation was changed to match an assumption, and no new game API collection was introduced.

The flight-pickup instruction was inside the navigation block removed by `ForAssessment` and
`ForPathfinding(false)`. It now lives in shared gameplay instructions, so normal advice and same-map
work retain it. Confirmed undiscovered nodes receive direct learning instructions; unknown nodes
retain conditional wording; confirmed learned nodes receive no repeated pickup. Destination research
and citation requirements remain unchanged. No movement, map browsing or local import triggers new AI work.

## Talent-spending advice

The level-19 Paladin's current and assessed talent observations contain three allocated nodes,
10 spent points, zero available points, no staged changes and ten purchasable entries. Immediate
talent-spending advice is already required by the shared prompt, and the context is present.
`canPurchase` entries alone do not establish an available point balance. The latest delta request
does not repeat unchanged talents; earlier full context and the retained assessed section contain them.

The prompt now explicitly distinguishes zero spendable points from upcoming allocation planning.
When exact-client research establishes the next earning milestone and eligible node/rank, Gear
should briefly explain that future choice alongside training preparation. It must not put future
spending in immediate Next steps, invent a point from a level-up, prescribe a respec because the
balance is zero, or substitute an unverified build. No class-specific strategy was added.

## Validation and deployment

Regression coverage checks provider payloads for unknown, undiscovered, legacy and confirmed learned
flight evidence, plus zero and positive talent balances without mutating original observations.
Prompt checks cover subscription and both optional providers, including disabled pathfinding.
These fake-provider checks establish context and instruction delivery, not actual model adherence.

The installed executable was running during this work. Release validation uses the isolated
`bin-advice-grounding/` output via `-p:BaseOutputPath=bin-advice-grounding/` to preserve its lease.
Pinned official helper preparation passed. The Release build passed with zero warnings/errors;
the final full Release test run passed all 596 tests with no skips.
The running application, addon installation, consent, persisted advice and character state were not
changed. No in-game smoke test or authenticated live research was performed.
