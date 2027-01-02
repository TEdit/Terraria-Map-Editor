# TEdit 5 desktop UI migration

Use the WPF application in [src/TEdit](../../src/TEdit) as the reference for the Avalonia desktop application in [src/TEdit5](../../src/TEdit5). The screen inventory below describes the WPF target. The core acceptance path is **open a world, paint a tile, undo, redo, save a copy and reopen it**.

- goal: require 1:1 workflow and feature parity with WPF for beta. Keep the same items, commands, shortcuts, focus, visibility rules and file workflows on Windows, Linux and macOS. Avalonia can improve layout and interaction while retaining the visual density of the WPF editor.
- anti: ship clipped, squished, misaligned or badly spaced controls. Every action must remain reachable in compact windows, with translated labels and at fractional display scales.
- anti: preserve the prototype's document tabs, file manager, property grid, test styling or layout. Start with one active world per window, as in WPF.
- goal: allow the shell and game view to develop independently and work together through a small explicit interface.
- anti: implement rendering, camera math, texture loading or the game-view panel in the shell. Keep WPF working throughout the migration and retain the existing file formats.

## Current implementation

World Explorer combines local and tModLoader worlds, the configured Steam Cloud location, detected Steam accounts and up to 20 recent paths. Explicit roots win over autodetection. Listing and preview follow linked home directories such as `/home` pointing to `/var/home`, preserving the displayed world path. Explorer still skips file links and rejects linked ancestors for backup writes, deletion and cache cleanup. External paths are opened individually, so unrelated files from the same folder stay out of the list. Recovery copies and versioned backups do not enter recent history. The desktop profile stores these choices separately from WPF.

House Generator reads named rooms and roofs from the JSON next to a `.TEditHGSch` template. Generate picks independent room variants and synchronizes roofs by default. The zero-based controls edit the preview. Re-enabling synchronization applies the first roof's current variant to all roofs. Copy takes a snapshot. Save and Save As write the generated tiles to a regular `.TEditSch` file. Removing an entry from the list leaves the source files intact.

Find stores a bit per world tile independently of the first 1,000 result rows. Compact layouts keep the search options visible when the first hit is selected. The search includes full sprite and container footprints. The viewport gives this mask priority over the display filter until a new search replaces it or the user clears it. Find, Filter and material pickers resolve virtual IDs against the active world. Applying a filter remembers its mode and darkening amount. The custom background accepts a typed color or RGB sliders. Editor and local script clipboard operations honor the selected sprite styles.

Changing worlds in the same window keeps the clipboard list and selected schematic. The selection on the map, pending paste and undo history belong to the individual world. Clipboard entries retain the original mod and material names. The panel warns when the destination lacks a tile, wall or item mod. Paste remains available. It maps tiles and walls by name, skips unavailable materials and preserves the corresponding destination layers. Older schematics without material names cannot verify world-specific IDs, so paste skips those materials. In partially compatible cells, only present, compatible layers are applied. Missing item mods trigger a warning only.

Paint preferences include independent Pencil and Brush routing. Escape cancels an active route before leaving routing mode. Instant Paste follows the pointer and keeps the source available until cancelled. Each stamp is separately undoable. History lists edits newest first and keeps Open at position zero. Choosing Open undoes every edit and leaves the redo branch available until the next edit. Special Tiles supports item and prefix search and clearing tree decorations. The item picker shows the same preview, rarity tint, localized name and ID in the selected value and the results. Navigation preserves the draft until a click or Enter confirms the choice. The object list and inventory scroll independently so browsing slots keeps the chest name, selected item controls and Save and Cancel in place. Short object and Find result lists advance one row per wheel notch. The NBT panel follows document edits.

On both desktops, the Palette header lists the fields Replace can change. The Eyedropper preset controls sampling. Mask Options determines which tiles match. Active mask modes have an accent border. The tile and wall masks still apply when their placement controls are off. Choose Disable Mask to ignore a condition. To replace Gold Ore with Platinum Ore while keeping walls intact, select Platinum Ore and enable only Tile. In Mask Options, match Gold Ore and leave the wall mask off.

The sprite browser uses separate virtualized wrapping grids for sheets and styles. Both lay out cells from frame metadata and request thumbnails for visible cells. The sprite editor loads bundled and user overrides, supports drag selection, zoom and frame editing, and refreshes the current browser after save or reset. Desktop overrides use the shared mod configuration format in the Avalonia profile. Embedded sessions without a profile directory keep edits in memory. WPF and Avalonia share [special preview configuration](../../src/TEdit.Editor/SpritePreviewConfiguration.cs). Biome previews follow the cursor or a manual variant. Remove Tile With and Text Statues use the full sheet catalog, independent of the visible content version.

Replay checks for unsaved frames before replacing a document or closing. Failed saves keep the recording available for retry. Opening a new Pixel Art image clears the preceding conversion. Settings folder pickers prefer the configured directory. Language changes offer a restart in the standalone editor after the normal unsaved-work checks. The dismissible texture notice is visible only while startup work remains. A satellite test checks the shared labels and formatting placeholders in every supported locale.

The desktop shell uses one active world, a collapsible rail with all 17 sidebar entries, a custom World Properties form and contextual tools. The two apps share the panel catalog, world generation and resize logic, tile editing helpers, paste settings, color mode, editable frame model and version sorting. The Avalonia project links WPF language resources and portable source files. Run [Sync-AvaloniaIcons.ps1](../../scripts/Sync-AvaloniaIcons.ps1) after WPF symbol changes to refresh the Fluent and custom icon paths.

The Content Version menu after Help uses the [shared filter](../../src/TEdit.Editor/Configuration/ContentVersionFilter.cs) to limit picker and search results. Locking uses the loaded world's version. Unlocking restores the last manual release or Latest. Settings → Filter & Search controls the defaults independently for vanilla worlds (unlocked) and tModLoader worlds (locked). Mod IDs remain available. The choice leaves world data, save format and scripting catalogs intact.

