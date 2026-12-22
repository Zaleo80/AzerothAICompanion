# ADR 0065: Local dungeon and raid floor maps with boss references

## Decision

On 2026-12-04 the Product Owner requested an improved dungeon/raid experience, with maps and
bosses on those maps as the minimum. Extend the existing native map shell with an embedded
instance atlas, dungeon/raid browsing, a floor selector and labelled boss markers.
Selection opens the existing sourced POI details. Keep ordinary outdoor maps, advice and Chat.

On 2026-12-05 the Product Owner refined browsing: remove atlas text links from outdoor map overlays;
clicking an entrance POI opens its uniquely identified map and the Selected POI tab. Shared entrances
keep the outdoor view and list every matching wing/instance under **Instances at this location**.
Only explicit selection of a listed choice opens its map. Matching uses sourced instance/physical-map
names, never a proximity guess or a random first match. Instance choices use local native text actions.
The floor selector covers that selected instance's layers only and appears when there is more than one.
Remove the boss dropdown and the information line below the controls. Keep source/build uncertainty
and missing coverage in the selected details.
Single-layer instances omit the floor name from their title, map picker, footer and details. Remove
the "Reference floor" caption; retain provenance in the underlying records and relevant details.
Dungeon and raid guide links open only on player activation; boss tactics are linked where the public
Forever guide actually supplies them. The guide manifest
retains reviewed URLs, source hashes and observation date, without copying tactics or treating a link
as provider search evidence. No new inference trigger, gameplay observation or completion is added.

Reuse the existing progression collector's supported `GetInstanceInfo` identity to select the
instance reference when following the player. Preserve a manually chosen floor, and never infer
the player's floor/wing or coordinates from an encounter, map diagram, entrance or plan. A newer
outside location invalidates retained instance metadata. Unsupported identities/builds fall back
to the existing map behavior. The player-location button can restore the observed instance view.

Instance floors use private display IDs and floor-relative positions. Their parent links have no
projection bounds, so outdoor coordinates and roads never project into dungeon rooms, and floor
markers never project onto outdoor terrain. Exclude these IDs/artwork from provider map context,
navigation image references and local terrain requests. Boss pins use a dedicated local filter
and skull icon; browsing, selecting, rendering and filtering never request inference, alter plans,
complete a boss/quest/checklist, change consent or invoke capture/game APIs from Windows.
No addon installation or update is needed.

## Reference evidence

Public Forever Dungeon Journal maps and boss positions retain their source page/image URLs and
SHA-256 hashes, observed 4 December 2026. Current build 71139's public `Map` table verifies physical
instance IDs and type. This is separate from floor artwork and does not establish a current floor
placement. Forever WoW Map's raid/Blackrock Spire diagrams explicitly retain their earlier Forever
build 1.60.1.70938 and visible current-layout uncertainty. They are dated reference diagrams, never
silently treated as current-build observations. No unrelated game version is used as current data.

Import only factual names/positions; do not copy source routes, strategies or recommendations.
Preserve unplaced boss names and report missing floor images. The first bundle has 82 floors and
312 placed boss references. Two unavailable image URLs (Shadowfang Keep floor 4, Blackmaw Hold
floor 7) are omitted. Unpublished raid maps/positions are not invented. This is an atlas, not a
complete verified encounter database or a claim that a raid has opened.

## Validation

Regression coverage verifies art checksums/dimensions, floor ownership, source/build labels,
private ID isolation, unsupported-client rejection, absent player coordinates and actual native
floor/boss/player-button interactions with temporary character data and no provider calls.
Preview screenshots cover a dungeon and a dated raid reference. Build and tests use a separate
output directory while the existing development executable is open. Published dependency smoke,
in-game smoke testing and authenticated live research are reported separately.
