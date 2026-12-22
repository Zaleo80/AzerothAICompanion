# ADR 0037: Brightness-tolerant visual display and local arrival

## Decision

The Product Owner reported a missing player marker after changing brightness and requested
automatic adaptation across display settings and environments. They also requested that reaching
a destination hide its path locally without an LLM request.

The supplied screenshot contains transformed RGB values and clipped high nibble levels. The old
exact-color transport cannot recover information lost through clipping; restarting it does not
calibrate colors. The addon now uses binary RGB components at the two display endpoints. Six
primary/complement header cells identify each channel, establish its observed dark/light levels
per frame and reject insufficient contrast. Packet bytes, checksums, identity checks, reconstruction
bounds, separate channels, pacing, opt-ins and three-second location expiry remain unchanged.
No game graphics settings are changed and restricted observations remain unavailable.

Location has 96 data cells in one row. Each context channel uses 192 columns and 16 data rows,
with unchanged 1,024-byte payloads. The receiver accepts both new binary and legacy nibble
displays. Binary display requires the matching updated EXE; the updated addon requires a manual
UI reload. Decoded coordinates stay transient. No location or display change triggers research.

Capture still reads only an unobscured top-left region of the selected Forever window within
the existing explicit capture opt-in. The capture thread temporarily uses physical per-monitor
DPI coordinates, then restores its prior context. The bounded region adapts to window DPI and
never exceeds the client rectangle or 2,048 by 640 pixels. Missing decoded frames permit bounded
region expansion for game/UI scaling independent of Windows DPI; a working region is retained.
If an expanded discovery region overlaps another window, capture retries the smaller bounded
regions and retains the clear working size. Unrelated covered pixels outside the strip cannot
leave discovery permanently blocked at its largest size. The selected rectangle still passes
the existing visibility checks; an actually covered strip remains unavailable.
Receiver diagnostics count accepted frames and changed-position samples per reporting interval,
without writing coordinates or transient visual packets to disk. A native regression sends
successive generated walking frames through this overlap fallback, decoding, expiry cache and
map marker refresh; a saved position after reload alone is not validation of movement updates.
The map footer now places a red/green reception dot before the character/map/coordinate line.
Green requires a fresh validated location packet or an opted-in context page for the selected
character within the existing three-second freshness bound. Red means no fresh incoming data;
saved coordinates, repeated stale packets and AI/provider status cannot turn it green. The dot
has a hover explanation and accessible text, updates through the existing local refresh and
never starts capture, import or an LLM request. Existing opt-ins remain unchanged.
Its hover/accessibility text distinguishes incoming context with no usable position from
incoming coordinates. Fallback coordinates are explicitly labeled `Saved`, and a rejected
older fallback is drawn stale even if its ordinary saved-position age limit has not expired.

Location collection validates supported fields independently. Unavailable/restricted optional
zone, map-name, bind, facing or movement observations cannot discard otherwise unrestricted
map coordinates. Partial telemetry can draw a location packet only after its required map ID,
coordinate pair, timestamp and checksum validation succeed. Restricted coordinates remain
unavailable; no position is reconstructed from context pages, minimaps or restricted values.
Newer metadata on the same map is not a newer coordinate sample. Map presentation compares
same-map coordinates against their own observation timestamp while preserving the map-identity
barrier for a different map. This changes neither strategic context nor assessment readiness.
It does not capture minimized/covered
windows or bypass restrictions. Contrast loss, missing packets and failed checksums fail closed.
Universal operation where a display removes or obscures the signal is not claimed.

Map observations can include unrestricted positive [C_Map.GetMapWorldSize](https://github.com/Gethe/wow-ui-source/blob/forever/Interface/AddOns/Blizzard_APIDocumentationGenerated/MapDocumentation.lua) dimensions from the
observed client. Missing/restricted/invalid dimensions stay absent. A fresh same-map position
within two yards of a sourced current destination hides that stop's travel geometry in session
memory. Later legs remain. This is display arrival, not quest completion, flight discovery or an
interaction acknowledgement. Existing actual Arrival stops use the same narrow physical radius
instead of the former broad map fraction. No inferred map scale or saved stale position can
establish a new arrival. Fresh arrival can also hide retained historical route geometry, while
its previous-navigation label, directions and disabled completion remain intact. This is the
requested local display exception to ADR 0036's geometry retention. Shared roads remain visible
when later unfinished stops still need them. Settings, character history and provider boundaries
remain unchanged.

Windows API contracts: [temporary thread DPI context](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setthreaddpiawarenesscontext)
and [window DPI](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getdpiforwindow).

## Verification

Generated fixtures cover brightness, gamma, offsets, clipping, fractional scaling, changed cached
grids, all four channels, checksum damage, unreadable frames and legacy compatibility. Capture
geometry tests cover DPI from 100% through 800% and client clipping without screen capture or
game-process enumeration. Lua tests check display bit order, changed-cell writes, opt-in
preservation and optional/restricted map dimensions. Arrival tests cover physical distance,
freshness, wrong maps, missing scale, retained navigation and unchanged quest completion.
Build/test and published dependency smoke checks use fake providers and generated pixels.
An actual game smoke test and authenticated live research remain separate checks.