Avalonia stores per-path overrides alongside camera position in its own `TEdit5/worldViewState.json` under application data. Path keys are case insensitive on Windows and case sensitive elsewhere. A preference without a camera position leaves the initial view at spawn. New, cropped and expanded worlds inherit the defaults and keep changes in memory until first save. Save As carries the active choice to the destination. Script loads and saves use the same document lifecycle. The viewport saves camera state on save, path change, detach and the existing three-minute desktop tick, even when recovery autosaves are off. WPF uses a 30-second interval.

Keyboard, pointer and wheel bindings use WPF action IDs and apply on Settings Save. The game host scopes pointer gestures so they do not steal input from sidebar lists or dialogs. Hold-to-pan requires a key or button. World edits use per-document history. Crop and Expand return a new unsaved document with a fresh history and require Save As. They reject unsupported modded and Windows Phone worlds. The UV editor stages changes until confirmation and records one undo entry. Sprite sheet metadata can be exported to a new JSON file.

The sprite browser, sheet editor, material buttons and search rows use [SpritePreviews](../../src/TEdit5/Services/SpritePreviews.cs) through the renderer's [AppTextures](../../src/TEdit5/Services/AppTextures.cs) service. Texture availability is independent of the installed directory shown in About. A source change invalidates the cache, refreshes attached controls and rejects results from earlier generations. Thumbnail requests decode sheets asynchronously. Recycled rows cancel pending requests and dispose their own bitmaps. The cache retains up to 4,096 crops within 16 MiB and one active sheet up to 8 MiB. The editor owns its open sheet separately. Both views map world UVs to texture coordinates for wrapped sheets. The editor supports zoom and selection, uses the WPF frame grid and detection algorithms, and can edit metadata when a texture is unavailable.

The shell owns selection PNG and Leaflet export destinations, progress and cancellation. The viewport supplies the export functions. Pencil and Brush support routed wires, and Fill, Hammer, Morph and Sprite use document history and dirty-region notifications. Both desktops reserve a fixed width for translated compass and depth readings and stack the status groups in narrow windows. Hovering keeps the viewport in place. Selection actions stay outside the horizontally scrolling tool options.

Loading validates the candidate before replacing the session. Interactive loads ask for confirmation when required. Unattended loads return a result without opening a dialog. Autosave tracks separate property and undo checkpoints so a recovery copy cannot clear the manual-save indicator. Backup and autosave sources require Save As. Local JavaScript and Lua commands share WPF engines, while MCP uses its own permissions and remains disabled by default. The desktop application starts its optional services only in standalone mode.

Local scripts use the WPF JavaScript and Lua syntax definitions. File operations validate replacement and overwrite decisions and rebind to the new document on load. Sprite APIs use the current world's unfiltered sheets. The interactive save prompt identifies the changed file in a world and its companion pair, including a deleted companion.

Compact horizontal sliders center their tracks after excluding the two unused Fluent tick rows. Regression checks measure thumb bounds at 100%, 125% and 150%. Settings sliders keep their value readouts and snap intervals. Saving a changed texture path switches the catalog. Settings → Paths can also request a rescan of the current Terraria and mod archives. Mod preview cache entries use archive, category and asset names because virtual IDs can change across worlds.

The standalone Avalonia desktop starts a local log before graphics initialization. **Help → Open Log File** shows version and runtime information, startup and shutdown events, graphics and texture cache status, world scan counts, operation outcomes and exception types. Paths, search text, world contents, credentials, exception messages and raw traces are excluded. **Help → Save diagnostic ZIP** uses the WPF session writer to export metadata and up to three 2 MiB logs for the selected session. Startup cleanup attempts to remove completed logs older than seven days and skips pending reports and linked paths.

MCP clients can dismiss the consent or load confirmation without accepting either. The localized consent dialog renders the bundled privacy policy on expansion without a network request. In the default deployment, Yes records local interest only and never authorizes transmission. A standalone Release deployment may supply the runtime configuration property `TEdit5.ApplicationInsightsKey`. A valid routing key requires a separate user decision tied to that destination and the current data policy. Legacy interest cannot enable delivery. Disabling reporting in Settings → Privacy and saving disposes the transport. The adapter makes a single bounded HTTPS attempt for an unhandled exception with an allowlisted category, numeric version, OS family and UTC time. It has no disk queue, retry or redirect support. Tests inject an in-memory handler. Deployment approval, regional ingestion compatibility and retention review remain open.

The bundled texture pack serves previews without an installed game. A partial installation can override individual sheets while the rest come from the pack. Vanilla and mod readiness each refresh attached previews. The selected world's mod maps supply the material picker entries. A missing mod asset leaves its preview empty. The player file model currently supplies vanilla item IDs only.

WPF and Avalonia isolate modded preview colors by world so browsing another world leaves the open document’s palette unchanged. Material pickers match localized names, English names and IDs. Down opens the list, Tab accepts the highlighted result and typing in the list resumes search. The Wire and Wire Replacement toolbars place red and green above blue and yellow. The Palette panel keeps the WPF sidebar order.

Special Tiles keeps each object’s draft when filtering or switching targets. Save commits the active draft and Cancel discards it. Chest Paste and Max Stack affect selected slots. Ctrl+A selects the whole chest. Collapsing the panel clears the viewport’s open-chest frame and keeps the draft. Enter stops adding sign lines at ten displayed lines, including wrapped text. Longer existing text stays intact. The editor can focus its target in the NBT explorer.

The player editor asks for confirmation when the open player file has changed or disappeared, or when Save As targets an existing file. Equipment and its dye share a clipboard separate from inventory and banks. Paste preserves the destination slot’s favorite flag. Local scripts use the same filtered selection copy helper as the editor clipboard.

Headless tests use the bundled pack by default. Set `TEDIT_TEST_CONTENT` to a Terraria Content directory for installed texture coverage. The test host creates a separate cache under its output directory. The modded round-trip test needs both Git LFS fixtures in `src/TEdit.Tests/WorldFiles`, `CalamitySmall.wld.zip` and `CalamitySmall.twld`.

