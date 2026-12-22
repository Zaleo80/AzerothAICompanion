# Relative balance UI patch for 0.8.2

The Product Owner requested hidden numeric weights, a goal-count-independent useful slider range,
positive importance for every retained goal, a maximum two-to-one difference, compact rows, reliable
scrolling, red game-styled slider knobs and matching game-styled Lock checkboxes (ADR 0091).

Relative scores span one to two. Bounded allocation stores exact shares internally; feasible locks
keep their original share. Incompatible locks need explicit unlocking. RelativeBalance persists the
ratio/positive-weight boundary for later validated edits and adaptation. The Balance explanation and routine status rows are hidden to reclaim vertical space.
Numeric shares are omitted
from the onboarding Balance and Done presentations. Existing excluded goals stay excluded.

Rows remain stable during mouse/keyboard adjustments. Wheel input scrolls rather than altering a
weight, including fractional high-resolution deltas. Lock controls retain native checkbox semantics,
keyboard operation and accessibility, with custom dark inset/bronze/gold rendering.

Verification: Release build succeeded with zero warnings/errors; full suite passed 1,269 tests
(relative-balance-final.trx). The subsequent precise-wheel, custom-checkbox and collapsed-explanation updates passed the
30 affected core, native-control, onboarding and integration checks. Randomized allocation covers
1–64 goals and 100 adjustments per count. Native previews were rendered and inspected. Providers
and captures are fake; no credentials or real AI requests are used by these automated checks.

This patch retains application version 0.8.2 and its validated seven bundled public-reference inputs,
with original source evidence unchanged. A new checksum identifies the updated executable. The portable
publish must pass its standalone smoke check before atomic deployment. Preserve existing saved data,
settings and addon state with a private backup, and close the old desktop through its lifecycle channel
before replacing the single-file executable. No game input or new inference trigger is introduced.
