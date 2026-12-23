# Intelligence protocol v1

The Windows host owns admission, player data, Codex RPC, tool execution, original
evidence and commits. The worker is a local policy engine. It prepares each
authorized turn and ranks already eligible alternatives. The host can keep
working locally without a worker. There is no network listener or discovery
of executables on PATH. The official build embeds one explicit binary.

## Transport

Launch a fresh process for each operation. Send one UTF-8 JSON object followed
by LF and close stdin. Read one UTF-8 object followed by LF and EOF on stdout.
Allow 16,384 request bytes, 524,288 response bytes excluding LF, depth eight
and 15 seconds per operation. The host terminates the child on cancellation or
timeout. Exit zero indicates success. A malformed request returns a nonzero
exit without a result. Never restart an interrupted operation automatically.

The first frame negotiates version and task. Echo Version, Id and Task exactly.
Use a fresh nonempty UUID for Id. Fields are case sensitive. Reject unknown or
duplicate fields, unsupported versions, correlation failures, duplicate results,
unexpected tool sets and invalid permutations. The host never forwards arbitrary
RPC or tool names from this channel.

## Preparing a turn

```json
{"Version":1,"Id":"38c7257f-7c11-4738-bee0-0d794ed9757e","Task":"chat","Paths":true,"Native":false,"Maps":true,"Sender":false,"Retail":false,"Repair":false,"Routine":false,"Steps":5,"Delta":false}
```

Paths indicates pathfinding. Native means local terrain is available for routing.
Maps indicates scoped renderer metadata. Sender selects bank transfer guidance.
Retail selects the game product. Repair is allowed for navigation only. Routine
marks a settled, previously assessed quest-only change. Steps ranges from 1 to 10.
Delta reuses a validated advice thread. Alternatives must be absent or null.

| Task | Tools in order | Purpose |
| --- | --- | --- |
| chat | lookup, strategy, session | Explicit conversation |
| setup | goals | Draft analysis |
| advice | lookup, strategy | Progression assessment or delta |
| navigation | lookup | Navigation research or its authorized repair |
| bank, bankChat | lookup | Inventory assessment or manual bank conversation |

Return Instructions containing the mandatory public GameBoundaryPolicy verbatim
for a fresh thread and an empty string on a delta. Effort is low, medium or high.
Journey is a nonempty string for advice and null otherwise. Step is a nonempty
string on deltas and null otherwise. Tools is the ordered array above. Order is
null. SectionLimit (1–768) and ScalarLimit (1–300) can only narrow the public
observation projection. No prompts, question, raw observation, coordinates,
images, account credentials or authentication links are sent to the worker.
The host supplies the compact data directly to the restricted Codex turn.
Local communication diagnostics can still contain the resulting prompt.

## Interpreting alternatives

For Task rank the host first binds the model's session review to the active
profile and removes excluded domains and the primary itinerary. Alternatives
contains two to four arrays of at most 64 anonymous objects with integer Weight
and Value in 1–10000. No domain, goal or character identifier crosses the pipe.
Set flags false and Steps to 1. Return Order as a zero-based permutation of
those rows. Instructions is empty, Effort is none, Tools is empty and Step and
Journey are null. The host rejects unknown, missing or repeated indices.
This operation has no provider access and cannot replace the primary itinerary.

## Integration

Run `./scripts/Test-IntelligenceProtocol.ps1` to build and exercise the
[standalone reference process](../scripts/IntelligenceReference/Program.cs).
It keeps the supplied ranking order. To run the same synthetic client against
an independent native worker, pass `-Executable` and `-ExpectedSha256`. These
checks do not start a provider. The reference process is for development only.

The deterministic test worker and adversarial frame tests live in
[EngineFixture.cs](../tests/AzerothAICompanion.Tests/EngineFixture.cs). The source-only
test assembly installs the fixture in its own process. Production builds never
substitute fixture output. A compatible independently built worker can be supplied
through the same pinned build inputs described in the [README](../README.md).
Sharing a protocol does not grant permission to redistribute other implementations.

