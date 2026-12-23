# 0134. Share product logic and isolate edition and build inputs

Accepted by the Product Owner on 2026-12-23. This is the default for all work
on the Windows companion, Lua collector and private Intelligence.exe worker.
It extends ADRs 0128, 0129 and 0133. It replaces older single-product assumptions
and preserves ownership, privacy, game-input and release boundaries.

## Decision

Implement each behaviour once in its owning component. Resolve a supported
game edition, version and build at the boundary. Supply compatible data,
artifacts and explicit capabilities to the shared implementation. Shared logic
does not require sharing a runtime, executable or private source code.

* **Windows** owns one implementation of each workflow, including planning,
  eligibility, navigation, presentation, persistence, updates and diagnostics.
  Select map transforms, terrain, services, prices, restrictions, images and
  other references through the active context. One planner evaluates directed
  walks, connections, costs, cooldowns and waits for both games. Derive map
  geometry and directions from the same itinerary. Never draw through missing
  terrain or infer unlocks from public topology.
* **Collector** shares event handling, collection semantics, batching and
  the outward protocol. Keep API signatures, field translations, availability
  and package metadata in versioned adapters. Unsupported or restricted data
  stays unknown. No inbound commands or game input.
* **Intelligence.exe** shares reasoning, tool contracts, research, planning
  and validation across editions. Bind each authorized request to the supplied
  product context. Verify source applicability before using local or online
  facts. Preserve provenance, build, phase and uncertainty. Never substitute
  a similarly named location, item, character, mechanic or service across games.
  The host computes local paths. The worker supplies grounded goals and missing
  transport facts within the existing request policy.

## Implementation and review

1. Start with the shared contract. Add edition-specific code only to resolve
   an API, capability, artifact or data format. Prefer capability checks in
   the workflow. Document any necessary exception with its evidence.
2. Select by product before using IDs or comparing versions. Preserve source
   version, hash, observation time, compatibility policy and evidence. Allow
   only documented within-product compatibility. Missing inputs remain missing.
   Unknown context may use generic behaviour without game-specific assumptions.
3. Keep data immutable during a calculation or request. Scope caches and work
   to the owning product, revision and character where applicable. Invalidate
   stale results on switches. Preserve local player history, settings and access
   to every enrolled character. Do not copy or relabel data to fill gaps.
4. Exercise both games through the same public behaviour, including colliding
   IDs, switching, incompatible builds, unavailable capabilities and missing
   sources. Keep synthetic tests independent of accounts and the running game.
   Report in-game validation separately.

This is an architectural constraint for new changes and incremental migration.
It makes no claim that every existing adapter or dataset has equal coverage.
