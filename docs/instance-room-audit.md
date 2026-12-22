# Instance room label audit

The bundled Forever atlas (source build 1.60.1.70938, generation 384dd9af46fb4133b0e9fc253ac30785) contains 85 diagrams. The reviewed room list supplies 166 label occurrences on 56 diagrams. These are artwork labels, not observed client strings or measured player coverage. See [ADR 0125](adr/0125-instance-room-highlights.md) for the display rules.

## Method

Join instance-rooms.json to the InstanceAtlas manifest in vendor/public-references/bundle.zip by artwork SHA-256 and verify the physical map ID. Group room labels by that ID and the normalized name used in InstanceMapCatalog.RoomKey. Compare against both floor titles and all supplemental room labels, counting distinct diagrams before ranking. A title can win the existing floor selection even when the name is ambiguous. The 151 keys below have 138 single-diagram matches and 13 conflicts. A single diagram does not establish a unique footprint.

## Display recommendation

Use the observed floor when available. Scope the room lookup to that floor and the confirmed instance. Without an observed floor require a unique diagram across the instance. Highlight only a reviewed room outline tied to the active artwork hash. Keep the name alone for missing geometry or unresolved ties. Clear the highlight when observations expire, conflict, become empty or change character. Retain the original time. Never use a room as a player coordinate, route origin or proof of progress.

The archived atlas floor records contain no room boundaries. The bundled UiMapAssignment CSV (1.60.1.71139) has no MapID matches for the reviewed physical instances. A map label can lie outside its room, as seen on the Uldaman fallback drawing. Do not center an estimated player marker on the lettering.

## In-game validation still needed

On the supported client, compare the existing Player area display with the actual room at entry, transitions in both directions, corridors, stairs and exit. Check Uldaman (Temple Hall), Gnomeregan (Engineering Labs) and Naxxramas (The Outer Ring). Record build, locale, original time, available map IDs and unmodified subzone. Count missing, stale, ambiguous and incorrect matches separately. Test manual browsing and returning to follow mode. No live observations were used here.

## Candidate diagrams

