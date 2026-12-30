# Offline travel advice scenarios

Run `dotnet test AzerothAICompanion.sln -c Release --filter FullyQualifiedName~TravelAdvice` after preparing the contributor build. Run `./scripts/Test-Contributor.ps1` for the whole suite.

`TravelAdviceScenarioTests.Cases` generates a repeatable set using a separate seed for each quest. The client supplies the map names and frames. All coordinates, quest identities, contacts, access observations, routes and fares are synthetic. The level caps follow the saved journey fixtures. Production reads each character's observed cap.

| Client | Faction | Levels | Base | Extra endgame | Local | Regional | Overseas |
| --- | --- | --- | ---: | ---: | ---: | ---: | ---: |
| Forever | Alliance | 1–60 | 120 | 6 | 42 | 42 | 42 |
| Forever | Horde | 1–60 | 120 | 6 | 42 | 42 | 42 |
| Retail | Alliance | 1–90 | 180 | 9 | 63 | 63 | 63 |
| Retail | Horde | 1–90 | 180 | 9 | 63 | 63 | 63 |

Each level has two base quests. One extra max-level quest per twenty base quests gives 30 bonus quests across 630 journeys. Each journey starts at a generated player position. It includes a quest offer, a transport contact, a conditional point or approximate objective area and a conditional hand-in. Half of the six patterns start on the second home map and return to it. The others end near the objective.

* Alliance starts in Elwynn Forest or Westfall and can cross to Dustwallow Marsh. Horde starts in Durotar or the Barrens and can cross to Silverpine Forest.
* The seeded service pool includes faction and neutral flights and portals, Alliance trams and Horde zeppelins. Overseas cases use portals or zeppelins. Each synthetic service has its own directed edge. A round trip includes a separate return edge.
* The solver checks the selected service, the opposite faction, missing access for flights and portals, and insufficient flight funds. The map tests check each contact, its precision, its activation conditions and hit testing. An inaccessible service must leave independent quest work intact.
* Removing the outbound connection stops each journey at the departure. Removing a required return connection stops it at the objective. Flight cases also check the shared budget one copper short of a round trip, and an unquoted outbound fare with a separately priced return. Only the known subtotal counts against the budget. The unquoted leg retains its 1–5 silver estimate.
* Every overseas journey also has a gated approach. The same coordinates and transport lead to the objective only with current positive access. A locked intro, absent or expired evidence, and a missing final road each stop the journey short. These are synthetic access tokens, independent of any playable campaign.
* Separate regression tests cover missing keys, compound actions, incompatible editions, phases and builds, duplicate history, observed markers, the selected receipt and local deferrals. A station name can differ from a flight master's name only with corroborating evidence.
* In both editions a player, a contact and an estimated quest area can share one position. The map offsets the advice icons and keeps the original area selectable. Moving away restores the first icon to its anchor.
* A dense landmark grid near the top edge of the map tests three turn-ins for one step at the player's position. Each advice icon remains individually selectable on compact and wide maps without changing the source coordinates.

The test output reports cumulative time for `MainAdvice.StepLocations` and the successful `NavigationSolver.Find` call separately per client and faction. These measurements exclude case generation, graph setup, assertions and negative controls.

These are component tests. Real terrain connectivity, quest availability, live account research and in-game interaction are outside this dataset.

## Local route checks

The terrain tests use separate, edition-specific fixtures. Run the tests in
`LocalRoutingTests`, `SharedRoutingTests`, `NavigationLoopTests`,
`NavigationSolverTests` and `HearthstoneNavigationTests` alongside the scenarios.

* The solver prefers the longest connected sequence of ordered stops. An approach can end on a known surface near the next stop. It cannot satisfy that stop, provide a transfer or lead into a later leg. The time and fare cover only the selected legs.
* When the first destination is unresolved, compare the direct walking option with the selected approach. Keep the original marker and any uncertainty at either end. A closer endpoint can justify a longer walk within the detour bound. A known start must stay known.
* If a fully connected route leaves an optional Hearthstone destination unresolved, the local route can be complete while the missing inn remains a research fact. Missing destinations and crossings still block completion. No route result establishes arrival, completes a quest or schedules research.
