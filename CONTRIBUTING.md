# Contributing to AzerothAICompanion

You can change and test the public companion without the private Intelligence worker,
a WoW installation, a ChatGPT account for the app, or a running game. Codex and
Claude Code are optional development tools. Each uses its own authentication.

## Fork, clone and create a branch

Install Git with Git LFS, x64 PowerShell 7 and the Windows x64 .NET 10 SDK
specified in [global.json](global.json). [Fork the public repository](https://github.com/Zaleo80/AzerothAICompanion/fork).
In PowerShell, replace `YOUR-HANDLE` with your GitHub login and choose a descriptive branch name.

```powershell
git lfs install
git clone https://github.com/YOUR-HANDLE/AzerothAICompanion.git
cd AzerothAICompanion
git remote add upstream https://github.com/Zaleo80/AzerothAICompanion.git
git fetch upstream
git switch --no-track -c codex/map-filter-test upstream/Develop
git lfs pull
```

## Shared logic and game-specific inputs

Follow [ADR 0134](docs/adr/0134-shared-logic-edition-data.md) across the entire
companion, collector and Intelligence.exe. Implement each workflow once in its
owning component. Resolve game edition, version and build at the boundary.
Isolate sources, artifacts, API adapters, caches and capability descriptions.
Never substitute one game's data for the other. Preserve local user data.
Test both editions, switches and missing or mismatched inputs.

## Build and test

Leave `IntelligencePath` and `IntelligenceSha256` unset. Allow network access for
NuGet and pinned public assets, including the official Codex helpers bundled
by the host. You do not need the Codex CLI to build.

```powershell
./scripts/Test-Contributor.ps1
```

This runs the managed Release build, storage checks, fake-provider tests and
synthetic protocol checks. The build uses a 20 GiB temporary-output budget
outside the checkout. Run one build at a time per checkout. A running test
host can lock the next build's DLLs.

## Working with an agent

Open the clone as the project root. Codex uses [AGENTS.md](AGENTS.md).
[CLAUDE.md](CLAUDE.md) imports the same rules and this guide for Claude Code.
Start with a small reproducible issue. For example, give the agent this prompt.

> Read the project rules and inspect the existing diff. Find the map filter
> implementation and its tests. Add a regression test that changing a filter
> makes no provider request. Use synthetic data. If the test fails, fix the
> smallest relevant code path. Run contributor checks and summarize the diff
> and any untested behavior. Do not publish, install or access player data.

| Area | Start with |
| --- | --- |
| WinForms, map rendering, menus and startup | `src/AzerothAICompanion.Bridge` |
| Planning, persistence, routing and provider integration | `src/AzerothAICompanion.Core` |
| One-way observation export | `addon/AzerothAICompanion_Collector` |
| Regression tests and synthetic policy | `tests/AzerothAICompanion.Tests`, especially `EngineFixture.cs` |
| Worker contract and synthetic process | [Protocol](docs/intelligence-protocol.md), `scripts/IntelligenceReference` |

The source-only app keeps local features available. Real AI features require
a compatible worker. Keep the synthetic worker out of production. See
[ADR 0129](docs/adr/0129-open-companion-native-aot-engine.md) for ownership.

After the first build, run a focused test while iterating. Omit `--no-build`
when you have edited code. For protocol work the second command runs independently.

```powershell
dotnet test AzerothAICompanion.sln -c Release --no-build --filter FullyQualifiedName~MapViewSettingsTests
./scripts/Test-Contributor.ps1 -ProtocolOnly
```

For packaging changes, `./scripts/Publish-Portable.ps1 -LocalOnly -VerifyOnly`
builds, tests and smoke-checks a staged package without replacing an installation.

## Share a batch of changes

Keep iteration, verification and intermediate commits on your local branch.
Push the selected changes together when you are ready to share them. If you are
working with an agent, explicitly ask it to push and open or update the pull
request. The agent runs the local checks before the push and waits for GitHub
Actions for the submitted revision. If those checks fail, reproduce and fix the
problem locally before sending the next update.

Target **Develop**. The owner promotes stable work to main. See [the release process](docs/adr/0136-develop-and-releases.md).

Run `./scripts/Test-Contributor.ps1` again. Follow [publication privacy](docs/publication-privacy.md)
before sharing. Configure a public Git handle and no-reply address. Stage only
intended files, including new tests. Keep player data, credentials, private
matching terms, binaries and raw logs out of the change.

```powershell
git status --short
git add -p
# Use git add -- <path> for each new file you intend to include.
git diff --cached --check
git diff --cached
./scripts/Test-PublicationPrivacy.ps1 -Path @(git diff --cached --name-only --diff-filter=ACMRT)
git commit -m "Cover map filter behavior"
git push -u origin HEAD
```

Open a [pull request](https://github.com/Zaleo80/AzerothAICompanion/compare)
from your fork's branch to `Zaleo80/AzerothAICompanion` on `Develop`. Describe the
behavior, reproduction steps and checks. Report in-game checks and authenticated
research separately. Review the Windows CI results for the submitted revision.

## Local field testing with unpublished references

A field build from an exported tree or edited vendor files can expect different
bytes from those available on GitHub. For an authorized local field deployment,
pass `-FieldProduct Forever` or `-FieldProduct Retail` to `Publish-Portable.ps1`.
This pins the current public main commit before building. After smoke checks,
it compares the selected game's inputs with that commit and stages only missing
or differing files in the portable data cache. Keep that cache alongside the
field executable. Matching files still download from GitHub on first use.
Existing files and other games are left alone.
Use the normal release workflow without this option for public distribution.

To repair a field cache, use the exact source tree that produced the executable.
Run `./scripts/Prepare-FieldReferences.ps1 -Product Forever -OutputDirectory <portable-folder>`
for a Forever build, then reopen the companion. A different checkout may have
different hashes and leave the download incomplete. The companion verifies the
whole group against its own index before activation.

## Optional Intelligence binary

For local integration only, use a trusted checkout. Review the script and
`scripts/Intelligence.sha256` against upstream before running code from a fork.
The following command downloads or revalidates the Windows x64 binary without
executing it or changing your environment.

```powershell
$worker = ./scripts/Get-Intelligence.ps1
$worker | Format-List
```

The script uses the Bridge project version to request
`AzerothAICompanion-Intelligence.exe` from the public GitHub release tagged
`v<version>`. It checks the SHA-256 pin before saving `Intelligence.exe` under
`%LOCALAPPDATA%/AzerothAICompanion/Contributor`, outside Git. If the release
is missing or verification fails, continue with source-only checks. Never
change the pin to match a failed download.

To explicitly build with the verified binary, first create your own private
matching list as described in [publication privacy](docs/publication-privacy.md).
Run this in a fresh shell with both worker variables unset. This runs the
worker during testing. Use only reviewed code and keep the output local.

```powershell
$worker = ./scripts/Get-Intelligence.ps1
if ($worker) {
    try {
        $env:IntelligencePath = $worker.IntelligencePath
        $env:IntelligenceSha256 = $worker.IntelligenceSha256
        ./scripts/Build.ps1
    } finally {
        $env:IntelligencePath = $null
        $env:IntelligenceSha256 = $null
    }
}
```

Maintainers keep the engine source private. For a release with a standalone
worker, pin its approved digest in the tagged checkout and attach only the
privacy-checked binary under the exact asset name above. Public PR builds
remain source-only. Corresponding-source ZIPs are also available for reproducing
packaged versions when provided with a release.
