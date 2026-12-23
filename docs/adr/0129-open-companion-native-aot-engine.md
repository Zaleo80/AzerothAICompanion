# 0129. Keep the companion open and publish a separate Native AOT intelligence engine

Accepted by the Product Owner on 2026-12-22 as the target architecture.
The process boundary is implemented locally. Public distribution is pending. See the
[migration plan](../ai-engine-migration.md).

## Context

Contributors should be able to build, test and change the full Windows companion
without access to private sources. The Product Owner wants to retain control of the
official prompts and orchestration. Today the advisor shares application types,
navigation code, account operations and diagnostics with the host. A required
managed DLL would keep those dependencies and expose readily inspectable IL.

## Decision

Maintain two GitHub repositories and two independently buildable programs.
Stay on .NET 10 LTS. Starting with the first public release, distribute one
portable, self-contained AzerothAICompanion.exe containing the separately built engine.
Extract and launch it locally as a child process alongside the existing helpers.

| Responsibility | Owner |
| --- | --- |
| Public GPL-3.0-or-later application | WinForms, bridge, addon integration, collection, SQLite, preferences, maps, Shortest Path Forever, routing, public data, UI and diagnostics |
| Public application policy | Request eligibility, isolation, pacing, budgets, immutable evidence, local tools, proposal checks, result validation, persistence and event acknowledgement |
| Private proprietary Intelligence.exe | Context selection within authorized inputs, prompt composition, strategic planning, adaptive proposals, research orchestration and response interpretation |
| Official Codex tools | Subscription OAuth, OS keyring, token refresh and provider execution under the existing restrictions |

Keep sign-in and account controls in the public application. The engine may
orchestrate an authorized turn through the official pinned helper. Neither program
handles token contents. Preserve the existing subscription-only flow, tool
restrictions, observed search and citation requirements. No new service, billing
path, inference trigger, gameplay input or automatic software download is introduced.

Use a [versioned JSON protocol](../intelligence-protocol.md) over redirected standard streams.
Support an independent reference implementation and a standalone engine test
client. Exchange bounded task data without sharing application assemblies,
database layouts or internal object graphs. The public build must work offline
for local functions even when the official engine is absent. Show AI availability
honestly and preserve pending work. Never substitute simulated advice in production.

Publish only the engine with [Native AOT](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/)
for Windows x64. Keep the existing WinForms publishing model. Native compilation
makes reconstruction harder. It cannot guarantee secrecy of prompts, runtime
messages or local diagnostics. Keep original evidence local and review what is
included in public source, test fixtures and release artifacts.

## Implementation boundary for version 1

The worker returns a declarative turn plan. It selects prompt content, tool
groups, context limits, effort and journey policy. The host validates that plan
and binds actual inputs, images and tools. Only the host communicates with Codex.
The host retains original search observations, schemas, parsing and validation
of provider replies. The engine interprets eligible alternative benefits through
a separate numeric ranking operation. No private implementation can issue an
arbitrary provider call or request more player data through this protocol.
This keeps account operations and the helper lifetime independent of the worker.

## Licensing and distribution

Retain the [existing GPL declaration](../../THIRD-PARTY-NOTICES.md) and upstream
terms. This decision grants no rights over third-party code or previously
distributed copies. Verify ownership and permission before taking any existing
implementation private. Retain all corresponding source obligations for past releases.

The Product Owner considers the engine an independently usable and replaceable
program and accepts the residual risk of distributing both programs together
from the first public release. The intended distribution is free of charge and
noncommercial. GPLv3 has no general noncommercial exemption. Neither a different
supplier nor separate processes, JSON and AOT alone establish independent works.

Document the actual dependencies, protocol semantics, packaging and terms against
[GPLv3 sections 1, 4, 5 and 6](../../LICENSE). Include the
[prior provenance investigation](../closed-source-navigation-provenance.md).
Record evidence for the independent-program assessment and any contrary findings.
The decision accepts uncertainty without requiring a separate legal opinion.
It cannot waive third-party rights. If the programs constitute a single covered
work, the corresponding source obligation could extend to the engine.

## Optional contributor binary

The Product Owner authorized an explicit contributor download from the public
companion repository's GitHub Releases. Contributions use forks, Git LFS clones
and pull requests. The private engine repository remains separate. Only the
Windows x64 binary is eligible for this optional release asset, subject to
the distribution and privacy checks above.

`scripts/Get-Intelligence.ps1` selects `v<Bridge version>` and the asset
`AzerothAICompanion-Intelligence.exe`. The trusted checkout supplies the digest
in `scripts/Intelligence.sha256`. Verify before promotion and on cache reuse.
Keep the cache outside source control. No automatic download, execution,
fallback to another version or runtime update is authorized. Public CI uses
synthetic download fixtures and source-only builds. See [the contributor
guide](../../CONTRIBUTING.md#optional-intelligence-binary).

## Consequences

The public program remains replaceable and testable without private build access.
The official engine introduces protocol compatibility, child-process lifecycle,
native toolchain and release verification work. The official bundle contains
proprietary software and must be described accordingly. Existing behavior and
deployment rules remain in force throughout migration.
