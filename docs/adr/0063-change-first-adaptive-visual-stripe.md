# ADR 0063: Change-first delivery and an adaptive visual stripe

## Authorization

On 2026-12-04 the Product Owner requested earlier delivery of specific changed information
instead of waiting for its page in a state loop, and a stripe occupying only the space needed
while retaining display stability. This extends ADRs 0030, 0035, 0037 and 0057. The direction
remains from the in-game addon to the Windows companion, without acknowledgements to WoW.

## Change delivery

Keep the independent event, changes and recovery channels. Quest lifecycle observations keep
their existing schema-5 fast bundle. Other small changed sections can now use a schema-6
`section-change` bundle in that same fast slot. It contains the semantic changes since its
exact complete baseline, selected section names, and cumulative events since that baseline.
Timestamp-only section refreshes do not count as changes. Existing collector/export cadence,
event coalescing and the budgeted visual worker remain in place.

Reuse the collector's validated immutable JSON fragments to skip sections larger than 4096
serialized bytes before walking or compressing unrelated data. Bound the compressed fast
bundle to 4096 bytes; larger bundles remain in the complete schema-3 delta. This is section
granularity, not individual field patches. Large sections and startup recovery still need
pages. A fast transfer completes its current pass before adopting a newer pending bundle;
alternate fast and complete changes pages so neither can starve the other. Recovery retains
its independent uninterrupted three-pass behavior. Repetition is necessary because Windows
may miss frames or start after transmission, and the addon receives no acknowledgement.

All existing identity/session/baseline matching, frame and transfer checksums, bounded
assembly/decompression, timestamp freshness and observation validation remain. A compact
bundle cannot establish a character or a session. Windows merges only its named sections
into the current session, preserving unrelated observations and the complete export ID,
export time and collector revision. Full and partial worker queue entries remain separate.
Only the validated in-memory assembler sets the partial marker; ordinary export JSON cannot.

The persisted `QuestContextRevision` field retains its original storage name and now represents
the required complete revision for either compact format. Earlier complete imports cannot
overwrite newer partial observations. Partial imports never satisfy that barrier, including
after restart. Assessment pacing, quest quiet periods, successful event acknowledgement,
automatic budgets, immutable requests, completion and Chat/progression separation are unchanged.
Local imports and movement do not request inference.

## Display geometry

The packet protocol remains its existing fixed 1064 bytes. Only the displayed binary encoding
changes: show the 36-byte header, actual page payload and original four-byte checksum, omitting
the known zero padding between payload and checksum. A distinct six-color header identifies
this compact display format and channel. Windows reads the bounded payload length first,
checks that all required rows fit, restores the zero padding, then runs the existing packet
decoder/checksum. It continues accepting both older fixed binary and legacy nibble displays.
Cached grid hints still validate headers and complete checksums and rediscover after movement,
scale, row-count or format changes. A short frame cannot authorize a larger out-of-bounds read.

Keep the fixed 192 physical-pixel width and full-intensity RGB bit encoding. Each context
channel occupies one header row plus only the rows containing its bytes. Hidden channels
occupy no rows. Pack channels vertically and hide unused textures; resize the background to
the occupied height. Maximum payload requires fifteen data rows rather than the previous
sixteen. For example, a 200-byte payload needs four data rows plus its header instead of
sixteen data rows plus a header. Cells are not shrunk. Reapply the inverse UI scale when
rendering so UI-scale/resolution changes do not leave a stale scale until reload. Unchanged
cell colors and visibility do not generate repeated texture writes.

Brightness calibration, fractional grid fitting, consent gates, bounded visible-region
capture, transient-only pixels/positions and three-second location expiry remain. There are
no new supported-game-API collectors, inbound channels, provider calls or settings. Synthetic
coverage cannot guarantee every real HDR, fullscreen or graphics configuration.

## Loading and verification

Windows version 0.7.21 and addon 0.6.26 are a matched update. Older Windows versions cannot
read the compact stripe. Loading it requires an explicitly authorized addon package update
and a player-controlled reload/login. Implementation does not install the addon, replace a
running executable or change any consent setting. A future deployment must use staging,
published dependency smoke verification, the executable lease and an atomic replacement
after the target application is closed.

Generated Lua/bitmap and temporary-SQLite tests cover early section delivery before large
compression, complete-delta/recovery fairness, exact baselines, full-context barriers across
restart, event deduplication, separate full/partial queues, original checksum preservation,
damage/truncation/channel rejection, fractional scaling and brightness, cached format/size
changes, actual Lua texture layout and UI-scale changes. Full Release build/test results are
reported separately. No test uses real screen capture, credentials or paid AI requests.
In-game latency/display checks and authenticated live research are separate unperformed checks.

