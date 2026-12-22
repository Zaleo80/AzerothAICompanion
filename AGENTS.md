# AI Assistant development

Stay on .NET 10 LTS for development, tests and releases. Skip .NET 11 STS.
Reconsider the target framework with the Product Owner only after the next .NET LTS release.

ADR 0124 supersedes the earlier manual-only public resource startup rules. After the
once-per-launch revision check, automatically fetch only detected public data updates
in a compact progress window with Skip. Close on success, continue after failures and
show only failed resource names with Close and a reference to About → External updates.
Keep that full manual view and its diagnostics. Preserve validation, evidence, no retries
and all software, addon, game interaction and inference boundaries.

ADR 0096 records the Product Owner's storage authorization: use stable per-workspace build/test
output outside OneDrive, check a 20 GiB temporary-output budget, clean inactive marked stages and
disposable caches safely, and retain only the current and previous portable packages. Keep source
archives and original compact build/smoke/failure evidence separately. Never sweep player Data,
source, Git, unmanaged directories, linked targets or running/leased executables. Use scripts/Build.ps1
and scripts/Publish-Portable.ps1; do not create new per-change bin-* or .artifacts output directories.
Direct Release build/test commands use the same managed output and storage gates. Existing
installations are preserved; updating them still requires staging, smoke checks and a closed target.

ADR 0092 records the Product Owner's compact advice and batching authorization: send effective
intent, current accepted planning and compact observation summaries, using immutable local lookup
tools for details. Keep original evidence locally. Share exact domain enums between provider schemas
and validation. Persist failed major-batch identities and do not automatically retry them unchanged;
retain pending events and prior guidance. New supported major events and explicit manual actions
retain readiness, quiet-time, pacing, recovery and budget boundaries. Bundle quest-hub changes after
15 seconds of quiet, without forcing a request in the middle of continuous interactions.

ADR 0091 records the Product Owner's relative-balance requirements: hide numeric weights in the
onboarding balance/review, keep every retained goal positive, cap the strongest at twice the weakest,
and use compact game-styled red-knob sliders with stable scrolling. Preserve exact feasible locks;
incompatible locks require explicit unlocking. Persist the relative-balance boundary for later edits
and adaptation. Sliders and scrolling remain local; only Done saves the onboarding draft.

ADR 0090 records the Product Owner's semantic goal-duplication correction: automatic onboarding
analysis reconciles the complete current goal set by intended outcome, using explicit bounded identity
claims from the existing provider request. Replace append-by-title behavior; preserve original wording,
combined importance, exact lock boundaries, exclusions, distinct ambitions and final-Done persistence.
No vocabulary/quest/class-specific deduplication rules or additional inference trigger are authorized.

The Product Owner subsequently authorized ADRs 0088 and 0089: replace the seven-stage onboarding
with Describe, automatic Analyse (including complementary goals), Your goals (add/remove), Balance,
Your companion (Proactive and Automatic defaults), and Done. Use one description, character-only
scope and initially included candidates; save only on Done. Reopening Preferences uses the current
profile. Character exposes only the selector, Preferences and Advanced settings. ChatGPT contains
Settings / Sign in; Help contains only About and Debug. Remove the coordinate grid. Automatic advice,
Windows visual capture and visual context import are always enabled with no user switches. This
explicit authorization supersedes earlier opt-in/default-off preservation for these three Windows
settings only. Preserve other hard settings, per-character LLM controls, addon display control, one-way
collection, event triggers, pacing, evidence and all game-input restrictions.

The Product Owner subsequently authorized ADR 0087 and completion of Phase 1, including bounded
gameplay-based weighted-preference adaptation with selectable manual/suggest/automatic modes and
validated objective/preference proposal tools. Preserve hard settings, explicit opt-ins, character
isolation, locks, original evidence and all game-control restrictions. Proposal tools are allowlisted
and request-owned; they never execute arbitrary code, files, SQL or HTTP or operate the game.
The onboarding wizard must present exactly this sequence: Describe; Quantify; Extend; Balance;
Companion behaviour; Adaptive intelligence; Review & finish. Quantification and complementary-goal
review are separate stages; suggestions require confirmation, balance totals exactly 100%, and final
save reviews the complete profile. This supersedes conflicting Phase 1 exclusions in ADRs 0062/0078
only within ADR 0087's bounded authorization. Existing installations retain their opt-in settings.

