# 0131 Product filenames and upgrade compatibility

Accepted by the Product Owner on 2026-12-22.

Use AzerothAICompanion for the solution, projects, executable, package, managed output
roots and new databases. Keep the executable lease,
staged release checks and one desktop lock shared with earlier releases.

An upgrade uses the existing Data directory and authentication profile. Open the
previous database in place when no current database exists, keeping SQLite journals
together. Never move or rewrite game-owned SavedVariables. Explicit collector updates
reuse an existing collector folder, manifest name and saved variable names so WoW
can load the same account data. Reject ambiguous dual installations on update.
The Product Owner subsequently chose `AzerothAICompanion_Collector` for fresh installations.
The folder, manifest and SavedVariables file share that base name. The reader also accepts
both previous export filenames. The Lua globals and desktop database name stay unchanged.

No installation, publication, game action or inference is triggered by the rename.
