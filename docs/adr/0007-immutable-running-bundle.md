# ADR 0007: Immutable running portable bundle

Accepted 2026-11-29. Refines ADR 0006 deployment/update handling.

## Incident and evidence

The first deployment renamed an already running single-file executable and placed a newer bundle
at its original path. The active process was started at 16:58, before the 17:03 replacement.
Later, the sign-in callback failed to load System.Diagnostics.Process 10.0.0.0. A fresh process
using the same published executable successfully loaded that assembly, started the official
helper and read account metadata. The missing component was not an external-runtime requirement.

The deployment sequence left a running process resolving lazy-loaded components against a
different on-disk bundle. Rendering the Settings form had not exercised its sign-in callback.

## Decision

Keep a read-only executable lease, sharing read access only, for the complete application lifetime.
Windows must reject writes and renames while the app is open. The publishing script checks for
a running target, publishes to staging, executes a fresh-process dependency smoke check, rechecks
the target and atomically replaces it only after the app has closed. Never work around a locked
executable by renaming the running image.

Keep an exception boundary outside the asynchronous account operation so a lazy-load/JIT failure
before its internal try block produces an actionable restart message instead of an unhandled UI
exception. Test real Sign in / Check account button handlers with fake OAuth and browser callbacks.
The published smoke check now explicitly loads the Process dependency.

No authentication route, credential storage, billing mode, sharing consent or addon behavior changes.