The Product Owner subsequently authorized ADR 0080: every portable release includes validated
public-reference snapshots for all seven supported components, including fishing, so a fresh
installation needs no initial resource fetch. Prepare and verify these as release inputs; do
not rely on the developer's local cache being present on a player's machine. Preserve original
source builds, hashes, dates, source snapshots and attribution; unknown publisher builds remain
unknown. Keep downloaded current/previous generations and prefer newer valid collected data.
This supersedes ADR 0077's lack of bundled fishing data only. ADR 0079's metadata-only startup
checks and explicit later fetching remain unchanged. Never bundle private player data.

The Product Owner subsequently authorized ADR 0079: cheaply check the revision of every
supported public-data component once per executable launch. The original three components
were not an exhaustive list. Read bounded revision metadata only; never collect reference
content automatically. Open Updates & compatibility only for actionable availability or
revision changes, and let the player explicitly fetch or ignore until the next launch.
Unknown publisher revisions remain unknown. Preserve cached content, original evidence,
consent and one-attempt/no-retry boundaries. This supersedes ADR 0071's automatic content
fetch and ADRs 0075/0077's exclusion of newer public components from startup checks. Software,
helpers, codecs and addons remain application-release components without self-update.

The Product Owner subsequently authorized ADR 0078: existing authorized AI requests may use
bounded read-only local game-data tools for imported reference assets and selected-character
observations, including POIs, fishing samples and dungeon/raid bosses. Preserve original source
builds, hashes, timestamps, expiry, eligibility and character isolation in one immutable view per
request. Replace broad automatic reference payloads with a compact index and on-demand lookup.
Only allowlisted data functions may answer client tool calls; no arbitrary files/SQL/HTTP,
updates, capture, game interaction, new inference trigger or consent change. Map output remains
the existing validated structured marker/journey pipeline. Private instance floor metadata can
be queried without becoming outdoor coordinates, terrain or completion evidence.

The Product Owner subsequently authorized ADR 0075: world map artwork, dungeon/raid maps
and the public flight catalogue can be checked and fetched from Updates & compatibility
without an EXE release. Use bounded public source reads, a bundled raster decoder, validated
atomic local generations with previous/bundled fallbacks, and original source-build labels.
Read published atlas JavaScript only as a literal JSON assignment, never execute it. Retain
public source snapshots, attribution/licences, stable floor identities, faction/class limits,
and the distinction between public flight facts, learned unlocks and current game fares.
Opening the form or fetching these components never requests AI, changes opt-ins, updates
software/addons, or broadens automatic startup polling. This supersedes ADR 0073's
application-release-only restriction for these three data components only.

The Product Owner subsequently authorized ADR 0074: login restores the last SavedVariables
context and must not itself trigger AI advice or navigation research. Retain a non-priority
loaded lifecycle marker so an active character cannot be mistaken for a final logout snapshot.
Group roster changes and dungeon completion also do not trigger advice or navigation research;
retain their observations without promoting location to dungeon-completion evidence. Dungeon
quest changes use the ordinary quest triggers. UI reload, logout, other major gameplay events
and explicit manual actions retain their existing triggers, deduplication, context readiness,
consent and pacing boundaries.

The Product Owner subsequently authorized ADR 0073: add an Updates & compatibility window
under About with the observed game build, external component versions/source builds, source
links, compatibility and update availability. Give each supported public-data component a
separate check/fetch action using the bounded public updater and coherent atomic generation.
Keep availability-check timestamps separate from reference and character evidence. Bundled
software/artwork remain application-release components; this adds no executable/helper/addon
self-update, AI request, game interaction, automatic retry or consent change.

