# ADR 0018: Window-bound lifetime and repeated desktop launches

Accepted 2026-11-30; amended the same day at the Product Owner's request to replace the previous desktop on a new launch. Refines the Windows launch lifecycle without changing the portable executable or game transport boundaries.

## Problem

Closing the map window previously hid it in the notification area. The single-instance mutex made another shortcut launch exit silently, leaving the user without a visible window. The Product Owner explicitly removed tray/background operation: the app must either have its normal window open or be closed. A development shortcut also retained the old build target while newer portable artifacts were published elsewhere.

## Decision

Bind the application context to the map shell as MainForm. Closing it exits the UI loop, stops the hosted workers and releases instance ownership. Remove the notification icon and close-to-tray handler. Normal minimization remains visible in the taskbar.

Acquire the existing session-local mutex before ordinary startup reads settings, extracts assets or starts workers. A new launch signals a session-local auto-reset close event, then waits up to 30 seconds for the previous desktop to release ownership. The previous instance polls this event on its UI thread and closes its normal map shell. Only the mutex owner starts the application host and its workers. If the old instance does not finish closing, the new launch reports the problem and exits without starting another desktop. The earlier show-window event remains for compatibility with older launchers. No arguments, paths, scripts, game commands, provider requests or context enter either event. Utility commands retain independent lifetimes for smoke checks and other explicit command-line actions.

For an older mutex owner without the close event, request a normal window close only from AzerothAICompanion desktops in the current Windows session. Never force-kill another desktop or take ownership while its mutex is held. The host cancels outstanding manual and automatic provider requests and waits for their failure/uncertainty bookkeeping before disposing owned helpers and releasing instance ownership. Manual requests run off the UI thread so stopping the UI loop cannot prevent that bookkeeping. Interrupted requests retain pending changes and require the normal recovery review; reopening does not clear uncertainty or retry AI automatically.

The executable lease remains active throughout each process, including replacement launchers. Deployment still stages, smoke-checks and atomically replaces only a closed target. The existing shortcut target can be replaced after closing the old app, preserving its adjacent configuration and data without copying OAuth contents or resetting opt-ins. One AzerothAICompanion desktop does not imply literal one-process OAuth: the bundled official Codex helper remains an owned child process when needed and is disposed during host shutdown.

## Validation

Regression checks exercise the production desktop window with temporary data and a provider that rejects any AI request. A replacement launch must close the old minimized window, dispose it and raise the application context's exit event before ownership passes. Separate checks cover a nonresponsive owner, legacy window-close handoff, ownership after shutdown, and canceling a fake manual provider request while preserving uncertainty and pending events. Published smoke checks and actual repeated executable launches are reported separately from these regressions.
