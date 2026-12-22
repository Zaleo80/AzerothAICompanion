# Compact advice release 0.8.3

This release addresses oversized advice requests, strategic output rejection, unchanged failed-batch
retries and quest-hub coalescing. See [ADR 0092](adr/0092-compact-advice-and-failed-batches.md).

An offline benchmark using the same private saved character for both projections measured 510,663
characters in the previous gameplay-input shape and 78,454 in the compact shape: an 84.6% reduction.
No character data is included in this report or release. Preparation detail fell to 1,217 characters,
background exchanges to 506, and travel planning to 462. Current goals, accepted planning, quest
objective counters and evidence identifiers remain supplied; original detail remains queryable locally.

The recorded old request submitted 126,721 characters of instructions twice. The consolidated
assessment uses 62,365 characters once. These are character measurements, not token counts or a
promise of response latency. Live token usage and end-to-end timing require a subsequent authorized
gameplay assessment; the benchmark uses an intercepted fake RPC and sends no provider request.

Retained diagnostic replies contained `quest` and `Quest`. The provider schema now declares exactly
the runtime domains Quests, Gear, Dungeons, Travel, Talents, Inventory and Professions, including the
development proposal tool. Regression tests exercise all seven, lowercase variants and singular
variants. Provenance enums, finite kinds/statuses and relevant lengths/ranges are also constrained.
New Model/Research hash placeholders are bound by the host; this does not relax search/citation or
exact observation proof requirements. Debug distinguishes a received reply from application acceptance.

Regression coverage includes a continuous 42-second hub sequence of five turn-ins and three pickups:
one assessment becomes eligible 15 seconds after the last interaction, with all eight events captured.
Another test persists a failed batch across serialization/restart, adds routine bag changes without
authorizing a retry, then admits a new major quest event and accepts the combined pending batch.
Explicit recovery remains required for uncertain results. Earlier guidance and pending events survive
failures, and events received during inference retain their existing separate acknowledgement boundary.

Deployment uses a separate build output and staging directory, the published dependency smoke check,
a closed executable lease, a backup and atomic executable replacement. Existing SQLite data, settings,
authentication references and game SavedVariables are retained. The collector has no code changes;
its eleven installed files were verified against the bundled source. All seven public-reference
components were prepared and validated as release inputs with original provenance and attribution.

Validation: Release build passed without warnings; the full suite passed 1,281 tests. After the final
cached-research clarification and removal of repeated local completion baselines, 111 focused tests
passed. Automated providers were fake and the published smoke check sent no provider request or
captured game pixels. Authenticated live research and in-game acceptance are separate from these checks.