The Product Owner subsequently authorized ADR 0072: retain confirmed character flight-point
unlocks across compatible WoW:Forever patch/build changes within the same major/minor version.
Apply this in both the addon SavedVariables cache and Windows persistence, migrating existing
proof without renewing its original observation timestamp or source client/build. Preserve
character isolation; passive/unknown discovery flags do not become learned access. Fares remain
exact-build observations and are discarded across build changes. Major/minor, unsupported-flavor
or invalid client changes do not reuse unlocks. This creates no new AI trigger or consent change.

The Product Owner subsequently authorized ADR 0071: check the public resources managed by
the map updater automatically once per application launch, in the background after a
supported character's client information is available. Compare public source revisions and
content hashes, use bounded conditional downloads, and activate a validated generation only
when its source data changed. Keep cached maps/routing usable during checks and on failure;
show nonmodal status and retain the manual update action. Never turn polling, character
switching or a failed check into automatic retry loops. This authorizes public reference
downloads only, without AI requests, game/addon changes, executable/helper updates or changes
to capture/import/advice opt-ins. Unchanged checks do not renew reference/observation evidence.

The Product Owner subsequently authorized ADR 0070: extend the same explicit public-map
update action to terrain and directed transport connections, independently of EXE releases.
Read bounded, immutable public source as data using managed code; never execute downloaded
Lua/scripts or require external runtimes. Validate a coherent terrain/transport/POI generation
before atomic activation, retain the previous generation on failure, and keep one immutable
dataset per local search. Preserve source build/provenance, GPL licences/corresponding source,
faction/class/learned-access requirements and all existing consent/inference/event boundaries.
This supersedes ADR 0069's display-only update scope. Route captions reuse identified transport
POIs instead of drawing duplicate icons at their separate walking-approach coordinates.

The Product Owner subsequently authorized ADRs 0068 and 0069: client build/patch changes
must not disable public POIs, map transforms or native routing. Major/minor mismatches
show an informational map notice without blocking use. Preserve original source versions,
integrity, character eligibility and private research/observation boundaries. Add an explicit
Map menu action to download bounded, validated public transport-marker coordinates and
zone POIs into a reusable atomic local cache, retaining the previous data on failure and
the bundled offline starting catalogue. No AI, addon change or game interaction is involved.
POI downloads do not replace terrain, transport topology or character unlock evidence.

The Product Owner subsequently authorized ADR 0067: use the exact last logout/reload SavedVariables
as the fixed visual-context baseline. Send only changed sections/maps and events newer than that
file; do not periodically transmit its full context or historical journal again. Repeat cumulative
updates for missed frames. The saved file is a structural anchor, never renewed observation evidence;
fresh packet/source limits, identity/session/hash/revision checks and original timestamps remain.
Require a matching saved export before the new collector's context stream can start. Use pinned
private LibDeflate zlib level 1 with the existing cooperative time budget, bounded .NET decompression,
and preserve all capture/import/advice opt-ins. No inbound acknowledgements or forced reloads/writes.

The main product goal is recorded in [docs/project-brief.md](docs/project-brief.md), confirmed by
the Product Owner on 2026-12-02. Treat it as the primary product intent for scope, priorities and
acceptance: a second-screen Windows companion for the player's whole WoW:Forever journey,
using the ChatGPT subscription, persistent human-described playstyle/goals/preferences and known
character context. Text advice paired with automatically plotted travel and key events on the map
is the key output. Preserve player freedom and the existing ADR evidence, consent, request,
progression/Chat separation and local restoration boundaries when realizing that goal.

The Product Owner subsequently authorized ADR 0064: explicit Chat may supply permitted scripts
or macros as reviewable fenced code blocks with a local Copy code action. This supersedes the
blanket generation refusal and removed copy presentation of ADR 0032 only. Copy writes solely
to the Windows clipboard on player activation; the application never executes, stages or sends
code into WoW. Keep the removed Scripts / Macros tab, settings and addon inbound channel removed.
Preserve literal snippet content and exact-client research, EULA, protected-action and anti-cheating
boundaries. Copy/rendering creates no inference or gameplay event acknowledgement.

