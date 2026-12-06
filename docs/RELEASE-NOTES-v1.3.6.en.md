# Eikura v1.3.6

- Fixed external subtitle styling being lost when subtitle cues were flattened into plain text. Primary ASS/SSA subtitles now use LibVLC's native subtitle renderer to preserve script-level fonts, colors, positioning, outlines, shadows, and related effects.
- Added common inline formatting support to SRT/VTT and WinUI overlay subtitles, including bold, italic, underline, strikethrough, font family, font size, and text color.
- Primary and secondary subtitle overlays now size themselves to their actual text content, remain horizontally centered, and are capped to the video surface width. Long cues continue to wrap.
- Applied the adaptive subtitle-width behavior to picture-in-picture so subtitle backgrounds no longer stretch across the entire surface.
- Added regression tests for SRT HTML formatting and ASS style / override-tag parsing.
- Updated product / MSIX versions to 1.3.6 / 1.3.6.0.

This version first provides a signed x64 acceptance package for installation and playback testing. Formal publication remains a separate release step.
