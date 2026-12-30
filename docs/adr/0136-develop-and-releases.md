# 0136. Develop, promotion and versioned releases

Contributors submit pull requests to Develop. The destination workflow runs without
checking out contributor code. It retargets other contributions to Develop. GitHub
still permits selecting a different base in the creation form. Only the repository
owner promotes the repository's own Develop branch to main.

Routine development and verification stay local. Run the contributor checks, then
push the selected work together when explicitly approved for sharing. Review the
GitHub Actions results for that revision. Promotion to main is a separate release
decision by the repository owner.

## Promotion

Use a merge commit from Develop to main so the release commit can fast-forward both
branches. Choose at most one label on the promotion PR before merging.

| Label | Example starting at 0.9.4 |
| --- | --- |
| None or `release:patch` | 0.9.5 |
| `release:minor` | 0.10.0 |
| `release:major` | 1.0.0 |

A direct main push defaults to patch. Changes confined to `website/` do not
trigger a release. Mixed pushes with changes outside that directory still do.
An ambiguous selection fails. Keep the current
version on Develop. The main workflow assigns the same version to the host, reference
manifest, Collector TOC and Lua export on every release, even when only desktop code
changes. Both Forever and Retail use that version. Promotion stops if the versions
disagree before the bump. It retains the validated archive and original evidence.
The release commit precedes compilation so all indexed files point to that exact revision.

## Builds and publication

Push engine changes to private main first. Wait for the complete Windows release
build to succeed before promoting Develop. The public release job reads the latest
private main push run and stops if that run failed, is incomplete or has expired.
It validates the artifact digest, extracts only Intelligence.exe, applies the new
Windows version to a copy of the unsigned binary and verifies the protocol.
The release commit pins that copy's SHA-256. The portable app embeds the same copy
and the Collector from the release commit. Both Windows executables must match
the release file and product versions before publication.

Keep INTELLIGENCE_ACTIONS_READ in the main-only release environment. Grant only
Actions read access on the private repository and mandatory metadata access.
This permission also covers build logs. Use the secret only in the download step.
Never expose it to PR code, the build, or the published files. If the artifact
expires, rerun the latest private main workflow before the next release.

The repository variable `AUTO_PUBLISH=true` enables publication on main pushes.
A manual run tests a candidate without pushing refs or publishing. The same applies
during workflow setup while the variable is unset. Use .NET 10, privacy checks,
synthetic protocol and application tests, dependency smoke and updater handoff.
Hosted builds check runner identities and general publication rules. Keep personal
matching terms local and scan changes before pushing.

After checks, push the version commit, tag and Release_vX.Y.Z branch together.
The repository locks Release_v* against updates and deletion. An independent
archive workflow handles manually created version tags and refuses to move an
existing branch. Upload the complete app, worker, checksums, corresponding source
and notices as a draft. Verify uploaded digests before marking the release latest.
If staging fails, inspect the existing refs and draft before retrying. Never move a
release tag or overwrite a published asset. If Develop advanced during the build,
merge the release commit back before the next promotion.
