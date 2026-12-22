# ADR 0098: Stalled requests and the Hearthstone response contract

Date: 2026-12-14. Status: correction within existing request, recovery and navigation boundaries.

The Product Owner reported a Chat spinner beside an unrelated paused-advice message. Local
communication evidence showed a manual Chat turn with search completion followed by silence,
and an earlier rejected navigation answer. Compact Chat hid its healthy waiting label, leaving
only the spinner while the map footer described the separate failed navigation batch as advice.
The native navigation instructions also omitted the readiness requirement that the existing
Hearthstone edge validator requires. An otherwise useful reply with only `item:<id>` was rejected.

Keep the ten-minute total turn limit, but stop an accepted turn after two minutes without its
own progress notifications. Other concurrent turns cannot renew that deadline. Send one bounded
interrupt to that exact thread/turn, explain the timeout, retain the uncertain request marker,
pending observations, original question and prior guidance, and require the existing recovery
review before another attempt. Do not retry automatically or weaken completion/citation checks.

Show Chat's waiting status and elapsed time in the compact Chat surface. A failed navigation
batch names Navigation and the Research navigation action, independently of Chat and advice.
The provider instructions require both the owned-item and readiness tokens for Hearthstone
edges; runtime validation remains strict, and observed binding/cooldown/access still control use.

Regression coverage uses fake providers, silent notification streams and generated UI data. It
checks a single owned interrupt, retained uncertainty, no retry, waiting/error/draft presentation,
correct navigation status, and acceptance/rejection of complete/incomplete Hearthstone edges.
