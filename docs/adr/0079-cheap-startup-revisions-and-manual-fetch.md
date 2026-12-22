# ADR 0079: Cheap startup revisions for every public component

Status: Accepted by the Product Owner, 2026-12-05.

## Decision

The Product Owner clarified that the original three public components were not an exhaustive
list. Check every supported public component's revision once per executable launch, cheaply,
after supported client information is available. This supersedes ADR 0071's automatic fetch
and ADRs 0075/0077's exclusion of additional data components from startup checks. Collecting
reference content is always a separate explicit player action.

Use a bounded GitHub branch-reference JSON record for terrain and HTTP HEAD revision headers
for map tables and publisher indexes/catalogue sources. Share duplicate source-header probes
within a check. Read no reference tables, catch logs, images, atlas JavaScript, zone detail
pages, flight detail pages or source archives during checks. Use no cookies, credentials,
inference or game interaction. Reject redirects and cap the terrain metadata response at
64 KiB, headers at 16 KiB, individual requests at eight seconds and startup work at 90 seconds.
No retries or character-switch/movement checks are added.

Preserve separate receipts for availability and previously observed publisher revision markers.
Where cached GET metadata is tied to the installed source's SHA-256, compare those markers.
Otherwise retain a clearly unverified first observation and detect later marker changes.
An unavailable or non-comparable publisher revision is not evidence that content is current.
Publisher index headers can indicate publisher changes, not prove that every contained asset
changed or establish exact-client gameplay applicability. Full source hashes and coherent
generation validation still run only during explicit Fetch.

Open Updates & compatibility automatically only when a revision change is detected or an
uncollected fishing catalogue is available. Unknown/offline checks remain nonmodal and keep
saved references usable. Add Ignore until next launch; closing the window has the same effect.
Do not reopen it in that process. An ignored update remains offered at the next application
launch, including a new EXE. An explicit successful collection clears its pending revision
notice, even when full validation finds identical content. Manual Check also reads metadata;
Fetch remains explicit, bounded and atomic. Unverified sources offer a clearly labelled manual
Fetch data action.

Software/helper/addon/codec components remain application-release components. This adds no
self-update, background content collection, consent change, request trigger or source-evidence
renewal. Preserve the idle-refresh flicker/scroll correction and independent row actions.

## Acceptance

Fake HTTP responses throw if a HEAD body is consumed. Check all seven components, bounded
small revision JSON, failed/headerless publishers, later-component continuation, persistent
ignored revisions and explicit collection acknowledgement. Native UI tests cover no automatic
window for unchanged/unknown results, one actionable notice per launch, Ignore dismissal,
unchanged row text/size/scroll and independent manual Check/Fetch buttons.
