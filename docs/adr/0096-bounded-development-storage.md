# ADR 0096: Bounded development storage outside OneDrive

Date: 2026-12-12. Status: accepted by the Product Owner.

## Context and authorization

Hundreds of independent build/test/publication directories accumulated in the synchronized
checkout. Cleanup removed 104,841 reproducible binary files (468.97 GiB), retaining source,
Git, player data and original evidence. The Product Owner explicitly authorized implementing
stable external output, automatic cleanup, a proposed 20 GiB temporary budget, current/previous
package retention and complete Git exclusions for generated directories.

## Decision

Use the SDK artifacts layout in a stable LocalAppData directory keyed by the checkout path.
Separate SDK output, generated smoke stages and test results from the persistent portable
installation and retained source/evidence archive. Validate output overrides before restore/build;
reject output outside the managed root. Explicit portable destinations remain supported, and CI
uses runner-local output. Tests locate source through assembly metadata, not relative bin depth.

Check temporary storage before and after build/publication; wrappers reserve 4 GiB within a
20 GiB budget before work. Reclaim inactive marked stages and disposable SDK caches when safe.
Stop if protected/busy files prevent sufficient reclamation. This is a bounded build workflow,
not an OS disk quota: an operation may exceed the threshold before its post-check rejects it.
Do not prune SDK caches while SDK/test processes are present. No scheduled task or background
service is introduced.

Publication holds a stage lease through the fresh-process dependency smoke test. It retains
compact original failure/smoke/test evidence and corresponding GPL source separately, then
cleans the stage in finally. Retain one previous package using an allowlisted package manifest;
never rotate or delete current/previous player Data. Source archives use content hashes to avoid
copying identical archives repeatedly. The outer application-source archive has stable member
ordering/timestamps; embedded upstream archive bytes and provenance manifests remain unchanged.
Evidence/source retention is intentionally separate from
disposable output and must not silently erase original provenance.

Deletion requires a marked root, a recognized absolute child path, no junction/symbolic-link
ancestors or descendants, and process/file-lease checks. Unknown directories, source, Git,
player data and original reference snapshots are never swept. Existing installations and
shortcuts are not relocated or restarted. Application runtime, addon, OAuth, consent and inference
boundaries remain unchanged. The executable lifetime lease and atomic replacement remain mandatory.

Ignore all bin-*, obj-*, .artifacts and Python cache output in Git. Ignore patterns do not remove
existing Git objects or prevent OneDrive synchronization; external output prevents new temporary
files entering OneDrive. Existing loose Git objects are preserved rather than blindly pruned from
this previously uncommitted repository.

## Validation

Use the pinned assets, Release solution build/test, generated-file storage regression checks,
and the published dependency smoke test. Exercise budget rejection, inactive-stage reclamation,
held leases, Data retention, link rejection, source deduplication and previous-package retention
using isolated temporary fixtures. Verify legacy output overrides fail before creating output.
Authenticated research and in-game acceptance are separate and are not requested by this change.

References: [SDK artifacts layout](https://learn.microsoft.com/dotnet/core/sdk/artifacts-output),
[stable MSBuild hashes](https://learn.microsoft.com/visualstudio/msbuild/property-functions).
