# Contextual desktop menus and floating-target sizing

Both desktop hosts render the same `ActionMenuTree` over the unchanged action registry. The tree is presentation metadata: it does not resolve private parameters, install tools, execute actions or perform file I/O. The flat CLI/MCP catalogs retain the same action IDs and execution contracts. Optional `DropAction.MenuPath` adds category keys without changing a positional constructor.

A genuine single input family shows operation categories directly. PDF opens with Extract, Pages, Convert, Optimize, Protect, Edit and OCR; PNG starts with Convert, Resize, Crop & Canvas, Rotate & Flip and Adjust. Output formats, presets and other variations stay in cascading submenus. Right-click an action to add it to Favorites. When an action can run on the current selection, it moves to the Favorites branch at the top, in pin order. It is not also listed under its usual category. Searching shows matching actions under their usual categories, and clearing the search restores Favorites. Unavailable favorites stay in their usual categories with the reason they cannot run. Mixed drops show only actual eligible families with distinct file counts; cross-family actions appear once with their complete accepted selection. Common File tools appear once, last, after a divider when contextual categories precede them.

Missing dependencies disable their action leaves inside the appropriate category. The Settings entry remains available for configuring tools. The menu does not ask for password files or replay saved private values while browsing. Category navigation never executes an action. A leaf uses the existing review, parameter, sample, execution, recovery and undo pipeline with its exact filtered input subset.

Compatibility action IDs remain callable through CLI/MCP, chains and presets. Where two IDs describe the same operation, the tree presents one canonical leaf. Favorites and recent-use marks resolve to that leaf without rewriting saved requests or changing either ID's output contract.

The selected leaf's body preview describes its effect and a tentative output example. It does not create folders, reserve an output name or inspect private parameters. Branch selection clears the example. Enter belongs to the focused control; category navigation cannot trigger a previously selected action.

The preview reserves a fixed 52-pixel area while browsing. A short prompt fills it until a preview is available. Updating or clearing its text never moves the categories, window or toolbar under the pointer.

For two or more matching files, ordinary actions with a declared per-file
output open **Review batch output**. It shows the accepted and skipped
counts from the files already detected, notes a known folder scan limit,
and lists configured destinations with up to five output examples. Existing
files are kept; a likely name collision may give an example ending in
_2, _3, and so on. Examples are not reserved and can change when the action
runs. Cancel does not start a job or save the options entered for this run.
Single-file, sample-first, and change-originals flows are unchanged.

For batches of TXT to Markdown, RTF, Word, HTML, or PDF, and for line
filtering, **Choose output folder** uses an existing local folder for this
run only. Review the updated output examples before selecting **Run**.
**Use Settings folders** restores the original route. Cancel creates no output
and does not save the folder. An interrupted run remembers its explicit
folder for resume; if it is unavailable, CtxDrop does not redirect the output.

The native regression check uses the test-only portable profile and an
aitools off-screen Windows desktop. Set CTXDROP_OFFSCREEN_NATIVE_TESTS=1
in the test runner's environment and filter for BatchOutputReviewNativeTests.
Do not run this check on a visible desktop.



`MenuContentEvidence.Inspect` performs bounded background inspection with cancellation and an aggregate read budget. Signature-based formats require matching content evidence; Office ZIP containers require bounded structural names. Extension-only binary claims, unavailable cloud-only files and unknown content retain safe file operations with an inspection notice. This is contextual eligibility evidence, not complete document validation or a hostile parser sandbox. The legacy detector and automation API remain compatible.

Windows uses native ToolStrip cascades, keyboard navigation and menu accessibility objects. Surfaces add restrained bevel/highlight details using the current system or saved theme. High contrast uses solid system colors. Native keyboard/mouse, physical display transitions and assistive-technology qualification are separate checks; an object role or screenshot alone does not establish accessibility.

