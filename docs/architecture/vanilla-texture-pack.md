# Avalonia texture packs

The Avalonia editor uses the portable `TEdit.TexturePacks` library for CPU decoding. The library has no dependency on WPF or a graphics device. It uses MonoGame DesktopGL's XNB decompressor and SkiaSharp for mod PNGs. When updating MonoGame, check the internal `GetContentReaderFromXnb` hook and the first-read synchronization for LZX tables.

## Lookup and lifetime

Construct one application-wide `TextureCatalog` before opening the world picker. Supply the Terraria Content directory (or null), a writable local cache directory, and optional tModLoader Mods and Steam Workshop roots in priority order. Partial installations are valid. The constructor starts background work. Neither the dialog nor the render loop needs to wait.

```csharp
using var sheet = catalog.Open("Tiles_21");
if (sheet != null)
{
    var texture = new Texture2D(device, sheet.Width, sheet.Height);
    texture.SetData(sheet.Pixels, 0, sheet.ByteCount);
    // Keep the GPU texture in the renderer's cache.
}
```

Keys accept either separator, optional `Images/` and optional `.xnb`. The returned sheet owns a rented byte array of native-size premultiplied RGBA. Only the first `ByteCount` bytes are valid. Concurrent callers own independent leases. Dispose each after upload or after copying the preview crop. Dispose the catalog at shutdown to cancel outstanding work. Existing leases remain valid until returned.

* Before `Ready`, the bundled half sample supplies visible vanilla sheets. If the bundle or a requested sheet is absent or unreadable, TEdit tries the installed XNB immediately. With no installation, the sample remains available offline.
* On publication, `Generation` changes. At the next frame boundary, invalidate cached sheets and misses on the graphics thread. The UI must likewise discard its active sheet and derived thumbnails. Discard results of pending work from an earlier generation.
* Once ready, each request uses the validated full-size entry, then the installed XNB on a cache miss or changed file, then the corresponding bundled sheet. A missing or corrupt sheet with no usable source returns null. A bad cache cannot prevent the editor from using working sheets.
* Mods use `OpenMod(modName, category, name)` with the archive's internal mod name and a category of `Tiles`, `Walls` or `Items`. Use the world's virtual ID map to resolve names. Mod availability has its own `ModsReady` and `ModGeneration`. Absent mods and missing sheets return null. There are no bundled mod assets.

## Local caches

`Vanilla.tcache` stores individually Brotli-compressed original pixels after both color keys are removed. Each launch or explicit `RefreshAsync()` enumerates eligible XNBs and computes SHA-256 over each file, including files whose name, length and timestamp have stayed the same. Only changed or added sheets are recompressed. Unreadable or removed files are excluded. During refresh the previous snapshot remains usable. A source timestamp change bypasses the old compressed entry. For changes made while running, request a refresh and invalidate consumer caches on generation change. There is no filesystem watcher.

`RefreshModsAsync()` rechecks the mod roots independently. Each installed mod has a separate cache in `Mods/`, keyed by a hash of its internal name and validated by SHA-256 of the whole archive. The first matching root wins, preferring direct files and then newer Workshop version directories. The cache includes standard tile, wall and item folders. For missing categories, TEdit uses the extractor's scan of nonstandard folders such as Components and Stations. These sheets are stored once. Standard category assets stay separate. Exact matches win, followed by tile suffix variants, shared Player turret sprites, or walls without Safe and Unsafe prefixes. Uninstalled archives cannot be loaded from leftover cache files.

Each cache has a versioned header and a whole-file digest. Writers use a temporary file in the same directory, then replace the destination atomically. An unwritable cache directory leaves decoded content available in memory. Local cache files are never part of the application payload.

## Bundled vanilla assets

`VanillaTextures` selects paths from Terraria configuration and the renderer's lookups, including legacy mannequin slots and raw item-frame IDs. Update the allowlist when the renderer starts requesting new assets.

A TEP2 file starts with the magic and a little-endian index offset. Each sheet has an independent Brotli stream. The compressed index at the end stores the UTF-8 asset path, original dimensions and compressed length in payload order. TEdit opens the index on first fallback, then decompresses only requested sheets.

The encoder applies both Terraria transparency keys before averaging premultiplied color in 1×1, 2×2 or 4×4 blocks. Each sheet indexes the distinct straight RGB values **after** sampling, keeping the hues of individual sprite variants. Code zero means transparent. A little-endian 16-bit color count precedes the RGB triples. The indices use 4 bits for up to 15 colors (low nibble first), 8 bits for up to 255 and 16 bits little-endian for larger palettes. Where blocks cannot reproduce alpha exactly, the encoder also stores a full-resolution alpha plane. The decoder expands blocks to the original bounds, including partial edge blocks, and restores premultiplication before GPU upload. Frame rectangles and preview crops keep their pixel coordinates. Sampling can average colors within a block. Palette indexing adds no further color loss. Quarter sampling can produce more distinct colors and a larger file than half sampling when it averages neighboring pixel-art blocks.

## Rebuilding and comparing

Run from the repository root with a complete vanilla installation.

```powershell
dotnet run --project src/TEdit.TexturePacker -c Release -- "C:\Program Files (x86)\Steam\steamapps\common\Terraria\Content" src/TEdit.TexturePacks/Content
```

The packer verifies every decoded sheet's dimensions and alpha against the source. Release builds and published outputs include only the checked-in half-resolution `Content/Vanilla.tpack`. The same command regenerates the optional local `Vanilla.full.tpack` and `Vanilla.quarter.tpack` comparison files. Debug builds copy these files when present. Run `dotnet test --project src/TEdit.TexturePacks.Tests -c Debug --minimum-expected-tests 1` to check the bundled pack and compare any regenerated samples.

For a forced Debug launch, set `TEDIT_TEXTURE_SAMPLE` to `full`, `half` or `quarter`. These modes bypass the vanilla installation and runtime cache for comparison. Clear it for automatic loading.
