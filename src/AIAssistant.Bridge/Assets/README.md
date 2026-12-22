# Application icon

`AppIcon.png` is the transparent source artwork generated on 2026-12-03 with the
built-in image generation tool. It is an original fantasy companion emblem, not
an official game application icon.

`AppIcon.ico` packages 16, 20, 24, 32, 40, 48, 64, 96, 128 and 256 pixel PNG frames.
Regenerate it from the source with `scripts/Convert-ApplicationIcon.ps1` on Windows.
The executable resource and themed windows use the same icon; no loose image is
needed beside the portable executable.

The 0.7.12 revision enlarges the cyan AI stars using the built-in image editing tool.

## Star enlargement prompt

Use case: precise-object-edit. Image 1 is the edit target, the current Windows application icon. Enlarge the three cyan four-point AI stars so the AI accent reads more prominently at small taskbar sizes: make the large star about 25% larger and the two small stars about 35% larger. Keep the three-star cluster at the upper right, spaced clearly, overlapping the rim a little more. Preserve the golden W, blue circular medallion, gold rim, existing bevels, lighting, colors, overall identity and transparent outside background. Adjust star positions only as needed to fit all three complete enlarged stars within the same square canvas without clipping; do not shrink the medallion or W. No added elements or text. The only visible change should be slightly larger, more prominent AI stars.

## Prominent AI stars revision (0.7.14)

The built-in image editor substantially enlarged all three cyan stars so the AI
accent remains prominent at desktop and taskbar sizes. The edit prompt was:

Use case: precise-object-edit. Image 1 is the edit target, the current Windows icon. Make the three cyan four-point AI stars MUCH BIGGER and unmistakably prominent: the main star should be approximately 55–60 percent of the entire icon width (currently about 42 percent), and each of the two supporting stars approximately 23–25 percent of the icon width. The AI star cluster should be a strong co-primary symbol with the golden W, clearly visible at 16–48 pixels. Expand the main star leftward and downward over the medallion and let it overlap the upper-right part of the W if needed. Keep the two supporting stars clearly distinct and fully visible near the upper right, repositioning them just enough to fit. Preserve the same golden W, circular gold rim, rich blue enamel center, bevels, fantasy craftsmanship, palette and lighting. Keep medallion and W at the same size, with a transparent outside background and a square canvas. Do not clip any star. No added elements or text. This must be a visibly substantial enlargement, not a subtle adjustment.

## Original generation prompt

Use case: logo-brand. Asset type: Windows application icon for AI Assistant, a WoW:Forever companion. Create one polished compact fantasy game emblem: a bold sculpted golden W inside a thick antique-gold circular medallion, deep royal blue enamel center, with one large bright cyan four-point AI sparkle and two smaller cyan sparkles overlapping the upper right edge. Rich Warcraft-inspired high fantasy craftsmanship, strong simple silhouette, restrained bevels, crisp high contrast. Icon must remain recognizable at 16, 24, 32 and 48 pixels: thick shapes, minimal ornament, no tiny details. Centered single emblem nearly filling square canvas with a small safe margin. Transparent outside the emblem. No background scene, no app mockup, no text except the central W, no subtitle, no watermark. This is a new companion app mark.