Verified on 2026-12-04: pinned helper preparation succeeded; Release build completed with zero
warnings/errors; all 881 tests passed. Build/test used `-p:BaseOutputPath=bin-adaptive-visual/`
because the default Release application was running. No addon installation, executable
replacement, in-game smoke test or authenticated live research was performed.

## Authorized local deployment

The Product Owner subsequently requested deployment of both components on 2026-12-04.
Prepared the pinned assets, published 0.7.21 to a separate staging directory and passed the
published dependency smoke check (no provider request or screen capture). Closed the running
0.7.20 application gracefully, waited for its executable lock to release, and atomically
replaced the closed executable with the checksum-verified staged bundle. Retained the previous
executable and distributed the corresponding-source archive, license and third-party notices.

The bundled installer backed up the previous addon and installed 0.6.26 into the configured
`_forever_/Interface/AddOns/AzerothAICompanion` directory. Verified all ten bundled file contents against
the source. Restarted a fresh 0.7.21 process from the desktop shortcut's existing executable
path and observed its responding Map & Chat window. State/authentication directory references
and existing automatic-advice, capture and context-import choices were preserved through startup.
The installed Lua still needs one player-controlled reload/login. No game input, in-game
transmission verification or authenticated research check was performed for this deployment.

## Recovery investigation and preparation budget (2026-12-05)

The Product Owner reported context remaining pending for ten minutes while position continued.
Existing logs show 115/116-page recovery streams and incomplete reception (including 113/116),
as well as periods without decoded context while position packets remain valid. They do not
record missing page identities, transfer ages or validation rejection, so they cannot establish
one definitive cause. A 116-page first pass takes 116 seconds at 1 Hz after preparation only if
no pages are lost; another pass is necessary to fill holes. All pages must validate against one
immutable transfer before context import. Position and event channels are separate and do not
establish that a complete context transfer was received. Minimized/covered periods do not capture.

Local offline diagnosis of the saved export found 640657 JSON bytes, approximately 114 compressed
pages, and 389 preparation frames with the old operation ceiling. The preparation cap forced a
yield after 2048 operations even when the profiling clock's one-millisecond budget was unused.
Version 0.7.23 / collector 0.6.27 retains the time deadline, checks it every 128 operations, and
allows at most 16384 operations when the clock is available. Keep the 2048-operation fallback
without that clock. This is a bounded cooperative budget, not a frame-time guarantee. Explicitly
yield immediately after publishing compact quest/section bundles and complete deltas so they do
not remain behind larger preparation in the same resume. No display-rate setting changes.

A generated 116-page regression also reproduces premature replacement at frame 233: the
330-second scheduling cutoff denies the intended third pass even with only two seconds of
preparation. Change that scheduling margin to 358 seconds, reserving two seconds inside the
unchanged receiver limit of 360 seconds. A new pass starts only if its estimated end fits.
Fresh 116-page transfers can therefore receive all three passes; older transfers still yield
to their pending replacement after one or two passes as required by the same expiry boundary.
This does not renew timestamps, relax validation, or guarantee reception while capture is paused.

The receiver now distinguishes unique recovery pages from the currently displayed page and from
unrelated delta streams. Diagnostic logs record missing page numbers, source age, transfer hash,
expired packet metadata and complete-transfer checksum/schema rejection without raw observations
or pixels. The footer exposes received/total context progress while waiting. Missing pixels no
longer produce the unsupported conclusion that an addon reload is required. Existing freshness,
source timestamps, baseline identity, assembly bounds, inference readiness and opt-ins remain.

Generated regression fixtures exercise more than one hundred pages with three missed frames,
later repetition, independent delta progress, expiry and receiver statistics. Budget regressions
exercise the profiling deadline and both finite operation ceilings. The separate saved-export
diagnostic is local replay only; it is not an in-game transmission check or an authenticated
research check. Real reception after loading this collector remains to be verified with WoW visible.
The same local replay required 49 preparation frames after the scheduling improvement, versus
389 previously; the real time still depends on game FPS and profiling-clock measurements.

Release verification passed with zero build warnings/errors and all 899 tests. Build/test used
`-p:BaseOutputPath=bin-context-recovery/`. The third-pass regression was first observed failing
at frame 233 with the original cutoff, then passed with the correction; the older-source cases
still stop after only one or two passes as required by the unchanged freshness limit.

