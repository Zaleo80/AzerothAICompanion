# Historical release notes

Preserved from the README on 2026-12-05. These entries describe successive releases and
validation sessions; later ADRs supersede earlier behavior. Use the current
[README](../README.md), [product brief](project-brief.md) and latest accepted ADRs for
the supported product. Historical test counts and live checks retain their original scope.

# WoW:Forever AI Agent

Version 0.7.36 enables **Check / Fetch update** for world artwork, dungeon/raid maps and
the flight catalogue in **Help → About → Updates & compatibility**. These public data
components update independently of EXE releases and remain available offline. Each
validated generation retains source builds, hashes, original source snapshots and credits;
failed/cancelled updates keep the previous data, with bundled starting data as fallback.
World images preserve their map frame; instance floor crops and boss positions remain
private atlas diagrams. Flight facts never grant learned access or renew game fare quotes.
Image decoding is bundled in the portable EXE; downloaded scripts are never executed.

Version 0.7.35 adds **Help → About → Updates & compatibility**. The window shows the
observed game/collector build, each external component's version or source build,
compatibility, source links and update status. Terrain/transport, client map tables and
zone POIs each have a **Check** action and a **Fetch update** action when data is available.
Fetching validates one coherent public dataset before activation; failures keep saved data.
Availability checks have their own timestamps and never renew character/reference evidence.
Bundled software, artwork and atlas components are identified as application-release updates;
the window does not download or execute replacement helpers, addons or application binaries.

Version 0.7.34 retains confirmed learned flight points across compatible Forever patches
within the same major/minor version. Original observation dates and source builds survive
addon/Windows cache migration and restart. Fare quotes remain exact-build observations.

Version 0.7.33 checks the updater's public map resources automatically in the background
once per launch, after a character's client version is available. POIs, terrain, transport,
flight endpoints, map names and frames update only when source revisions/content change.
Conditional requests and a bounded local download cache avoid transferring unchanged data;
unchanged resources do not rebuild the terrain or renew existing source timestamps.
The map opens with saved data, automatic failures remain nonmodal, and the Map menu shows
the check status alongside the manual update action. No AI, addon or executable update is triggered.

Version 0.7.32 extends the action to **Map → Update maps and POIs from public sources…**.
It refreshes native terrain, directed transport connections, flight endpoints and POIs
from immutable public Shortest Path Forever source plus Wago/Undying. A managed reader
validates and caches the complete dataset locally; no Python or downloaded Lua execution
is needed. Updates activate together, remain available offline after restart, and keep
the previous dataset on failure. Each search keeps one coherent dataset. Original source
versions, GPL attribution/corresponding source and character access checks remain intact.
Unsupported future source formats retain the previous data until the reader is updated.
Route captions also reuse the identified fixed transport POI, preventing duplicate boat icons.

Version 0.7.31 adds **Map → Update POIs from public sources…**. This explicitly downloads
current public transport coordinates and public zone landmarks/dungeon entrances, validates
them and saves a reusable local cache. Failed updates keep the previous data; bundled
references provide the offline starting point. The update does not use AI or require an
addon/EXE rebuild. It does not update native terrain or discover new transport connections.

New client builds and patch versions no longer disable public POIs, map transforms or native
routing. A major/minor version mismatch shows an informational map notice while these features
remain available. Original source versions remain recorded, without claiming renewed verification.
Faction/access checks, character unlock evidence and map filters still apply. Build 71309 also
has separately reviewed current mooring/entrance positions. No addon update is needed.

Version 0.7.29 gives transport portals and dungeon/raid entrances distinct native icons.
Transport destinations in Selected POI are local links: clicking one opens its map,
centers/highlights the exact destination POI and shows its information. This includes
same-map crossings, paired public portals, zeppelins and the tram. Overlapping markers
select the nearest icon center. No addon update is required for these presentation changes.

Version 0.7.28 places on-map travel captions around the displayed route geometry, with
clearance for the dotted path, player and transport markers. Captions reposition locally
when routes, player position, zoom or pan change, retaining their endpoint leaders and map links.

Version 0.7.27 and collector 0.6.29 send only changes since the exact last logout or UI reload
SavedVariables: changed sections/maps and newer journal events. The file stays the fixed baseline;
the strip no longer broadcasts the full snapshot/history periodically. Cumulative updates repeat
for missed pages, and Windows can reconstruct them after restart from the same file. A missing
matching file requires one normal saved export and UI reload. New packets use pinned private LibDeflate
zlib level 1 within the existing cooperative frame budget; Windows retains bounded legacy decoding.
All existing capture/import/advice choices stay unchanged. See
[ADR 0067](docs/adr/0067-savedvariables-deltas-and-fast-zlib.md).

Version 0.7.26 adds pinned current-build boat and zeppelin connections to native local routing,
including transfers and the Stormwind–Darkshore and Southshore services. Fixed docks, towers,
tram entrances and sourced portal entrances appear as reference POIs for eligible characters;
enemy-faction stops are hidden and neutral stops are shared. Selected POI lists destinations.
Eligible public portals join the graph after their landing references match the current opposite
threshold and the native solver finds access. Boarding/cruise times remain estimates; older
transport schedules are excluded. See [ADR 0066](docs/adr/0066-fixed-public-transport-network.md).
No addon update is needed.

Version 0.7.25 accepts a packed stripe header when the preceding payload ends in the same
color as its first cell. Grid discovery still checks the full header, geometry and packet
checksum; it no longer assumes a blank row above each channel. This Windows-only decoder
fix requires no addon reload. Collector 0.6.28 remains the bundled collector version.

Version 0.7.24 and collector 0.6.28 deduplicate unchanged compact section/event replays. New
export IDs, collector revisions and observation timestamps alone do not move the required
complete-context revision. Windows also rejects these no-op partial imports from an older
collector. New facts/events still retain the full-context barrier; no inference is requested
by deduplication and no existing pending requirement is cleared.

Version 0.7.23 and collector 0.6.27 use the available one-millisecond visual preparation budget
with a finite operation ceiling instead of yielding after every 2048 operations when a profiling
clock is available. Compact changes explicitly yield to the display before larger work continues.
The recovery scheduler allows its intended third pass when it fits inside the unchanged
360-second source limit; the old 330-second cutoff denied that pass to 116-page transfers.
The footer shows unique received context pages while context is pending. Connection diagnostics
separate recovery progress, missing page numbers, source age, packet expiry and complete-transfer
rejection. A missing decoded page no longer claims that reloading the addon is necessarily required.
The one-way channel, selected display rate, strict validation and source expiry are unchanged.

Explicit Chat can now supply permitted scripts/macros as monospaced code blocks with a native
**Copy code** action. It copies only that block's literal contents to the Windows clipboard;
the player reviews, pastes and manually uses it. No execution or game-input channel is added.
See [ADR 0064](docs/adr/0064-chat-code-blocks-and-clipboard-copy.md).

Version 0.7.21 and collector 0.6.26 send small changed observation sections ahead of larger
context bundles, extending the existing quest fast path. Complete recovery still repeats
independently so missed frames and late-starting Windows sessions can catch up. Partial
observations update locally while advice waits for the matching complete context. The stripe
omits unused packet padding, packs channels into only their occupied rows, and reapplies
physical-pixel sizing when UI scale changes. Brightness-tolerant encoding and existing opt-ins
remain. Both components need the matched update and the addon needs one manual reload/login;
these source changes do not install it or replace the running app. See
[ADR 0063](docs/adr/0063-change-first-adaptive-visual-stripe.md).

