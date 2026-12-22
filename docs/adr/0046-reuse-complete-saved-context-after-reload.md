# ADR 0046: Reuse complete saved context after reload

## Decision

The Product Owner authorized using the complete reload snapshot for advice without waiting for
all visual recovery pages again, unless relevant context actually changed. This extends ADR 0034's
lifecycle handling and ADR 0016's exact-baseline delta transport. It does not waive context validation.

Windows already imports the complete outbound SavedVariables snapshot directly. The visual
assembler now also accepts that exact validated JSON payload as a local delta baseline, keyed by
its byte checksum. The addon retains the incoming saved payload at PLAYER_LOGIN before the first
in-world export replaces the variable. In its existing budgeted visual worker it validates identity,
session, revision ordering and source age, then computes cumulative changed sections and new events
against that saved baseline. The packet's base checksum and delta baseExportId identify the exact
payload on both sides. A timestamp change alone does not resend a section; empty JSON objects keep
their object identity through decoding so they cannot cause false changes.

An unchanged reload therefore needs only its compact lifecycle delta, rather than a complete
recovery transfer. A changed quest, equipment, client/build or other section is included in the delta
and must arrive completely before the matching priority event becomes ready. A bare session_started
notice never proves that nothing changed. Unknown, wrong-character, wrong-session, corrupt, missing
or expired baselines fall back to complete recovery. Existing 360-second baseline bounds remain.
Original section timestamps remain intact for reused data; no evidence or research lifetime is renewed.

Disk arrival may precede or follow the compact delta. A locally registered baseline can release
an already assembled waiting delta. A newer imported visual snapshot is never replaced by the
older disk snapshot. Complete visual recovery continues independently and becomes the delta baseline
after its first transmitted cycle. No inbound addon communication or game file writes are added.

Advice becomes context-ready without repeated full recovery, subject to the existing fifteen-second
lifecycle/quest quiet window, pacing, opt-ins, budgets and uncertainty rules. Event acknowledgement
still occurs only after a successful captured assessment; later events keep their own readiness barrier.
Importing or seeding a baseline cannot call a provider. Coordinates remain outside strategic context.
Receiver baseline reuse is inside both existing capture/context-import opt-ins and uses no additional
capture APIs. Subscription providers, navigation and Chat boundaries are unchanged.

## Verification

Lua, generated-frame and fake-provider regressions cover unchanged reloads with large saved context,
budgeted preparation, changed multi-page context, missing pages, exact-byte matching, either arrival
order, expiry, later gameplay barriers, restart/import deduplication, disk worker/receiver wiring and
both capture opt-ins. Existing complete recovery and provider/OAuth regressions remain required.
In-game smoke checks and authenticated live research are reported separately from automated tests.

The portable Windows application and collector both need this update. Updating the installed addon
requires explicit authorization; the player then reloads the UI once to load its new code. Settings,
consent and saved observations are preserved. The executable must be published to staging and pass
the dependency smoke check before an atomic replacement while the target application is closed.
