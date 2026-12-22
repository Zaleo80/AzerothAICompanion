# AI engine migration plan

[ADR 0129](adr/0129-open-companion-native-aot-engine.md) governs this work.
Started on 2026-12-22. The first public release includes
both programs. Intermediate builds stay local. Keep each change reversible and
exercise only one production advisor per request.

The [implementation record](intelligence-implementation.md) tracks locally
verified behavior, scope changes, inventory and outstanding release checks.

## 1. Establish the baseline and source inventory

- [x] Run the existing managed Release build and fake-provider tests. Record
  representative synthetic inputs, expected decisions, citations, usage,
  failure outcomes and committed events. Cover Chat, advice, navigation and
  repair, onboarding, bank advice, adaptation and manual research checks.
- [ ] Inventory prompts, schemas, tests, fixtures, logs and transitive dependencies
  across Core and Bridge. Record authorship, permitted use and destination for
  each candidate. Keep GPL-derived navigation implementations and data public.
  Review [existing findings](closed-source-feasibility.md), map artwork, fonts,
  public snapshots, notices and corresponding source separately.
- [ ] Prepare clean public and private source manifests. Inspect history, generated
  files, test output and archives before publication. Exclude credentials,
  private prompts, player data and local diagnostics from public artifacts.

**Exit when** each component has an owner, a rights record and baseline tests.

## 2. Establish independent clients and a public contract

- [x] Keep `IAdvisor` and `INavigationRepairPolicy` in the host. Introduce a process
  adapter behind `SubscriptionAdvisor` in `BridgeWorker.cs`. Preserve the outer
  `ResearchCachingAdvisor` and `ObservationEngine` orchestration in `Program.cs`.
  Replace the dependency on `ChatGptAdvisor.InterruptedTurn` with a host failure type.
- [x] Specify UTF-8 newline-delimited JSON, version and capabilities handshake,
  request IDs, cancellation, bounded frames, total bytes, depth, timeouts,
  errors and exactly one terminal outcome. Reserve stdout for protocol messages.
  Define task and result schemas with exact enums and synthetic examples.
  Keep evidence, images, lookups and proposals in the host. Reject incompatible major
  versions, unknown operations, duplicate results and mismatched identities.
- [x] Expose only request-owned lookups against an immutable snapshot. Preserve
  game, character, session, build, expiry and provenance. Never pass a serialized
  `CharacterState`, database handle, unrestricted query, arbitrary path or token.
  Only explicit Chat may receive the authorized coordinate context.
- [x] Build a public deterministic reference worker for contract tests and a
  standalone client that can exercise the real engine with synthetic data.
- [ ] Confirm licensing of protocol materials for independent reuse.

**Exit when** the host works with the reference worker without private assets,
and protocol tests reject malformed, oversized, late and cross-character traffic.

## 3. Prove Native AOT with one vertical slice

- [x] Create an independent private .NET 10 console project for `Intelligence.exe`.
  Set `TargetFramework=net10.0`, `RuntimeIdentifier=win-x64`, `PublishAot=true`
  and self-contained publishing. Provision the Windows C++ build tools on the
  build machine only. Keep the public WinForms project unchanged.
- [x] Add a managed engine publishing step using ADR 0096 storage gates and
  stable output outside OneDrive. Use the existing build and portable release
  scripts for integration. Pin the SDK and record native toolchain versions.
- [x] Port one explicit Chat request from `ChatGptAdvisor.cs` through a fake
  Codex transport. Replace anonymous serialized payloads with typed records and
  a source-generated `JsonSerializerContext`. Audit reflection, dynamic code,
  trimming and native dependencies. Resolve AOT warnings at their source.
- [ ] Run the published native executable with the standalone client on a clean
  Windows x64 environment without an installed .NET runtime. Retain private
  symbols separately. Measure startup, working set and package size.

**Exit when** the native binary completes and cancels a synthetic turn without
the public assemblies, a game installation, live credentials or provider calls.

## 4. Move orchestration while preserving host authority

- [x] Extract account status and login from `ChatGptAdvisor` for `SubscriptionSignIn`,
  `SubscriptionUsageMonitor`, setup and CLI checks. Keep Codex responsible for
  keyring storage and refresh. Test actual sign-in controls with fake handlers.
- [x] Move prompt composition, context budgets, tool selection and alternative
  ranking into the worker. Split navigation policy text from public routing.
  Keep the existing advisor as the public adapter for provider operations,
  observation projection, parsing, proposal validation and persistence.
- [x] Apply the engine's turn plan using the host's restricted transport to the official version-matched
  app-server and code-mode host. Preserve standalone search, tool allowlists,
  EULA, anti-cheating and anti-exploit instructions. Disable shell, apps,
  browser, computer control and delegation. Keep observed search events and
  citation evidence distinct from model claims. No arbitrary RPC forwarding.
- [ ] Keep request admission, quiet periods, budgets, repair authorization,
  proposal validation, locks and writes in the host. Preserve parallel manual
  Chat and serialized progression. Reject stale results after character changes.
  Test crashes before and after dispatch, cancellation, invalid replies and
  missing binaries. Preserve prior guidance, failed batch IDs and pending events.
  Never replay an uncertain turn automatically or acknowledge failed work.
- [x] Preserve original local evidence and review `SqliteLlmDebugStore` and
  diagnostic exports for disclosure. Keep secrets out of logs. Document which
  prompts may remain visible locally. Do not promise prompt confidentiality.

**Exit when** deterministic replay matches baseline behavior in both games,
including offline maps, local restoration, event accounting and failure paths.

## 5. Prepare the first public release

- [ ] Build and test a clean public checkout without private repository access.
  Run private CI independently. Transfer only the versioned native executable,
  digest, protocol compatibility metadata and notices to trusted release staging.
  Keep private artifacts and credentials out of public pull request jobs.
- [x] Integrate with `scripts/Prepare-BundledAssets.ps1`, `scripts/Build.ps1` and
  `scripts/Publish-Portable.ps1`. Verify pinned hashes before embedding and
  launching. Extract atomically to a versioned local directory. Test concurrent
  launches, tampering, shutdown and child cleanup. Never replace a leased file.
- [ ] Publish matching GPL source and build instructions with accurate component
  licenses, attribution and notices. Document independent use, alternative worker
  tests, actual protocol coupling and the accepted residual risk in release notes.
  Identify the proprietary engine separately from the open-source application.
- [x] Run Release tests and staged dependency smoke for the combined package.
- [ ] Run a clean-machine test of the single download. Record in-game smoke and authenticated research with
  observed search and citations separately from automated tests. Keep evidence
  and the previous portable package under ADR 0096.

**Exit when** both independent builds and the staged combined package pass,
with no private source or player data in public outputs. For rollback, restore
the previous verified compatible package as a unit after closure and smoke checks.
Before the first release, revert to the last internal build. Preserve player data
and pending events throughout. Never retry a request as part of rollback.
