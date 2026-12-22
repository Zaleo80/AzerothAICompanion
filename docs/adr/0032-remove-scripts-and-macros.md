# ADR 0032: Remove Scripts / Macros

[ADR 0064](0064-chat-code-blocks-and-clipboard-copy.md) subsequently permits reviewable snippets
and local clipboard copy in explicit Chat. The removed tab, schemas, staging and addon inbound
channel remain removed.

## Decision

The Product Owner requested removal of the Scripts / Macros functionality, tab and settings,
and explicitly reaffirmed that the addon only observes/exports game context: no communication,
commands, AI replies, scripts, macros, acknowledgements or gameplay input may go back into WoW.
This supersedes ADR 0011 and the diagnostic/macro portions of ADRs 0010, 0014 and 0031.

Remove the desktop tab, diagnostic operation selector, review/approval workflow, macro editor/copy
action, provider suggestion fields and parsers, and persisted script suggestions/results. Existing
saved fields are ignored when loading and omitted on the next save. A saved selection of the removed
tab falls back to Next steps; unrelated map preferences, consent, goals, history and uncertainty remain.

Remove both diagnostic Lua resources and their TOC entries, execution hook and result exports.
The addon no longer has the inbound file-staging exception: Windows cannot stage executable
diagnostics. An explicitly authorized addon installation/update backs up existing addon files and
removes the retired diagnostic files, including a pending staging temporary file and the obsolete
BridgeInbox.lua. This decision does not itself install or modify the user's game addon. The updated addon takes effect on manual reload/login.

Legacy diagnostic packet fields remain readable and validated solely for compatibility with existing
exports and complete visual delta baselines. They are not stored in character state or sent to a provider.
Current addon packets do not emit them. The unused legacy addon inbox reader, inbox writer
helper and inbox path setting are removed as well; the desktop-only offline viewer can still read
historical response files without writing to the game. Routine collector availability/error explanations,
connection diagnostics, supported context collection, visual opt-ins and batching remain unchanged.

Provider schemas no longer request diagnostic or macro suggestions. The existing EULA, cheating,
exploitation and player-controlled action restrictions remain in force. No new transport, game input,
provider or deployment mechanism is introduced.

## Validation

Regression coverage checks both provider schemas, legacy state loading without losing manual
conversation/goals/uncertainty, removal and backup of old addon files on an explicit update, and the
map shell's tabs and fallback selection. Release build and tests use fake providers and temporary data.
In-game smoke testing and authenticated live research are separate checks.
