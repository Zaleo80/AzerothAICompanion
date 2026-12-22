# ADR 0064: Explicit Chat snippets and local clipboard copy

## Decision

On 2026-12-04 the Product Owner asked why Chat refused an equipment script and requested code
blocks with a copy control. Explicit Chat may provide permitted scripts or macros as reviewable
text. Each fenced code block has a native **Copy code** action that writes only its contents to
the Windows clipboard when the player activates it with the mouse or Enter/Space on the selected
action. A brief tooltip reports success or a busy clipboard; the player can retry.

This narrowly supersedes ADR 0032's blanket script-generation refusal and removed macro-copy
presentation. The separate Scripts / Macros tab, diagnostic staging, settings, structured suggestion
fields and addon execution channel stay removed. Windows never sends the text into WoW or runs it.
The player chooses whether to paste and manually use a snippet. No game input, file staging,
automation or acknowledgement is introduced. Existing restrictions on EULA violations, cheating,
botting, exploits and bypassing protected actions remain. Version-dependent commands/API calls
require exact-client research through the existing observed-search/citation path.

The permission is part of explicit Chat instructions; routine assessments/navigation do not solicit
snippets. Existing reply text/history carries Markdown, without a new schema or persistence field.
An earlier refusal in conversation history is not a continuing instruction to refuse permitted code.
There is no new inference trigger, provider capability, consent toggle or addon update.

Native code rendering preserves literal content independently of prose cleanup: URLs, game-link
syntax, numeric item references, brackets, indentation, line endings and emoji remain unchanged
in the clipboard payload. Fenced backtick and tilde blocks, including longer closing fences and
unfinished blocks, share one parser with the reference/name formatters. Code is monospaced without
emoji pictures or Markdown emphasis. Every action belongs to its own block, coexists with local
Draw on map links, and is recreated/cleared when the conversation is rendered or characters change.
Copying never includes the language label, fences, surrounding reply or another block.

## Validation

Fake subscription RPC checks the actual Chat instructions, literal reply parsing, retained EULA
restrictions and absence of an execution request or plan output. Native STA tests exercise mouse
and keyboard actions with a fake clipboard writer, multiple blocks, resize/zoom, route links,
busy-clipboard retry, cleared replies and restored per-character Chat. Literal preservation is
checked through the full Chat/reference rendering path, including CRLF and incomplete fences.
Tests do not access the real clipboard, credentials, game input or paid inference.

Release build and the complete test suite use a separate artifacts directory while the existing
Release executable is running. In-game smoke testing and authenticated live research remain
separate checks; automated tests do not establish which game commands a particular build permits.
