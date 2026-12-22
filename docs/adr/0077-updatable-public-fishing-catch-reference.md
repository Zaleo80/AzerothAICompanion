# ADR 0077: Independently updatable public fishing catch reference

Status: Accepted by the Product Owner, 2026-12-05.

## Decision

The Product Owner requested a database describing fish catches by map as a new externally
updatable resource. Use The Salty Bobber's public Forever catch log JSON:
[catch-tables.json](https://thesaltybobber.com/data/catch-tables.json), used by its
[Forever Where to fish page](https://thesaltybobber.com/forever/where-to-fish/).
Do not use the separately published Classic or Retail datasets.

Add Fishing catch catalogue to Updates & compatibility, with independent explicit Check/Fetch
through the bounded public downloader and atomic reference-generation store. Opening the form
is local. Preserve original JSON, SHA-256, retrieval time, publisher publication date and source
attribution in sources.zip. The publisher declares no exact client build or explicit reuse
licence: label these honestly, imply no permissive licence and bundle no scraped guide prose.
This is a local factual reference cache, not a redistributed verified game database.

Allow only the HTTPS public Forever JSON endpoint, capped at 2 MiB. Parse JSON as data, enforce
bounded zone/spot/item counts, unique identities, positive samples and coherent item/spot/zone/
catalogue totals. Never execute publisher scripts. Check receipts are distinct from source dates;
unchanged checks retain the same generation. Keep the prior valid generation on update or
decoding failure and load the previous pointer if current data is corrupt. No bundled fishing
dataset is claimed; an unfetched resource remains unavailable without blocking other guidance.

Match zone names only to unambiguous existing sourced map identities. Preserve unmatched zones
as named references. The source supplies named spots and item IDs/counts, not coordinates,
skill requirements, pool categories or sightings. Never place a fishing marker at a fabricated
lake/zone centre. Map → Fishing catch references searches fish, maps and spots, displays the
sample counts, and opens known maps locally. Counts/shares describe the sample, not catch
probabilities, availability, an optimal spot for the character or guaranteed loot. Missing rows
are not absence evidence. Keep open-water records distinct from unspecified water types.

Supply bounded relevant samples to existing authorized AI requests as a separate public
reference channel with explicit current-build verification requirements. They cannot establish
private researched map pins, observed search completion, quest progress, access or skill.
Normal research may verify applicability and useful opportunities under ADR 0076. Fishing is
considered alongside other professions, with no standing priority or dedicated advice section.
The user's attached comparison table is unverified reference material, not current facts.

Do not expand automatic startup checks, add requests on movement/resource fetch, change opt-ins,
install an addon, upload catches, send messages, obtain credentials or update executable code.
Fishing generations do not invalidate cached terrain or map artwork revisions.

## Source review

On 2026-12-05 the public JSON parsed successfully: publisher date 2026-12-03, 751 catches,
15 zones, 35 named spots and 24 item identities, including Forever's Zephras Isle. Coverage is
partial and several samples are tiny. AzerDex has transparent but narrower community fishing
coverage; sources explicitly reusing Classic data were rejected as current Forever facts.
The generic screenshot guarantees, school depletion counts and skill thresholds were not imported.
