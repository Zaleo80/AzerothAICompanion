# ADR 0089: Always-enabled companion inputs and simpler map

On 2026-12-07 the Product Owner explicitly requested that Automatic advice, Visual prototype capture
and Visual context import always be enabled and removed as settings options. Production settings
loading/saving normalizes these three legacy Windows flags to true, including fresh installations.
Remove their switches and obsolete opt-in guidance. This supersedes earlier default-off and separate
Windows opt-in preservation rules for these three flags only. Internal receiver guards remain testable
with fake settings/captures. No production UI or configuration opt-out for these flags is supported.

Keep per-character LLM disable, On demand behaviour, supported event triggers, budgets, immutable
request/evidence boundaries, transient local pixels and the addon's separate visual display control.
Imports, coordinates and map interaction alone never request AI; no pixels are retained or sent to AI.
No game input, inbound addon channel, capture bypass or automatic addon installation is authorized.

Remove the coordinate grid painter and menu item. Ignore legacy grid preferences while preserving
other per-character map filters, views and saved data. Keep the legacy SQLite field readable.
