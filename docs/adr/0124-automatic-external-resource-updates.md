# ADR 0124 — Automatic external resource updates

Accepted by the Product Owner, 2026-12-21.

Run the bounded metadata checks once per launch after a supported character becomes
available. Only a detected update authorizes automatic collection. A missing optional
catalogue, a changed HTML index, a failed check or an unknown revision stays available
for manual review. This supersedes the manual-only collection and startup dialog rules
of ADRs 0079 and 0080 for changed public reference resources.

Show a small nonmodal progress window only for updates. Start automatically, offer
Skip to cancel outstanding work and close on success. Continue independent updates
after a failure. At the end list only the failed resource names, a Close button and
the path to Help → About → External updates. That full view keeps manual checks,
downloads, compatibility, publisher links and failure details.

Use the existing allowlisted downloads, validation, atomic activation and retained
generations. Do not retry failed downloads automatically during this launch. This
does not authorize software, helper or addon updates, game interaction or AI requests.