The remaining parity review includes platform-specific settings, mod assets, optional reporting infrastructure and native startup, file and update dialogs. Verify the inventory below with the integrated renderer before marking beta ready.

## Main screen

Reference [MainWindow.xaml](../../src/TEdit/MainWindow.xaml), [code-behind](../../src/TEdit/MainWindow.xaml.cs), [App.xaml](../../src/TEdit/App.xaml) and [GlobalStyles.xaml](../../src/TEdit/Themes/GlobalStyles.xaml). Compare the same world and window size in both apps. Start at 1600 × 900 logical units.

```text
┌──────────────────────────────────────────────────────────────────────────────┐
│ TEdit icon · world / application title                       Window controls │
│ File   Edit   Layers   Plugins   Debug   Help                                │
├──────┬────────────────────────────────────────┬──────────────────┬───────────┤
│ File │ Context controls, horizontally         │ Minimap          │ Sponsor   │
│ Zoom │ scrollable as one strip                │ 300 × 130        │ 140 wide  │
│ Edit ├────────────────────────────────────────┴─┬─┬──────────────┴────┬──────┤
│      │                                          │ │ Panel title       │ Rail │
│ Tool │ Game-view host                           │ │ and content       │  ⋮   │
│ list │                                          │ │                   │      │
│      │                                          │ │ or panel picker   │ More │
│      │                                          │ │                   │ All  │
├──────┴──────────────────────────────────────────┴─┴───────────────────┴──────┤
│ Position · Depth · Tile · Wall · Extras · Frame · Paint · Size · Mode    Job │
└──────────────────────────────────────────────────────────────────────────────┘
```

- **Theme and geometry.** Base Avalonia Fluent styles on WPF's dark resources. Start with 12-unit type, 24-high title bar and compact text inputs, #2D2D2D controls, #181818 sidebar, #CCCCCC text and #3CC83C accents. Match custom vector icons, hover, pressed, focus and disabled states. Respect native window controls, placement and scaling.
- **Menus.** File covers New, Open, save variants, language, Settings, map export, update indicator and Exit. Edit covers history, clipboard, delete and selection export. Layers covers texture and color modes, grid, backgrounds, walls, tiles, coatings, glow and intensity, liquids, actuators, wires and transparency, points, radii, minimap, borders and zoom thresholds. Bind Plugins to registered actions. Debug toggles NBT overlay. Help opens wiki, log, diagnostics export and About.
- **Left rail.** Use 32 × 32 buttons with 20-unit icons and vertical wrapping. Start with New, Open, Save, Zoom In/Out, Undo/Redo, Delete, Crop, Expand and Copy. Follow the [tool registration order](../../src/TEdit/ViewModel/ViewModelLocator.cs) with Paste, Arrow (default), Selection, Picker, Pencil, Brush, Shape, Hammer, Fill, Point, Sprite2 and Morph. Reflect the active tool and configured shortcuts in buttons and tooltips.
- **Status and overlays.** Show hover details, selection dimensions, drawing mode and progress. Clicking Frame with an active selection opens the UV editor. Place notifications, owned dialogs and operation cancellation above the shell. Block conflicting commands and world edits while busy. Keep progress, cancellation when supported and viewport presentation alive.

### Context strip

Activating Sprite2 opens the Sprites sidebar. Arrow inspects the tile at secondary-button release, so dragging can change the target without moving the sidebar during the gesture. Losing capture cancels inspection.

The [WPF tool test](../../src/TEdit.Tests/Mcp/WpfToolbarMcpTests.cs) and [Avalonia toolbar test](../../src/TEdit5.Tests/Tools/ToolbarMcpTests.cs) use isolated worlds and temporary read-only MCP profiles. They compare selection bounds, spawn coordinates, tile and wall changes, slopes and sprite frames. They inspect Picker and Arrow state directly and check the backing tiles remain unchanged. Avalonia uses headless button clicks and a unit-scale pointer surface. WPF dispatches the editor's tool and tile mouse events. The viewport tests cover camera transforms and rendering separately.

Evaluate the [six views](../../src/TEdit/View/TopPanel) independently, in this order. Keep the minimap and sponsor area pinned at the right. Keep Deselect and Export pinned while the tool controls scroll horizontally. Use the same spacing between groups when a selection appears or clears. Test a brush with a selection and a floating paste with a selection.

| View | Visible when | Controls |
|---|---|---|
| NPC selector | Point | Point or NPC target |
| Brush settings | Brush-type tool, including Hammer, or Morph | Dimensions, outline, shape, rotation, flip and spray |
| Shape | Shape | Figure, sides, fill, dimensions, rotation, skew, outline thickness, Apply and Cancel |
| Paint mode | Brush, Shape, Pencil, Picker or Fill | Tile/wall, liquids, paint, coating, extras, wire routing and replacement, track and platform options |
| Morph biome | Morph | Safe/destructive conversion, biome, moss, affected types and excluded tiles |
| Paste layer | Paste is floating | Position, size, flip, rotate, accept and cancel |
| Selection toolbar | Selection is active | Deselect, PNG scale choices and map tile export |

### Right sidebar

The table follows [default display order](../../src/TEdit.Editor/SidebarDefinition.cs). Keep [SidebarTab IDs](../../src/TEdit.Editor/SidebarTab.cs) stable through reorder, hiding, localization and overflow. The WPF XAML declares tabs in ID order. Using that order for the rail would put History last.

