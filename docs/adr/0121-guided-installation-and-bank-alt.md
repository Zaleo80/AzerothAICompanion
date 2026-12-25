# ADR 0121 — Guided installation and character bank alt

The Product Owner authorized a one-time Windows setup guide and an optional bank-alt
preference for each character. This extends ADRs 0088 and 0089.

On the first launch, detect the Forever folder, use the existing subscription sign-in,
ask before installing the bundled addon and offer to open the installed Battle.net launcher.
Only a button click opens the launcher. The player chooses Play, logs in and enters
`/acc update` or `/accupdate` in WoW. The manual launch option works without a launcher in the usual location.
No game process control, login automation, simulated input or file-write request is involved.
New addon characters default to local collection and a visible 2 FPS display. Retain explicit
stop, display and cadence choices.

The guide observes a successful import through the existing worker. It never consumes the
pending character setup, starts another collector or requests inference. It closes before
the map offers Preferences. Further characters use the per-character wizard directly.

Describe combines imported character names with local character folders from the
selected Forever installation. The picker checks for standard character file names
without reading their contents. It excludes the current character and deduplicates
names. Local folders can be stale or missing, so manual entry remains available.
Only Done stores that choice on the selected character. Regular Chat, advice and
navigation receive the declared preference through the normal character context. The
choice grants no access to the other character's records or assets. Never infer ownership,
available funds, item quantities or transfers from a name. The list of candidates stays local.