The companion now distinguishes lasting preferences, session constraints, active goals and
incidental Chat. Clear player statements can create scoped memory automatically; corrections
supersede outdated context while preserving original wording locally in SQLite. Chat shows the
actual save result. **Keep as goals / character notes** still explicitly saves the original message.
In **Character setup**, the final review offers **Review with companion** for clarification and
draft corrections before saving. Session memory expires within twelve hours or at the end/change
of its observed collector session. Saving, displaying or expiring memory creates no additional
AI request and does not change application settings or the current itinerary. See
[ADR 0062](docs/adr/0062-scoped-player-memory-and-clarification.md).

Version 0.7.19 grounds every selected physical journey stage during the gameplay assessment,
including dungeon meeting/entrance locations, quest objectives and conditional returns. It
reviews useful later stages within the character's configured step limit instead of ending
at group formation. Local routing, destination identity and map numbering distinguish each
action's explicit quest phase; planning never confirms a party, objective or turn-in.

Version 0.7.18 makes class training and role readiness explicit parts of every gameplay
assessment. Current spell ranks, funds, equipment and party evidence accompany follow-up
deltas as well as snapshots. The model reviews useful currently learnable upgrades,
including missed ranks, before selecting comfortable group content and sequences verified,
affordable preparation first. Private review findings remain separate from observations,
completion and research provenance; no new automatic request trigger is added.

Version 0.7.16 prevents expired map coordinates from freezing old navigation. Advice,
checklist and routing changes invalidate the old plot even while coordinates are unavailable,
and completed local calculations still publish. Fresh observations resume local planning;
arrival remains separate from quest and checklist completion.

Version 0.7.15 keeps **About** focused on the general APIs, services and bundled reference
datasets used by the app. Incidental research publishers remain attributed in their
original findings and reference records rather than the general credits.

Version 0.7.13 updates the product name throughout the Windows UI, executable metadata
and bundled collector display. **About** now credits the supported Blizzard quest/game
APIs, direct Wowhead item metadata and reference links, general map/travel datasets,
AI providers and bundled software/artwork. Full third-party notices are available inside
the portable executable. See [the source inventory](THIRD-PARTY-NOTICES.md).
The executable remains `AIAssistant.exe` and existing settings/data retain their paths.

