# Eikura v1.3.7

- Fixed repeated subtitle element reconstruction on every playback-position update. Unchanged subtitle cues no longer recreate Runs, fonts, or brushes.
- Increased the default primary and secondary subtitle sizes and scale them with the video surface height. Picture-in-picture subtitles are also more readable.
- Moved playback-history persistence off the UI thread to avoid periodic JSON serialization and disk writes interrupting the player interface.
- WebDAV playback now trims the media cache group and enforces global cache policy after every eight written blocks, reducing read-path maintenance stalls.
- Preserved original ASS/SSA styling, content-sized subtitle overlays, and the existing WebDAV block-cache and read-ahead design.

This release focuses on subtitle readability, subtitle-rendering overhead, and WebDAV remote-playback stutter.
