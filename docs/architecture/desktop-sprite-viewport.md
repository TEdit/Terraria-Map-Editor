# Desktop world viewport

MonoGame DesktopGL is the approved, sole world renderer for TEdit5 on Windows, Linux (X11 and Wayland) and macOS. The [document view](../../src/TEdit5/Views/DocumentView.axaml) hosts [DesktopGlWorldRenderBox](../../src/TEdit5/Controls/DesktopGlWorldRenderBox.cs) directly. Avalonia uses Skia for UI composition and the small sidebar minimap. WPF keeps its WindowsDX device.

- goal: maintain one set of world drawing passes, with native Avalonia input and composition.
- anti: add a second Avalonia world renderer, an SDL child window, per-frame CPU readback or a full-resolution UI texture cache.
- anti: assume visual parity or cross-platform performance from a Windows smoke test.

## Shared drawing code

[WorldRenderXna.Layers.cs](../../src/TEdit/View/WorldRenderXna.Layers.cs) contains the sprite placement code for both desktop hosts. WPF compiles the file next to its existing control. TEdit5 links the file and supplies a [DesktopGL host](../../src/TEdit5/Controls/WorldRenderEngine/WorldRenderXna.DesktopGL.cs) with its own viewport bounds, settings and GPU resources. Changes to tile, wall, background, glow, wire, liquid, tile entity, world border, buff radius and NBT passes belong in the shared source. The projects also share the WPF blend rules, color calculations, framing and glow tables.

DesktopGL uses ordered deferred batches for normal and inverted walls and tiles, additive glow and a back-to-front batch for wires, liquid and tile entities. The drawing passes disable depth testing. Darken filters render to a temporary GPU target and apply a mask using the shared effect. Find uses the same mask for textured views and applies darkening directly to pixel chunks at low zoom. It keeps every matched position visible, including multi-tile footprints and hits beyond the 1,000 displayed rows. Replacing results invalidates cached chunks. Clearing Find restores the active filter. Script result rows without a hit mask leave the filter unchanged. The compiled OpenGL effects ship as embedded resources so Linux and macOS builds do not need a shader compiler. Rebuild them on Windows after changing the corresponding WPF effect sources. From the repository root run

```powershell
dotnet tool install dotnet-mgfxc --version 3.8.6 --tool-path src/TEdit5/obj/effect-tools
foreach ($name in 'InvertEffect','DarkenEffect') {
  & ./src/TEdit5/obj/effect-tools/mgfxc.exe "src/TEdit/Content/$name.fx" "src/TEdit5/Controls/WorldRenderEngine/$name.mgfxo" /Profile:OpenGL
}
```

At low zoom, when textures are hidden, or when neither the installed nor bundled content is available, the same SpriteBatch draws the world as cached 128×128 map-color chunks. Each chunk contains one pixel per tile. A reusable upload buffer bounds CPU staging memory. Region notifications invalidate affected chunks and neighboring UVs. Layer changes invalidate cached colors. The editor draws on demand. Hover changes request a redraw when the cursor enters, exits or changes tile. Panning redraws even within a tile. The minimap retains a small immutable image and coalesces tile notifications.

## Hosting and input

[DesktopGlSurface](../../src/TEdit5/Controls/WorldRenderEngine/DesktopGlSurface.cs) uses Avalonia's current OpenGL context, physical framebuffer dimensions and presentation. The viewport matches Avalonia 12.2.1 by truncating each scaled dimension to a minimum of one pixel. Check this against `OpenGlControlBase` on Avalonia upgrades. The host initializes MonoGame with an unrun Game. [DesktopGlContext](../../src/TEdit5/Controls/WorldRenderEngine/DesktopGlContext.cs) temporarily replaces MonoGame's internal SDL delegates for GL entry point resolution and context ownership. Every frame updates MonoGame's default framebuffer so returning from an intermediate render target restores the correct Avalonia surface. The renderer retires resources before restoring the delegates.