The subscription helper identifies this integration as `wow_ai_assistant`, with the display
title **WoW:Forever AI Agent**. This metadata does not establish a named entry in ChatGPT's
usage analytics. The pinned helper ignores the display title for upstream identity, and
OpenAI controls usage categories and chat listings. See the
[verified attribution limits](docs/adr/0004-chatgpt-account-authentication.md#usage-attribution-verification-2026-12-04).

Version 0.7.10 makes map travel labels compact: the departure shows only the transport
destination caption, with no icon inside the box. The arrival flight point shows
**Departure: place, region** with a link back to its map. The large duplicate departure
box on the arrival map is removed; both map links remain local and preserve the route.

Version 0.7.9 puts the selected flight/transport destination, departure, arrival identity,
fare and wait directly on the map in anchored callouts. Arrival markers appear on their
own map and relevant parent maps; clicking the departure callout opens the arrival map.
The separate strip above the map is removed. Annotations follow local route progress,
show fares only when known, preserve previous-route labels, and never request AI or complete
actions. Unknown fares remain unknown internally and are omitted from visible directions.
See [ADR 0060](docs/adr/0060-map-anchored-travel-context.md).

Version 0.7.8 puts a clickable external-reference icon directly after the Selected POI title.
The panel explains the marker's relationship to the current plan or Chat request, shows actual
quest objectives/progress and relevant existing progression guidance, and retains faction,
class, level, group and profession facts. Related references scroll with the content. Selection
and local refresh never request AI; richer researched POI purpose comes from normal assessments.

Version 0.7.7 re-evaluates unfinished next-step confirmations from grounded quest phases,
including same-map turn-ins and conditional pickups, while keeping every step manually
checkable. Assessment results provide explicit per-step confirmation criteria; ordinary
conjunctions and safety cautions no longer block automatic checks. The travel strip previews
the selected onward flight even when visiting its flight master is a separate action.
Unchanged Chat content no longer redraws on polling when replies add named references.
Trainer pins use the same category contract in provider schemas and the map parser.

Version 0.7.6 removes the manual spending-limit setting from character setup, preferences,
saved preferences, provider context and routing. Older stored limits are ignored. Affordability
uses the observed carried balance, with justified reserves for the shared journey; known fares
still share that budget, and missing fares retain an unknown total. See
[ADR 0059](docs/adr/0059-remove-character-spending-limit.md).

Version 0.7.5 adds a five-step **Character setup** wizard with optional player-written experience,
story/leveling pace, solo/group playstyles, PvE/PvP interests, goals and other wishes. Examples stay
visible beside the writing fields and are never saved as answers. Existing role, group, challenge,
and next-step settings accompany the prose, followed by a review before saving. Setup is
offered for characters without a saved profile; **Not now** leaves their data untouched. Revisit it
through **Character → Character setup**. Saving is local and applies to subsequent requests.
See [ADR 0058](docs/adr/0058-character-onboarding-and-context-reset.md).

Version 0.7.4 and collector 0.6.25 prioritize a compact quest-log bundle for quest acceptance,
objective completion and turn-in
on the visual changes channel before larger context updates. Quest progress can update locally
while advice waits for the matching complete context. Recovery continues independently, and
the existing fifteen-second quest quiet period is preserved. Both the Windows application and
addon need the updated code; loading the addon still requires an authorized installation and
one manual reload/login. See [ADR 0057](docs/adr/0057-compact-quest-change-delivery.md).

Version 0.7.3 keeps learned flights eligible when their fare is missing. The map shows
**Fare: unknown** and the journey total remains unknown; known fares still respect the
shared budget. Fare quotes update routing locally without an LLM call. See
[ADR 0056](docs/adr/0056-flights-with-unknown-fares.md).

Local routing uses pinned, exact-build **Shortest Path Forever** data. Thank you to
Cillian Berragan and its contributors. The Navigation tab has been replaced by the
map's top-right local refresh button; hover it for solver-generated travel details.
The travel strip above the map shows the chosen transport destination, departure,
available arrival NPC/region and fare directly, without hover or an additional AI call.
It updates automatically as fresh positions follow the route, including transport handoffs
and onward walking. Arrival pauses at quest/service actions until they are confirmed.
Choose **Character → Preferences → Maximum next steps** (1–10, default 5). Click a
next-step square to confirm completion manually; supported quest evidence checks it
automatically. Manual confirmations are stored separately from game observations.

The application and derived navigation data are distributed under **GPL-3.0-or-later**;
see [LICENSE](LICENSE) and [third-party notices](THIRD-PARTY-NOTICES.md). Portable
distribution includes the corresponding-source ZIP, pinned upstream source and build
instructions. Independent bundled components retain their own licenses. For terrain
applicability and reconstruction see [local navigation](vendor/local-navigation/README.md)
and [ADR 0053](docs/adr/0053-native-local-routing-and-checklists.md).

Your personal AI companion throughout Azeroth.

The [main product goal](docs/project-brief.md#main-product-goal) is a second-screen Windows guide
for the player's whole WoW:Forever journey through their ChatGPT subscription. Persistent playstyle,
goals and preferences described in ordinary language shape guidance from levelling through end-game,
professions, gathering, class development and the desired story/lore or progression pace.
**Text advice and automatically plotted travel and key events on the map are the key output.**
The player remains free to choose their own actions.

Generated AI replies use a character voice based on supplied race, known gender/pronouns and
class/archetype/role, including saved playstyle descriptions. All nine Forever races and both
Skyborne faction identities are covered. Dwarves use a sturdy, mostly human-like fantasy register.
Unknown gender stays neutral; no addon update is needed. See
[Character voice and Chat presentation](docs/chat-presentation.md).

Chat also provides on-demand quest help, finding difficult-to-locate things, locating the nearest
suitable trainer/mailbox/inn, gearing advice, dungeon and boss tactics, lore and general conversation.
Relevant answers can provide sourced map guidance independently of the progression plan.

Paste an image into **Chat** with **Ctrl+V**, review or remove its thumbnail, and press **Enter**
to send it with your question. Image-only messages also work. Up to four images can be attached;
images are context for that request only, while **Keep as goals / character notes** saves text.
See [ADR 0049](docs/adr/0049-explicit-chat-image-context.md).

Chat renders Unicode Emoji 17.0 with bundled offline color artwork, including flags, skin tones
and joined sequences. Copying retains the original Unicode characters. Chat's system prompt
describes this support. Each route reply ends with a compact **[✏️ Draw on map]** link that
restores its own journey locally. See [Chat presentation](docs/chat-presentation.md).
Emoji artwork: [Twemoji 17.0.3](https://github.com/jdecked/twemoji), licensed under CC BY 4.0.

Version 0.6.53 gives navigation research the sourced public map images and one bounded repair pass
for missing road connections, within the existing pacing and attempt budget. A final assessed logout
snapshot can finish its queued navigation while the game is closed. The parchment and pencil use
the same locally affordable route; future quest returns remain conditional on objective completion.
No addon update is needed. See [ADR 0050](docs/adr/0050-connected-navigation-and-offline-continuation.md).

Version 0.6.52 supplies coordinate-free cached connectivity gaps to navigation research, including
disconnected ordered stops and isolated destinations. Research prioritizes missing approach roads
instead of treating a destination pin as a plotted route. This local review never requests inference
or grants transport access. An unavailable pencil action explains missing road coverage.

Version 0.6.51 keeps previous navigation directions readable when the player reaches a historical
route endpoint while replacement work is pending. Viewing **Next steps** or **Navigation** shows
the progression map instead of allowing an older Chat journey to mask it. Chat keeps its separate
journey selection, and historical geometry still requires an explicit local **Draw on map** action.

Version 0.6.50 preserves exact, unexpired cached node/edge citations when navigation research omits
them from its new citation list. Changed facts still require current cited evidence; reuse never
renews the original expiry. Routine money and equipment observations recheck local route options
without stranding a changed-advice navigation ticket or requesting advice themselves. Major events
and quest changes still wait for assessment. Learned, affordable flights compete with walking and
retain the sourced access walks on both maps. This release includes the display changes below.

Version 0.6.49 measures **Last update** in Next steps and Navigation from when completed content
is displayed. Previous advice and navigation text remain readable while replacements are pending;
polling, failed requests and tab switches preserve their display age. Completed journeys still clear,
and historical map geometry remains available through **Draw on map**. No addon update is needed.
See [ADR 0048](docs/adr/0048-displayed-result-age-and-navigation-text-retention.md).

Version 0.6.48 presents **Draw on map** as a square pencil icon immediately to the right of the
Navigation research icon, using the same frame and interaction styling in one compact footer.

Version 0.6.47 simplifies the Navigation parchment to one **Draw on map** button. It always draws
the progression route described above it, including when a separate Chat journey is currently on
the map. There is no route selector. Chat reply buttons still draw their own independent journeys.
See [ADR 0047](docs/adr/0047-progression-parchment-draw-action.md).

Version 0.6.46 reuses the complete SavedVariables snapshot as a visual delta baseline after reload.
Unchanged context needs only the compact loading event; genuinely changed sections still require
complete matching data. Full stripe recovery continues independently, with existing batching,
consent and event acknowledgement rules. This requires Windows 0.6.46 and collector 0.6.24, then
one manual UI reload after the authorized addon update. See
[ADR 0046](docs/adr/0046-reuse-complete-saved-context-after-reload.md).

Version 0.6.45 clears previous navigation from the text and map automatically, and hides travel
directions when their plotted journey is completed. **Draw on map** can restore the
saved journey locally, including after arrival on the destination map. Current verified replacement
directions remain available while their new map coverage is incomplete. Saved research and history
remain intact; drawing does not request AI or complete gameplay interactions. No addon update is
needed. See [ADR 0045](docs/adr/0045-clear-previous-and-completed-route-displays.md).

Version 0.6.44 lets explicit Chat guidance create a separate sourced **Chat journey**, including
on the current map. It reuses the native maps, road solver, transport/access checks and shared spending
reserve without replacing progression advice, selecting quests or completing progression stops.
The reply has a native **Draw on map** button; drawing data and commands never appear in the visible
conversation. That button can restore the reply's journey after another route is displayed.
In **Navigation**, **Draw on map** restores the progression route shown on the parchment. Each Chat
reply's button restores its own journey. Restoring is local and requests no AI research. Each retained reply keeps
its own dated journey; unrelated Chat and background advice cannot erase or renew it. Existing build,
source freshness, pathfinding and capture consent rules still apply. No addon update is needed.
See [ADR 0044](docs/adr/0044-independent-chat-journeys-and-route-restoration.md).

Version 0.6.41 adds fixed **Deeprun Tram** entrance icons to the Ironforge and Stormwind maps,
including when no route is selected or pathfinding is disabled. The Tram and Reference POIs filters
still apply. See [ADR 0042](docs/adr/0042-fixed-tram-map-landmarks.md).

Version 0.6.39 adds **Advice / Chat model** (GPT-6.1 Terra) and **Navigation model**
(GPT-6.2 Sol). Existing OpenAI profiles receive these defaults once; later choices persist.
Navigation research uses Medium effort with a focused context and output contract, retaining road
geometry, access, cost and citation requirements. Local routing and sourced-coverage reuse remain.
Existing providers and consent are preserved. See [ADR 0040](docs/adr/0040-task-models-and-compact-navigation.md).

Version 0.6.38 automatically selects the matching Windows profile when the existing visual feed
identifies a different logged-in character. Map, Chat, advice and saved per-character map settings
switch together. Known characters use fresh validated location frames or complete event/context
packets; new characters must finish validated context assembly and import first. Saved imports,
assessment completion, stale frames and ambiguous hashes never identify the current character.
Capture and context-import opt-ins are preserved, and selection itself never requests AI. Manual
profile browsing remains available until the observed character changes again. This Windows-only
change requires no addon update.

Version 0.6.36 selects **Next steps** once when new advice completes for the selected character,
including automatic advice. Loading saved advice, local imports, Chat replies and navigation-only
results preserve the current tab. The completed advice request identity distinguishes repeated
assessments even when their text, context version and completion second are unchanged.

Version 0.6.35 removes the extra blank line between Chat messages. Player/model colors still
distinguish speakers, and line breaks and paragraphs within each message are preserved.
Player-control/EULA boundaries remain background instructions rather than routine reply footers.
Supplied observations are the working context; replies omit routine live/saved/last-known and
snapshot-age caveats. Timestamps, provenance and existing collection/expiry rules remain in the
background, and missing facts are not invented. This applies to the ChatGPT subscription connection.

Version 0.6.33 marks Chat messages with a small gold **◆ Saved note** label after their character
note has been stored locally. The indicator survives conversation reloads and restarts and links to
the specific saved note, so repeating the same text without the checkbox does not mark that later
message. Existing history recovers only unambiguous exact matches to saved notes. The checkbox
still resets after sending; a failed local save never shows a saved indicator. Notes continue to be
background context for future advice, navigation research and Chat for that character. No addon
update is needed.

Version 0.6.32 discovers new characters from a complete validated visual context snapshot, including
when Windows has no saved characters yet. Discovery uses the existing capture and context-import
opt-ins, bounded assembly, freshness, checksum and exact identity validation. On each new character,
enable addon collection with `/ai export` and its display with `/ai visual on`; keep the game display
visible until all snapshot pages arrive. The character then appears under **Character** in Windows.
`/ai export` followed by a manual `/acc update` or `/accupdate` remains the disk fallback. Existing character preferences,
consent and event-based advice rules are preserved. This Windows-only fix requires no addon update.
Automated checks use generated frames and fake providers; in-game discovery and authenticated live
research must be checked separately.

Version 0.6.21 reduces repeated addon snapshot serialization, redundant compression and strip-cell
updates. Visual preparation is spread across frames. `/ai fps:1` through `/ai fps:5` selects the
per-character visual position/page rate (default 1); the matching EXE automatically reads it from
validated packets. Character collection/export remains on its separate one-second/event/minute
schedule. Existing collection, display, capture and context-import choices are preserved. Update
both components, then manually reload the game UI. See
[ADR 0035](docs/adr/0035-addon-performance-and-visual-cadence.md).

Assessments also review outgrown quests for possible abandonment after checking researched follow-ups,
class/dungeon/event prerequisites, story goals, rewards, progress and remaining effort. Low level or
low XP alone never decides. Suggestions explain the reason in Quests and remain manual player actions;
the observed quest log stays unchanged until a later export confirms removal. Pending suggestions stay
outside required fallback actions and navigation without becoming a permanent quest blacklist.

Opted-in advice triggers on **UI reload and logout** snapshots. Login restores SavedVariables
without requesting new advice or navigation research ([ADR 0074](docs/adr/0074-login-restores-context-without-advice.md)).
Group roster changes and standalone dungeon completion also remain context only; dungeon quest
changes retain the normal quest triggers.
Version 0.6.20 introduced lifecycle snapshots, using the
same quiet-window batching and complete-context safeguards. It improves visual packet reception
and recovery so missed pages do not repeatedly prevent quest/level-event assessments. Navigation
still runs only after genuinely changed main steps and missing sourced coverage. See
[ADR 0034](docs/adr/0034-lifecycle-advice-and-context-recovery.md).

Version 0.6.19 shows **Updating advice** and **Updating navigation** separately. Automatic advice
requires a major observed game event; routine imports and stale observations alone do not request
AI. Consecutive quest accepts/turn-ins/removals, including related level gains, wait for **15 seconds
of quiet** and share one assessment. Automatic navigation requires genuinely changed main next
steps after new advice, checks existing sourced roads first and consumes its one-use refresh ticket.
Rewording or expired/missing coverage alone does not start another request. Manual update/research
buttons remain available. Supported positive dungeon-completion notifications enter the same major-
event path; no completion is inferred from a boss kill or zone departure. See
[ADR 0033](docs/adr/0033-major-event-advice-and-plan-change-navigation.md).

Version 0.6.18 combines priority synchronisation with the concurrent panel and outbound-only maintenance changes. Receiver availability and page progress are logged locally at most once per ten seconds without images or payloads.

Version 0.6.17 separates visual recovery snapshots, changed context and repeated major-event notices.
A major event is announced independently of the snapshot rotation; advice waits for its complete,
revision-matched observations. Priority work uses 3-second settling (15-second maximum burst),
30-second automatic pacing and a durable budget of 20 automatic attempts per character per hour.
Routine work keeps 60/300/120 timing. The briefing and navigation support at most **five main next
steps**, reusing valid sourced roads before additional research. Existing settings and all opt-ins
are preserved. After updating the addon, **manually reload the game UI or log in once** to load the
new strip. Next-capture delivery is a target, not a hard one-second guarantee; unavailable/stale
observations remain labelled. See [ADR 0030](docs/adr/0030-priority-synchronisation-and-five-main-actions.md).

Version 0.6.17 gives manual **Chat its own saved conversation**, separate from assessment/navigation
history. Old built-in research prompts and acknowledgements move out of Chat on load; background
refreshes cannot fill or evict the manual history. Character/class/location, next steps and travel
plans remain hidden provider context. Chat's result contract supports replies, searched map annotations
and reviewed script suggestions, without producing a replacement itinerary or gameplay panels.

Chat-requested map markers remain visible independently of the active journey. Navigation refreshes
and unrelated Chat replies cannot remove them, and additional markers retain their own original
research dates and expiry. Class/faction/profession eligibility and user map filters still apply.
Older disappeared markers can be recovered only from retained manual replies plus matching dated,
exact-build search/citation provenance. See [ADR 0031](docs/adr/0031-manual-chat-history-and-map-annotations.md).

Version 0.6.16 lets **Chat run while advice or navigation research is busy**. Chat keeps the selected
character's class, observations, goals, preferences and current plan. Its own answer and sourced map
overlay cannot replace the shared plan, reorder objectives or acknowledge pending gameplay events.
Only one Chat request and one advice/navigation request run at a time; each has its own reply and
recovery state. New saved goals or preferences prevent older work from replacing the current plan.

An explicit Chat request includes the current map and coordinates as **background context**, without
inserting them into the visible message. This is the Product Owner's authorized exception to the
earlier local-only coordinate boundary. It uses an already-decoded fresh location only while capture
is opted in; after three seconds it falls back to timestamped saved observations. The transient Chat
snapshot is not persisted. Movement/imports never request AI; strategic assessments and navigation
research still exclude coordinates. See [ADR 0029](docs/adr/0029-parallel-chat-and-background-location.md).

Assessments look ahead to a meaningful upcoming milestone and research useful prerequisite quests
while the player is already in a relevant area. Lower-level and low-XP stages can remain valuable for
story continuity, unlocks and rewards. Safe solo preparation and a later group activity are assessed
separately, with one route and budget and a brief explanation of what the current stage leads to.
There is no fixed zone/dungeon/level sequence or assumption that associated quests unlock dungeon entry.

Item-objective fallback text reports requirements, without assuming the item is collected from the
world. Those facts appear under Quests outside numbered travel steps. The advisor uses quest, recipe,
inventory and researched evidence to distinguish inputs, crafting and delivery; missing map pins do
not turn a crafting requirement into a collection trip.

The status row stays beneath the map only, with location on the left and consumption on the right;
the advice tabs use the full sidebar height. For **ChatGPT subscription (OAuth)**, consumption shows
the applicable quota window with the highest percentage used. Hover for all reported active-model
and shared Codex windows, their reset times and the last check. Window durations come from the
official helper, so the display can show a short-term, daily or weekly limit without assuming one
exists. These account-wide percentages include use outside this app, refresh every minute through
read-only account metadata, and never request an LLM assessment. Unavailable percentages remain
unknown; reset times do not establish permission to make another request. See the
[official quota protocol](https://developers.openai.com/codex/app-server/#6-rate-limits-chatgpt)
and the version-matched `rust-v0.172.0` helper schemas.

The local **LLM tokens** counter remains available when no subscription-usage reader is attached.
It totals reported consumption across characters and retains previously recorded history. Hover for input/output counts, cached input,
reasoning and tracking start time. Pending requests or missing usage reports show an unavailable
count or a lower-bound total (≥). Earlier requests cannot be reconstructed; this counter is not a
billing estimate. Reading the local counter never requests AI. No credentials are read or copied
to obtain either usage display; authentication remains owned by the official helper.

Advice derives one main activity sequence from each character's goals, observations and researched
evidence. Opportunistic objectives progress alongside that route. Profession materials needed for a
quest normally remain companion needs in Professions and optional gathering opportunities; they do
not create required numbered steps or block ordinary questing. A changed player focus or a real
dependency can promote an objective, with a reason. No fixed quest/character/profession sequence is
encoded. The provider keeps the same roles, order and timing across panels, pins and navigation.
Navigation checks every numbered action and stops before a coverage gap. The previous advice stays
visible while a response is in progress. Completed researched directions update independently of
remaining map gaps; retained older geometry is labeled **Previous route**. Quest-log row ordering
does not invalidate advice or cancel an authorized navigation handoff. See
[ADR 0041](docs/adr/0041-navigation-handoff-and-directions-publication.md).
Sourced local segments cover departure, transfer and destination maps. Permanent flight-node identity
preserves existing street access across label changes; overlapping neighbouring maps cannot introduce
stray route lines. Hearthstone callouts use the local casting origin and remain visible on parent maps.
See [ADR 0043](docs/adr/0043-sourced-map-route-continuity.md).
The last complete route remains in memory and on screen until a complete
replacement is ready. Retained navigation is labeled as previous and cannot automatically complete
stops. After restarting with an assessment pending, previous map coverage can be rebuilt locally
from the saved assessment, persisted location and valid sourced references; missing geometry stays
undrawn. Unchanged destinations reuse sourced coverage without another navigation research request.
Small animated indicators beside **Your next adventure** and **Navigation** identify the actual
active operation while the older content remains readable. Map clustering cannot undo the selected
quest order, and local fallback steps preserve opportunistic roles across imports and restarts.
See [ADR 0027](docs/adr/0027-shared-advice-sequence-and-navigation-coverage.md) and
[ADR 0036](docs/adr/0036-retain-advice-and-complete-navigation-during-updates.md).

The gold-framed reload icon at the bottom-right of the advice sidebar manually updates advice using
the latest imported context, including in full screen when the menu is hidden. It uses the same
request and recovery flow as **Assistant → Update advice** and is disabled while awaiting a reply.
The age beside it tracks the selected character's last completed assessment, including automatic
updates, and keeps counting locally. Hover over the age for its date and time.

Gameplay assessments now consider spending newly earned talent and Legacy points and earning suitable
Legacy rewards on the current route or at an upcoming level/skill milestone. The collector observes
committed point balances, allocated traits, bounded purchasable choices and positive point-reward
challenge criteria through supported read-only APIs. The advisor researches exact-client requirements,
accounts for account-wide completion, and combines suitable opportunities with the shared quest,
profession, travel and spending plan. Allocations appear in Gear, earning details in Quests or
Professions, and immediate actions in Next steps. Points are always spent manually by the player.
Update the addon through Settings and manually reload/login once to load the new collector code.
Existing automatic-advice and visual-context opt-ins and batching limits still apply; a local import
does not itself contact the provider. These changes have not yet had an in-game or authenticated
live-research check.

Travel assessments include a persistent Navigation itinerary alongside the shared quest, profession and gear plan. As suitable quests run low, the advisor researches the next appropriate area, first hub and timing rather than waiting for an empty log. Navigation compares walking, usable mounts, affordable flights, portals, boats, zeppelins, the **free Ironforge–Stormwind tram in either direction** and an available Hearthstone. Door-to-door comparisons include access walks, transfers, waits and the shared spending budget; unaffordable flights lead to a grounded walking/free-transport alternative. Unknown fares, unlocks and cooldowns stay conditional. Relevant flight-path pickups include researched coordinates, with conditional wording when discovery status is unknown.

The local navigation solver minimizes estimated journey time through the next three or four ordered advice actions on a current sourced road/transport network. The game supplies carried money, retained flight discovery and directional fare quotes; the LLM plans upcoming spending, the shared reserve and justified incidental detours. Manual travel reserves, access checklists and cooldown confirmations are retired. **Map → Enable pathfinding** is the single navigation preference. Turning it off hides route geometry and the **Navigation** tab, omits the large navigation schema/reference payload, and prevents separate navigation requests. Next steps contains gameplay objectives; directions have their own Navigation tab.

The plotted origin stays fixed between major changes and walking zone handoffs. Planned flight/boat/zeppelin/tram journeys retain their plot through intermediate zones and hand off in the destination area using supported taxi/vehicle observations or walking arrival evidence. Ordinary position updates move only the player marker and never request AI. A red ring identifies the road join; the painted X remains destination-only. Separate navigation research preserves the shared advice order and pending gameplay changes.

The embedded flight catalogue contains 71 public flight-point records, 69 sourced locations and 296 published direct connections. Its table source is build 70938 and its review/version provenance remains visible to the advisor: a newer observed build requires verification before relying on old facts. Reference locations never establish learned access. Current game quotes take priority over applicable list fares; unknown flags remain unknown. Addon 0.6.3 collects these supported observations and must be installed with consent and loaded by a manual UI reload/login.

Sourced map-local route segments draw as **thick red dashed lines**, independently of landmark/reference POI filters. An **X** marks the selected primary destination only on its own map, never a transfer or incidental resource stop. Networks bind to the exact client build, current advice and character goals, and expire. Missing connections leave an explicit coverage message or connected prefix instead of an invented shortcut. This is approximate reference routing, not a complete world database or live turn-by-turn tracking. Older exports keep flight discovery unknown; updating the bundled addon requires consent and one manual reload. See [ADR 0020](docs/adr/0020-researched-travel-navigation.md) and [ADR 0021](docs/adr/0021-local-affordable-navigation.md).

Questions, saved goals and selected character context can be sent through the ChatGPT subscription connection for AI requests. There is no separate sharing toggle; legacy sharing flags are ignored. Automatic advice, visual capture and visual context import remain separate opt-ins. See [ADR 0017](docs/adr/0017-provider-sharing-without-toggle.md).

## Current release: 0.6.21

Visual context recovery keeps incomplete full snapshots when newer partial deltas fill the bounded
receiver queue. Deltas still require their exact complete baseline and all packet freshness and
validation checks remain in force. This prevents changing partial transfers from repeatedly discarding
the recovery pages needed to import level, quest and inventory updates. Connection details show context
transfer status even while location packets are fresh, with separate context export/import timestamps.
The advisor actively researches applicable training at observed level/skill milestones and states
unresolved evidence gaps. This Windows receiver update does not require an addon update or UI reload.

Flight discovery now requires retained character-specific evidence from the player's flight window or a real reachable fare quote. Passive map markers and older unproven flags never grant access. Reviewed road coverage supports walking onward when a destination flight is unlearned; NPC references use the newest valid evidence rather than conflicting older cached copies. See ADR 0026 for the observation and migration boundaries.

Hearthstone context includes the game's bound inn, a bind-event map when observed, ownership from the supported Hearthstone API, observation/current time, cooldown remaining and ready-at time. Bind changes and observed player use enter the normal major-event pipeline; countdown ticks do not request AI. Navigation compares cooldown wait, cast and landing-side travel with other modes, can use a ready/soon-ready stone from the current location without inventing an origin road, and rejects cached routes to an old bind. Hearthstone bind and cooldown observations remain planning context; the Navigation tab does not show a separate Hearthstone clock/countdown box. A manual reload/login is required after the approved collector update.

General local navigation now follows sourced road/trail/access geometry on every covered map, using thick red dashes and a painted destination X. Unconfirmed shortcuts and independent historical route lines cannot bypass the common road router. Source coverage remains partial and travel times are estimates.

Visual location and context decoding now fits fractional display scales from the visible strip headers. Previously, a readable strip could still leave the map at its saved position when location cells were not whole pixels or context cells were not half pixels. The Windows-only fix keeps packet checksums, character matching, freshness limits and separate opt-ins. No addon update or UI reload is needed.

Map POIs now use original native game-inspired icons: quest !/turn-in ?, skulls for sourced combat destinations, gryphons for flight points, ore deposits, herbs, hearthstones, vendor coins, trainer books, dungeon portals, sailboats and zeppelins. Existing quest difficulty and gathering skill-up colors, area shading, route lines and numbered steps remain. Older quest pins without explicit combat metadata keep a quest symbol until refreshed research identifies their purpose; no rarity/campaign status is guessed. Icons scale with Windows DPI and their selectable bounds match their displayed size.

Trainer books, mailboxes and boat/zeppelin boarding stops appear only when selected in the current researched next steps. Class/profession restrictions still apply; generic, unrelated and cached-only trainers stay hidden. Advice chooses useful, affordable training along the shared route or a practical nearby accessible alternative, with reasons for necessary detours. Mailing considers a player-confirmed bank alt, suitable surplus and exact-version restrictions/costs; full bags alone do not show mailboxes. Travel pins identify the sourced departure and intended crossing, not a live vehicle. Training/inventory changes suppress service stops whose assessed need is stale. These Windows-side changes require no addon update or reload, and local map actions never request AI.

Gameplay assessments now consider carried bag capacity and contents alongside the shared route and budget. The LLM can prioritize making space before questing/gathering, combine vendor or auction-house stops with planned travel, use materials through learned professions, or suggest affordable larger bags. Purchase advice weighs the practical benefit against the current observed balance and reserves for upcoming repairs, supplies, training, travel and relevant mount/skill costs; cheaper solutions or waiting can take priority. The collector exports per-bag and total slot counts, binding, quality, stack capacity and observed per-item vendor prices; auction prices and sale income are not inferred. Loading these additional observations requires updating the addon and manually reloading once. Older exports without slot counts remain unknown rather than full.

Version 0.6.3 uses neutral quest actions based on observed objectives. An accepted quest or retained plan never proves the player has started it; 0/8 produces a concrete collection action. Older Dutch/English continuation wording is rendered neutrally without rewriting historical receipts. Current researched quest destinations supersede old cached alternatives; multiple locations in the newest set and separate quest phases remain supported. Quest-level bands are only screening: advice must also consider actual enemies, mixed camps, pulls and current gear. This Windows-only update needs no addon reload.

Version 0.6.2 sends the first complete visual baseline before prioritizing deltas and repeats the baseline before replacing it, so missed pages can recover. The footer briefly identifies old context, and actual automatic assessments show “Updating advice…”. Level-ups and quest turn-ins retain the existing 60-second sliding / 300-second maximum / 120-second automatic cooldown rules after context arrives.

The 0.6.1 equipment fix excludes the ammunition slot unless public APIs confirm ammunition use, treats item ID zero as empty, and exports readable slot names. Older Paladin slot-0 records must not produce missing-gear advice.

- Additional public observations: carried materials/consumables, learned spell-book entries/ranks, visible own-profession recipes and reagents, character-bank tabs, group composition and current instance. Bank/recipe data keeps its actual observation date when stale. Hidden spells, omitted recipes, account/reagent banks and unobserved attunements/access remain unknown.
- Dated, exact-client-build SQLite cache for researched map locations with observed search and matching citations. Entries expire after seven days; this is not a complete game-fact database.
- Persistent suitable objective order with sourced numbered destinations, objective-to-turn-in progression and shared provider planning. Quest completion/removal updates it locally.
- Character → Preferences: separate preferred solo and group roles, solo/group mode, challenges and maximum next steps. An existing shared role is retained in both role fields until edited. Retired session-duration, profession-priority and spending-limit settings are ignored when loading older preferences. Connection settings remain separate.
- Small cumulative changed-context pages are prioritized over complete recovery snapshots on the same compact visual strip. Missing baselines wait for recovery; coordinates never request AI.
- Chat input, saved-goal option and Send button appear only in Chat. Native Markdown renders short lists, **bold**, italic, headings and code without a browser engine.

Earlier release descriptions below describe the implementation at that time. The current boundaries and regression coverage are documented in [ADR 0016](docs/adr/0016-context-plans-and-priority-deltas.md). After an addon update, manually reload once to load the new code. Initial context still needs one saved export; the opted-in visual channel then avoids repeated reloads while WoW is visible. Automated fixtures do not certify real-game API availability, transport latency or policy approval.

Run **AIAssistant.exe** on Windows x64. It includes .NET 10, SQLite, the lightweight WoW addon and the official Codex app-server for ChatGPT subscription sign-in. No installer, development tools, separate runtime or helper installation is needed.

## First use

1. Open the app and choose **Settings / Sign in**.
2. Keep **ChatGPT subscription (OAuth)** selected. Choose **Sign in with ChatGPT** and complete the official browser login.
3. Questions, saved goals and selected character context are sent through the ChatGPT subscription connection when requesting AI advice. Automatic strategic advice is a separate opt-in.
4. The addon can be installed/updated from Settings after confirmation. This deployment also supports an explicitly authorized command-line update.
5. In WoW, use **/ai export**, then reload the UI or log out. Select that character in Windows. General chat works before any game export.

Your existing ChatGPT subscription allowances apply. ChatGPT subscription sign-in is the only supported AI connection; API-key providers and their credential-entry/storage code have been removed. OAuth tokens remain owned by the official helper in Windows Credential Manager. There is no provider or billing fallback. See [ADR 0061](docs/adr/0061-chatgpt-subscription-only.md).

## Portable deployment

The only required distribution file is AIAssistant.exe. Writable runtime data is created in Data beside it; if that is not writable, LocalAppData/AIAssistant/PortableData is used. Existing automatic-advice and visual opt-ins are preserved; the retired sharing flag is ignored and omitted when settings are saved. Existing authentication profiles are referenced, never copied or read for tokens. Older provider selections are removed from settings; retired providers migrate once to the ChatGPT model defaults. Existing ChatGPT model choices, saved data and all automatic-advice/visual opt-ins are preserved. Migration makes no AI request and does not sign in automatically.

The official Codex app-server v0.172.0 is embedded, verified against its pinned SHA-256 and extracted automatically to Data/Runtime. It runs as a private child process for OAuth and ChatGPT calls. This exception to the earlier literal one-process goal was accepted by the Product Owner. The synchronization bridge remains inside the WinForms process. The helper requires no separate user installation, service or administrator rights.

SQLite stores character observations/history, pending events, acknowledged AI baselines, conversations and saved goals. Existing JSON state remains available for migration and is never deleted. Logs contain operational status and error types, not prompts, credentials or raw character exports. Moving the executable to another computer requires sign-in again. Legacy API-key files are no longer read or written.

**Help → Debug** opens local LLM monitoring for Chat, advice and navigation. Select an entry to inspect the sent instructions/context, returned response, observed searches, token usage, errors or retries. Filter by activity or errors/retries, follow the newest event, or copy a selected entry. Monitoring starts with this build; historical request bodies cannot be recovered. The separate SQLite debug history retains at most 500 entries and 32 MB, with explicit truncation after one million characters per entry. Authentication traffic, credentials, private model reasoning and transient captured Chat locations are excluded. Opening Debug never sends an AI request.

With automatic advice enabled, interrupted background work retries after a 120-second backoff when a supported pending event or authorized navigation ticket still needs work. Freshness, exact-context readiness, blocked-state checks, 30-second pacing and the 20-attempt hourly budget still apply. Interrupted-attempt identities remain in character history, and only successfully captured results acknowledge events. Explicit Chat is never automatically replayed. Recovery stays available for manual requests; an idle interruption or automatic retry wait remains visible in the footer.

## Transport and limitations

The supported full-context transport is **outbound SavedVariables**:

    WoW collector -> UI reload/logout -> saved context file
       -> internal Windows importer -> local state -> optional AI request -> Windows UI

Windows never writes game SavedVariables or addon response files. The installed TOC does not load legacy addon chat, batching or inbox files. Old source files remain in the repository for preservation/regression coverage, outside the packaged addon.

Coordinates/facing are sampled every second inside WoW. Full character sections are refreshed every 60 seconds and on explicit export/world entry, independently of the coordinate cadence. These are in-memory preparations, not timed disk writes: they reach Windows only when WoW saves on manual reload/logout. Timers create no gameplay event or AI request. Only meaningful event batches or explicit questions request advice; coordinates and local map layers never enter strategic context. No supported live outbound channel has been demonstrated.

Version 0.4.0 additionally includes an **experimental visual location prototype, disabled by default**. It is not policy-certified or verified in the real game. The addon draws a small location strip only after `/ai visual on`; Windows reads it only after separately enabling the visual capture checkbox in Settings. Local export must also be enabled. While opted in, Windows samples a small visible top-left game region once per second, validates fresh packets for an imported character and updates only the map. Images are discarded, never saved or sent to AI. No location packet creates an AI request or changes saved character context. After three seconds without a valid packet, the map falls back to the saved position. Keep the game visible and the strip unobscured; scaling/HDR/fullscreen may prevent decoding. Turn off the checkbox to stop capture and use `/ai visual off` to hide the strip. See ADR 0013 for protocol, privacy and validation boundaries.

The local addon journal retains the latest 10,000 major events, reports expired entries through /ai status, and never receives acknowledgements. Windows deduplicates by character/session/sequence, imports snapshots locally, computes section deltas against successful assessments, and retains pending events during provider failures or concurrent imports.

Windows automatic batching uses a 60-second sliding window, 300-second maximum wait and 120-second minimum automatic interval. Combat/NPC state is known only at the last export: blocked exports defer automatic advice; exports older than five minutes require manual assessment. Provider requests use immutable captured context and successful replies acknowledge only that captured event set. Uncertain outcomes require explicit Recovery before retrying.

General and per-character conversations work without starting WoW. Use **Keep as goals / character notes** to save preferences/handovers. **Assistant → Update advice** flushes known pending changes using the last exported observations. If an interrupted request requires recovery, this action opens the recovery confirmation and then submits the update when approved. Declining preserves the retry block and pending changes. The advice panel explains the blocked state; a successful refresh clears the update notice unless newer relevant observations arrived during the request. With automatic advice enabled, Windows also queues a stale assessment even when no gameplay event remains, then researches missing navigation coverage for the resulting shared plan. These requests retain the 60-second sliding/300-second maximum batch window, 120-second cooldown, recent-export and blocked-state checks. A partial research result is not repeatedly requested for the same captured plan, including after restart. Coordinate changes, map controls and local imports do not themselves request AI. Uncertain requests still require reviewed recovery. Closing the window shuts down the application and its hosted workers. There is no tray icon or hidden background mode. Minimizing uses the normal taskbar. Launching the app again requests a clean shutdown of the previous desktop and waits before starting its replacement; a shutdown timeout exits the new launch rather than starting duplicate workers. Interrupted requests retain pending changes and uncertainty. The official Codex OAuth helper may run as a child process when needed and closes with its owning app.

## Current collection coverage

Version 0.6.13 exports individually guarded statistics plus observed trainer offerings/costs, merchant
purchase/repair quotes and loaded results from manual auction searches through the existing Windows
context path. Bag counts, travel, talents/Legacy, bank and recipes remain included. Window snapshots
retain their original dates after closing, and collector version is exported to distinguish loaded
code from installed files. See [supported context export](docs/context-observation-export.md) for
coverage, units, source provenance and manual reload requirements.

The initial compatibility target is installed Forever 1.60.1.71139 / Interface 16001. Actual client version/build is collected at runtime. Identity, XP/rested XP, money, basic stats, quests/objectives/historical flags, equipment, carried inventory/capacity and location have collectors. Skills, reputation, spells, talents/Legacy, recipes, character bank, party, instance and travel have bounded or partial coverage. Bank and recipe observations retain their original dates when their windows close. Access, fares, cooldown readiness and challenge eligibility are not a complete verified database. See [the imported-context audit](docs/context-coverage-audit.md) for observed gaps and refresh requirements; implemented collectors do not establish that their current code has loaded in the game.

Gear advice compares equipped items with carried equippable items on gameplay assessments. Both retain observed instance links, stat tables and tooltips (damage/speed, effects and requirements), with per-field availability. Inventory includes non-equippable contents, stack counts and per-bag/total capacity; bank is separate and unresolved item details remain pending. The advisor uses confirmed fields from partial sections and gives constructive actions without routine missing-data caveats. Absent capacity does not imply full bags or justify an inventory detour. The advisor considers class/role, requirements, paired slots, weapon setups, binding and trade-offs; higher item level alone is not treated as proof. New/removed gear or resolved gear details enter the normal Windows batch; consumable stack changes and bag rearrangements do not create gear events. Advice never equips or otherwise operates an item. After updating the addon, reload to load it, then use `/ai export` and reload again to persist the new bag observations through SavedVariables; an already opted-in visual context channel can instead deliver a complete updated packet.

`character.moneyCopper` is the carried balance in copper (100 copper per silver; 10,000 per gold). Affordability uses that balance and the shared plan's justified upcoming expenses. The collector captures only after `PLAYER_ENTERING_WORLD` and freezes its last complete export at `PLAYER_LEAVING_WORLD`/`PLAYER_LOGOUT`. Disk saving does not recollect potentially cleared loading/logout APIs or refresh observation timestamps. Genuine zero money and empty equipment observed in-world remain valid; no heuristic replaces them with old values.

The addon detects login, quest lifecycle, level/equipment/zone changes, supported recipe/mount/spec events and observed profession/reputation milestones. It does not collect player chat, automate gameplay or bypass restricted data.

## World map and coordinated advice

Version 0.7.22 adds offline dungeon and raid floor references through **Map → Dungeons / Raids**.
Click a dungeon/raid entrance POI to open its map and the Selected POI tab. Shared entrances list
their choices under **Instances at this location**, where selecting one opens that instance.
The floor selector appears only for maps with multiple layers; boss markers open details directly.
The right panel includes a Forever guide link and boss tactics where available, while map and source
details stay in that panel. The first bundle contains 82 floor diagrams and 312 boss
positions. Existing supported instance observations can open the reference automatically; the
player's floor and position are never guessed. Floor browsing and boss selection are local.
Earlier Forever raid/Blackrock Spire references visibly retain their source build and uncertainty.
Missing floor images and boss positions remain unavailable. See [ADR 0065](docs/adr/0065-local-dungeon-and-raid-atlas.md)
and the [source manifest](vendor/maps/instance-sources.json) for coverage and provenance.

The app opens one combined map-and-chat window with a native second-screen map with 48 embedded Forever reference maps and 784 reference POIs, zoom/pan, F11 full screen, monitor placement, searchable layers, hover details, a parchment location detail view and optional source links. Personal-pin controls have been retired; startup removes saved personal pins without changing character history or researched POIs. Reference locations are not live sightings; some area centers are approximate. Game quest/area/flight POIs are exported through supported APIs separately from strategic context. Player position/facing appears only with valid coordinates for the exact selected UI map ID. Missing data draws no guessed player marker. A compact player footer stays visible; full diagnostics are in Help → Connection details. The opted-in visual channel supplies current position/facing.

One assessment supplies a continuous read-only quest briefing on a parchment surface. It opens with three or four useful next steps (fewer when appropriate), combining compatible stops, then adds short Quests, Professions and Gear paragraphs supporting that same story. General chat stays brief. Routing, training, dungeon/class prerequisites, deadlines and spending use a shared priority/budget; separate trips need a reason. Sources are interpreted directly, with an optional Sources link beside the briefing when citations exist. The Assistant menu contains Update advice, navigation research and Recovery; the redundant General chat, Saved context details and Research sources entries are removed. Researched map pins require observed research and matching citation provenance. No position, map/filter interaction or POI-only export starts an AI request. Older saved advice remains readable, using up to four retained quest actions until the next assessment supplies the new opening.

Profession layers require confirmed skills. Gathering nodes additionally require reliable required-skill and no-skill-up thresholds for the client version: orange means skill-ups possible, yellow means no gains at the node threshold or current training cap. Ineligible/unknown nodes are hidden. There is no bundled comprehensive gathering-node database: those pins come from grounded strategic research with sourced thresholds. Faction/class/level restrictions are applied where supplied; reference flights with unknown faction are hidden. Empty filtered layers do not prove resources or opportunities are absent.

Scripts / Macros has been removed. The addon only observes supported context and exports it outward. No commands, AI replies, scripts, macros, acknowledgements or gameplay input go back into WoW. Existing script suggestions and results are ignored. An explicitly requested addon update backs up and removes the retired diagnostic files; manually reload/login afterward. See ADR 0032.

The 0.4.1 decoder supports enlarged display cells through 32 pixels. A separately authorized live test on the user's setup verified changing positions/facing and the map overlay at roughly one update per second; both controls were explicitly enabled for that test. This is distinct from the automated tests and does not establish Blizzard policy approval. Other display/fullscreen/HDR configurations remain unverified.

## Focused map workspace (0.5.0)

The main window keeps the map visible beside the read-only Next steps briefing. Chat contains conversation history and the typing box; Navigation and Selected POI have their own tabs. Enter sends; Ctrl+Enter adds a line. Use Keep as goals / character notes to remember a preference for the selected character. Controls, sources and diagnostic details are in menus. Map layers/filters are saved per character, including disabled Landmarks. Divider proportions, the selected sidebar tab, window size/location, monitor, maximized state and F11 fullscreen state are also saved per character and restored when switching characters or restarting. A disconnected monitor falls back to the primary screen, with window bounds kept inside its working area. These local view changes never request AI. Marker movement/facing uses a short local interpolation; capture remains once per second and animation stops when settled.

New-quest guidance prioritizes sourced destination/search-area pins and short actions. POIs can be points, shaded areas or route lines; approximate search halos are schematic, and route vertices require sourced locations. General chat stays conversational. Panels omit rejected options and non-issues; warnings address actual observed problems. Existing older advice is refreshed by the next assessment.

The optional compact visual context channel can import quests, equipment, money and other collected sections without repeated reloads. It has a separate Settings opt-in and reuses the existing sharing/batching consent. After installing the updated addon, manually reload once and enable /ai export plus /ai visual on. Keep the game/strip visible. Compressed pages transfer complete snapshots, typically over several seconds; capture images are never saved or sent to AI. Position/facing stays a separate one-second stream. Completing quest objectives prepares a new context snapshot and major event separately from quest turn-in. Only meaningful event batches or explicit questions request advice; minute refresh and movement never do. SavedVariables remains a fallback. See ADR 0014 for bounds and limitations; Blizzard policy approval and the new compact display configuration require separate verification.
Gameplay assessments also consider changing the Hearthstone bind when quest focus shifts to another hub. Advice names a researched eligible innkeeper, explains the benefit and fits the manual binding interaction into the shared journey when justified. A proposed bind never replaces observed binding or cooldown evidence.

## Build, test and publish

Named NPCs and destinations can also use native bracketed references in Next steps, Navigation and Chat. Links come from unexpired exact-client research pins, validated route nodes or dated bundled reference nodes, or explicit NPC entity links with an exact citation in observed research for the assessed client snapshot. Source-only NPC references can link without a known location; a link does not establish route coverage. Newer findings supersede older reference alternatives; equally current conflicting names remain plain. Hover and clicks reuse the native reference controls and do not request AI or web research.

Version 0.6.7 presents identified item and quest names in square brackets throughout advice and Chat. Brackets are added once as a display projection; saved replies, counts and literal code remain unchanged. Quest links use observed Forever quest IDs or a citation-backed quest source, with local quest-log hover details. No quest-specific lookup table or new hover-time network request is introduced.

Version 0.6.8 uses padded rectangular hover and click targets for each rendered line of item and quest links, including spaces and brackets. Targets follow wrapping, resizing and scrolling without covering the empty area between wrapped segments.

Version 0.6.6 adds a general item resolver across the briefing and Chat. Resolvable item references show names, native hover details and clickable Wowhead Forever item pages. Names and exact instance tooltips come from imported observations first. The existing Windows worker preloads missing public metadata for referenced item IDs and mentioned recipe outputs/reagents using Wowhead's Forever tooltip dataset; there is no hardcoded item-name list. Only item IDs/dataset parameters are sent for these public lookups. Results are cached for seven days under the current client version/build. Hover itself is local and requests neither AI nor HTTP. Unavailable details remain unavailable; observed instance stats take precedence over base-item references. Closing the app also cancels reference lookups. See ADR 0019.

Version 0.6.5 shows the latest gameplay acknowledgement beside the quest briefing, so completed quest and equipment actions are visible without opening Chat. When imported quest or equipment observations differ from the last assessed snapshot, Windows hides affected saved details and old narrative steps and uses the updated local objective plan pending reassessment. This presentation check does not edit historical replies, acknowledge pending events or request AI. Completed personal upgrades and quest delivery materials remain separate in provider instructions.

Version 0.5.1 adds conservative quest colors and solo priorities: orange at 2–3 levels above the character; red at 4+ or for elite/group objectives. Yellow is around your level, green is lower, gray is unknown. Hover shows level/group details. This applies to points, areas and paths; the planner receives the same classification and favors suitable solo objectives. Reload the updated addon once to add observed group/elite metadata; existing exported levels already support level coloring.

Development only requires the .NET 10 SDK. User machines do not.

    ./scripts/Prepare-BundledAssets.ps1
    dotnet build AIAssistant.sln -c Release
    dotnet test AIAssistant.sln -c Release
    ./scripts/Publish-Portable.ps1

The preparation script downloads the pinned official helper and verifies its release digest. CI builds/tests and uploads the single executable plus checksum. No GitHub remote or release exists in this checkout; publishing here means local portable publishing.

Automated tests use fake providers, a Lua interpreter, SQLite and real filesystem imports. They do not prove the game client has loaded the addon or that a real research request succeeded. The executable supports --smoke-test, --diagnose and --report <absolute path> for non-secret deployment checks. --diagnose checks account metadata/models and export parsing without sending inference requests. Never call an unsigned-out or consent-disabled installation fully connected.

See docs/adr/0006-portable-collector-mvp.md and docs/compatibility.md for boundaries and sources.

Portable updates must close AI Assistant first. Never rename or replace an open single-file executable. The app holds its executable immutable, and the publishing script stages and smoke-tests a new build before replacing a closed target. Version 0.2.1 fixes the interrupted-bundle sign-in crash; see ADR 0007. Version 0.6.4 removes tray/background mode: closing the main window shuts down the app.

Version 0.2.3 also embeds the official Codex tool-runtime companion required by code-mode-only models, so subscription web research needs no separately installed tools. The helper may start its own companion child process. Shell, app integrations and browser/computer control remain disabled. A live subscription check observed a real web-search completion and a Blizzard source citation. The verification command now fails if search/citations were not observed. Chat controls: Enter sends; Ctrl+Enter inserts a new line.



Map browsing supports a small, font-height **Player location** compass icon to return to the character's observed map and fit the full map in the viewport without recentering on the marker. **Right-click** moves city → region → continent → Azeroth; click a labeled region or major city to open its map. Browsing stays local and does not request AI or recalculate the retained journey. The same sourced route geometry is projected and clipped across map levels, without inventing inter-map connectors; the destination X remains on its own map. Navigation frames are pinned to Forever 1.60.1 build 71139 and require a matching imported client key. Overlapping map frames have separate labeled links. Zephras Isle has a selectable world link but no invented world placement. No addon update is required.
