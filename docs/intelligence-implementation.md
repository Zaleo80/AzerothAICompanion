# Intelligence implementation record

Local migration of 22 December 2026 under [ADR 0129](adr/0129-open-companion-native-aot-engine.md).
The [contract](intelligence-protocol.md) specifies how independent workers communicate.

## Source and build inventory

| Source | Responsibility and evidence |
| --- | --- |
| Public Core | IntelligenceClient checks a SHA-256-pinned resource, extracts it atomically, holds a read lease and bounds a single request. SubscriptionAccount handles sign-in. ChatGptAdvisor executes a validated plan against the existing ICodexRpc. |
| Public Bridge | SubscriptionAdvisor retains product, model, map and character selection. The hosted worker pauses automatic requests without an engine. The packaged smoke test calls the engine without contacting a provider. |
| Public navigation, storage and validation | Existing GPL-3.0-or-later host. All game data, native routing, hard constraints, evidence, account controls, output schemas and proposal validation stay here. See THIRD-PARTY-NOTICES.md for individual terms. |
| Public fixtures | EngineFixture supplies synthetic policies only to source-only tests. The standalone IntelligenceReference project implements the protocol independently. Text-specific tests run against the official worker. |
| Private engine | The separate Intelligence project contains Program.cs and 24 policy files. These include the extracted character, advice, manual Chat, gear, journey, map research, goal reconciliation, memory and strategy instructions. It has no application project references. Its build inputs include the pinned .NET 10 SDK, Microsoft Native AOT compiler, Windows SDK import libraries and Visual C++ x64 toolchain. |
| Public distribution tooling | Build-Intelligence.ps1 runs a trusted external checkout in a child shell. Prepare-BundledAssets.ps1 and MSBuild check the native digest. The versioned executable cache is verified before every launch. The public source archive builder only walks the public repository and adds the upstream source archive. |

## Boundaries and changes to the initial plan

The local protocol uses one operation per process. Version and capability checks
are part of that exchange. The engine cannot originate a lookup, tool or provider
call. Instead it selects allowed groups and returns a declarative policy for the
host to apply. Raw player data and images never enter the worker. A separate
post-response ranking operation sees only anonymous weight and contribution pairs.
The host validates the permutation and keeps the accepted itinerary first.

Compact observations, identity checks, snapshot capture, hard eligibility,
memory and planning state changes, provider transport, search observation,
response parsing and validation remain public. The language model generates the
actual suggestions through the existing subscription. These responsibilities
are intentionally visible in the host. The private implementation does not
replace the model or the official helper. AOT and separation of repositories
cannot conceal the runtime prompt from someone inspecting their own machine.
The original local diagnostic trail still contains instructions. A public source
tree includes safety policy, response schemas and excerpts in regression tests.
The host sanitizes authentication fields, reasoning and image data before
recording diagnostics. Never include player diagnostics in public archives.

The resolved host dependency graph still contains the 38 external packages
listed in [the package inventory](closed-source-package-inventory.csv).
The worker's separate assets file lists Microsoft.NET.ILLink.Tasks,
Microsoft.DotNet.ILCompiler and runtime.win-x64.Microsoft.DotNet.ILCompiler
10.0.15. Windows SDK import libraries come from the build-only package
Microsoft.Windows.SDK.CPP.x64 10.0.26100.9457. Neither host assembly appears
in the worker dependency graph. This metadata check does not establish rights
to the extracted policy material.

The local website links to a historical 0.9.0 source archive. Its copies of
ChatGptAdvisor, AdviceFormat, StrategicPlanning and CharacterVoice contain
instruction text. No attempt has been made to withdraw that source or change
past recipients' rights. Whether the website or archive has already been
published is unknown. The scope of this migration starts with the new build.

## Verification and release work

The pre-change managed test run passed 1,696 tests. A synthetic standalone Chat
operation on the developer machine used the x64 executable with SHA-256
`F26765699DABF112B585E19F73B2196B5FDA822AFE4A2C7895045D04EB6E51A2`.
Its PE header contained no managed metadata. The file was 2,974,208 bytes.
One local measurement including process startup took 100 ms and sampled a
10,305,536-byte working set. This is a single measurement on a development
system. Both the reference process and native worker passed the standalone
synthetic protocol checks.

The source-only suite passed 1,707 tests without the private worker. Public
fixtures verify host behavior and the official build additionally checks
specific prompt content. A full official run overlapping another WinForms
suite had one focus failure in the Escape key test. The complete isolated
official rerun passed all 1,707 tests without changing that test. A separate
six-process check cancelled one child and received five correctly correlated
results with no response from the cancelled child.

The staged 0.9.2 executable passed its dependency smoke with nativeIntelligence
and success both true. The corresponding source archive with SHA-256
`6e3ba497fe7870af4b42aae988b85ee724ac83f94bd3a8ac3cd5844d864d33e1`
contained 844 entries. Checks found no exact private C# file matches, selected
private prompt markers, executable, symbol, database or log entries. The
156,521,908-byte public reference bundle was present in full. Keep this
verification separate from a complete licensing, privacy or historical review.

Before public distribution, review source history, rights to move previously
distributed code, licensed assets, private engine terms, required third-party
notices and the actual corresponding-source archive. No GitHub publication
has been performed by this migration. Keep the prior public source obligations
and original release evidence. Test the final download in a clean Windows x64
environment. Record real in-game testing and authenticated live research
separately. Do not treat either as covered by the fake-provider suite.

