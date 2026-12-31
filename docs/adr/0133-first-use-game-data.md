# 0133. Download game data on first use

Accepted 2026-12-23 at the Product Owner's request. Supersedes the offline
packaging requirements of ADRs 0080, 0128 and 0130. Keep the product boundaries
of ADR 0128 and the update and failure behaviour of ADR 0124.

The portable executable contains an index of public file names, source revisions,
lengths and SHA-256 digests. The build takes these from the allowlisted vendor
inputs. The game data itself stays outside both application assemblies. Software,
the collector, attribution, codecs, fonts and application artwork ship as before.

When a selected character or configured game identifies the product, fetch only
its missing data. Use the existing skippable progress window once per launch per
product. A skipped or failed transfer can be started manually in External updates.
Do not start inference, send game data, use account credentials or update software.
Without a baseline, leave unavailable maps and local reference lookups empty.
Retail tables can work independently of the Retail backgrounds and terrain.
Forever zone levels have their own download so a missing guide cannot block maps.

Use the public repository's raw files and Git LFS media for the Forever snapshot.
Keep verified files under References/Forever and References/Retail by digest.
Check length and digest before moving each temporary file into place. Expose a
group only after all of its members verify. Preserve source-specific parsing,
archive limits, attribution, evidence and existing current/previous update stores.
The regular revision check continues after the baseline becomes available.

Before release, make all indexed vendor inputs publicly readable at their indexed
revisions, including LFS objects. A local checkout with uncommitted additions
can test their hashes and readers offline but cannot prove public availability.
For the release build use a public commit containing the reviewed data. The
test and portable smoke harnesses use the explicitly supplied vendor fixtures
without copying game data into the shipped application.

### Local field builds

The public GitHub repository remains the source for first-use downloads.
A field build from an exported or modified tree must not pair local hashes
with a moving branch. Resolve the public commit before the build and compare
the selected game's files against that commit during field preparation.
Seed only unpublished differences in the field cache by digest. A connection
failure cannot establish that a file is unpublished. Keep the same runtime
verification, group activation and manual recovery as a public release.
Normal release builds use the release commit and require clean vendor inputs.

### Compatibility across releases

Keep published release commits, tags, protected release branches and their
LFS objects available for older executables. Before making a release public,
check both editions against its pushed commit using anonymous GitHub downloads.
Do not substitute the current branch for unavailable historical data. Retain
different digests of the same file side by side so switching versions can
reuse each verified set independently.
