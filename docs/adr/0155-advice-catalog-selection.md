# 0155. Bind advice actions to the edition catalog

1 January 2027. Follow-up to [ADR 0152](0152-gameplay-assessment.md) and
[ADR 0154](0154-gameplay-evidence.md) after the [signed-in trials](../gameplay-live-validation.md).

## Why

One full assessment combined a valid review key with a valid element from a
different review. Another reached the schema's 160-character limit with one
non-BMP digit and failed the local UTF-16 length check. Both failures prevented
otherwise useful work from reaching the remaining checks.

## Decision

Use a single shared string enum for selected actions, supporting work, alternatives
and menu choices in the advice response. Generate it from the captured edition
and build at assessment time. Entries identify an element and activity, or just
the element when no defined activity describes the work. Omit unavailable,
planned and held entries. The vocabulary supplies no public or personal evidence.

Expand that selection into the canonical review key, element and optional activity
before inspecting the plan. Reject unlisted or mixed representations. Preserve
the original reader for previously captured work. The existing validation of
benefits, goals, evidence, cost, times, destinations and exclusions still applies.
Keep the original provider answer locally. No schema migration or new request
is needed. Count the review candidate and basis in Unicode code points and name
the failing review field without echoing private text.

For large recurring advice requests, represent uniform arrays of events, quests,
development observations and equipment slots as ordered columns and rows when
this reduces bytes. Leave heterogeneous arrays intact. Preserve every nested
value, timestamp, explicit null, observation path and row position. Do this
after local coverage checks, only in the provider projection. The original
immutable lookup and stored observations retain their shape.

The Product Owner prioritizes a thorough first description per character.
Onboarding keeps one free-text input, automatic analysis, local review and
the existing save and timing boundaries. The recurring advice optimization
does not apply to onboarding.

## Verification

Check the full edition register against the bound enum, including every
activity. Exercise a cross-element mismatch, a conflicting legacy identifier,
both sides of the Unicode limit and round trips for full and delta payloads.
Repeat the signed-in comparison with the same exports and separate draft
profiles. Track input bytes separately from elapsed time, searches, tool
responses, schema and final plan acceptance.