This bridge is version-sensitive and supports one active viewport per process. TEdit5 pins DesktopGL 3.8.6.1. MonoGame uses desktop GL compatibility features. Windows uses WGL, X11 tries GLX then EGL, Linux accepts `--wayland` to select native Wayland, and macOS requests native OpenGL. A device without usable desktop GL cannot draw the world. An explicit Wayland request that fails during Avalonia Wayland setup reports the compositor error and returns exit code 3. Retry without `--wayland` to use X11 or XWayland. Debian WSLg ran the bundled editor and thumbnail checks on X11 with Mesa llvmpipe. Its Wayland compositor lacked the required xdg_wm_base version 3. On that compositor both checks exited with the X11 retry message. Under private headless Weston 14.0.2, both native Wayland checks passed with Mesa llvmpipe GL 4.5, including stationary frame comparisons, exports and catalog replacement. These software GL checks do not establish hardware acceleration or presentation performance. Validate driver compatibility, context loss, presentation and memory on physical Linux and Mac systems before release.

The shell's `GameHost` binds a single selected document. The viewport subscribes to that document only while attached. The shell supplies the active tool, selection, paste state, focus and zoom commands, layer settings and inspection state. Cursor math uses logical coordinates, with DPI applied when drawing. The wheel and keyboard zoom around the pointer when applicable. Shift+wheel centers the pointed location. Toolbar zoom uses the center. The shell resolves configurable mouse buttons and modifiers before dispatch to the active tool or pending paste. Middle-drag and Space with pointer movement pan by default. The viewport skips wheel and button actions already handled by the shell. Losing capture ends the gesture. The Arrow tool inspects the tile under the right-button release. Releasing outside the viewport or world cancels inspection. The selected chest in the object inspector drives the shared open-chest frame. Clearing the selection restores its closed frame.

The viewport and picker share the per-world [view state store](../../src/TEdit5/Services/WorldViewStateStore.cs). The existing autosave tick, successful saves and document detachment persist fractional zoom and the negative top-left tile coordinates. Save As records the current view under both paths and keeps the picker choice for each file. On attachment the viewport waits for layout before converting saved scroll offsets to a camera center, keeping at least one tile visible. Missing cameras and picker-only records with zero zoom start at spawn. Changing the picker version leaves the camera, world layers and GPU texture cache intact.

[Avalonia overlays](../../src/TEdit5/Controls/WorldRenderEngine/WorldOverlays.cs) draw the grid, spawn and team markers, NPCs at their home tiles, selection, search and wire tracing. Town NPC lookup handles variants, parties and shimmer. The grid uses WPF’s grid image and WorldGrid spacing, offsets and accent lines in world coordinates. High-quality brush previews cache a mask on the GPU using the same offsets as painting. Disabling that option draws a bounding box. Route previews use the tool's route calculation. Sprite thumbnails and placement previews share wrapped UVs, biome offsets, frame crops and variable row heights. The browser stitches cells without frame gaps and caches crops by texture, rectangle and cell layout. Tree and palm previews use their separate sheets. Automatic placement chooses tree variants from the world at the cursor. Special frames are clipped to the available texture. Relics combine the statue from Extra_198 with a shared pedestal. Pylons fill transparent pixels in the frame with the Extra_181 crystal. Each placement preview uploads the resulting 48×64 crop once per style and texture generation. Magic droppers use their separate animation sheets. A floating paste supports moving and eight resize grips. [PastePreview](../../src/TEdit5/Controls/WorldRenderEngine/PastePreview.cs) builds 256×256 pixel textures for visible parts of the clipboard and discards offscreen sections. Moving reuses buffer-relative textures unless masking occupied world tiles. Changes to paste settings, dimensions or source invalidate affected previews. Instant paste follows the pointer and retains the buffer after each click. Each stamp has its own undo entry. Right-click cancels the preview. Keyboard panning uses 10 or 50 logical pixels, and dragging the sidebar minimap recenters the camera.