The Product Owner subsequently authorized ADR 0062: infer scoped memory from explicit player
statements in existing Chat requests, distinguishing lasting preferences, temporary session
constraints, active goals and incidental questions. Preserve original wording and supersession
history in local SQLite; validate scoped changes before saving and never infer preferences from
gameplay behavior. Optional onboarding clarification edits a private reviewable draft until the
player saves it. Memory edits never change explicit application settings, observations, completion
or the current progression plan, and memory maintenance never requests inference on its own.

The Product Owner subsequently authorized ADR 0061: retain only ChatGPT subscription sign-in.
Remove all other provider options, API request adapters and API-key entry/storage code. Migrate
retired provider settings once to ChatGPT model defaults while preserving existing ChatGPT model
choices, saved data, authentication profile references and every automatic-advice/visual opt-in.
This supersedes earlier optional API-provider authorization. Never fall back to API billing.

The Product Owner subsequently authorized ADR 0060: put selected travel context directly on
the map, anchored to sourced departure/arrival endpoints, and remove the separate travel strip.
Use a compact destination caption and reciprocal departure/arrival map links. Omit repeated
icons and detailed prose from the boxes; preserve identities, fares and waits underneath.
Off-map endpoints remain named and locally navigable, never plotted at invented positions.
Preserve selected-route, previous-route, observation, consent, source and completion boundaries.

The Product Owner subsequently authorized ADR 0056: a missing flight fare does not exclude
a learned, otherwise eligible taxi/flight from local routing. Show a fare only when known; preserve
the unknown total and budget only the known subtotal, without inventing a free fare or
confirming total affordability. Known quotes still enforce the shared budget. Missing fares
alone never request inference; access, faction/class, source/build and cooldown checks remain.

The Product Owner subsequently authorized ADR 0055: general transport directions cover all
bundled flight endpoints and supported transport modes. Resolve service names from current
observations and applicable owned research, falling back to sourced endpoint/region names.
Advance travel guidance locally from fresh observations, preserve the current connection during
observed transport, and pause at interaction stops without completing their quest/checklist.
An already-published in-memory itinerary continues locally while assessment is pending, labelled
previous; cold-start historical drawing still requires explicit refresh. Keep Chat progress separate.

The Product Owner subsequently authorized ADR 0054: show the selected route's next transport
destination, departure, verified arrival identity and fare in a wrapping strip above the map.
Hover-only travel directions are insufficient. Keep the existing layout and removed Navigation
tab; derive this display locally from the same selected route without requesting inference.

The Product Owner subsequently authorized ADR 0053: use pinned, exact-build Shortest Path Forever
data for native local pathfinding, with GPL licensing, corresponding source and About credits.
Keep the existing map/parchment UI, remove the Navigation tab and put local route refresh in the
map's upper-right corner. Native geometry and directions use one solver; provider work researches
missing destination/transport facts, never repairs native terrain gaps. Refresh may explicitly draw
the retained itinerary while assessment is pending, labelled previous and unable to complete stops.
Configure 1–10 main next steps per character, default 5, superseding ADR 0030's fixed maximum.
Persist next-step checklists separately from observations: auto-check only supported quest-phase
confirmation, allow manual completion, and never treat manual confirmation as a game observation.

The Product Owner subsequently authorized ADR 0050: finish navigation from the final assessed
logout snapshot with the game closed. Use dated, exact-client bundled public map images in a
separate navigation reference channel and one paced, budgeted repair within the same immutable
job. Never create new work from missing coverage alone. Derive plotted paths and usable directions
from the same local solver; preserve raw research and conditional future quest phases. Saved
planning cannot establish live arrival or quest completion. Preserve consent, source expiry and
the executable lease; application close/restart for this deployment is explicitly authorized.

The Product Owner subsequently authorized ADR 0048: Next steps and Navigation show elapsed time
since completed content was displayed, independently of request and evidence timestamps. Keep
previous navigation prose readable while replacements are pending; this supersedes ADR 0045's
pending-prose hiding. Completed journeys still clear, and historical geometry still requires explicit
drawing. Polling, imports, failures and tab/character switches never reset the displayed result's age.

