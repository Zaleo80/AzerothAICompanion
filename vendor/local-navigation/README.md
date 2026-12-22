# Local navigation reference

Derived from [Shortest Path Forever](https://github.com/cjber/shortest-path-forever),
by Cillian Berragan and contributors, pinned at
`06c540a994c72d355e9caf27f7054fb67c7e37fa` (2026-12-02), GPL-3.0-or-later.
The complete license and upstream third-party notices accompany these files.
`manifest.json` records source/output hashes, exact client and covered maps.

Local modifications: decode collision/floor/entrance data into bounded little-endian
tiles in `world-navigation.zip`; omit old-build road preferences and cliff/drop links;
project with the separately sourced exact-build UiMapAssignment table; import taxi
endpoints/connections with unknown fares and estimated duration. Do not import Classic
flight timings or older spawn/transport schedule facts. Runtime interpretation and
search are implemented in `LocalTerrain.cs` and `LocalNavigationPlanner.cs`.

The travel converter also imports current-build boat/zeppelin stop order and dry
boarding surfaces from `Data/Routes.lua`, and uses `Data/ZoneCells.lua` for region
membership. It excludes upstream Classic-derived timetables, instead marking its
cruise/boarding weights as estimates. Fixed transport landmarks retain source URLs,
destinations and factions. Public paired portal landings are revalidated against their
opposite current entrance and native terrain, retaining older coordinate provenance
and positional uncertainty. Unpaired/restricted landings are excluded. See ADR 0066.

Run `pwsh -File scripts/Prepare-BundledAssets.ps1` before Release build/test. Prepared
assets need no Python or game installation. To reconstruct them, remove this directory's
generated manifest and run preparation with Python 3 available. Preparation downloads
only the pinned public upstream archive, verifies its hash and runs the two converter
scripts. Use the existing public build 71139 CSV in `vendor/maps`; never extract game data
as part of a build. Converter-only `resource` stubbing supports Windows; no bake is run.

The portable source archive includes the pinned upstream ZIP under `upstream/`. Its
contents, original Lua navigation packs and reconstruction tooling form the upstream
corresponding source. See ADR 0053 for applicability, evidence and completion limits.
