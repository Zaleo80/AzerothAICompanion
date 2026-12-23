# AzerothAICompanion

*Your journey. Your goals. Your AI companion.*

**[Website](https://azerothaicompanion.com/)** · [Report a bug](https://github.com/Zaleo80/AzerothAICompanion/issues/new?template=bug.yml) · [Share feedback](https://github.com/Zaleo80/AzerothAICompanion/issues/new?template=feedback.yml) · [Follow progress](https://github.com/users/Zaleo80/projects/2)

GitHub issues are public. Keep personal details, game files, logs and chat history private.

A portable Windows companion for the player's journey in WoW:Forever and World of Warcraft Retail, designed for a
second screen beside the game. It combines character observations, human-described goals
and playstyle, and researched evidence into concise next steps with matching map guidance.
The [product brief](docs/project-brief.md) defines the product goal; the
[ADRs](docs/adr) record accepted decisions and supersessions.

The companion add-on is **AzerothAICompanion — Collector**. The executable
(`AIAssistant.exe`), add-on folder (`AIAssistant`), SavedVariables and local data identities
remain unchanged so existing installations keep their settings and character history.

The [GPL companion](LICENSE) builds independently. The official package also
contains a proprietary Native AOT worker, `Intelligence.exe`. AI features
require that worker or a compatible implementation. A source-only build keeps
local features and never substitutes test advice. See the [process contract](docs/intelligence-protocol.md).

## Current application

Version 0.9.2 follows the visible Retail or Forever installation automatically.
It uses the same collector as 0.9.1.

Version 0.9.1 includes collector 0.6.47 and supports Retail and Forever characters
in one installation. See [Using Retail and Forever together](#using-retail-and-forever-together).

Version 0.9.0 connects the first unfinished checklist step to a practical tip,
observed quest counters and a short look ahead when useful. Select **Plan my
first steps** after setting up a character. The regular **ChatGPT → Update
advice** action remains available. Check a step yourself or let supported quest
observations confirm it. The focus advances locally. Use **Why this plan** for
the reasons behind the journey. See [ADR 0101](docs/adr/0101-action-tips-and-local-presentation.md).

New advice for the selected character plays a ding and lights up the panel border
in green for one second. Select the speaker beside **Update advice** to mute or
restore the sound for that character. A slash marks the muted state. The green
border still appears while muted.

Collector 0.6.39 adds Alive or Dead to the visual location strip. While dead or
a ghost, a gold-edged coffin marks the body when WoW supplies its position.
The arrow follows the player. The coffin clears on resurrection, missing coordinates
or visual packet expiry. With pathfinding enabled, a temporary local walking route leads to the coffin.
If the signal drops, guidance waits for a fresh observation. Resurrection resumes
the Next steps route from the new position. No AI request or checklist update
is triggered by the detour.

Collector 0.6.46 keeps recent characters' saved context separate when switching.
New characters start with local export enabled and a visible strip at 2 FPS. Save
once by reloading or logging out. A character without a retained snapshot needs
a new save. Keep the top-left display strip visible. A recognized character
or a newly imported login selects that character's map, chat and preferences.
Manual selection lasts until the next detected switch or login. Saved logout
files alone cannot identify who is currently playing.
See [character continuity](docs/adr/0100-character-switch-continuity.md).

Version 0.8.6 explicitly reviews useful flight-point pickups along the planned journey. A compact
candidate index covers the current and accepted journey areas, excluding known and ineligible nodes.
It uses the same immutable public facts as the request's local lookups. Compact
discovery summaries distinguish confirmed learned, confirmed unlearned and unknown access, while
local lookups retain original proof. Useful pickups can share an existing step without discarding
the journey's later stages or claiming that arrival proves learning.

Version 0.8.4 retains verified onward walking paths near an uncertain starting floor, with the
unmapped approach labelled separately. It never guesses a floor or draws a connector through walls.
Assessments explicitly review researched conditional later stages within the character's step limit;
they use higher reasoning effort without adding requests or a minimum checklist length.

Version 0.8.2 reconciles onboarding goals by intended outcome. Differently worded versions of the
same intention become one goal, with combined importance and original wording retained. Distinct
ambitions stay separate; complementary ideas must add a distinct outcome. The fix uses the existing
private analysis request and saves only on Done. See [ADR 0090](docs/adr/0090-semantic-goal-reconciliation.md).

The simplified Phase 1 strategic loop remains unchanged. **Character → Preferences** follows
**Describe → Analyse → Your goals → Balance → Your companion → Done**. Write one description;
the companion identifies goals and adds complementary ideas automatically, with a spinner. Remove
unwanted goals or add your own, then adjust relative focus with compact red-knob sliders. Numeric values stay hidden; every
retained goal stays positive and the strongest can be at most twice the weakest. New setups start with Proactive
behaviour and Automatic adaptation. The detailed example is editable inspiration, never a default.
The draft saves only on Done; reopening preserves current, possibly adapted, weights and choices.

**Character → Advanced settings → Gameplay profile** provides locks, exclusions, history, session
focus, development wishes, milestones, resource reservations and recommendation feedback. Objectives,
Player memory and Character limits are in the same advanced dialog. One accepted itinerary drives
every advice panel and the map. Accepted reserves protect carried gold and items; forecasts never
establish unlocks. Small automatic changes require sustained contextual evidence; new availability
and prerequisites alone do not establish changed preferences. See the
[Phase 1 ledger](docs/phase-1-release.md), [ADR 0088](docs/adr/0088-simplified-character-preferences.md)
and [ADR 0089](docs/adr/0089-always-enabled-companion-inputs.md).

By default, advice sits above Chat on the left and the map fills the right side.
Drag a panel's six-dot handle to an edge to dock it or onto another panel to swap them.
The gold outline previews the drop. **View → Dock panel** offers the same edge choices
and can arrange all three panels in a row or column. Drag a divider or focus it and use
the arrow keys to resize. Double-click a divider or press Home to reset its proportion.
Each character remembers the arrangement. **View → Reset layout** restores the default
panels and sizes for the selected character without changing map filters or chat history.

The artwork fills the map panel at its original proportions. Drag to explore cropped
areas and use the mouse wheel to zoom. With **Follow player map** enabled, the map
pans just enough to keep the moving player visible and stops at the artwork edges.
**View → Map → Reset zoom** restores the minimum zoom for the current panel size.

Click a map marker to open its parchment details. You can keep browsing the map
while the dialog is open. Click another marker to update it. Choose **Goodbye**,
click the gold X or press Escape to dismiss the dialog. **View → Map** and
**View → POI layers** contain the map controls.

Click an underlined place or NPC in advice or Chat to browse its map when the
companion has a matching location. A known marker opens its details. Browsing
turns off **Follow player map**. Use **Show player map** to return. For names
with a cited source, Ctrl+click opens that source directly. A source also
opens on a normal click when no matching map location is available.

Use **Draw on map** in a reply to show a Chat journey and the map refresh button to return
to the progression route. The briefing coordinates quests, professions, gear, preparation and travel as
one plan. Each character can choose a limit of 1–10 suggested steps. The default is 5.

In character Chat, say **“Add that to my next steps”** to put a specific action
on the checklist. When you ask whether something is feasible, Chat can offer to
add it. Reply **“Yes”** to accept that offer. A question or a request for a map
marker alone leaves the checklist unchanged. Look for **Added to Next steps**
and the step number in the reply. Chat considers prerequisites, timing, budget
and travel when placing the action. You can also specify where it belongs.
Up to 10 requested steps can sit among the suggestions. They survive advice updates and
restarts. The route uses verified destinations. An unresolved stop stays on the
list while its location is missing. Check a step when done or select **Cancel**
beside it to remove it. You can also report completion or cancellation in Chat.

Checklists keep manual confirmations separate from supported quest-phase observations.
Each assessment weighs available bag space against expected loot, gathering and rewards before
the next service stop. Next steps can combine selling junk and repairing with a planned visit,
or name items to bank or auction. Gear can explain what to keep and why. Destruction advice
requires evidence that an item is obsolete, unsellable and has no remaining use or value.
Even with free slots, Gear can suggest banking a recipe or book until you reach the required
skill and tell you when to retrieve it. Keep active tools, travel items and useful consumables
handy. If small bags limit questing, Gear can suggest a larger bag, show the net slot gain
and point out a verified quest reward worth pursuing. It weighs buying, crafting and waiting
against your level, gold, upcoming expenses, learned recipes and other uses for the materials.
You can bank a memento if space allows. Quest completion alone never establishes that an
item is safe to destroy. All item actions remain manual.
Character → **Advanced settings → Objectives** manages persistent goals, priorities, prerequisites and success criteria.
Existing stated goals become reviewable proposals. Accepted objectives connect to the shared
briefing/map itinerary; pausing or completing one never invents game progress or sends an AI request.
See [ADR 0086](docs/adr/0086-persistent-player-objectives.md) for objective lifecycle and evidence boundaries.
Assessments review all known active quests for useful progress along the selected journey and
conditional later stages, using the player's playstyle, current observations and sourced facts.
Brief optional quest opportunities appear beside the relevant step without becoming required
stops or completion criteria. The private journey review records selection and deferral reasons;
it is model reasoning, never new observation or research evidence.
Chat can answer questions, explain quests or lore, and draw an independent requested journey
without replacing progression advice or acknowledging gameplay events.

Preferences saves the player's one description of their ideal experience. Earlier separate
answers are consolidated without truncation. Saving replaces the current profile and balance.
The app keeps no previous profile versions to restore. Chat can maintain scoped preferences, temporary
constraints and goals from explicit player statements. `/keep <message>`
retains the original message explicitly. Memories never establish game progress or change
application settings. Goal analysis receives the description, current goals with their balance
and links, and hard constraints. It has no Chat history, gameplay observations or memory editing
tools. Only **Done** saves the character draft. See the [legacy input audit](docs/legacy-input-audit.md).

The only AI connection is **ChatGPT subscription sign-in** through the bundled official
Codex app-server and matching code-mode host. The helper owns OAuth tokens and refresh in
the required OS keyring. It runs as a child process; API providers and billing fallback are
removed. Advice/Chat and navigation have independent model selections. Shell, app, browser,
computer and delegation tools are disabled for application requests; code-mode orchestration
and standalone web search remain enabled.

## Using Retail and Forever together

One companion can keep characters from both games. Retail support targets live Mainline
12.1.7 (interface 120107). Choose a game folder in **ChatGPT → Settings / Sign in**.
Use the detected **Retail** or **Forever** button when available. Check the account file,
confirm the collector installation separately for that game and save the connection.
Follow the setup steps below for each game. Use **Character → Add new character…** for
each additional character, including a character with the same name in the other game.

The character selector identifies the game and realm. Selecting a saved character switches
to its remembered game folder when available. One connection is active at a time. With the collector installed in both games,
the companion follows the visible, non-minimized WoW window. With both open, bring
the desired game to the foreground. Clicking back into the companion keeps that
choice. Only fresh validated addon data identifies the character. If multiple
account exports exist for an unconfigured game, choose its account file once in
Settings. If you move a game, select its new folder in Settings. Each character keeps its own history,
preferences, advice, inventory, travel evidence and completion. Nothing is transferred
between games. To compare two profiles, open **Character → Advanced settings →
Progression overview → Compare locally**, select the other character and click **Compare**.
The comparison stays local. Identical item IDs can refer to different items across games.

Retail starts with an offline reference atlas. Map locations can appear on a schematic
background. Use **Help → About → External updates** to check Retail sources or fetch
art for the selected map where available. **Fetch missing maps** prepares the available
Retail world and eligible single-floor instance images for offline use. Run it again
after upgrading to collect newly supported 1022 × 668 images. Where a single image
is unavailable, the overview shows cached zone maps in known frames. Click a zone
name to open it. Rectangles show image extents, not terrain boundaries. Maps without
usable frames or artwork retain a schematic view. Map browsing
and movement never download images. Retail has no verified walking terrain grid.
The native terrain and fishing coverage described for Forever below is specific to that
game. See [ADR 0128](docs/adr/0128-retail-and-forever.md) for coverage and limitations.

## Getting started

1. Run `AIAssistant.exe`. Check the detected game folder (`_forever_` or `_retail_`) and click **Continue**.
2. Select **Sign in with ChatGPT**. Complete sign-in in your browser if prompted.
3. Confirm **Install / update addon**. New characters start collecting locally with the
   visible strip at 2 FPS. Existing addon choices are preserved.
4. **Start World of Warcraft** opens Battle.net. Select the matching game and click **Play**.
   You can also launch it yourself. Keep the companion open for updates while playing.
   The addon can collect independently. If the companion is closed, reload or log out
   normally so WoW saves the observations for the next launch.
5. Enter the world. For more complete advice, open each profession's recipe list with
   filters cleared, your character bank at a banker and the Flight Map at a flight master.
   Let each window load before closing it. Skip anything unavailable and visit it later.
   Then press Enter, type `/reload` and press Enter again. After the saved
   character is imported, the waiting window closes. For your first character,
   **Preferences** opens when fresh addon data identifies the logged-in character.
6. Describe your goals. The bank alt list combines imported names with character folders
   on the selected installation. A folder can remain after a character is deleted. You can
   also type a missing name. Review your selection and click **Done** to save the profile.

After your first setup, log in with the next character and choose **Character → Add new character…**.
Follow the checklist, confirm the detected name, and choose **Continue**. Only **Done** adds
the character. Use **Character → Preferences** to edit characters you already added.
Until you start adding another character, AzerothAICompanion ignores that character's saved and
visual imports. The one-way WoW addon still saves its own observations locally.

Reopen the guide from **ChatGPT → Settings /
Sign in → Guided setup**. Folder, account file and model overrides are under **Advanced settings**.
You can also launch `AIAssistant.exe --guided-setup` to reopen the guide without clearing settings.
Setup, preferences, confirmations and file selection open inside Map & Chat. Drag a panel by
its title to move it. Escape or the panel's red close button returns to the previous view.
Debug, updates and map details let you continue using the map. General Chat also works without
a character snapshot.

Right-click a ChatGPT tab to create, rename or close a window. Each character has
one to four tabs. Each tab keeps its own conversation and shares the selected
character's game context and saved notes. Use `/create <name>` to open a new tab
and switch to it immediately. Names may include spaces. Use `/rename <name>` to rename the active
tab and `/close` or `/exit` to close it. The last tab always stays open.

In the ChatGPT panel, Enter sends and Ctrl+Enter inserts a line. While typing,
Escape clears the input and returns focus to the chat log. The prefix stays
visible whenever the input contains text. Up and Down cycle
through this tab's previous messages, slash commands and unfinished draft. Recall
only changes the input box. Commands stay in memory for the current app session.
Type `/help` or `/h`
for local help. Commands ignore case. Use `/keep <message>` to save and send one note,
then chat returns to the selected model. Use `/say` or `/s` to send literal text.
After an interruption, **ChatGPT → Update advice**, the advice refresh icon and
`/update` or `/advice` each request another attempt without a confirmation dialog.
The earlier attempt may already have used some of your subscription allowance.
An interrupted Chat request remains separate.

The menu shortcuts are `/update` or `/advice`, `/nav` or `/navigation`, and
`/recover` or `/recovery`. Use `/clear`, `/cls` or `/new` to clear the selected chat and its provider conversation context. Persistent notes and background advice remain. After clearing, use `/help` to see the command list again. Controls and diagnostics are in menus. Closing the main window ends
the application; there is no service or tray/background mode.

For **bank alt advice**, open **Character → Preferences** on the storage character,
check **This character is a bank alt**, and choose **Done** after reviewing the settings.
Automatic advice reviews stock on login. Chat and manual advice stay focused on making
gold, auctions, vendoring, scrapping and eligible disenchanting. Use **ChatGPT → Update
advice** after receiving mail or viewing prices if you want another review.

On each sender, check **I use a bank alt** and select or type the recipient. The map can
show a prepared mailing list within 30 yards of a researched mailbox stop when a fresh
position and matching inventory are available. With the updated collector, opening a
mailbox also queues advice under the usual automatic request limits. Confirm the recipient
and send items yourself. Characters never share inventory or balances.

For any character that needs no AI, select that character and open
**Character → Advanced settings → Character limits…**, then clear **Enable AI requests for this character** and save.
This persisted choice blocks Chat, setup assistance, manual/automatic advice and navigation
research for that character, and cancels running requests. Local imports, maps and routing
remain available. Other characters and General chat keep their own behavior. Re-enabling
uses the existing event triggers, pacing, budget and recovery rules; saving alone
does not send a request. See [ADR 0085](docs/adr/0085-per-character-llm-controls.md).

## Observations and request boundaries

The Lua collector reads supported public game APIs and exports outward only. It never
receives advice, commands, scripts, macros, acknowledgements or gameplay input. It does not
write SavedVariables to disk on demand. Retired addon UI/batching/inbox files are removed
only during an explicitly authorized package update. `/ai stop` stops local export;
automatic AI advice follows the selected companion behaviour and per-character AI control.

The visual strip starts at 2 FPS. Optional commands include `/ai visual off`, `/ai visual on`,
`/ai fps:1` through `/ai fps:5`, `/ai stop` and `/ai export`. Windows capture and context import
are enabled automatically. The receiver reads only the visible strip, discards images and never sends
capture pixels to AI. Locations expire after three seconds and fall back to saved observations.
The current collector anchors cumulative changed sections,
map data and new events to the exact last logout/reload SavedVariables file, using private
pinned LibDeflate zlib level 1. A matching saved export is required before that context stream
can start. Complete bounded packets enter the ordinary local import pipeline.
Reload updates compare quest membership/progress independently of quest-log order and ignore
observation-clock-only changes. Small changes inside a large section use bounded value patches
against that exact saved file, preserving unchanged evidence timestamps and cumulative recovery.
Location/facing stay on their independent expiring channel. See [ADR 0083](docs/adr/0083-compact-reload-context-updates.md).

Automatic advice requires a supported major event with ready context and enabled character AI requests.
Login restores saved context and records a non-priority loaded marker. Login, group roster
changes, standalone dungeon completion, routine imports, movement, XP updates, map browsing,
missing coverage and stale data do not themselves request advice. Dungeon quest changes use
the ordinary quest triggers. Specialization notifications for other units never create a player
event or refresh player collectors; only the explicit player unit can trigger that change.
Logout saves the snapshot and suspends automatic advice and navigation. Login restores
the plan locally. A confirmed UI reload requests an assessment only when local review
finds a planning need. Independent major changes and explicit manual requests remain
available. See [ADR 0110](docs/adr/0110-local-session-review.md).

Equipment Manager sets are included in SavedVariables: names, saved items per slot and the
client's equipped flags, including multiple overlapping matches. Set edits/status changes use
the existing cumulative stripe/import path. Gear advice and explicit Chat receive this context;
existing equipment-change advice triggers remain unchanged. See [ADR 0084](docs/adr/0084-equipment-manager-observations.md).

Priority work uses three-second settling, a fifteen-second maximum burst window, a fifteen-second
quiet period for quest bursts and eligible reloads, a thirty-second minimum automatic interval
and a persisted twenty-attempt hourly budget per character. Context readiness, combat/NPC
blocking, retry backoff and captured-event ownership still apply. Routine batching retains its
60/300/120-second policy where applicable. Successful assessments acknowledge only captured
events. An unchanged failed batch cannot retry automatically. Interrupted requests
can be reviewed through the relevant manual update action.
Completed replies rejected by plan validation retain previous guidance and queued events without
requiring Recovery. The map shows active work and flags stale context for pending advice.

Separate automatic navigation research requires changed assessed main destinations, a matching
cross-map ticket and missing sourced destination/transport facts. Same-map or unresolved
journeys cannot queue it. Local routing, route refresh, drawing historical paths, map filters
and POI selection make no AI request. Explicit Chat may include one already-decoded fresh
location or saved fallback as background context; assessments/navigation remain coordinate-free.
Changing only a citation URL in an unresolved step does not authorize another navigation request.

## Maps, travel and sources

Hover over neighboring land or the edge of a zone map to see which zone opens
with a click. Right-click still opens the parent map. These shortcuts use the
continent artwork outlines and do not indicate a walkable crossing.
Travel captions marked **Later** show connections further along the route.

Select a flight point and choose **Show me where I can fly.** Switch continents to
browse neutral and faction flight points available to your class. Green marks the
selected departure, ivory marks learned points, and red marks unknown or unlearned
points. Lines show direct public connections. Hover over a marker or click it to
keep its details visible. Selecting a departure does not mark it as learned.

At a boat dock, choose **Show me where I can travel.** Numbered stops show the
sailing order. Select a later stop to see where to stay aboard. Both maps open
locally and leave your current journey unchanged.

Dungeon/raid map following uses a sourced floor UiMap identity when the game exposes it.
Supported matching coordinates can draw the player on that floor; unavailable instance coordinates
are reported in the map footer. Physical instance identity alone cannot establish the current floor
or position. Explicit Chat can add researched, cited pins to the exact dungeon floor diagram;
these annotations retain their own expiry and filters and never become outdoor routing geometry.
See [ADR 0081](docs/adr/0081-instance-map-following-and-chat-markers.md).
The collector also exports the unrestricted minimap map ID separately for floor following.
The map footer shows the observed room name when available. While following, the map
can use that name to select a likely floor. If the area is unambiguous and the artwork
has a reviewed outline, a translucent gold highlight shows its approximate extent.
The bright outer rim gently expands and contracts while the map stays still.
An exact player marker takes priority. The highlight disappears after three minutes
without a fresh room observation. Manual browsing hides it. Use **Show player map**
to resume following. See [ADR 0119](docs/adr/0119-room-based-instance-floor-following.md)
and [ADR 0125](docs/adr/0125-instance-room-highlights.md).

During ordinary advice updates, researched active quest targets can appear on
their dungeon or raid floor with a gold ring. Look for a skull for combat, a
target for an interaction or a question mark for a hand-in. A shaded area
shows where to search. Select the marker for details. Keep **Quest** and
**Research pins** enabled under **View → POI layers**. Opening a floor uses
existing evidence and does not request new research.

Within an existing Chat, advice or navigation request, missing or uncertain necessary facts
require live web research before declaring them unavailable. Local catalogue gaps and an
unhelpful first database are not proof that no online location exists. Research can use other
relevant sources and published map markers, retaining the exact map frame, source and precision.
This changes research instructions only; it creates no automatic requests or inference retries.

Each portable release embeds a validated snapshot of all seven supported public-data components,
including fishing samples. A fresh installation can use these references offline without an
initial Fetch action. Original publisher builds and source dates remain visible; newer valid
explicitly downloaded data takes precedence. See [ADR 0080](docs/adr/0080-complete-release-reference-bundle.md).

Native C# routing uses pinned Shortest Path Forever terrain with directed transport connections.
The same solver supplies geometry and directions. Paths and destinations are never invented to
fill missing coverage. Local refresh is in the map's upper-right corner. Selected transport
captions appear at sourced departure/arrival endpoints with local map links. Learned flight
access is character-specific; compatible patch changes preserve its original proof. Fares remain
exact-build observations. Unknown fares remain unknown and are omitted from visible directions.
When a path is shown but later destination facts are unresolved, the status distinguishes that
partial journey from a missing path. Reading the status never schedules research.
An unambiguous supported quest-map marker can supply a local approach for the matching accepted
quest phase when its research binding is unavailable. It remains an approximate game-map hint,
with its original observation time, and cannot confirm completion or trigger research. Later
unresolved stops do not hide an earlier grounded path. Invalid supplied navigation networks now
reject the reply explicitly instead of reporting successful research with an unchanged route.
See [ADR 0093](docs/adr/0093-observed-quest-destinations-and-navigation-rejection.md).
Known first legs of compound actions remain drawable when a later conditional pickup is unresolved.
For approximate quest-map hints on overlapping destination floors, a bounded native approach may
end at nearby verified terrain; the final gap stays undrawn and cannot confirm arrival. Unknown
origin floors and widely separated destination floors remain blocked. Queued advice explains its
settling, pacing, backoff or interaction gate; title spinners represent actual requests only.
A published native route stays visible during advice work and local recalculation, labeled previous
while pending. Loot-money changes and unchanged reassessments do not blank the map; empty or failed
replacements retain the last plot. Completion, identity, access, budget and disabled-pathfinding
boundaries still apply. Cold-start historical routes continue to require explicit local refresh.
Compact preparation includes separate observed Talent/Legacy balances without adding shared
currency across trees. See [ADR 0094](docs/adr/0094-queued-advice-and-point-allocation-evidence.md).
Overlapping floors require a verified endpoint height or a short native walking connection
between every possible surface and their common approach in both directions. Outdoor ground
labels do not identify an interior floor. When a verified path starts nearby, the map shows it
without a warning and leaves the unverified gap undrawn. If no path is available because of
overlapping floors, the map shows a notice. Sourced destinations and advice remain available without new research.
Identified public transport destinations retain their original sourced height. Matching a
landmark's coordinates alone never supplies a player's missing floor observation.

Public POIs, frames and routing remain usable across client patch/build changes; major/minor
mismatches produce an informational notice. Public facts keep their original source builds.
Private research pins additionally require applicable, dated, character-owned research proof;
expired or mismatched retained pins cannot become current destinations. Historical advice and
records remain available without renewing evidence. Current researched locations supersede older
alternatives while preserving separate quest phases and equally current locations.

Quest map mouseovers show the selected character's task requirements and observed progress,
including kill and collection counts. Pickups and turn-ins have separate action labels;
ready quests replace old objective instructions with the hand-in action. Hovered counts refresh
locally as observations change. Technical marker sources and geometry stay out of hover text.

**View → Map → Update maps and POIs from public sources…** refreshes a bounded coherent terrain,
transport and POI generation. Supported client information starts one cheap revision check for
every public component per application launch. Detected updates download automatically
in a small progress window. **Skip** cancels the remaining work. The window closes on
success. If an update fails, the other downloads continue. The final list names any
failed resources and stays open until you choose **Close**. Cached data remains available.
**Help → About → External updates** has failure details and individual Check/Fetch actions for terrain/transport,
client map tables, zone POIs, world artwork, the dungeon/raid atlas and the flight catalogue.
Checks read revision metadata only. Choose **Fetch update** for one row
or **Update all newer resources** for every row marked **Update available**. The map components
share a single validated dataset. Updating one can refresh the other two. Unknown revisions
remain available for individual manual fetching. A missing header, a change of validator type
or an older modification date cannot trigger the window on its own. Changes to HTML indexes
alone leave flight, zone and artwork updates unconfirmed. Use **Fetch data** on those rows
to validate the actual content. The panel closes when
the batch finishes. If a download fails, a separate message identifies the resource and cause.
When a terrain revision is available but a zone page has been removed, the importer can reuse
the complete matching zone catalogue with its original evidence. It reports those zones as
unavailable for refresh. Race-restricted portals are excluded from local route planning.
See [ADR 0124](docs/adr/0124-automatic-external-resource-updates.md) and
[ADR 0075](docs/adr/0075-downloadable-artwork-atlas-and-flight-catalogue.md) for automatic updates and atomic fetching.
The separately checked/fetched **Fishing catch catalogue** uses The Salty Bobber's Forever
community samples under [ADR 0077](docs/adr/0077-updatable-public-fishing-catch-reference.md).
**View → Map → Fishing catch references…** searches catches by fish, zone and named spot and opens
known maps. Sample counts are not guaranteed rates; the source has no exact build or spot
coordinates. No fishing locations are invented.
Software, helpers, codecs and addon packages remain application-release components.

During existing authorized Chat/advice/navigation requests, the LLM can use read-only
`game_data_catalog` and `game_data_query` tools to look up imported map/POI metadata, dungeon/raid
floors and bosses, fishing samples, flights, transport, terrain coverage, source/asset hashes,
applicable cached research/items and the selected character's observations/events. Results keep
original source/build provenance, timestamps, expiry and restrictions, with bounded paging.
Ordinary requests send a compact reference index instead of whole reference catalogues;
core observations and the active plan remain available. Lookups never fetch or change data,
request AI independently or count as web research. The map is the output visualization:
Windows renders the model's validated structured markers/journeys. See
[ADR 0078](docs/adr/0078-read-only-game-data-tools.md).

Public downloads are managed data reads with byte/time/format bounds, provenance, source snapshots
and atomic validated activation. Downloaded Lua/scripts are never executed. Failed updates retain
the prior generation and bundled offline fallback. Availability timestamps never renew reference
or character evidence. Dungeon floor diagrams and boss reference positions do not establish the
player's position, encounter presence or completion. Public flight facts never grant learned access.

Profession layers require confirmed skills and applicable eligibility facts. Gathering nodes with
unknown requirements stay hidden; orange means skill-ups possible, yellow means none at the
observed rank/training cap. Public references are not live sightings. Optional sources remain
accessible beside interpreted advice and POI details.

Progression advice, checklist criteria and map destinations share a structured itinerary
([ADR 0076](docs/adr/0076-structured-journey-and-local-review.md)); older saves remain readable.
Brief optional activities appear beside useful steps when observed skills and context support
them. Fishing receives the same consideration as other professions, without a fixed advice section.
**Character → Player memory…** reviews original wording, scopes, supersession and expiry and
previews local corrections/retirement. Saving memory does not request AI or change the current
plan, observations or settings. **Help → Performance measurements** shows aggregate timings
from this session; it retains no player text or credentials.

## Persistence and delivery

SQLite stores observations, pending/history events, assessed baselines, preferences/memory, Chat,
research and checklists. Writable data lives in `Data` beside the EXE, falling back to
`LocalAppData/AIAssistant/PortableData` if needed. Legacy JSON character files remain available
for migration. Retired provider settings migrate once to subscription defaults while existing
ChatGPT model choices and authentication profile references survive. Windows always enables
automatic advice, visual capture and context import. Old switches disappear when settings load.
Per-character AI controls and the addon display setting remain independent. Retired API-key
files are never opened or decrypted. Personal-pin creation/storage is removed; its old table is
retired without touching character data or researched pins.

The product is one self-contained .NET 10 WinForms executable with an embedded SQLite engine,
image codec, artwork/reference data and collector package. Users need no installer, external
.NET, Node, Python or browser engine. The extracted official OAuth helper and its companion are
bundled runtime components. The addon package is installed only with authorization.

Distributions also include GPL licensing/notices and corresponding application/upstream source.
See [third-party notices](THIRD-PARTY-NOTICES.md) and the bundled source manifests. The running
executable holds its lease for its whole lifetime. Publishing stages and smoke-tests a new build,
checks that the destination is closed, and replaces it atomically. Never rename or overwrite a
running single-file executable.

## Development and validation

Use Git LFS when cloning the repository to retrieve the bundled public
references in `vendor/public-references/bundle.zip`. Corresponding-source ZIPs
contain the actual archive. From the repository root with the .NET 10 SDK and PowerShell:

```powershell
./scripts/Build.ps1
./scripts/Publish-Portable.ps1 -LocalOnly -VerifyOnly
```

### Optional Intelligence worker for contributors

From a trusted clone of the default branch, run the following in PowerShell 7
on Windows x64. No tag checkout or private repository access is required.

```powershell
$worker = ./scripts/Get-Intelligence.ps1
./scripts/Test-IntelligenceProtocol.ps1 -Executable $worker.IntelligencePath -ExpectedSha256 $worker.IntelligenceSha256
```

The downloader selects the public release matching the project version, verifies
the SHA-256 pin and caches the binary outside the clone. The second command
runs the verified worker with synthetic data. To build with it locally, use
a fresh PowerShell session for the commands above and the following steps.

```powershell
$env:IntelligencePath = $worker.IntelligencePath
$env:IntelligenceSha256 = $worker.IntelligenceSha256
./scripts/Build.ps1
```

Close the session to return to source-only development. Keep the binary out
of Git and leave both variables unset in public pull request jobs.

### Maintainer builds

For maintainers with a trusted, separate engine checkout, the following command
publishes the worker, runs its synthetic tests, builds the host with that exact
binary and verifies the staged portable package without changing the installation.

```powershell
./scripts/Build-Intelligence.ps1 -EngineRepository $engineCheckout -Action Verify
```

Use `-Action Build` for build and tests only. `-Action Publish` also promotes the
verified package to managed portable output. To use a prebuilt compatible worker,
set `IntelligencePath` to its absolute executable path and `IntelligenceSha256`
to its trusted build digest in the build environment. Run
`./scripts/Publish-Portable.ps1 -VerifyOnly` to verify it. Never set these inputs
on public pull request jobs. The private project, symbols and credentials stay
outside the public tree and corresponding source ZIP. Never publish a historical
source ZIP as the current version without checking its contents.

After building the pinned native worker locally, the standard
`./scripts/Publish-Portable.ps1` entry point also recognizes its managed output
if it matches `scripts/Intelligence.sha256`. Rebuilding with a different compiler
can change the digest. Verify the new binary before updating the pin.

Builds use the pinned .NET 10 SDK. `Build.ps1` prepares the pinned assets, runs storage safety
checks, builds Release and runs the fake-provider test suite. Direct commands remain supported:

```powershell
dotnet build AIAssistant.sln -c Release
dotnet test AIAssistant.sln -c Release
```

Temporary SDK output, publish stages and test results live under
`%LOCALAPPDATA%/AIAssist/Build/<workspace-id>`, outside OneDrive. Project/configuration/RID
directories are reused; do not create per-change `bin-*` or `.artifacts` outputs. Legacy output
overrides outside managed storage are rejected. Source lookup in tests uses build metadata,
so it does not depend on the depth of the output directory.

A 20 GiB budget is checked before/after builds and publication; the wrapper reserves 4 GiB
before starting work. It reclaims inactive marked stages and, when needed and no SDK/test
process is active, disposable SDK caches. Busy/leased executables, links, unmanaged directories
and any SDK output containing `Data` are preserved; an unsafe or insufficient cleanup stops the
build. This is a build gate, not a filesystem quota that interrupts writes mid-operation.
Run the portable installation rather than the development output while building.

The default portable installation is `%LOCALAPPDATA%/AIAssist/Portable/<workspace-id>`.
Publication retains the current package and one `previous` package, without moving or deleting
their `Data` directories. Corresponding source archives (deduplicated by hash), original smoke
reports and failure/test evidence are retained separately in
`%LOCALAPPDATA%/AIAssist/BuildEvidence/<workspace-id>`; source/licensing and diagnostic evidence
are outside the disposable budget. Existing installations are not relocated. Use
`Publish-Portable.ps1 -OutputDirectory <existing-installation>` for an explicit update.

The publish script prepares pinned assets, builds/tests, stages the self-contained EXE, creates
corresponding source, runs the published dependency smoke check and only then replaces a closed
target. Its `finally` block removes the marked smoke stage on success or failure after preserving
the reports. CI uses that same path and uploads the executable, checksum, source bundle and licenses.
Python converters are development-only tools for regenerating reference assets; the bundled
generated assets require no Python on the player's machine.

Before each new application release, explicitly prepare its public references using the existing
bounded updaters, starting from the previous bundled public snapshot:

```powershell
./scripts/Prepare-PublicReferenceBundle.ps1 -ClientKey 'Forever/1.60.1/71309'
```

When an upstream source is unavailable during release preparation, use
`-RetainBundled` with the same client key to revalidate the embedded public snapshot
offline. This option rejects a different client or an external seed. It preserves
the original evidence dates and does not check for new source content.

The default command checks current public source content and embeds all seven components without packaging
private player data. The bundle records the application version, so a new release requires this
preparation step. Normal builds verify the pinned bundle offline and fail if it is missing
or damaged; the published smoke check requires all seven in an empty data directory.

Automated tests use fake providers/HTTP/game APIs, temporary data and generated images. Native
WinForms/RichEdit tests run without concurrent test collections to avoid process-wide native
rendering races. No real credentials, paid API calls or screen captures belong in tests.
`--smoke-test --report <absolute path>` checks the published dependencies without AI;
`--diagnose` checks metadata/export parsing without inference. Actual in-game collection,
authenticated sign-in/research with observed search completion and citations, and a clean-machine
portable check are separate acceptance checks.

[Current application audit](docs/application-audit-2026-12-05.md) records repairs and proposed
priorities. [Historical release notes](docs/release-history.md) preserve earlier behavior and
validation records; superseded instructions there are not current configuration options.