The Product Owner subsequently authorized ADR 0047: the Navigation parchment always shows the
progression route and has one Draw on map button for that route, without a route selector. Chat
reply buttons continue to draw their independent journeys. Drawing remains local and does not
request inference or change progression advice, completion, consent or route evidence.

The Product Owner subsequently authorized ADR 0045: automatically hide previous navigation text
and geometry, and clear travel directions when their plotted journey is completed. Keep sourced
route history for explicit Draw path restoration, including after arrival on the destination map.
Drawing is local, never renews evidence or creates provider work, and cannot complete old stops.
Current verified replacement directions remain available independently of map coverage. This
supersedes ADR 0036's automatic previous-route display and permits explicit restoration of a
previous cross-map route under ADR 0039. Preserve advice retention and all research/event boundaries.

The Product Owner subsequently authorized ADR 0039: separate navigation research and plotted paths
are needed only for journeys whose main next steps require leaving the player's current map.
Same-map steps keep destination markers and normal advice. Unresolved maps never authorize
automatic route research. Retire local-only navigation tickets without deleting saved research,
history or uncertainty; movement and map browsing cannot create a new ticket. Cross-map journeys
still reuse sourced coverage before research and retain local road segments on all relevant maps.

The Product Owner subsequently authorized ADR 0036: keep the previous advice and last complete
navigation visible until complete replacements are ready. Label retained routes as previous,
keep them separate from current stop completion, and animate each title only during its actual
active operation. Unchanged destinations with usable sourced coverage never require new research.

The Product Owner subsequently authorized ADR 0034: login/loading, reload and logout snapshots
are also advice triggers. Preserve valid in-world observations during unload, coalesce lifecycle
and quest bursts, and retain exact-context readiness. The visual receiver polls at 250 ms inside
the existing opt-in/capture boundary, and recovery baselines repeat three times within freshness
bounds to recover missed pages. This supersedes ADR 0033's lifecycle exclusion.

The Product Owner subsequently authorized ADR 0033: automatic advice is triggered only by supported
major in-game events, with fifteen seconds of quiet for quest accept/turn-in/removal bursts including
related level gains. Routine imports, movement or staleness alone must not request AI. Automatic
navigation requires genuinely changed main next steps after a new advice result and reuses local
sourced coverage first; expiry/missing coverage alone never creates work. Show `Updating advice`
and `Updating navigation` separately for the actual active operation. Manual actions remain available.

The Product Owner authorized ADR 0030's counterproposal: independent event/change/recovery visual
channels, revision-matched context before inference, 3s settling/15s maximum bursts with 30s minimum
automatic priority/navigation pacing, and a persisted 20 automatic attempts/hour/character budget.
This supersedes uniform 60/300/120 timing for priority work only; routine work retains it. Preserve
all existing settings and opt-ins. Support at most five main next steps with local sourced-road reuse
before more research. No forced game file writes, game input automation or hard one-second SLA is added.

All code, comments, technical documentation and commit messages are English. The Product Owner determines scope and architecture. Reuse the existing collectors and provider logic.

The supported game remains WoW:Forever, latest retail version only. Do not target Classic, legacy expansions or other game versions. Keep supported API observations, research and sourced reference data matched to the current retail version and observed build; do not treat older-version facts as current without verification.

Wowhead remains one of the main public reference resources. Use its current retail content where relevant, verify version/build applicability, and preserve observed research and citation provenance. It is not the sole permitted source.

Application prompts must explicitly prohibit bypassing Blizzard's End User License Agreement (EULA), cheating and exploiting bugs. Do not recommend, facilitate or implement those activities, including workarounds for game restrictions. Keep all assistance within supported observations and permitted player-controlled actions. The Product Owner requested that these remain background behavior rules: do not append routine compliance or player-control reminders to replies. Use the supplied observations as the working context without routine live/saved/last-known or snapshot-age caveats. Preserve timestamps, provenance, uncertainty, capture consent and expiry in the underlying context; do not invent missing facts.