| Group | Panel and ID | Main interactions | Step |
|---|---|---|---|
| World | World Properties (0) | Identity, seed, spawn/dungeon, time, weather, heights, difficulty, progression, events, ores, trees and background previews | 2, 5 |
| Edit | Palette (1) | Tiles and Masks tabs, shared pickers, mask presets, replace all or selection | 3 |
| Edit | Special Tiles (2) | Arrow secondary action opens the matching object editor | 5 |
| Edit | Sprites (3) | Vanilla/mod search, tile/style grids, size, biome, auto selection and sheet editor | 4 |
| Edit | Clipboard (4) | Schematic list, previews, import/export, layer options, transforms, instant and floating paste | 4 |
| Edit | History (16) | Undo/redo counts, current and undone states, jump to start or entry | 3 |
| Inspect | Find (12) | Chest contents, tiles, walls, sprites, selection scope, result list and navigation | 5 |
| Inspect | Filter (11) | Tile, wall, liquid, wire and sprite filters, hide, darken, desaturate, background, clipboard and apply/clear | 5 |
| Inspect | Analysis (6) | Run analysis, view report and save | 5 |
| Inspect | Tile Entities (9) | Inspect entity data, item slots, stack, prefix and logic state | 5 |
| Inspect | NBT Explorer (14) | Requires `HasTwldData`. Search/refresh tags, edit supported values, zoom and open related editor | 6 |
| Characters | NPCs (5) | Add/remove, rename, variants, shimmer, party and go to NPC | 5 |
| Characters | Bestiary (7) | Search, load, clear, complete, save and update kill tally | 5 |
| Characters | Banners (8) | Import, filter, view kills, edit claimable counts, max, reset and save | 5 |
| Creative | Creative Powers (10) | Load, edit and save world powers | 5 |
| Creative | Player Editor (15) | Requires `EnablePlayerEditor`. Separate player file, appearance and preview, equipment, inventory, banks, buffs, stats and Journey | 6 |
| Scripts | Scripting (13) | Script and engine selection, editor, completion, API reference, run/stop, progress and output | 6 |

Start at 440 wide including the rightmost rail, with a 5-unit splitter and 600 maximum. Use 36-high shortcuts with 18-unit icons through 1080 window height and 48-high shortcuts with 24-unit icons above it. Clicking the active shortcut collapses to 50 and disables the splitter. Restore the previous width on expansion, with a 300 minimum for Find, Filter, NBT and History and a 408 minimum for paired controls. Selecting another panel or opening the picker expands it.

Port [shortcut handling](../../src/TEdit/UI/Xaml/SidebarTabControl.cs) and [overflow behavior](../../src/TEdit/UI/Xaml/OverflowTabPanel.cs). Reserve the bottom button for the grouped panel picker. Overflow lists shortcuts that no longer fit. Hidden shortcuts remain accessible through the picker. Unavailable panels cannot open. Share visibility and ordering with Settings, including hold-and-drag, move up/down and reset. World Properties, Sprites and Clipboard cannot be hidden. Preserve panel state on switches and route automatic navigation by ID, including Sprite2 → Sprites and Copy → Clipboard.

## Other screens and entry points

| Entry | Screen or dialog | Step |
|---|---|---|
| Launch | Optional splash, missing content path, texture notice and telemetry choice. Complete prompts before loading a command-line file or opening World Explorer | 2 |
| Open or startup without a path | World Explorer with vanilla/tModLoader switch, search, favorites, metadata, cloud/corrupt/backup indicators, backup actions, preview, browse, reveal, refresh, clear cache and New. File drop uses the same load path | 2 |
| New | World properties and expandable generation options for hills, caves, underworld and ores | 2 |
| Load or reload | Confirmation for newer, legacy, modded and invalid worlds. Keep the current session until a replacement loads successfully | 2 |
| Save, replace world or exit | Native file pickers, Save As Version with preservation option, backup and overwrite handling, unsaved changes, failure and cancellation. Track autosave separately so the title and close prompt still reflect changes since the last manual save | 2 |
| File → Settings | Searchable groups, paths, privacy, experimental features, layers, rendering, filters, scripting and panel picker. Capture keyboard, mouse and wheel gestures, remove and reset bindings. Stage MCP preferences until Save and keep live profile actions separate | 1, 2, 6 |
| Help and application services | About, wiki/log opening, diagnostics save, crash report choice and update prompts | 2, 7 |
| Selection, File or Edit | Crop confirmation, Expand World, UV editor, selection PNG at 1/4/8/16 pixels per tile, whole-world or selection map export | 4 |
| Sprites → Edit | Sprite Sheet Editor with selection and preview | 4 |
| Special Tiles | Instructions, sign, chest, item frame, Dead Cells jar, plate, mannequin, hat rack, weapon rack, kite, critter and Christmas tree views. Reuse the item editor in player and entity screens | 5 |
| Plugins | Block Shuffle, House Gen, Image to Pixel Art, Randomizer, Remove Tile With, Replay recorder/player, Simple Ore Generator and Text Statue windows | 7 |
| Other registered plugin actions | Cleanse World, Player Map Renderer, both chest removal actions, Sand Settle, Sprite Debugger, Unlock All Chests and debug-only Texture Export. Preserve prompts, file pickers and results | 7 |

Use [popups](../../src/TEdit/View/Popups), [sidebar views](../../src/TEdit/View/Sidebar) and [plugins](../../src/TEdit/Editor/Plugins) reachable from the application. Exclude the test window, old chest/sign popups and standalone Mask and Kill Tally views unless a live entry point emerges. Their active workflows belong in Special Tiles, Palette and Bestiary.

## Game-view integration

