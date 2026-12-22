# Offline chat emoji assets

Run `scripts/Prepare-EmojiAssets.ps1` to reproduce the pinned assets. It is also called by
`Prepare-BundledAssets.ps1`. The upstream archive, Unicode data and license are SHA-256 verified
before use. The generated ZIP contains unmodified 72×72 PNGs with deterministic names/timestamps;
the catalog maps all 5,225 fully/minimally qualified, unqualified and component forms in Unicode
Emoji 17.0 to artwork and Unicode names. `sources.json` records upstream and generated hashes.

Twemoji artwork is CC BY 4.0, with its complete license in `LICENSE-GRAPHICS.txt`. The upstream
code license is in `LICENSE.txt` (no JavaScript is bundled or executed). Unicode data is covered
by `UNICODE-LICENSE.txt`. Attribution is also in the project README and third-party notices.