Use one general, context-driven approach assisted by an internet-searchable LLM for gameplay interpretation, research and recommendations. Do not hardcode quest-, situation-, character- or profession-specific settings, strategies, recommendation branches or prompt overrides. Derive advice from supported observations, the player's goals and preferences, and current researched evidence with observed search completion and citation provenance. Fix general reasoning and evidence handling instead of adding special cases for individual quests, situations, characters or professions. Public sourced reference data is allowed, including quest-, situation-, character- and profession-specific facts; retain source provenance and applicable freshness requirements. Reusable game API collection, local map/display rules and user-selected per-character preferences also remain supported. Reference facts must not encode fixed gameplay advice or replace general context-driven reasoning. Preserve existing consent, batching and local-only update boundaries.

The final product is one portable self-contained .NET 10 WinForms AIAssistant.exe with an internally hosted bridge, embedded SQLite and a bundled lightweight Lua collector. No installer, service, external .NET runtime, Node, Python or browser engine is required. The Product Owner explicitly accepted bundling the official Codex OAuth helper: it is extracted automatically and runs as a child process. Never claim literal one-process OAuth operation.

The primary connection is the user's ChatGPT subscription through the official Codex-managed OAuth flow. Let Codex own token storage and refresh; require its OS keyring and never read/copy token contents. The Product Owner additionally authorized optional API-key providers for other users. Those require explicit selection and billing acknowledgement; never switch automatically. Keys use Windows DPAPI.

The addon only reads supported game context, major events and coordinates and exports observations outward. No communication, AI responses, commands, scripts, macros, acknowledgements or gameplay input may be sent back into WoW. The previous approved diagnostic staging exception is revoked; Scripts / Macros functionality and settings are removed. Advice remains in Windows for permitted player-controlled actions. Addon installation/update still requires explicit user authorization and is package maintenance, never a runtime command channel. SavedVariables export requires UI reload/logout. Never claim live tracking or Blizzard approval. Never use process memory, injection, packet interception, automated input, botting or sandbox bypasses.

Windows owns preferences, chats, persistence, prompts, actual web research, citations, 60s sliding/300s maximum batching and 120s automatic cooldown. Coordinates are excluded from strategic context and never trigger LLM requests. Keep pending changes separate from immutable in-flight context, acknowledge only successful captured events and retain failures and uncertainty across restarts. Preserve distinct export/import/assessment timestamps.

User consent to addon installation is required. An explicit user request or --install-addon command authorizes the addon update; the normal UI asks. The Product Owner explicitly removed the provider-sharing setting: questions, saved goals and selected character context may be sent to the selected provider for AI requests without a separate sharing toggle. Ignore the retired allowContextSharing setting in existing files. Automatic advice, visual capture and visual context import remain separate opt-ins; preserve those choices during migration. Local imports and coordinate/display-only updates do not themselves request AI.

Build/test with dotnet build AIAssistant.sln -c Release and dotnet test AIAssistant.sln -c Release. Prepare pinned official helper assets with scripts/Prepare-BundledAssets.ps1 first. Tests use fake providers and temporary data; never make paid API requests or use real credentials in automated tests. An in-game smoke test and authenticated live research must be reported separately from tests.

Never rename, replace or publish over a running single-file executable. Keep its executable lease for the entire process lifetime. Publish to staging, run the published dependency smoke check, verify the target app is closed, replace atomically and then start a fresh process. UI rendering alone does not validate sign-in callbacks; exercise the actual buttons with fake OAuth/browser handlers in regression tests.

