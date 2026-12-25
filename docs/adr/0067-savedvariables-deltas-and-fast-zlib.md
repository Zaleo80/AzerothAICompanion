# ADR 0067: SavedVariables deltas and fast zlib

## Authorization

On 2026-12-05 the Product Owner requested updates only, then clarified the reference point:
send only information newer or changed since the last SavedVariables written by logout or UI reload.
The Product Owner additionally requested zlib's fast setting without heavy game load. This
supersedes the rotating visual full-snapshot baseline/recovery behavior of ADRs 0016, 0034, 0046
and 0063 for the new collector. Existing consent, evidence, completion and inference boundaries stay.

## Fixed file baseline

At login retain the exact incoming `AzerothAICompanionExport` JSON before in-world exports replace that
Lua variable. Decode and checksum it in the budgeted worker. Validate character, collector session,
schema and increasing revision. The resulting exact-byte checksum and export ID stay fixed until
the next player-controlled reload/login loads a new saved file.

The primary context grid sends schema-7 `saved-delta` messages: only sections/maps whose semantic
content differs from the file, removed sections, and journal events with sequences newer than the
file's last event. Timestamp-only section changes do not resend data. Zone context is derived from
saved telemetry without exporting coordinates. A return to a baseline value is reconstructed from
that file when a later complete delta omits the formerly changed section. Deltas are cumulative
since the file, so a dropped message does not create a chain of missing patch dependencies.

Complete deltas repeat to recover missed frames and finish the current page pass before adopting
a pending newer delta. Existing compact quest/section and event lanes remain independent. There is
no periodic compression or transmission of the whole snapshot/history in this mode. If no valid
matching saved file exists, require enabling export and one player-controlled reload/logout to
initialize it; do not silently fall back to broadcasting full context. No file write or reload is
automated. Legacy codecs remain readable during the matched application/addon update.

## Windows reconstruction

Windows reads the exact configured SavedVariables through the existing import path, even if newer
visual state is already present. The receiver registers its exact validated bytes as a bounded
in-memory structural anchor. A Windows restart can register the same file and apply the next complete
cumulative update without collecting a full visual baseline. A new file replaces the prior pinned
file anchor for that character. Wrong hash, character, session, export ID or revision cannot satisfy
the new delta. A pixel-only baseline cannot authorize a schema-7 message; it must match a file anchor.

The anchor can predate the normal 360-second source limit because it is already-saved structure,
not fresh observation evidence. Merely registering it emits no observation/event, renews no
timestamp and requests no provider work. New display pages still require fresh emission, source
age at most 360 seconds, checksums and bounded complete assembly. Waiting updates are rechecked
against that source limit when the file arrives. Unchanged sections keep original timestamps and
stale/unavailable status. Research expiry, visual position expiry, readiness barriers and successful
event acknowledgement are unchanged. Neither coordinates nor manual completion become observations.

## Fast zlib and resource bounds

Use the pinned LibDeflate 1.0.2-release source at commit
`afc3b78d12fb3bcfa6b21e5332031ad3d7572e19`, with original source/license and SHA-256 retained.
`Prepare-LibDeflate.ps1` generates a private, marked addon copy. Its compression loops call the
existing cooperative checkpoint, retaining the one-millisecond target and finite operation caps.
It never registers over or reuses another addon's LibStub library. Compression is explicitly
`CompressZlib(..., {level=1})`; there is no automatic switch to expensive compression levels.
Tiny priority notices retain the existing inexpensive encoding outside the worker.

Checksum-covered packet version 3 selects zlib while keeping the existing RGB bit grid, identity,
payload length, baseline hash, source/emission timestamps and display-rate metadata. Old versions
1/2 retain LZW decoding. Stream assembly rejects mixed compression metadata. .NET uses built-in
ZLibStream with header/trailer validation, a 256 KiB compressed limit and bounded 2 MiB output;
no new runtime dependency is needed by the portable executable. Corrupt/truncated streams fail closed.

## Verification and loading

Generated Lua/bitmap and temporary-store regressions cover old fixed file anchors across hours,
new-events-only payloads, unchanged large sections/maps, strict no-file behavior, matching identities,
late file arrival, lost/out-of-order pages, expired waiting messages, Windows restart reconstruction,
zone/coordinate separation, cooperative yields, all-byte Lua/.NET zlib interoperability, corruption
and decompression limits. Automated tests use no real captures, credentials or provider requests.
Offline saved-export replay and actual in-game reception are reported separately.

Windows 0.7.27 and collector 0.6.29 are a matched update. Addon installation remains explicitly
authorized package maintenance and requires a player-controlled reload to activate. Preserve existing
settings/data and the executable lease; stage and smoke-test before replacing a closed executable.
Combat/chat logging and additional capture APIs are not introduced.
