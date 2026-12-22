# ADR 0011: Explicit approval for built-in observation diagnostics

Superseded by [ADR 0032](0032-remove-scripts-and-macros.md): the Scripts / Macros feature and inbound diagnostic exception have been removed.

The Product Owner requested a Scripts section and approval button, then clarified that the product must remain a context/advice assistant rather than a bot. Useful gameplay macros are suggestions that the player reviews and manually runs.

Permit a narrow exception to the outbound-only boundary: the Windows UI may write ApprovedDiagnostic.lua after reviewing a fixed built-in read-only operation and checking explicit per-request consent. Allowed operations are context refresh/status, carried money, equipped gear and position/facing. No arbitrary model/user script body or macro text is accepted by the staging API; macro suggestions are editable clipboard text only. No loadstring, input automation or protected-action bypass is added.

Staging validates the Forever folder/current addon, scopes approval to an imported character/build, records the body SHA-256 and expiry, writes an audit record and replaces the single approved file atomically. The addon loads it only on manual UI reload/login, checks identity/build/expiry, records consumption before the protected call, bounds the result and isolates API failure/restriction. Results are exported separately, remain local and do not trigger AI. The normal addon update resets pending approval. No command channel, recommendation inbox or automatic game operation is introduced.

SavedVariables cannot guarantee durable at-most-once execution across a crash before the next disk save. This limitation is acceptable only because all staged operations are fixed read-only observations; no gameplay action or macro is staged. Windows consent is not a game hardware event, and protected actions remain subject to WoW rules. The UI reports staging and exported completion separately; it never labels a write as executed.

Tests use temporary fake game folders, fake Lua APIs and fake UI handlers. No real diagnostic approval is clicked or game script executed by automated validation. Actual in-game receipt return requires a user-approved manual smoke check.
