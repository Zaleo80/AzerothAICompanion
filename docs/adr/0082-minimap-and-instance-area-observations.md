# ADR 0082: Minimap floor identity and observed instance area names

## Decision

On 2026-12-06 the Product Owner selected `C_Minimap.GetUiMapID()` and
`GetSubZoneText()` as additional instance-location context. The Product Owner
clarified that combat-log tracking is outside this change and that withheld
player coordinates must not be reconstructed.

Read `C_Minimap.GetUiMapID()` as an optional public collector field. Validate
serialization before inspecting it, reject unavailable/restricted/invalid values,
and preserve ordinary map ID, coordinates and facing in their original frame.
Export the minimap identity in SavedVariables and the existing coordinate-free
visual zone context, including its semantic change key and baseline reconstruction.
Keep its original observation timestamp separate from coordinate evidence.

Following may select a unique sourced atlas floor matching a current minimap map
identity. Newer map/instance observations supersede older minimap metadata.
Manual browsing and Show player map retain their existing behavior. A minimap ID
does not create coordinates and cannot move an old point onto another floor.
The existing supported-coordinate renderer remains unchanged in that respect.

Reuse the already collected subzone name for a plain player-area label in the
map footer. Associate it with the observed instance using its supported identity
or the same location observation's sourced floor ID. Preserve the source timestamp
in connection details. A newer empty or unrelated area does not revive an older
label. A room name never selects a floor, creates a marker/position, or establishes
arrival, quest progress, boss presence or completion.

This adds no combat-log reader, game command, restricted-value workaround,
automatic AI request, reference download, screen capture or consent change.
The existing capture/context-import opt-ins and SavedVariables baseline rules
remain in force. Installing this requested collector update is package maintenance;
the player reloads the UI manually when ready.

## Evidence and validation

The API references describe a nullable minimap UiMap ID and a subzone name which
may be empty. Actual instance coverage in the observed client remains an in-game
smoke check, separate from generated-data tests:

- [C_Minimap.GetUiMapID](https://warcraft.wiki.gg/wiki/API:C_Minimap.GetUiMapID)
- [GetSubZoneText](https://warcraft.wiki.gg/wiki/API:GetSubZoneText)
- [C_Map.GetPlayerMapPosition](https://warcraft.wiki.gg/wiki/API:C_Map.GetPlayerMapPosition)

Regression coverage uses fake APIs, synthetic packets and temporary character
state to verify invalid/restricted values, Lua-to-Windows transport, original
coordinate frames/timestamps, floor following, manual browsing, area labels and
unchanged completion/history boundaries. No real capture or AI requests are used.