A privacy notice can appear for an explicitly selected key, password database,
or configuration file. It is a hint from the file name only, not a claim that
the file contains a secret. It does not read the file, change the available
actions, or put the name in the notice. Review files before sharing results.
CLI and MCP dry runs include the same notice when a selected name matches.

## Example Trees

These selected branches use registered actions for one genuine PDF or PNG. Other contextual branches remain available. Missing dependencies disable their leaves. A narrow screen collects remaining contextual categories under More Categories before the divided File branch. Favorites stays at the top and does not move under More Categories.

```text
report.pdf
├─ Extract ▸ PDF to text / Embedded images / Comments and highlights / Form field names
├─ Pages ▸ Delete pages / Extract / Reorder / Rotate
├─ Convert ▸ PDF to images (PNG pages)
├─ Protect ▸ Add a password / Remove a password
├─ … other PDF categories
├─ ─────────────────────
├─ File ▸ Copy / Compress / Hash / …
└─ Icon footer: Copy | Move ▸ | Rename | Properties | Delete

image.png
├─ Convert ▸ AVIF / JPG / PDF / WebP / ICO
├─ Resize ▸ 50% / Fit 1920 / Fit 1280 / Custom / Thumbnail
├─ Crop & Canvas ▸ Crop / Aspect ratio / Trim / Square
├─ Rotate & Flip ▸ Clockwise / Counterclockwise / 180° / Horizontal flip / Vertical flip
├─ … other image categories
├─ ─────────────────────
├─ File ▸ Copy / Compress / Hash / …
└─ Icon footer: Copy | Move ▸ | Rename | Properties | Delete
```

The footer labels above explain the icons; the actual five buttons have no visible text. Tooltips and accessible names identify them. Rename is not duplicated in the primary menu. Favorite and recent-use markers stay on the action leaves, including those shown in Favorites. See [file management](FILE-MANAGEMENT.md) for review, checksum and destination behavior.

Actual Windows dark-mode screenshots: [PDF menu](images/menu-context-pdf.jpg), [PNG menu](images/menu-context-png.jpg). Colors follow the user's Windows appearance or saved overrides.

## Floating target

Ctrl + wheel over an unlocked Tile adjusts its longest edge by eight logical pixels per 120 wheel units. A shared bounded scale preserves rectangular proportions within integer-pixel rounding. High-resolution wheel fractions accumulate. Logical edges remain within the existing 64–1024 limits, rendered dimensions fit the working area, growth stays centered on the old target where possible, and the resulting clamped position is saved with the logical size. Plain wheel, a pointer outside the target, locked targets and Edge/Minimal styles do not resize.

The pure canonical `CtxDrop.Domain.FloatingTargetResize` helper is shared by both hosts. Windows reads the event-time Ctrl flag and cursor position from `WM_MOUSEWHEEL`; it does not alter global scrolling settings or register an input hook. Actual inactive-hover delivery depends on the operating system's routing. Physical Ctrl-wheel delivery and other monitor/DPI contexts require separate qualification.

`tools/NativeWheelProbe` verifies an owned hidden native form through real Windows wheel messages, size/position persistence, restoration, high-resolution/negative steps, lock/style/outside/plain no-ops and working-area clamping. It creates a private portable marker/configuration next to its own probe output, refuses existing state, creates no AppHost/hooks/watches, and removes that fixture state afterward. The observed local run used 96 DPI.

## Shortcut ownership boundary

Portable startup does not enumerate Send To or create a shortcut COM object. Explicit shortcut creation remains a deliberate Settings action. Nonportable chain synchronization only mutates links whose normalized target is the current executable, whose generated chain arguments match the chain filename, and whose description has the dedicated ownership marker or the recognized legacy description. Foreign, malformed, oversized and reparse-point links are preserved. The plain application link is never touched by chain synchronization. Manual creation refuses conflicting targets or unrecognized ownership instead of silently replacing another installation's link. COM link and shell objects are released on all normal/error paths.
