# ADR 0105 — Separate public knowledge from character eligibility

The player authorizes sharing public research between characters and migrating
individually reviewed world facts from one character. This extends ADR 0104.
Existing local searches and inference triggers are unchanged. No maintenance
request, network fetch, addon change or separate service is involved.

Store one shared row under the empty owner for each public finding and exact
client. Preserve its research time, source URL and original expiry. Accept
catalogue links beyond Wowhead only on recognized public entity paths with
matching subject type and numeric ID. New facts still require the observed
search URL and matching citation. Public typed links discard private detail.
Short factual fragments may cross characters only when matched verbatim to
that URL's search snippet. Other free-form detail stays private.

Known faction, class, minimum level and profession rank requirements describe
the world fact. Unknown or incompatible character observations cannot satisfy
those requirements for automatic selection. Direct local lookup keeps these
facts discoverable with their conditions. A listed match does not prove access,
ownership or completion. Quest level does not establish a minimum level.

Local maintenance accepts explicit hashes of individually reviewed private
payloads, with any verified restrictions. It transactionally moves those rows
without changing their sources, original dates or expiry. The original digest
remains verifiable. No automatic sweep, game-specific migration list or provider
tool can reclassify personal data. Private map markers, progress, advice,
inventory, preferences and observations remain scoped to their character.
