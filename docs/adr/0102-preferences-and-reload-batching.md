# ADR 0102 — Keep additive preferences local until the next assessment

The player wants to avoid routine manual refreshes and keep AI usage bounded.
A saved Chat preference can change the request fingerprint even though the
accepted objectives and the journey are unchanged. Retain the journey only
when removing the newly added durable memories and their matching new notes
reproduces the exact original planning fingerprint. Corrections, replacements,
profile edits, session constraints and changed objectives retain their checks.
The next eligible request receives the full current preferences. The comparison
does not modify the stored plan, its evidence or in-flight validation.

The collector's logout and UI reload initially share the same disk event.
During the observed reload, the start event arrived 53 seconds after the end
event occurred. An automatic request had already started. Allow 60 seconds
from an ambiguous end event while the snapshot is still unloaded. Once the
matching reload arrives, apply normal lifecycle and quest quiet time. A true
logout remains eligible after the grace period. No extra inference trigger,
retry, acknowledgement or change to the hourly budget is introduced.

Evaluate the fresh unblocked context signal from ADR 0101 at automatic
publication as well as during later local presentation checks. This avoids
unnecessary deferral when the game already reported a suitable moment.
No signal can renew stored evidence or confirm gameplay progress.
