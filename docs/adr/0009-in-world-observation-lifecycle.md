# ADR 0009: Preserve in-world observations through reload/logout

The former manual spending-budget distinction below is superseded by
[ADR 0059](0059-remove-character-spending-limit.md): affordability now uses observed funds and
the shared plan's justified expenses, without a character spending-limit setting.

## Context

An imported export reported zero carried money, zero experience and all equipment slots empty, conflicting with prior observations. The collector initialized at PLAYER_LOGIN and unconditionally recollected at PLAYER_LOGOUT. That allowed loading/shutdown API defaults to replace earlier gameplay observations. The exact phase causing the user's historical values cannot be established from that export alone.

## Decision

Initialize collector state at login, but capture only after PLAYER_ENTERING_WORLD. Stop capture at PLAYER_LEAVING_WORLD or PLAYER_LOGOUT, preserving the last complete encoded in-world export and its original section/export timestamps. The existing two-second in-world observation loop and explicit export command remain. Do not invoke any gameplay action or add transport; SavedVariables still reach Windows only on reload/logout.

Do not reject a balance of zero or an empty equipment set merely because it differs from older observations. Those values are valid when observed in-world. Provider instructions identify moneyCopper as carried copper, convert its units and distinguish available funds from the player's chosen spending budget. Missing, stale or conflicting evidence can still require clarification.

## Validation and limits

A fake Lua lifecycle test exercises login before world readiness, valid money/gear, leaving-world API clearing, delayed money/bag events, explicit export, logout with and without a preceding leaving event, and re-entry with genuine zero money/empty gear. No provider requests or game inputs are involved. A fresh real in-game export is still required to validate the user's current balance after installing this change. Up to one observation interval of unexported changes can remain absent from the last encoded snapshot; the event journal persists for the next in-world export.

The lifecycle event contracts are declared in the [Forever UI System documentation](https://github.com/Gethe/wow-ui-source/blob/forever/Interface/AddOns/Blizzard_APIDocumentationGenerated/SystemDocumentation.lua).