Deployed 0.7.23 and addon 0.6.27 locally under the existing deployment authorization. Published
to staging, passed the dependency smoke check without provider requests or real capture,
atomically replaced the closed installed executable with a checksum-verified bundle, retained
its backup and corresponding source, and verified all ten installed addon files. Existing
settings were preserved. WoW was closed during deployment; loading the new collector and
verifying actual complete-context reception still requires the player to open/login or reload.

## Live reception and unchanged fast replays (2026-12-05)

With WoW visible, the live receiver collected all 113 pages of one transfer and imported complete
context. Read-only SQLite inspection then exposed an additional fast-lane regression: an unchanged
cumulative section/event bundle with a newer export ID/revision could advance the required complete
revision again. Complete transfer reception alone therefore did not guarantee the pending barrier
would settle. Timestamp-only replays must not count as new observations or new events.

Version 0.7.24 / collector 0.6.28 deduplicates fast section bundles by exact baseline hash plus sorted
semantic section signatures and retained events. Export IDs, revisions and wrapper observation times
do not change that signature. Returning to the baseline clears the remembered signature so a later
real change can publish again. Windows independently ignores no-op section bundles whose semantic
content and events are already imported, including from an older collector; object property order
and timestamp-only differences do not count as new content. Genuine changed observations or fresh
events still require their matching complete revision. Existing pending requirements are never reset.

Regressions first reproduced both the republished Lua fast bundle and the Windows requirement moving
from revision 3 to 4 on a no-op replay. The correction passes both, as well as later genuine events,
changed money observations, repeated journal deduplication, restart persistence and changed-back
observations. The full Release suite passes all 900 tests. No diagnostic creates an AI request,
acknowledges an event, reads credentials or writes the character database.

Live follow-up after the player-controlled reload confirmed collector 0.6.27 in imported client
metadata, a complete 114/114 recovery, and `ContextPending=false` in the persisted character state.
Windows 0.7.24's no-op import guard also handles the still-loaded 0.6.27 collector; bundled 0.6.28
loads on the next player-controlled reload/login. Earlier live metadata had still reported 0.6.26,
so installed files alone had not established that the previous fixes were loaded inside WoW.

Generated pixel regressions also exposed a channel-discovery flaw: grid fitting rejected any
candidate whose immediately preceding vertical pixel matched its first header color. That
assumption is invalid for vertically packed channels with no blank separator. All three context
channels reproduced this failure despite valid complete checksums. Windows 0.7.25 removes that
vertical exclusion, retaining horizontal start detection, full color-header matching, fitted
bounds, payload decoding and packet checksum validation. Incorrect offsets remain rejected by
the existing codecs. This is a Windows-only correction, without further game reload requirements.

Final Windows 0.7.25 verification passed: Release build with zero warnings/errors, all 909 tests,
and the published dependency smoke check without provider requests or real capture. Deployed
the checksum-verified staged executable after graceful close and lease verification, retained
its backup and corresponding source, preserved settings, and observed the restarted responding
Map & Chat window. The previously verified 0.6.28 addon files remain installed; the current live
session reports 0.6.27, which is supported by the Windows replay guard and decoder correction.

After the final 0.7.25 restart, live reception rebuilt the in-memory cache to 114/114 pages.
Read-only inspection confirmed complete collector revision 142018 matched the required partial
revision 142018, exceeded the priority notice revision 141170, and had `ContextPending=false`,
zero pending events and no uncertain request. The complete export time was 1796427660 and its
import time 1796427667. Position packets continued at the selected 1 Hz rate. This verifies
actual reception/import and readiness in the player's current display configuration; diagnostic
inspection itself issued no provider request, captured no additional pixels and changed no state.

## Live recheck after display changes (2026-12-05)

At the Product Owner's request, rechecked the existing receiver after a resolution/display-layout
change. Windows reported a 2560x1440 primary desktop, a 1920x1080 secondary desktop and a 1080x1920
portrait desktop; these are desktop bounds, not a claim about WoW's internal rendering resolution.
The running application remained 0.7.25 and the observed loaded collector remained 0.6.27.
Existing capture and context-import choices stayed enabled and unchanged.

Observed consecutive validated position packets at the selected 1 Hz rate and further complete
context imports: complete revision 142270 advanced to 142360. The latter exceeded required partial
revision 142321 and priority revision 141170; persisted `ContextPending` was false, with zero pending
events and no uncertain request. Its source export time was 1796428002 and import time 1796428009.
The separate recovery stream also rolled locally to its next 114-page baseline while usable
complete context continued to advance. No application restart, addon installation, player reload,
game input, additional image capture or diagnostic provider request was needed for this recheck.
