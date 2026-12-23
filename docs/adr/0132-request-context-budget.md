# 0132. Measure request size and share repeated context

The Product Owner requested shorter task-specific prompts, measurements before
and after and checks for lost relevance. The private engine now composes each
task directly. The public host keeps the same protocol, tool allowlist, response
schemas, validation and request eligibility.

## Data sent to the model

On new threads omit absent top-level values. On reused threads retain explicit
clears. Reference effective preferences only for equal fields. Share item
counts only when the complete ID-to-count mapping matches. Preserve differing
available quantities, reservations and conflicts. Keep the question, accepted
plan, objective counters, hard limits, evidence and uncertainties available.
Full records stay in the immutable request snapshot.

The variable input has a soft target of 4,000 tokens for Chat and setup,
6,000 for navigation and 10,000 for assessments. The host uses three UTF-8 bytes
per token as a pressure signal. Above target, replace optional observation
detail only where the existing projection yields a smaller lookup summary.
Navigation already uses a scoped projection. Setup keeps the complete draft.
Neither mode truncates input. An overrun is allowed. No extra inference,
search trigger, automatic retry or change to tool budgets follows.

## Diagnostics and reproduction

In Debug, Context budget reports the newly submitted field sizes, instructions,
tools, schema and rough estimates. A delta does not resend thread instructions
or tool definitions. Request outcome records lookup result bytes, search and
lookup counts and provider-reported usage when available. Search payload tokens
are not separately identifiable. Never add estimates to reported usage.

For a local comparison, build the private engine and run the Release tests
with a fake provider. Set AAC_COUNT_TEST_TOKENS=1 for RequestBudgetTests
with Python and tiktoken available and o200k_base cached locally. Use detailed
console logging and compare only official=True rows. This optional developer
measurement streams synthetic request parts to the tokenizer. It saves no
prompts. The application and normal test suite do not require a tokenizer.

Each row sums independently encoded base instructions, dynamic tool definitions,
input text and output schema. It excludes transport framing, previous thread
history, images, search, tool replies, generated output and provider-specific
overhead. These are input measurements, not billing or live quality results.

## Initial comparison

The same fixed-clock synthetic character and fake provider were used on both
sides. The larger fixture adds 80 distinct carried items and one quest with
one of three required items collected. Navigation uses the same destination.
Each row represents one fresh thread.

| Task | Instructions before / after | Input before / after | Tools | Schema | Total before / after | Reduction |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Chat | 9,710 / 6,835 | 1,629 / 1,549 | 2,389 | 1,661 | 15,389 / 12,434 | 19.2% |
| Chat with inventory | 9,710 / 6,835 | 4,073 / 3,231 | 2,389 | 1,661 | 17,833 / 14,116 | 20.8% |
| Advice | 12,050 / 9,150 | 3,872 / 3,811 | 2,276 | 7,663 | 25,861 / 22,900 | 11.4% |
| Advice with inventory | 12,050 / 9,150 | 6,432 / 5,604 | 2,276 | 7,663 | 28,421 / 24,693 | 13.1% |
| Navigation | 3,631 / 2,489 | 954 / 954 | 238 | 790 | 5,613 / 4,471 | 20.3% |

Combined input fell from 93,117 to 78,614 tokens (15.6%). The 40–60% goal
remains unmet. This mix does not predict actual usage frequency. The advice
input includes a journey policy supplied as data. The measurement keeps that
policy in the input column on both sides.

Regression checks cover exact quantities, reservations, partial data, original
observations, retained steps, quest counters, delta clearing and access to
details. They cannot establish that generated advice is equally useful. For a
live comparison, evaluate matched situations for goal alignment, actionable
order, supported facts, prerequisites, affordability, grounded travel and
conciseness. Compare provider totals including follow-up lookups before drawing
conclusions about end-to-end savings.
