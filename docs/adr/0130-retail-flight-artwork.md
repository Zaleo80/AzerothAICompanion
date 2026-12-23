# 0130. Retail flight maps

The Product Owner requested the actual Retail map background and the complete
network, including destinations outside Azeroth. This extends ADR 0128 for the
local flight window. World browsing, instance floors and Forever keep their own
artwork paths.

## Artwork

Use the unphased Retail world map for each continent. Match the Retail build,
UI map ID and UI map art ID before loading the bundled JPEG. Keep a separate
manifest per map with image and input hashes, source addresses and original
retrieval times. A matching validated local area image takes precedence. If the
frame cannot be verified, label the missing background. Never substitute a
Forever map or stretch the zone images into a continent.

The development command `scripts/Prepare-RetailFlightMaps.ps1 -Collect` prepares
missing public inputs in the release source archive. Without that switch the
script works offline. Use `-MapId` to prepare a subset. The command reads the
Retail reference archive and the corresponding Wago Tools UiMapArt,
UiMapArtStyleLayer and UiMapArtTile tables. Check the full grid of base-layer
tiles and crop only the padding outside the published layer dimensions. For
standalone outdoor zones use the unique full-frame area from UiMapAssignment
or a unique matching top-level AreaTable record for the same game map.
The Wowhead JPEG publisher build is unknown. The source table build describes
the placement only. Review rights before external redistribution.

## Flight display

Use TaxiNodes coordinates with the same game map's UiMapAssignment bounds,
including partial assignments. Resolve overlapping continents through a
containing source zone's ancestry before comparing frame sizes. A Mapzeroth
position can supply a missing outdoor reference
through its original frame. Keep separate island maps when the parent overview
has no common geographic frame. Never project a private floor onto outdoor art.

The default view includes public map entries from either faction, known public
endpoints, observed points and direct destinations. Other named taxi records
remain in a separate list. Only show lines between verified endpoints of the
selected departure's directed links on the same map. A public entry, marker or
line cannot establish availability, learned access, fare, arrival or completion.
Use character evidence for learning status. Filtering, zoom, panning and region
selection are local display changes with no inference or game interaction.
