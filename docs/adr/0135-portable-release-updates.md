# 0135. Offer GitHub releases at desktop startup

The Product Owner authorized one-click software updates with maintenance of installed
Collectors. This supersedes the software self-update exclusion in ADRs 0079 and 0124
only for the following flow. Public data checks remain independent.

## Release contract

On ordinary startup of the portable AzerothAICompanion.exe, read the latest published
release from Zaleo80/AzerothAICompanion once, without authentication. A four-second
metadata timeout, offline operation or unusable metadata leaves startup available.
Accept only a newer three-part vMAJOR.MINOR.PATCH with one uploaded
AzerothAICompanion.exe at its canonical release URL and a GitHub SHA-256 digest.
GitHub and the release maintainers are the trust boundary. The digest checks file
integrity and does not provide an independent publisher signature. Protect release
permissions. No separate online manifest or worker download is needed.

**Later** leaves files unchanged. **Update and restart** authorizes the displayed
Collector paths together with the desktop update. Include existing supported installs
in configured, sibling and discovered game directories. Recheck product and identity,
preserve legacy names, use the new bundle's edition-specific manifest and skip identical
files. First installs still require separate permission. Never change WTF, send game
input, request inference or reload the UI.

When no newer desktop release is offered, including offline launches after
manual replacement, compare each installed Collector's TOC with the running
companion. Offer a single optional update listing the older versions and paths.
Skip missing, ambiguous, unrecognized, current and newer versions. Declining
leaves the installations untouched. Use the same backup and rollback path for
both update flows. After a successful change to Collector files, show a reminder
to type `/acc update` or `/accupdate` in WoW chat if the game is open. The player performs the reload.

Stage beside the executable and verify size and digest before running the new bundle.
The new process checks its version, embedded dependencies, SQLite, image codec and
available native engine before signalling readiness. Wait for explicit handoff and
old process exit. Verify exclusive access and original contents before atomic
replacement. Back up changed Collector files under AddonBackups. On a handled
Collector or process-start failure attempt to restore files and reopen the previous
version. Cross-volume changes cannot be atomic across power loss. A crash after
successful process creation is outside this rollback window. Preserve the handoff
protocol across future releases, including when a player skips versions.

## Field test before 1.0

1. Prepare 0.9.4 or the next unused 0.9 patch. Align the Bridge version and validated
   reference bundle with scripts/Prepare-PublicReferenceBundle.ps1 using the matching
   client key and -RetainBundled when retaining the existing validated snapshots.
   Run contributor checks and the staged package smoke check. The latter starts
   a second copy, waits for readiness and cancels without replacing any installation.
2. Follow the normal release, privacy and corresponding-source process. Attach the
   complete portable executable under the exact name above to the matching GitHub
   release. Mark it latest. GitHub prereleases and drafts are excluded even for 0.x.
   Older versions without this feature require a manual first download.
3. Start that build with both Collectors installed. Prepare the next patch (e.g.
   0.9.5) with a changed Collector version in the bundled TOC. Publish through the
   same process. Verify Later, cancellation, offline startup, one-click restart,
   correct version, no repeat prompt, existing profiles and both manifests.
4. In each live client verify Collector loading and export after a player-controlled
   reload, switch editions and check saved history. Repeat with just one Collector
   installed. Keep 1.0.0 pending acceptance of both clients.