[MainWindow](../../src/TEdit5/Views/MainWindow.axaml) exposes one stretching `ContentControl` named `GameHost` bound to `SelectedDocument`. Its replaceable `ContentTemplate` creates a `DocumentView` with the [DesktopGL viewport](desktop-sprite-viewport.md). Tests substitute a control with no graphics device. `MainWindowViewModel.ReplaceDocument` switches sessions. `DocumentViewModel` supplies `Layers` and paste state. It forwards selection and `TilesChanged(x, y, height, width)` from the shared [editor session](editor-systems.md#editor-sessions). The view registers focus and zoom handlers. Toolbar zoom uses the view center and keyboard zoom passes the keyboard flag so the viewport can apply the chosen cursor anchoring. Keep Skia for Avalonia composition and the minimap.

| Direction | Responsibility |
|---|---|
| Shell → game view | Supply host bounds and active session, request zoom, focus or pan to a tile, send layer/filter and interaction state, provide selection, tool preview and changed regions, request exports |
| Game view → shell | Report ready/error, supported features, zoom, hover tile or pointer exit, and tile-space pointer actions with buttons and modifiers. Return export progress and completion |
| Game-view owner | Implement the control, input capture and coordinate conversion, camera, drawing, overlays, minimap projection and renderer-backed preview/export services |
| UI owner | Own layout, commands, shortcut routing, dialogs, file destinations, status text, tool settings, edit dispatch and history. Host minimap and thumbnails and consume the owner's outputs |

Use world tile coordinates across the boundary. Attach once per active world, release subscriptions on replacement and ignore stale results. Route captured input once and end gestures on capture loss. Text fields, script editor and modal dialogs take priority over editor shortcuts. The test host can emit tile events and record requests without a GPU. Verify real minimap clicks, overlays, resizing and exports with the integrated control.

## Proposed mask controls

These controls are pending review. The current editor uses the Disable Mask choice in each mode list.

- goal: give Tile Mask and Wall Mask separate on/off controls. Turning a mask off pauses the condition. Turning it back on restores its mode and material. Keep all enabled masks independent of placement by default, as in WPF. With Wall placement off and a natural Dirt Wall mask enabled, Clay Block placement still requires that wall. Pausing the wall mask lets the user paint clay anywhere permitted by the other masks and selection.
- anti: change a placement checkbox when toggling a mask, clear the stored match, or tie either mask to preview visibility.
- goal: offer **Follow placement** for manual tile and wall painting. In this mode, temporarily ignore a type mask when the corresponding placement is off. Show which conditions are currently in effect. Check brush outlines, fill and paint-only operations before enabling the option.
- anti: let temporary tool flags or the placement preference broaden Replace All or Replace Selection. Require an enabled condition for either command and apply every enabled mask.

## Selection tools

A moving black and white dotted line marks every exposed selection edge, including holes and disconnected islands. The outline is a separate, non-interactive viewport layer. It caches the visible edges until the selection or camera changes. Animation redraws only that layer and stops when no edge is visible. Very dense outlines and large irregular selections at subpixel zoom use the blue fill alone. Mask preview lightens that fill to keep the matching tiles visible.

Brush strokes affect the selected portion of each stamp. Fill starts inside the selection and follows connected matching cells. Neither crosses a hole. Check the eraser and both masks if a tool appears to do nothing. A wall mask still limits tile edits when wall placement is off.

The Avalonia selection strip offers Rectangle, Ellipse, Lasso, Polygon, Brush, Magic wand and Move selection. The five mode buttons choose Replace, Add, Subtract, Intersect or Difference. The last option keeps cells selected by exactly one shape. An unmodified click uses the toolbar mode, initially Replace. Hold a shortcut on the first press to override the mode for one gesture. The cursor keeps that operation until release or until the polygon closes or is cancelled. Mode button tooltips show current bindings. Saved shortcuts take priority over conflicting selection defaults. Rebind them in Settings.

| Modifier with left click | Selection operation | Cursor mark |
| --- | --- | --- |
| Shift | Add | + |
| Alt (Option on macOS) | Subtract | − |
| Shift+Alt | Intersect | ∩ |
| Ctrl+Alt | Difference (XOR) | × |
| Ctrl+Shift | Replace | Plain crosshair |

For an existing rectangle in Replace mode, Ctrl adjusts the top-left corner and Ctrl+Shift+Alt adjusts the bottom-right corner. Ctrl still constrains a new rectangle or ellipse. Drag the lasso to draw a closed outline. For a polygon, click the vertices, then right-click or click the first vertex. Escape discards unfinished vertices. A radius of zero gives a one-tile brush.

The wand samples tile type, wall type, tile paint, wall paint, liquid type or the entire tile. Contiguous follows four neighbors. Turn it off to match anywhere in the world. Grow and Shrink use the Tiles field (1–9,999, initially 1). Each click adds one history step if the selection changes. Border keeps the one-tile inner rim and Invert uses the world bounds. From masks captures the current matches once. Subsequent edits leave those selected cells fixed. Enabled paint masks continue to filter strokes inside the selection.

Move selection and the arrow shortcuts move the outline. Use Cut and Paste to move content. Copy and Cut preserve holes. Paste Empty Tiles affects selected air only. Only Use Selection clips the paste to the active destination and keeps the outline. Clearing the selection while the option is checked leaves the paste empty. Uncheck it to paste without a selection. The default paste clears the outline with the edit. Undo restores both. A world switch keeps clipboard entries and starts a new selection history. Crop and image export use rectangular bounds. The rectangle-only forest generator skips irregular selections.

See the [selection menu and outline](../images/selection-tools.png) and [selection storage and undo](editor-systems.md#selection-regions) for the representation and file compatibility.

### Brush and mask presets

- Open Presets from Palette or Shape. Enter a name and choose Save brush or Save mask. Brush presets keep the tip and Tile/Wall, Wire or Liquid paint settings. Mask presets keep all match conditions independently.
- Choose a saved or recent brush to make it primary. Choose Secondary beside a brush to use it for backgrounds, or copy the current primary to secondary and then configure a different primary. The swap button exchanges the two brushes without changing the mask.
- Recent keeps the last ten distinct brush and mask combinations from committed Brush, Pencil, Fill and Shape edits. Select Mask beside a recent brush to restore its filter separately.
- To draw with both brushes, select Shape and enable **Use secondary for fills and QR backgrounds** in Presets. The preview shows a sample of each selected tile or wall texture at close zoom and its map color at low zoom. Effects without a material use cyan for primary and gold for secondary. Erasing uses red. With the option off, QR backgrounds stay untouched. Both passes respect masks and selection and undo together.

### Shape tool

[Shape palette and outline controls](../images/shape-tools.png) · [Two-brush preview](../images/shape-presets.png) · [QR code preview](../images/shape-qr.png)

Press and hold anywhere on Selection or Shape to open its menu. A quick click recalls the last choice in that family. You can also click the lower right corner, right-click the button or press Alt+Down while focused. The toolbar also offers the same choices.

- Open the Shape corner menu for a two-column palette. Pick a brush silhouette, polygon, rounded rectangle, diamond, trapezoid, arrow, star variant, cog, cloud, pie, segment, callout, teardrop, heart, spiral or QR code. Click to place a shape at the entered size or drag to define a box. Shift constrains a new box to a square.
- Drag inside to move. Drag a white handle to resize around the opposite side. Shift preserves proportions at corners. Drag the green circle to rotate (Shift snaps to 15°) or the gold diamond to skew. Edit dimensions and angles directly in the toolbar.
- Adjust polygon sides, star points, teeth, cloud bubbles, turns, arc angle, corner radius or hole size in the toolbar. Diagonals, X and linear spirals are open brush strokes. Enter the outline thickness in tiles to set both brush dimensions. Use the Brush tool for separate width and height, tip shape, rotation and flips.
- For QR codes, enter up to 256 characters and draw a box at least as large as the indicated minimum. The code stays upright, centered and square, with whole tiles per module. Use a contrasting background and check that masks and selections allow the complete pattern.
- The outline stamps the current brush tip along the perimeter, including size, shape, rotation and flips. Filled paints the exact interior and its edge. Spray and room carving are separate brush gestures. Use Tile/Wall, Wire or Liquid. Masks, the eraser and the active selection still apply.
- Enter or Apply paints a single history entry. Right-click, Escape, Cancel or switching tools or documents discards the draft. Clicking outside a draft leaves it in place. Below one pixel per tile, the viewport shows only the frame and handles.

## Mask preview

In Avalonia, enable a mask and toggle **Mask preview** in the paint toolbar or at the bottom of the Palette. Both buttons control the same per-world view, initially off. Matching tiles stay bright. Tiles outside the selection or failing the current mask are dimmed. Matching cells can already contain the target material. Replace All still checks the entire world.

Compare the [normal view](../images/mask-preview-off.png) with [Stone Block matches highlighted](../images/mask-preview-on.png).

Preview takes priority over Find and Filter. Turning it off or disabling the last condition restores the previous view. The viewport evaluates `TileMaskSettings.Passes` and `Selection.IsValid` as it fills visible chunks. A mask or selection change invalidates the display cache. Edits, undo and redo use the existing dirty region accumulated per frame. Preview leaves history, clipboard data, exports and saved worlds unchanged.

## Desktop packaging

Ship WPF and Avalonia side by side throughout TEdit 5.3 and make Avalonia the default desktop editor in 5.4.

Use PowerShell 7.3 or later and the latest stable .NET 11 SDK for local self-contained Release ZIPs. The Windows WPF build uses `build.ps1` and the same Velopack CLI as the Avalonia installer.

```powershell
./build-avalonia.ps1 -RuntimeIdentifier win-x64,linux-x64,osx-x64,osx-arm64
```

The default release is TEdit 5.3-beta6. ZIP and Flatpak filenames use `5.3-beta6`. The .NET product version and Velopack packages use `5.3.0-beta.6` so beta numbers sort numerically. Use `-VersionSuffix beta7` for the next beta or just `-VersionPrefix 5.3.0` for a stable build.

Outputs go to `release/` by default. Use `-ReleasePath` to choose another directory and `-Force` to replace same-name outputs. Release packaging requires the half-resolution `Content/Vanilla.tpack` and rejects full and quarter packs. Only `-Preflight` permits a missing pack, with distinct `*-preflight-*.zip` names.

### GitHub Actions

[Avalonia desktop CI](../../.github/workflows/avalonia.yml) runs on pushes to every branch, pull requests and manual dispatch. A branch push is skipped while the branch has an open pull request, whose run also tests the merge with its base branch. The default version stays at `5.3-beta6` across reruns. A manual run accepts `X.Y.Z`, `X.Y-betaN`, `X.Y.Z-beta.N` or `X.Y.Z-beta.N.M` and preserves that spelling in filenames. Use `5.3.0` to rehearse stable packaging without a tag. Choose a higher version than the installed build to exercise an update.

The Linux job tests the bundled pack, cache and headless editor in Release. With `TEDIT_TEST_WORLDS=ci`, jobs download only the newest version world and the `CalamitySmall.wld.zip` and `CalamitySmall.twld` fixtures from Git LFS, and cache them between runs. Fork pull requests stop after these tests. Other branches add one Apple silicon job that repeats the tests and builds the ZIP and unsigned installer. `main`, `avalonia_v5`, releases and manual runs repeat the tests on Windows and both Mac architectures, build ZIPs on their native runners and package the installers and Flatpak. Headless tests do not exercise the desktop compositor or GPU.

Before packaging, the Windows job also runs `WpfDesktopParityTests` and `WpfToolbarMcpTests` against temporary loopback servers. These checks compare inspect-only and editing clients across desktop hosts and exercise all eleven WPF toolbar tools. They require no external MCP endpoint or credentials.

The workflow keeps artifacts for seven days. Each `portable-<rid>` artifact contains `TEditAvalonia-<version>-<rid>.zip`. Packaging jobs consume the matching ZIPs to produce `installer-win-x64-<channel>`, `installer-linux-x64-<channel>`, `flatpak-linux-x64` and `installer-osx-<arch>-<channel>-unsigned` for both Mac architectures. The version selects `stable` or `beta`. The workflow has read-only repository permissions and creates no tags, releases or public feeds.

The [desktop release workflow](../../.github/workflows/cut-release.yml) runs on a pushed tag. Before packaging, it checks that the tagged commit is the tip of `origin/main` or an ancestor of that tip. A missing `origin/main` or a commit outside its history stops the release.

The workflow places a short download guide between the Terraria compatibility notice and the generated changelog. It uses the tag, update channel and signing mode to link the correct packages. WPF-only releases show Windows downloads. Cross-platform releases link the two Mac ZIPs unless signed installers are available. The full [installation commands](../../README.md#install-tedit) link points to the README at the release tag.

Stable `5.3.x` tags and short beta tags such as `5.3-beta8` call the same Avalonia workflow. One GitHub release includes WPF, four Avalonia ZIPs, Flatpak, Windows Setup and Linux AppImage. Signed macOS installers are optional. Each managed distribution includes its own full update package and feed. Existing three-part WPF tags such as `5.2.6-beta10` and `5.2.5` keep the WPF-only path. Only the final publication job has repository write access. It checks for missing or duplicate filenames, verifies each feed against its package and marks beta releases as prereleases before publication.

### Windows installer and updates

All managed package builds use the Velopack CLI version pinned in CI. Use a fresh output directory per build and PowerShell 7.4 or later for Linux and macOS packages. Run the following on Windows.

```powershell
dotnet tool install --global vpk --version 1.2.161 --allow-roll-forward
./build-avalonia-installer.ps1 -ArchivePath release/TEditAvalonia-5.3-beta6-win-x64.zip -ReleasePath release/installer -Channel beta
```

The result contains an unsigned Setup executable, a full `.nupkg` and Velopack indexes. Avalonia uses package ID `TEditAvalonia.win-x64` and `releases.avalonia-win-x64-<channel>.json`. WPF uses `TEdit` and `releases.<channel>.json`. Each feed references its own full `.nupkg` on the same release.

### Linux AppImage

Use Linux x64 with the same Velopack CLI and `squashfs-tools`. The build extracts the image without launching it and checks the updater, icon, manifest, assets and update package against the ZIP.

```powershell
./build-avalonia-linux.ps1 -ArchivePath release/TEditAvalonia-5.3-beta6-linux-x64.zip -ReleasePath release/linux -Channel beta
```

Save the AppImage in a directory you can write to, such as `~/Applications`. From that directory run `chmod +x TEditAvalonia.linux-x64-avalonia-linux-x64-beta.AppImage` and launch the file. The runtime needs FUSE. Updates replace the AppImage at its original path.

### macOS installer

Use a Mac matching the ZIP architecture, Xcode command-line tools and the same Velopack CLI. Substitute `osx-x64` for Intel. Both Unix scripts accept `-Preflight` on any host to inspect an existing complete ZIP offline, without packaging or credentials.

```powershell
./build-avalonia-macos.ps1 -ArchivePath release/TEditAvalonia-5.3-beta6-osx-arm64.zip -ReleasePath release/osx-arm64 -Channel beta
```

This produces an unsigned QA installer and a matching full update and feed. The installer supports `~/Applications/TEdit.app` and `/Applications/TEdit.app`. Native libraries sit beside `TEdit5` under `Contents/MacOS`. Relative links to `Contents/Resources` preserve asset lookup paths. The script expands the installer without running it and compares the bundle with the update payload.

For public macOS installers, restrict the `macos-signing` GitHub environment to protected release tags and set repository variable `MACOS_SIGNING_MODE=signed`. Configure these environment secrets.

- `MACOS_CERTIFICATES_BASE64` and `MACOS_CERTIFICATES_PASSWORD` hold a password-protected PKCS#12 export of both Developer ID certificates and their private keys.
- `MACOS_APP_IDENTITY` and `MACOS_INSTALLER_IDENTITY` use the forms `Developer ID Application: Your Name` and `Developer ID Installer: Your Name`. Omit the trailing `(TEAMID)`.
- `MACOS_NOTARY_KEY_BASE64`, `MACOS_NOTARY_KEY_ID` and `MACOS_NOTARY_ISSUER` provide an App Store Connect team API key (.p8), key ID and issuer ID for Apple notarization.

The protected job imports the identities into a temporary keychain and creates a notarytool profile. It passes `MACOS_KEYCHAIN`, `MACOS_NOTARY_PROFILE` and the two identity names to the script with `-Signed`. [Velopack](https://docs.velopack.io/packaging/signing) signs the bundle with hardened runtime and .NET entitlements, signs the installer and submits both for Apple notarization. Failed signing or validation stops publication. With the mode unset or `unsigned`, Mac releases include only the two portable ZIPs. Unsigned installers stay in CI for QA.

### Linux Flatpak

On Ubuntu 24.04, packaging uses `flatpak`, `ostree`, `appstream`, `appstream-compose`, `desktop-file-utils` and `python3`. Use the matching Linux x64 ZIP and version.

```bash
version=5.3-beta6
zip="release/TEditAvalonia-$version-linux-x64.zip"
bash packaging/flatpak/build.sh "$zip" "${zip%.zip}.flatpak" "$version"
```

The script exports stable versions to the `stable` branch and prereleases to `beta`. It imports the bundle into a temporary OSTree repository and compares the exported files against the staged payload. Building requires no Flatpak SDK or configured remote. Running requires Freedesktop Platform 25.08.

Launch with `flatpak run dev.tedit.TEdit` or open a `.wld` file using the desktop entry. The launcher uses X11 or XWayland when available, including on older WSLg. For native Wayland on a compositor supporting `xdg_wm_base` v3, use `flatpak run dev.tedit.TEdit --wayland`. The launcher selects Wayland automatically in a Wayland-only session, including when opening a world file.

The sandbox can edit the default Terraria data folder and the Steam Flatpak's Terraria data folder. It reads Terraria Content and tModLoader Workshop 1281930 in the usual Steam libraries. A single-file picker grant can omit a neighboring `.twld` or prevent creating temporary files and backups. To edit worlds elsewhere, grant access to the containing folder for that session with `flatpak run --filesystem="/absolute/path/to/worlds" dev.tedit.TEdit`. For alternate installations, use `--filesystem="/absolute/path/to/Content:ro"` and select that directory in TEdit settings. Network access supports optional MCP connections and online features.

### In-app updates

[DesktopStartup](../../src/TEdit5/Services/DesktopStartup.cs) checks public [GitHub Releases](https://github.com/TEdit/Terraria-Map-Editor/releases). Draft releases and CI artifacts cannot update a client. **Disabled** skips startup checks. **File → Check for Updates Now** still works on request. A saved channel overrides the initial choice. Stable follows stable releases, Beta also accepts betas, and Alpha accepts all three tiers.

| Distribution | Update behavior |
| --- | --- |
| Windows Setup, macOS app installed from a package, Linux AppImage | Velopack uses the installed manifest channel initially. It checks `releases.avalonia-<rid>-<tier>.json` and accepts newer packages with identity `TEditAvalonia.<rid>`. Notify Only shows an alert, Auto Download fetches the package, and Auto Install offers a restart. Manual checks also offer installation. Applying an update requires confirmation and the usual document safeguards. |
| Portable ZIP on Windows, Linux or either Mac architecture | The build version sets the initial channel. [PortableUpdates](../../src/TEdit5/Services/PortableUpdates.cs) checks the newest 100 public releases for an uploaded `TEditAvalonia-<tag>-<rid>.zip`. Every enabled mode shows a notification and version button. Clicking either opens the matching ZIP in the browser. The user extracts the new version manually. |
| Flatpak | Startup skips update checks. Manual checks open the GitHub releases page. |

Velopack marks both macOS bundles and Linux AppImages as portable. The editor recognizes managed packages by their manifest, channel and platform updater (`UpdateMac` or `UpdateNix`). A failed managed update never switches to a ZIP. The editor compares versions numerically, so `5.3-beta10` follows `5.3-beta9`.

## Implementation sequence and acceptance

| Step | Build in this order | Evidence to move on |
|---|---|---|
| 0 · Baseline and host | Capture WPF reference states. Agree on the host boundary, create the test host and decouple the preview as described above | Preview still opens a world. The shell can swap worlds and resize without a concrete renderer |
| 1 · Shell | Theme, icons, localization, command registry, dialog service, status and busy states, rails, panel picker, shortcuts and Settings frame | Compare expanded, collapsed, overflowing and reordered rails. A hidden shortcut opens by ID. Settings and the picker agree after restart |
| 2 · World lifecycle | Startup, Explorer, New, Open, Save, close, Settings, basic World Properties and read-only game view | Load from startup, drop and Explorer. Change a title, save a copy and reopen. Cancel a load, reject a bad file and verify the previous world survives |
| 3 · First edit | Implement undo and dirty-region reporting first. Add Arrow, Selection, Pencil, Palette and History, then Brush, Picker, Fill, Hammer and Morph with their strips | Paint, undo, redo, save and reopen. A stroke produces one history entry. Verify masking and keyboard focus with the real game view |
| 4 · Area and sprite editing | Clipboard, cut/copy/delete, Paste, selection actions, Sprites, sheet and UV editors, crop, expand and exports | Copy a selection with a chest, transform and cancel, then paste, undo and reopen. Check exported dimensions and sprite placement |
| 5 · Inspect and edit | Complete World Properties and Point. Build common search, item and sprite pickers, then Special Tiles, Find, Filter, Analysis, Tile Entities, character panels and Creative Powers | Find and navigate to an object, edit it, save and reload. Clear filters without changing world data. Verify linked panel navigation after reorder |
| 6 · Specialized editors | NBT, player files, scripting and MCP settings. Integrate the editor, preview and host services separately | Test vanilla and modded gates, player save to a copy, script completion and cancellation, and Settings Save versus Cancel |
| 7 · Plugins and release comparison | Port plugin windows and actions, finish diagnostics/update flows and run full desktop comparisons | Exercise every registered action in the applicable build. Verify no placeholder actions, stale data or dependency on the test host in shipping builds |

Steps 1 and 2 can progress against the test host while rendering evolves. Build the property forms and reusable pickers alongside step 3. Player editing depends on the item editor, NBT navigation on object editors, and scripting and plugins on the shared operation and undo path. Defer only renderer-dependent checks until integration.

### Implementation and verification notes

- Use compiled Avalonia bindings and ReactiveUI in TEdit5. Share translated [language resources](../../src/TEdit/Properties) and action IDs. Keep platform dialogs, shortcuts, clipboard access and icons in UI adapters. Avoid referencing the Windows desktop assembly from TEdit5.
- Keep window layout, shortcut bindings and user preferences at application scope. Give each world session its own selection, edit history, dirty state, operation lifecycle and panel data. Bind menus, tools and panels to the same commands and shared picker state.
- Reuse [TEdit.Editor](../../src/TEdit.Editor) and [TEdit.Terraria](../../src/TEdit.Terraria). Extract portable logic from the WPF tool, undo, clipboard and operation implementations as needed. Each [document](../../src/TEdit5/ViewModels/DocumentViewModel.cs) owns an undo manager built from the WPF sources. Changes flow through the region callback to the viewport and minimap. Save checkpoints use history entry identity to distinguish a new edit after undo.
- Test panel order and availability, command enablement, focus, shortcut conflicts, tool-strip combinations, busy/cancel and world replacement without graphics. Use the existing [sidebar](../../src/TEdit.Tests/Configuration/SidebarPanelTests.cs), [undo](../../src/TEdit.Tests/Undo), [clipboard](../../src/TEdit.Tests/Clipboard) and [operation](../../src/TEdit5.Tests/Scripting/WorldOperationCoordinatorTests.cs) tests as behavioral references.
- Compare WPF and Avalonia at 1600 × 900 and 1280 × 720, at 100% and 150% scaling. Include long translations, Arabic, keyboard-only navigation, missing textures, large lists, repeated open/close and monitor changes. Mask the game surface for shell screenshot comparisons. Check the combined application separately on Windows, Linux and macOS with temporary copies of vanilla, backup and modded worlds.
