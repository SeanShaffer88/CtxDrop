# Roadmap

What's next for CtxDrop, roughly in priority order. Finished work moves to the [changelog](CHANGELOG.md).

## Next

- **Settings that can't be saved**: while `config.json` has errors, changes made from the menu (theme, pins, drop target position) are quietly not saved. Say so when a change is made, and offer to open the file.
- **Photo metadata**: image conversions drop EXIF data (camera, date taken, GPS, orientation). Decide per action what to keep: likely keep date and orientation, drop GPS unless asked.

## Later

- **Large text files**: stream line-based text actions (line endings, encoding, sort, count) so they aren't limited to 64 MB.
- **Big images in batches**: shrink images while loading for **Combine images** and **Images to PDF**, so many large photos don't need their full size in memory at once.

## Still to check by hand

These changes are covered by tests but haven't been tried in these real situations:

- Dropping a real OneDrive online-only file (tests set the Offline attribute instead).
- A LibreOffice conversion that runs into its time limit.
- **Find duplicates** timing on a large real folder.
- A full release build since the MCP Registry `server.json` was removed from packaging.
