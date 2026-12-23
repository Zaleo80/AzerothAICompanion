# 0136. Develop, promotion and versioned releases

Contributors submit pull requests to Develop. The destination workflow runs without
checking out contributor code. It retargets other contributions to Develop. GitHub
still permits selecting a different base in the creation form. Only the repository
owner promotes the repository's own Develop branch to main.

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
version on Develop. The main workflow prepares a version commit with matching host
and reference manifest versions. It retains the validated archive and original evidence.
The release commit precedes compilation so all indexed files point to that exact revision.

## Builds and publication

The public main job verifies the existing release's pinned worker and embeds it with
the Collector from the new commit. Private worker source never enters the public runner.
To replace the worker, build the private tag first and verify the resulting native
artifact locally. Pair it with a matching manually prepared public tag and pin as in
0.9.4. The private tag job builds this combination. A private main build alone does
not change the worker used by public releases.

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
