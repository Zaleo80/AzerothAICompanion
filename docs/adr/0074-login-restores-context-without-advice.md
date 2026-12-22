# ADR 0074: Login, group and dungeon observations without new advice

Status: Accepted by the Product Owner, 2026-12-05.

## Decision

Login must not itself queue an AI advice call: the last logout SavedVariables already supplied
the saved context. This supersedes ADR 0034's login trigger. Group roster changes and standalone
dungeon completion must also not queue advice, superseding those triggers in ADR 0033. Dungeon
quest acceptance, objective completion/reopening, turn-in and removal retain the ordinary quest
triggers. UI reload, logout, other supported major gameplay events and explicit manual actions
retain their existing behavior.

On the first world entry after addon initialization, distinguish the supported UI-reload flag
from an ordinary login. A reload retains the priority `session_started` event with key `reload`.
A login records non-priority `session_loaded` with key `login`. Subsequent loading-screen or
instance transitions create neither event. Collection must be enabled for either marker.

Windows recognizes the loaded marker for lifecycle state, so a character that has logged in is
not treated as an unloaded final snapshot. The marker cannot authorize automatic assessment,
create a navigation refresh ticket, or renew saved observation/reference timestamps. Existing
journal deduplication preserves previously assessed logout events without replaying them as new
work. Genuinely pending, unassessed major events remain eligible under the existing rules.

Keep group and positively observed dungeon-completion facts as non-priority context/history.
Exclude `group_changed` and `dungeon_completed` from both the addon priority notice channel and
the Windows scheduling policy, including already-persisted events. Location can identify the
current dungeon for context, but neither a location change nor dungeon completion authorizes a
call; location alone never establishes completion. Ordinary context imports retain their existing
local-only behavior.

`PLAYER_SPECIALIZATION_CHANGED` also reports party/raid units. The collector admits only its
explicit `player` unit before refreshing collectors or recording `specialization_changed`.
Other-unit or missing-unit notifications cannot bypass the non-triggering roster boundary.
See the [event payload reference](https://warcraft.wiki.gg/wiki/Event:PLAYER_SPECIALIZATION_CHANGED).

Automatic navigation still requires changed main destinations after successfully applied advice,
a matching cross-map ticket and missing sourced destination/transport facts. Login creates none
of those permissions. No settings, opt-ins, game inputs, inbound channel or automatic addon
installation are added or changed.

## Verification

Lua-to-Windows fake-provider regressions distinguish login, reload and subsequent world entries,
preserve saved section timestamps and logout deduplication, and verify that login creates no
automatic advice/navigation work while actual quest events remain eligible. Fake-provider and
generated visual-packet checks verify group/dungeon events cannot schedule work or block current
navigation and that ordinary quest changes still trigger advice. Existing reload,
logout, readiness and source-boundary tests remain applicable. In-game verification is separate.
Walking plus party/raid specialization notifications is exercised through the Lua collector,
local imports and the fake-provider scheduler with zero calls; player-unit changes remain eligible.
