# 0146. Keep advice source checks available and preserve a completed draft

This revises the local tool budget in ADR 0092 for progression advice and
clarifies the optional correction in ADR 0145. Both editions and all
subscription plans use the same rules.

Broad character lookups could exhaust 128 KiB before the model checked its
citations. Allow up to 256 KiB of UTF-8 results per advice turn. When source
checking is available, at most 240 KiB may come from other tools. Charge
each result once against the aggregate, including reused pages and source
checks in any order. Keep the 16 KiB reply limit and the 64-call limit.
Use narrow queries and check URLs early. Other tasks keep their 128 KiB
limit. There is no additional inference, search authority or evidence.

Only a timed-out optional advice correction with a confirmed interrupt can
fall back to the first completed answer. Apply the normal ownership, source
and validation checks to that answer alone. Record the timeout and fallback
in diagnostics. Keep the existing rules for explicit cancellation, initial
timeouts, uncertain outcomes, automatic pacing and recovery. No extra retry.

Under ADR 0109 only real activity of the owning turn resets its idle timer.
Forward nonempty assistant message deltas as thread and turn identifiers
only. Do not retain, parse as an answer, display or log partial message text.
Count updates for diagnostics. Only completed output can become evidence or
advice.

For the large researched advice turns defined by ADR 0109 the Product Owner
extended the idle allowance from three to five minutes. Apply it as soon as
both a completed search and a final input of at least 15% of the reported
window are observed, in either order. Other turns retain two minutes.
The Product Owner authorized up to five extra minutes for an advice reply
already being written. Only an observed message delta of the owning advice
turn can extend the usual ten-minute limit. Returning to research removes
the extension. The hard limit is fifteen minutes from the original turn
start, even with continuous output. Other tasks keep ten minutes. Keep idle
limits, automatic triggers, request counts, model selection and retries.
