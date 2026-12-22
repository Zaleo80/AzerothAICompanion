# A first adventure without developer help

Proposed private beta plan, 15 December 2026. This is a testable product proposal.
Existing decisions govern collection, requests, recovery, publishing and deployment.

**A player can tell the companion what matters, understand where to go and why,
change their mind, and return tomorrow without having to manage a queue.**

## First engineering milestone

Reproduce a two-character session with generated frames, a fake clock and a
controllable provider. Record the first point where the displayed guidance diverges
from what the character can do. Keep the replay as a release regression.

| Exercise | Required result |
| --- | --- |
| Load A, save, play B, save, then return to A | Restore A's own plan. Verify that A can send a new quest change without a routine reload. No cross-character data or login-triggered request. |
| Advance two hours, drop a page, keep position frames arriving | Position still moves. An unmatched change stays pending. A repeated valid delta repairs it once. Preserve source times. |
| Turn in five quests and pick up three | One eligible assessment after 15 seconds of quiet. Confirmed steps update locally during the burst. |
| Delay the answer, then change equipment and take a detour | The existing journey remains usable. Movement creates no AI work. The reply acknowledges only captured events. |
| Interrupt the request, restart and try again | No duplicate automatic attempt. Keep the previous advice and pending events. Explain any required review inside the relevant action. Chat remains independent. |
| Accept a changed destination | Steps, pins and travel refer to the same plan. Show the supported portion when evidence is incomplete. Never invent missing legs. |

Start with the character switch. The collector currently loads one account-wide
export and requires a character and session match. Test a bounded, per-character
saved baseline on both sides of the transfer, preserving the original bytes and
verifying identity, session, checksum and revision. Measure file size and loading
cost before choosing storage. Migrate only matching exports. Never use another
character's baseline or renew its evidence. Document any protocol change in an ADR.

Next, have the worker and both views use one decision about whether work can run
and why. Include actual reception, context freshness, policy, budget, failed batch
identity and ownership of active work. Keep ordinary settling quiet. Distinguish
an interrupted request from missing observations. Preserve explicit review where
required. Keep cold-start historical drawing under the existing restoration rules.

## Prove that the intelligence matters

Run the same starting observations with different descriptions of a good evening.
Ask one player to prioritize discovery and another to prioritize a short session.
Then let each change direction. Judge whether the recommendation explains a real
trade-off, anticipates a useful later opportunity and respects explicit constraints.
An identical first step can be reasonable. Ask what would make it change.
Keep examples in evaluation only. Never encode a preferred route in production.

## Before handing out a build

- On a clean Windows profile, use a staged and smoke-tested package. Verify the
  executable hash, matching source, licences and all seven offline references.
  Inspect archive contents including test literals for private identifiers.
  Exclude local settings, player data, authentication files, debug logs and backups.
- Walk through sign-in, explicit addon installation, first saved export, visual
  display and preferences. Explain what stays local and what AI requests share.
  Ensure a player can tell which character is connected and how to get first advice.
- Record fake-provider regression results, published dependency smoke, in-game
  observation checks and authenticated search with citations separately.
  Verify an upgrade and rollback using disposable profiles.

## First player study

Invite five players with varied experience and goals after the technical checks.
Give them the package and a short getting-started page. Observe without coaching.
Ask them to choose their own goal, play for an evening, take an unplanned detour
and come back for a second session. Include a player who regularly switches characters.

Record time to first useful guidance, help needed, contradictions between map
and text, unnecessary interruptions and one decision the companion improved.
Ask “When did you stop trusting it?” and “Would you open it tomorrow? Why?”
Collect only voluntary feedback. Keep raw conversations and observations local.

Proposed threshold for expanding the beta: at least four of five reach useful
guidance unaided and can explain why it fits their goals. Every participant must
be able to resume without managing recovery. Any character mix-up, private data
in a package, false completion or silently stalled guidance blocks expansion.
This small study finds usability problems. It cannot establish general reliability.
