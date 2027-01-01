# Publication privacy

Keep a UTF-8 file at `%LOCALAPPDATA%\AzerothAICompanion\publication-private.txt` with one literal
per line. Include full names, surnames, usernames, street addresses, email addresses,
phone numbers and each character name. Add new characters and alternate spellings
before publishing. Keep the list outside Git, build inputs and website folders.
The scanner never queries game data or credentials. Matching ignores case and
uses whole names so longer public handles remain usable.

Official builds require a nonempty private list. The Release configuration of
the private Native AOT project uses `DebugType=none` to omit debug paths.
Build-Intelligence and Prepare-BundledAssets check the uncompressed worker
before packaging. The check allows only COFF groups and extended DLL
characteristics in the PE debug directory. It rejects symbol records, managed metadata,
typical local paths, PDB names, email addresses, GitHub domains, the GitHub
origin owner and GitHub no-reply author identifiers when available, and
private terms in UTF-8 and UTF-16LE. The worker check also matches private
terms inside longer strings because native strings can be stored back to back.
For the exact SHA-256 of the published 0.10.1 worker, five reviewed .NET runtime
identifiers allow matches strictly inside their UTF-8 spans. Each occurrence
is checked separately. Changed bytes, full identifiers, overlapping boundaries
and both UTF-16LE views retain the full check.
Include account handles in the private list on builders without a Git origin.
To check a standalone worker, run the following in PowerShell 7.

```powershell
./scripts/Test-PublicationPrivacy.ps1 -IntelligencePath .\Intelligence.exe
```

The source packager scans the completed ZIP before moving it into place.
Portable publication checks the executable and notices before installation.
On machines without the private list, including hosted CI, only general rules run.
These flag typical home paths, email addresses, Dutch street addresses, player GUIDs
and private files. Public third-party content and binaries still receive private
term checks. Review the actual published material, including screenshots, video,
encoded content and compressed executable resources that text matching can miss.

Before uploading a website or sharing a report, run the following in PowerShell 7
with the actual outgoing path. Stop on any failure.

```powershell
./scripts/Test-PublicationPrivacy.ps1 -Path 'D:\staged-site'
./scripts/Test-PublicationPrivacyRules.ps1
```

The local Git pre-push hook checks outgoing commit metadata, paths and changed
files before Git LFS uploads. Hooks are local to a clone. On another clone,
configure a public author name and no-reply address, create the private list and
pass the original pre-push input to the scanner before any existing LFS command.
Keep any existing hook checks. For a standard Git LFS shell hook, replace its
final invocation with these lines.

```sh
updates=$(cat) || exit 1
printf '%s\n' "$updates" | pwsh -NoProfile -File scripts/Test-PublicationPrivacy.ps1 -PrePush || exit 1
printf '%s\n' "$updates" | git lfs pre-push "$@"
```
