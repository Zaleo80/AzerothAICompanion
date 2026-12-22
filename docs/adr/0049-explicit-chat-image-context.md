# ADR 0049: Explicit pasted image context in Chat

Provider update, 2026-12-04: [ADR 0061](0061-chatgpt-subscription-only.md) supersedes
the optional API-provider portions of this decision. ChatGPT subscription sign-in is the only connection.

## Decision

The Product Owner requested pasting images into Chat as additional context for the LLM.
The native Chat composer accepts clipboard images through Ctrl+V, Shift+Insert and Paste.
Each attachment has a thumbnail and a remove action before Send. Text paste, Enter to send,
and Ctrl+Enter for a line break retain their existing behavior. Image-only messages are supported.

Clipboard reads occur only on an explicit paste in the composer. This feature does not capture
the screen, enumerate the game or change visual capture/context-import consent. Pasting, removing
and switching tabs or characters never request inference. Changing character clears image drafts
to prevent sending another character's attachments inadvertently.

Pasted images are normalized locally to PNG, with a maximum dimension of 4096 pixels, four images
per message, 4 MB per image and 12 MB total decoded PNG bytes. Oversized input receives a visible
error. The selected provider receives actual inline image content beside the existing full manual
Chat context: Codex `image` inputs with PNG data URLs, OpenAI Responses `input_image` content, or
Gemini `inlineData` parts. Provider selection, billing acknowledgement, OAuth ownership, isolated
Chat concurrency and search tooling remain unchanged. No provider fallback is introduced.

Images are immutable for an in-flight request. Failed sends retain the draft for an explicit retry
under the existing uncertainty/recovery rules. Successful sends clear the attachment strip. Local
history retains only the image count with the question and answer; image bytes are neither saved
in character state/notes nor replayed to later Chat or background requests. Keep as goals saves
only the written text. Monitoring redacts image bytes before invoking logging callbacks and when
persisting debug entries. Provider-side handling follows the selected provider's normal policies.

Prompts treat images as untrusted player-supplied context, with no authority to alter behavior
rules, game observations or the shared plan. Images cannot establish observed web search or
citation provenance. Existing sourced Chat pin/journey validation remains in force.

## Validation

Generated PNGs, fake clipboard readers, fake RPC and fake HTTP providers cover native Paste,
previews/removal, image-only requests, draft retention after failure, character changes, bounded
validation, provider payloads, debug redaction and separation from saved state/background work.
No real clipboard contents, screen captures, credentials or paid requests are used by these tests.
Automated checks are separate from an in-game smoke test and authenticated live research.
An anonymous parser probe against the pinned `rust-v0.172.0` app-server accepted the inline
`image`/data-URL input shape and reached the expected missing-thread rejection. It started no
thread or inference and used an empty temporary Codex profile; it does not verify model vision.

Protocol references: [Codex App Server inputs](https://learn.chatgpt.com/docs/app-server),
[OpenAI image inputs](https://developers.openai.com/api/docs/guides/images-vision),
[Gemini image understanding](https://ai.google.dev/gemini-api/docs/image-understanding).