| Physical map | Room label | Diagrams matching room or title |
|---|---|---|
| 109 | Chamber of the Dreamer | sunken-temple / The Temple of Atal'Hakkar |
| 109 | Lair of the Chosen | sunken-temple / The Temple of Atal'Hakkar |
| 109 | The Pit of Sacrifice | sunken-temple / The Temple of Atal'Hakkar |
| 109 | Sanctum of the Fallen God | sunken-temple / The Temple of Atal'Hakkar |
| 129 | The Bone Pile | razorfen-downs / Razorfen Downs |
| 129 | The Caller's Chamber | razorfen-downs / Razorfen Downs |
| 129 | The Murder Pens | razorfen-downs / Razorfen Downs |
| 129 | Spiral of Thorns | razorfen-downs / Razorfen Downs |
| 189 | Athenaeum | scarlet-monastery / Library |
| 189 | Chamber of Atonement | scarlet-monastery / Graveyard |
| 189 | Chapel Gardens | scarlet-monastery / Cathedral |
| 189 | Crusader's Armory | scarlet-monastery / Armory |
| 189 | Crusader's Chapel | scarlet-monastery / Cathedral |
| 189 | Footman's Armory | scarlet-monastery / Armory |
| 189 | Forlorn Cloister | scarlet-monastery / Graveyard |
| 189 | Gallery of Treasures | scarlet-monastery / Library |
| 189 | Hall of Champions | scarlet-monastery / Armory |
| 189 | Honor's Tomb | scarlet-monastery / Graveyard |
| 189 | Huntsman's Cloister | scarlet-monastery / Library |
| 189 | Training Grounds | scarlet-monastery / Armory |
| 229 | Chamber of Battle | blackrock-spire / Chamber of Battle |
| 229 | Halycon's Lair | blackrock-spire / Halycon's Lair |
| 229 | Hordemar City | **Ambiguous** blackrock-spire / Tazz'Alor, blackrock-spire / Skitterweb Tunnels, blackrock-spire / Hordemar City, blackrock-spire / Hall of Blackhand |
| 229 | Mok'Doom | blackrock-spire / Hordemar City |
| 229 | Skitterweb Tunnels | **Ambiguous** blackrock-spire / Tazz'Alor, blackrock-spire / Skitterweb Tunnels, blackrock-spire / Hall of Blackhand |
| 229 | The Storehouse | blackrock-spire / Halycon's Lair |
| 229 | Tazz'Alor | blackrock-spire / Tazz'Alor |
| 230 | Chamber of Enchantment | blackrock-depths / Shadowforge City |
| 230 | Dark Iron Highway | blackrock-depths / Detention Block |
| 230 | The Domicile | blackrock-depths / Shadowforge City |
| 230 | East Garrison | blackrock-depths / Shadowforge City |
| 230 | The Grim Guzzler | blackrock-depths / Shadowforge City |
| 230 | Hall of Crafting | blackrock-depths / Detention Block |
| 230 | The Imperial Seat | blackrock-depths / Shadowforge City |
| 230 | The Lyceum | blackrock-depths / Shadowforge City |
| 230 | Mold Foundry | blackrock-depths / Shadowforge City |
| 230 | Molten Core | blackrock-depths / Shadowforge City |
| 230 | Ring of the Law | blackrock-depths / Shadowforge City |
| 230 | Shadowforge City | **Ambiguous** blackrock-depths / Detention Block, blackrock-depths / Shadowforge City |
| 230 | Shrine of Thaurissan | blackrock-depths / Shadowforge City |
| 230 | Summoners' Tomb | blackrock-depths / Shadowforge City |
| 230 | West Garrison | blackrock-depths / Shadowforge City |
| 289 | Barov Family Vault | scholomance / Headmaster's Study |
| 289 | Chamber of Summoning | scholomance / Chamber of Summoning |
| 289 | The Coven | scholomance / The Upper Study |
| 289 | The Great Ossuary | **Ambiguous** scholomance / Chamber of Summoning, scholomance / The Upper Study |
| 289 | Hall of Secrets | scholomance / The Upper Study |
| 289 | Hall of the Damned | scholomance / The Upper Study |
| 289 | The Headmaster's Study | **Ambiguous** scholomance / The Upper Study, scholomance / Headmaster's Study |
| 289 | The Laboratory | scholomance / Headmaster's Study |
| 289 | The Reliquary | scholomance / The Reliquary |
| 289 | The Shadow Vault | scholomance / Headmaster's Study |
| 289 | Vault of the Ravenian | scholomance / Headmaster's Study |
| 289 | The Viewing Room | scholomance / Chamber of Summoning |
| 2959 | Cantrips & Crows | city-of-dalaran / The Underbelly |
| 2959 | The Eventide | city-of-dalaran / Dalaran |
| 2959 | Krasus' Landing | city-of-dalaran / Dalaran |
| 2959 | Runeweaver Square | city-of-dalaran / Dalaran |
| 2959 | The Violet Citadel | city-of-dalaran / Dalaran |
| 2959 | The Violet Hold | city-of-dalaran / Dalaran |
| 2970 | Abyssal Dais | drowned-city / The Drowned City |
| 2970 | Altar of the Serpent | drowned-city / The Drowned City |
| 2970 | Deep Archives | drowned-city / The Drowned City |
| 2970 | Eternal Amphitheater | drowned-city / The Drowned City |
| 2970 | Sunken Hollow | drowned-city / The Drowned City |
| 2974 | Blackmaw Stillwater | blackmaw-hold / Blackmaw Grove |
| 2974 | Bonesnout's Thicket | blackmaw-hold / Blackmaw Grove |
| 2974 | Festering Grotto | **Ambiguous** blackmaw-hold / Blackmaw Grove, blackmaw-hold / Festering Grotto |
| 2998 | Lost Dig Site | excavation-site-wetlands / Excavation Site: Wetlands |
| 2998 | Lost Marsh | excavation-site-wetlands / Excavation Site: Wetlands |
| 2998 | Site of the Guardian | excavation-site-wetlands / Excavation Site: Wetlands |
| 2998 | Stalker's Thicket | excavation-site-wetlands / Excavation Site: Wetlands |
| 2999 | King's Alley | ruins-of-lordaeron / Ruins of Lordaeron |
| 2999 | Lordaeron Graveyard | ruins-of-lordaeron / Ruins of Lordaeron |
| 2999 | Lordamere Overlook | ruins-of-lordaeron / Ruins of Lordaeron |
| 2999 | Market Street | ruins-of-lordaeron / Ruins of Lordaeron |
| 3001 | Loris' Tar Pits | shapers-terrace / The Shaper's Terrace |
| 3001 | The Path of the Shaper | shapers-terrace / The Shaper's Terrace |
| 3001 | Pillar of Assimilation | shapers-terrace / The Shaper's Terrace |
| 3001 | Prismatic Talus | shapers-terrace / The Shaper's Terrace |
| 3001 | Regrowth Vestibule | shapers-terrace / The Shaper's Terrace |
| 3001 | Tribunal of Ages | shapers-terrace / The Shaper's Terrace |
| 3065 | Anvilmar's Rest | hall-of-thanes / The Hall of Thanes |
| 3065 | Dark Iron Ingress | hall-of-thanes / The Hall of Thanes |
| 3065 | Reliquary of Kings | hall-of-thanes / The Hall of Thanes |
| 309 | The Cache of Madness | zulgurub / Zul'Gurub |
| 309 | The Coil | zulgurub / Zul'Gurub |
| 309 | The Devil's Terrace | zulgurub / Zul'Gurub |
| 309 | Mandokir's Domain | zulgurub / Zul'Gurub |
| 309 | Temple of Bethekk | zulgurub / Zul'Gurub |
| 329 | The Crimson Throne | stratholme / Crusader's Square |
| 329 | Elders' Square | stratholme / The Gauntlet |
| 329 | Festival Lane | stratholme / Crusader's Square |
| 329 | The Hoard | stratholme / Crusader's Square |
| 329 | King's Square | stratholme / Crusader's Square |
| 329 | Market Row | stratholme / Crusader's Square |
| 329 | Slaughter Square | stratholme / The Gauntlet |
| 349 | Earth Song Falls | maraudon / Zaetar's Grave |
| 349 | Foulspore Cavern | maraudon / Caverns of Maraudon |
| 349 | The Noxious Hollow | maraudon / Caverns of Maraudon |
| 349 | Poison Falls | maraudon / Caverns of Maraudon |
| 349 | Vyletongue Seat | maraudon / Caverns of Maraudon |
| 349 | The Wicked Grotto | maraudon / Caverns of Maraudon |
| 36 | Goblin Foundry | **Ambiguous** deadmines / The Deadmines, deadmines / Ironclad Cove |
| 36 | Mast Room | deadmines / The Deadmines |
| 409 | Magmadar Cavern | molten-core / Molten Core |
| 409 | Ragnaros' Lair | molten-core / Molten Core |
| 429 | The Athenaeum | dire-maul-west / Prison of Immol'Thar |
| 429 | The Conservatory | dire-maul-east / The Shrine of Eldretharr |
| 429 | Court of the Highborne | **Ambiguous** dire-maul-west / Capital Gardens, dire-maul-west / Court of the Highborne |
| 429 | Gordok's Seat | dire-maul-north / Gordok Commons |
| 429 | Halls of Destruction | dire-maul-north / Gordok Commons |
| 429 | The Hidden Reach | dire-maul-east / Warpwood Quarter |
| 429 | Prison of Immol'Thar | dire-maul-west / Prison of Immol'Thar |
| 469 | Dragonmaw Garrison | blackwing-lair / Dragonmaw Garrison |
| 469 | Hall of Strife | blackwing-lair / Halls of Strife |
| 469 | Nefarian's Lair | blackwing-lair / Nefarian's Lair |
| 469 | Shadow Wing Lair | blackwing-lair / Dragonmaw Garrison |
| 48 | Aku'mai's Lair | blackfathom-deeps / Moonshrine Sanctum |
| 48 | The Drowned Sacellum | blackfathom-deeps / The Pool of Ask'Ar |
| 48 | Moonshrine Ruins | blackfathom-deeps / Moonshrine Sanctum |
| 48 | Moonshrine Sanctum | blackfathom-deeps / Moonshrine Sanctum |
| 48 | The Pool of Ask'Ar | blackfathom-deeps / The Pool of Ask'Ar |
| 509 | The Comb | ruins-of-ahnqiraj / Ruins of Ahn'Qiraj |
| 509 | Generals' Terrace | ruins-of-ahnqiraj / Ruins of Ahn'Qiraj |
| 509 | The Hatchery | ruins-of-ahnqiraj / Ruins of Ahn'Qiraj |
| 509 | The Reservoir | ruins-of-ahnqiraj / Ruins of Ahn'Qiraj |
| 509 | Scarab Terrace | ruins-of-ahnqiraj / Ruins of Ahn'Qiraj |
| 509 | Watchers' Terrace | ruins-of-ahnqiraj / Ruins of Ahn'Qiraj |
| 533 | The Halls of Reanimation | naxxramas / The Construct Quarter |
| 533 | The Horsemen's Assembly | naxxramas / The Military Quarter |
| 533 | Kel'Thuzad's Chamber | naxxramas / The Upper Necropolis |
| 533 | Maexxna's Nest | naxxramas / The Arachnid Quarter |
| 533 | The Necrotic Vault | naxxramas / The Plague Quarter |
| 533 | The Outer Ring | **Ambiguous** naxxramas / The Construct Quarter, naxxramas / The Arachnid Quarter, naxxramas / The Military Quarter, naxxramas / The Plague Quarter |
| 533 | Sapphiron's Lair | naxxramas / The Upper Necropolis |
| 70 | Dig Three | uldaman / Hall of the Keepers |
| 70 | Dig Two | uldaman / Hall of the Keepers |
| 70 | Echomok Cavern | uldaman / Hall of the Keepers |
| 70 | Hall of the Crafters | uldaman / Hall of the Keepers |
| 70 | Hall of the Keepers | uldaman / Hall of the Keepers |
| 70 | Khaz'Goroth's Seat | uldaman / Khaz'Goroth's Seat |
| 70 | Map Chamber | uldaman / Hall of the Keepers |
| 70 | The Stone Vault | uldaman / Hall of the Keepers |
| 70 | Temple Hall | uldaman / Hall of the Keepers |
| 90 | The Clean Zone | gnomeregan / The Hall of Gears |
| 90 | The Dormitory | **Ambiguous** gnomeregan / The Hall of Gears, gnomeregan / The Dormitory |
| 90 | Engineering Labs | **Ambiguous** gnomeregan / Launch Bay, gnomeregan / Tinkers' Court |
| 90 | The Hall of Gears | **Ambiguous** gnomeregan / The Hall of Gears, gnomeregan / The Dormitory |
| 90 | Launch Bay | **Ambiguous** gnomeregan / The Dormitory, gnomeregan / Launch Bay |
| 90 | Tinkers' Court | gnomeregan / Tinkers' Court |
