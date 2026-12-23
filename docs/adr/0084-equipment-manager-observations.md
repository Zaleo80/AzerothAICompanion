# ADR 0084: Equipment Manager observations for gear advice

## Authorization and data flow

On 2026-12-06 the Product Owner requested Equipment Manager sets, the items in each set and
the equipped set for AI gear advice. They explicitly specified SavedVariables as the snapshot,
subsequent changes on the stripe, then informing the EXE and LLM.

Add the character-scoped `equipmentSets` observation section to the existing collectors. It
contains up to 32 saved sets, sorted by native ID, with name, API-reported equipped flag,
reported item/equipped/inventory/unavailable/ignored counts, and the normal 19 equipment slots
(ammunition only when the existing supported APIs confirm its relevance). Export all positive
equipped matches: ignored slots allow several sets to match simultaneously. Zero sets requires
a successful empty native list; unavailable/partial APIs never establish absence.

Each slot preserves its label, saved item ID when known, ignored/empty/item/unavailable/unknown
state and packed public inventory location when returned. The current public FrameXML decoder
may identify equipment, carried bags or bank storage. Obtain an instance link only from a
matching supported inventory read. Never inspect a closed bank for fresh item details; retain
the distinction between a reported bank location and an observed item. A missing set item can
be temporarily inaccessible, including in a closed bank; it is not proof of sale/destruction.
Cached base names/links are labelled base metadata and never replace observed instance effects.
Set membership alone is not evidence that an item is currently carried, usable or equipped.

Guard each set/slot independently and retain status, truncation and unavailable-set counts.
A restricted or missing set API cannot disable ordinary equipped-item collection. A set's
name is player data, not a local role classifier, inferred preference or gameplay strategy.

## Snapshot, stripe, EXE and provider

Save the section in the ordinary full `AzerothAICompanionExport` JSON. A player-controlled reload/logout
writes it through normal SavedVariables persistence. After that exact fixed file baseline,
cumulative schema-8 deltas carry changed set fields/slot assignments or a replacement collection
when needed. Timestamp-only recollection does not retransmit unchanged facts. Repeated pages
recover missed updates without resending the full snapshot or depending on earlier deltas.

The EXE validates and imports the section through its existing pipeline and per-character SQLite
store. Original observation/export/import/assessment timestamps remain distinct. Authorized
assessment and Chat requests receive the observations; assessment deltas retain set context in
`preparationPlanning`. Existing immutable local observation tools expose coherent set rows with
their source client, status and observation time. There is no separate AI request to notify the
model about a local import. Actual equipment changes retain the existing automatic advice
trigger; saving, renaming or deleting a set only refreshes observations. No new trigger or opt-in
is introduced. No automatic equip, set save/edit, bank opening or game input is implemented.

Gear reasoning considers role/activity suitability and useful saved alternatives, and accounts
for set membership before replacement/sale advice. It must compare exact observed instances,
current availability and applicable requirements rather than assuming a named set is optimal.
Local item presentation labels set references as assignments without asserting possession;
current equipped/carried/bank observations retain their existing precedence.

## API provenance and verification

Reviewed the public Blizzard UI source mirror at commit
`e52e9b10ac9a55e7e3a7956f407da0872bf8a922`. Its
[version.txt](https://github.com/Gethe/wow-ui-source/blob/e52e9b10ac9a55e7e3a7956f407da0872bf8a922/version.txt)
identifies Forever `1.60.1.71309`, matching the observed client family/build used for this release.
The contracts are in
[EquipmentManagerDocumentation.lua](https://github.com/Gethe/wow-ui-source/blob/e52e9b10ac9a55e7e3a7956f407da0872bf8a922/Interface/AddOns/Blizzard_APIDocumentationGenerated/EquipmentManagerDocumentation.lua),
with the read-only location decoder in
[Shared/EquipmentManager.lua](https://github.com/Gethe/wow-ui-source/blob/e52e9b10ac9a55e7e3a7956f407da0872bf8a922/Interface/AddOns/Blizzard_FrameXML/Shared/EquipmentManager.lua)
and slot/location constants in
[Constants.lua](https://github.com/Gethe/wow-ui-source/blob/e52e9b10ac9a55e7e3a7956f407da0872bf8a922/Interface/AddOns/Blizzard_FrameXMLBase/Constants.lua).
The supported inventory/container reads follow the location handling in
[Mainline/EquipmentManager.lua](https://github.com/Gethe/wow-ui-source/blob/e52e9b10ac9a55e7e3a7956f407da0872bf8a922/Interface/AddOns/Blizzard_FrameXML/Mainline/EquipmentManager.lua).
Reads still require runtime capability checks; source review and fixtures do not prove an
installed client's actual reception. Source Lua is consulted as documentation, never downloaded
and executed by the application.

Generated Lua/temporary-store/fake-provider tests cover sparse slots, multiple equipped matches,
base-ID ambiguity and exact instance links, unreadable/empty/truncated data, closed-bank isolation,
SavedVariables finalization, refresh events without new advice events, small cumulative stripe
updates, EXE persistence and character isolation, provider snapshots/Chat/assessment deltas,
and immutable local lookup provenance. In-game collection and authenticated research are separate
checks. Collector 0.6.34 is embedded in the portable application; preserve existing consent and
the executable lease during matched deployment. A player-controlled reload activates addon changes.