[WorldPalettes](../../src/TEdit5/Controls/WorldRenderEngine/WorldPalettes.cs) supplies the low-zoom world and minimap. Default colors come from game metadata. Minimap mode reads unpainted base colors from MapColors.xml. Realistic mode averages distinct nontransparent colors in representative unframed tile and wall samples. The UI keeps drawing with default colors while a worker builds the palette. Changing the texture generation invalidates derived colors. Neither mode mutates the shared tile configuration.

## Exports and capture

The [export adapter](../../src/TEdit5/Controls/DesktopGlWorldRenderBox.Export.cs) attaches to the current document. PNG selection export shares WPF's pixel and strip writers. Scale 1 uses the CPU pixel map. Scales 4, 8 and 16 request offscreen draws, omitting tools and screen-space backgrounds. Leaflet export shares the WPF zoom levels, support files and pixel-map writer. Textured output groups up to 8×8 map tiles into one render target before splitting and padding the edge tiles. Cancellation and document detach release pending requests. GL work runs inside the viewport's render callback and encoding runs off-thread.

Map inspection uses the same camera and an offscreen capture capped at 1024 pixels per side. SetMapView matches WPF camera coordinates exactly, preserving fractional zoom such as 0.125 even though the toolbar shows a whole percentage. Minimap navigation centers the chosen tile. Captures honor the texture threshold, grid, points, border and NBT layers. Pixel-map captures use the same alpha blending over the clear color as WindowsDX so partially transparent liquid pixels produce an opaque PNG. Selection, hover, buff radii and inspection filters are excluded. Readback is limited to explicit exports, captures and diagnostic checks.

## Content and memory

[DependencyChecker](../../src/TEdit/DependencyChecker.Content.cs) shares Steam library detection with WPF. [AppTextures](../../src/TEdit5/Services/AppTextures.cs) checks `TEDIT_TERRARIA_CONTENT`, the saved Terraria path and Steam installations. The Avalonia locator accepts a partial Images folder. WPF retains its existing validation. [TextureCatalog](../../src/TEdit.TexturePacks/TextureCatalog.cs) supplies both the UI and DesktopGL. Normal desktop startup creates the catalog before the first window. It starts independent vanilla and mod workers, then disposes the catalog on exit. Settings can replace it on path changes or rescan the existing directories. Headless checks default to the bundled sample, with no Steam scan.

During startup the bundled half-resolution pack supplies native-size sheets. Once ready, lookup prefers the validated full-resolution cache, then installed XNB and finally the bundled sample per key. See [vanilla texture packs](vanilla-texture-pack.md). The renderer uploads the valid RGBA bytes from a disposable sheet lease and immediately returns the pooled buffer. A first decode can still stall the GL thread. The direct [TextureReader](../../src/TEdit5/Controls/WorldRenderEngine/TextureReader.cs) is reserved for the explicit full-install benchmark and its format check.

[WorldTextures](../../src/TEdit5/Controls/WorldRenderEngine/WorldTextures.cs) caches successful and missing lookups. Virtual tile and wall IDs resolve through the active world's separate .twld maps and use the original mod and asset names. Unknown mod assets stay transparent. Changing worlds retires the previous virtual mappings. When either worker publishes a new generation, AppTextures notifies consumers on the UI thread, including an idle viewport. The next GL callback retires obsolete GPU textures and misses before rendering.

### Sprite browser and portraits

[SpritePreviews](../../src/TEdit5/Services/SpritePreviews.cs) decodes catalog sheets off the UI thread for browser rows. A cancelled row can release the shared decoder even if its UI dispatcher has shut down. One decoder serves the queue and retains the most recent sheet up to 8 MiB. A least-recently-used cache holds up to 16 MiB or 4,096 RGBA crops keyed by asset, render-space rectangle and cell layout. Each visible row owns a separate Avalonia bitmap. Rebinding or detaching a row cancels queued work and releases its bitmap. An open sheet editor owns its full sheet separately. [PlayerPortrait](../../src/TEdit5/Services/PlayerPortrait.cs) composites a standing player or hair thumbnail directly from borrowed CPU sheets. The limits cover cache payloads, excluding visible bitmaps, temporary decoding buffers and array pool capacity.

