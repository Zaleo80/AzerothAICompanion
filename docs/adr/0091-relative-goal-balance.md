# ADR 0091: Compact relative goal balance

On 2026-12-08 the Product Owner requested no numeric importance values, compact rows, reliable
scrolling, and game-styled sliders with red knobs and matching bronze/gold checkboxes. Every retained goal must stay positive and the
most important goal may be no more than twice the least important. Removal belongs in Your goals.

Sliders edit relative scores from one to two, using the entire track independently of goal count.
Windows allocates exact integer shares internally, retaining the total budget. Feasible existing
locks retain their exact shares; incompatible locks require explicit unlocking. The persisted
RelativeBalance flag also validates future edits/adaptation against the player's ratio boundary.
Canonical goal reconciliation rebalances combined groups within that same boundary.

Rows remain alive during drags and lock changes. Wheel input scrolls the list without changing a
slider's value. Compact rows and responsive widths avoid unused columns and horizontal scrolling.
Mouse dragging and keyboard arrows/Home/End remain available. No provider request, observations,
completion or consent changes occur from balancing. Only the wizard's final Done persists its draft.