The Product Owner has now authorized native maps/POIs, a WoW-inspired theme and separate coherent Quests/Professions/Gear panels beside concise general chat. Map navigation/filtering/position/POI updates remain local and never call an LLM. Use supported game APIs and embedded sourced reference maps. Hide unconfirmed professions and ineligible gathering nodes; orange means skill-ups possible and yellow means none at the observed rank/training cap. Unknown skill requirements stay hidden. Research pins require observed search plus citation provenance. Prefer interpreted findings over routine links; optional sources remain accessible. Plan one route, timing and affordable budget across all panels, with explicit reasons for necessary detours. Update ADRs for transport, provider or deployment boundary changes.
Subscription search requires the version-matched official app-server and code-mode-host resources. Keep code-mode orchestration and standalone search enabled, while shell/apps/browser/computer/delegation remain disabled. Do not equate a successful chat or model-supplied URL with verified research; require observed search completion and citations for the live search check. Enter sends; Ctrl+Enter inserts a new line.

The Product Owner authorized a disabled experimental visual location prototype (ADR 0013), without claiming Blizzard approval. Both addon display and Windows capture require separate explicit opt-ins. Capture disabled means no screen APIs or game-process enumeration by the receiver. Use only existing unrestricted public observations and transient visible-region pixels; never bypass restricted values. Keep decoded locations in memory for map presentation only, expire after three seconds and fall back to saved observations. Tests use generated bitmaps/fake captures, never actual screen capture or AI requests. Deployment must preserve existing consent and leave the new prototype disabled unless explicitly enabled by the user.

The Product Owner subsequently enabled the visual prototype and authorized compact paged context transmission to avoid repeated reloads (ADR 0014). Context import is a separate opt-in, default false on migration; current deployment may enable it under that explicit authorization. Validate complete bounded packets before passing observations through the existing import/batching path. No AI calls for coordinate or display-only updates. Production opens one map shell; the latest Product Owner instruction places the composer, saved-goal checkbox and Send button only in the Chat tab. Controls and diagnostics belong in menus. Save map layer/filter settings per character. Advice is short actionable next steps, with grounded quest POIs preferred over walkthroughs; general chat contains no duplicated gameplay advice. Preserve the fallback and do not claim Blizzard approval.

The Product Owner authorized richer supported observations, an exact-build sourced-reference cache, persistent suitable objective planning, structured per-character preferences and priority visual deltas (ADR 0016). Closed bank/profession windows retain stale observations with their original timestamp; filtered recipe lists merge only positive learned observations. Cached references require observed research/citation provenance and expire; they are not a complete verified game database. Deltas require an exact complete baseline, bounded reconstruction and the existing import/batching path. Keep player goals coherent across the retained plan and all advice panels. Use native Markdown formatting for brief lists and bold key actions; no browser engine is added.

An accepted quest or retained recommendation is not evidence the player has started it. Prefer concrete neutral actions from observed objectives; zero/unknown progress does not justify continuation wording or a claim that no attempt was made. Quest-level bands do not establish encounter safety: consider actual enemy levels, mixed camps, pulls, class/role and current gear. Current researched quest destinations supersede older cached alternatives, while retaining multiple current locations and separate phases.

The Product Owner authorized parallel explicit Chat alongside serialized advice/navigation research (ADR 0029). Chat retains selected-character context, class, goals and preferences without replacing the active plan or acknowledging gameplay events. The Product Owner also explicitly authorized sending the current map and coordinates as background context on explicit Chat requests. This supersedes the earlier local-only coordinate/provider boundary for Chat only. Capture one fresh already-decoded in-memory location, or fall back to timestamped saved observations; never initiate capture, game enumeration or an AI request because of movement. Do not insert this background context into visible user messages or persist the transient visual snapshot. Strategic assessments/navigation remain coordinate-free. Preserve capture opt-ins, expiry, consent and separate per-request uncertainty.

Manual Chat and background assessment/navigation have separate persisted histories (ADR 0031). Never display internal work prompts/acknowledgements as player Chat or feed manual questions back as itinerary instructions. Chat receives current character/class/location, next steps and travel plans as background context; its narrow output supports conversation and sourced map annotations, not plan replacement. Explicitly requested Chat markers remain visible independently of active-plan membership and survive background research, subject to existing source freshness, eligibility and user filters. Keep their per-marker provenance and expiry; unrelated replies must not erase or renew them. Migrate known legacy internal request templates without discarding genuine manual turns, goals, settings or uncertainty.
