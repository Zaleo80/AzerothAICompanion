# 0140. Check research evidence before accepting Chat and advice

This extends ADRs 0092, 0129 and 0134. The provider schema for Chat and
assessments, including bank profiles and incremental advice, requires
`researchCheck`. The worker protocol and saved data formats stay unchanged.

The worker distinguishes current observations, historical events and public
game facts. It requires verification of unsupported gameplay claims, including
player corrections. Verified general rules cannot establish individual history.

Windows matches Live citations against completed search results in the same
turn. Additional cached citations must match current facts offered or retrieved
for this client. Cached requires at least one such citation. Local has no
external citations. Inconclusive requires a completed search and may only cite
validated cached facts. Explicit map searches require a completed search.
Navigation retains its separate evidence contract.

Reject inconsistent declarations before accepting guidance. Preserve prior
guidance and pending events without an automatic retry. A matching URL proves
that the result was returned. Relevance, coverage and the classification of
free text still require model judgment. There is no additional inference pass.

## Activity and source checks within one turn

Where local lookup and research checks are enabled, expose a bounded
read-only check_search_sources function. It reports exact membership in
completed web result URLs from this request only. It cannot issue HTTP,
access another turn or create evidence. Count calls and response bytes
against the existing session limits. A negative answer may reflect a
pending result. No automatic retries or new inference triggers.

Require sourceNumbers on each selected and supporting activity in the
assessment schema. Positions are one-based in the original citation list.
Validate explicit bindings before expansion and report activity coverage
in Debug. Empty arrays are for direct observations or explicit intent.
Older responses still undergo the full research check. The model must
defer unsupported work together with its dependents before committing
the itinerary. Never slice a coupled plan after generation. Retain the
existing joint source, edition, goal, domain, route and budget checks.

Only standalone live map searches can project independent rows. Keep
only pins whose exact cited URL was observed in this turn, require a
verified live source even when no pins survive, then apply the existing citation,
edition, coordinate and marker validation. No such projection for Chat,
advice or navigation. Navigation keeps its own research contract.
