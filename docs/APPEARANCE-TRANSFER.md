# Export or import appearance preferences

Open **Settings → Files → Appearance transfer**.

- **Export appearance** saves a small local JSON file. Choose a new filename;
  CtxDrop does not overwrite an existing file.
- **Review appearance import** reads the file and shows the old and new
  values. **Cancel** is the default. Choose **Apply appearance** to save.
  Reopen Settings to see the new selections.

The file includes only menu and window theme, drop-box theme, accent color,
glass tint opacity, and interface language. It does not include folders,
positions, hotkeys, tools, apps, automation, account or secret data, history,
or other settings. This is not a full profile backup.

Imports require a supported `ctxdrop.appearance/1` UTF-8 JSON file, up to
4 KiB. CtxDrop rejects unexpected or repeated fields, unsupported values,
and cloud-only, linked, device or network paths. It never runs commands
or follows links from the preferences file.

Import writes only the reviewed appearance values. It preserves the current
values of other settings, including fields from newer versions. If the
appearance changed before confirmation, review it again. The settings
file's formatting may change. Avoid editing the same settings profile
from another process during import.