## Verification and measurement

On Linux, launch `./TEdit5` for X11 or XWayland, or `./TEdit5 --wayland` for a native Wayland session. Run both smoke checks on a compatible compositor with the following commands. Omit `--wayland` for the equivalent X11 checks.

```sh
dotnet run -c Release --project src/TEdit5.RenderSpike -- --preview-check --wayland
dotnet run -c Release --project src/TEdit5.RenderSpike -- --editor --check --world sample.wld --wayland
```

Use the [render spike](../../src/TEdit5.RenderSpike) from the repository root with .NET 11. Substitute a local world path. Only the benchmark replaces the editor's document template. The interactive editor and editor checks exercise the normal application control.

```sh
dotnet run -c Release --project src/TEdit5.RenderSpike -- --check
dotnet run -c Release --project src/TEdit5.RenderSpike -- --preview-check
dotnet run -c Release --project src/TEdit5.RenderSpike -- --editor --world sample.wld
dotnet run -c Release --project src/TEdit5.RenderSpike -- --editor --check --world sample.wld
dotnet run -c Release --project src/TEdit5.RenderSpike -- --editor --bench --split --world sample.wld
dotnet run -c Release --project src/TEdit5.RenderSpike -- --bench --long --split --world sample.wld
dotnet run -c Release --project src/TEdit5.RenderSpike -- --monogame --long --split --world sample.wld
```

- `--check` tests XNB color keys, fractional DPI sizing and camera math. The editor check additionally opens the world, compares eight successive stationary framebuffers at each of two zoom levels, exercises minimap navigation, remapped pan, wheel suppression, idle refresh, brush quality, grid spacing, route, repeat paste, Find mask replacement and clearing in both rendering modes, filter and layer invalidation, and verifies temporary PNG, map and region captures before closing. It uses isolated preferences to check camera restoration before and after layout, picker-only state, Save As and stable textured frames across a picker version change. It checks exact camera round trips and, when a standard chest is present, captures its closed, open and restored frames. It compares 1× pixels to the shared WPF color calculation and checks textured Leaflet tiles against the corresponding PNG pixels, including edge padding. This test-only readback checks the image before Avalonia composition. The editor check also uses temporary XNB and mod fixtures to verify installed overrides, bundled fallback, disposal of previous GPU sheets, negative-cache invalidation and independent tile and wall IDs.
- `--preview-check` exercises thumbnail creation and reuse on a small bundled sample of paintings, chests and furniture. It verifies same-sheet reuse, cross-sheet revisits and recycled row handling. Crop timings exclude list layout and presentation.
- `--bench` uses Avalonia, with `--editor` for the current shell's layout. Before warm-up it samples three framebuffer pixels to check render target switching, orientation and the inversion shader. `--monogame` runs the same workload in a standalone DesktopGL window.
- Quick comparisons use generated texels and a simplified placement loop. `--split` alternates between two equivalent sheets by material. `--dense` uses four physical pixels per tile instead of eight.
- The quick run discards 30 warm-up frames and measures 180. `--long` warms up for 420 frames and measures 1,260 on a repeated pan. Compare the same viewport dimensions, content mode, world and zoom. Submission excludes presentation and GPU completion. Callback intervals include scheduling and pacing. Draws per second cannot establish displayed FPS. CPU cores measure process CPU time divided by elapsed time.

Reserve the full pass for final validation. It loads the entire installed Images tree synchronously before warm-up and then executes the shared WPF sprite passes in the benchmark viewport. The full workload differs from the earlier simplified sprite test. First-run and warm filesystem-cache preload times can differ substantially. RGBA payload and process working set are separate from GPU residency.

```powershell
dotnet run -c Release --project src/TEdit5.RenderSpike -- --editor --bench --long --world sample.wld --full "C:\Program Files (x86)\Steam\steamapps\common\Terraria\Content"
```
