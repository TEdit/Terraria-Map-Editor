# TEdit in the browser

`src/TEdit5.Browser` compiles the Avalonia editor to WebAssembly. It links the sources in `src/TEdit5` and replaces the parts that need a desktop operating system. The desktop project does not reference it.

The browser and desktop startup code both call [AddMouseTools](../../src/TEdit5/Editor/MouseToolRegistration.cs). The toolbar enables a slot only when its tool is registered.

## Goals and antigoals

- goal: open, edit and save a world in a browser without installing TEdit or uploading the world to a server
- goal: compile the same editor, tools, panels and world renderer as the desktop app
- goal: keep files, settings and autosaves in the browser's own storage between visits
- goal: draw with the bundled `Vanilla.tpack` as the only texture source
- goal: run from any static file server, without special response headers
- anti: change world serialization or the desktop app's behavior
- anti: fork the shared tile renderer or the view markup for the browser
- anti: send worlds, paths or usage data to a server
- anti: load textures from an installed game, mod archives or an on-disk texture cache
- anti: support MCP, in-app updates, crash reporting or an installed Terraria folder in the browser
- anti: run user scripts until they can be interrupted. One endless loop would freeze the page and lose unsaved work

## Hosting

- goal: serve the newest `main` at `beta.tedit.dev`, updated by every merge that can change the site
- goal: serve `tedit.dev` from release tags only, once the cutover from the TypeScript editor is decided
- goal: give each address its own Cloudflare Worker, so one can change without the other
- anti: replace or redirect the current `tedit.dev` page before that cutover
- anti: update `tedit.dev` from merges to `main`
- anti: put a host name in the build. The same output must work at either address
- anti: let a failed web build or deploy block the desktop release
- anti: give GitHub a token that can create Workers, or change DNS or any other Worker

`deploy/web` holds the Worker and one Wrangler config per address. On each push to `main`, `deploy-web.yml` builds the site and sends it to the `tedit-web-beta` Worker. Pull requests build the site the same way but do not deploy it. Release tags do not affect it. It can also be started by hand on `main`. It needs two repository settings:

| Setting | Kind | Value |
| --- | --- | --- |
| `CLOUDFLARE_ACCOUNT_ID` | Variable | The account that holds `tedit.dev`. Without it, the workflow is skipped |
| `CLOUDFLARE_API_TOKEN` | Secret in the `web-beta` environment | An account API token with the Workers Editor role on `tedit-web-beta` only |

Set up each address once in the Cloudflare dashboard, because that token cannot do it:

1. Create a Worker with the name in the Wrangler config. Any starter code will do, since the first deploy replaces it.
2. Attach the address under the Worker's Settings → Domains & Routes as a custom domain.
3. Create the token. The Worker must exist before a token can be limited to it.

In GitHub, limit the `web-beta` environment to protected branches, so that only reviewed code on `main` can read the token. `tedit.dev` will need its own Worker, token and an environment that allows release tags.

Workers reject static files over 25 MiB, and the runtime is larger than that. `build-web.ps1` ships only its Brotli copy, which the Worker serves. Cloudflare serves all other files without running the Worker.

To keep the runtime small, only the assemblies in `NativeCode` in the project file are compiled ahead of time. The rest are interpreted. Add an assembly there if profiling shows that it is slow.

Saved worlds and settings belong to the address that stored them. Users who move from `beta.tedit.dev` to `tedit.dev` do not see their earlier files there.

## Build and run

Install the .NET SDK version in `global.json` and the WebAssembly tools, then run the project:

```powershell
dotnet workload install wasm-tools
dotnet run --project src/TEdit5.Browser
```

`./build-web.ps1` writes the release site to `release/web`. Ahead-of-time compilation takes several minutes. For a static file server other than the Worker, add `-KeepLargeFiles`. The script deletes `obj/Release` first, because reused object files can produce a site that stops at the loading screen. Do the same before running `dotnet publish` directly.

To try the release site with its Worker, run:

```powershell
npx wrangler@4.175.0 dev --config deploy/web/wrangler.beta.jsonc
```

`TEdit.slnx` lists the project but does not build it, so desktop contributors do not need the WebAssembly tools. Build it explicitly after changing shared code in `TEdit5`.

## How it differs from the desktop app

| Area | Browser |
| --- | --- |
| Windows | `Platform/WindowHost.cs` draws the main window and dialogs as layers in one page. The build rewrites `Window` markup to `BrowserWindow` |
| Rendering | `Graphics/` implements the MonoGame types the shared renderer uses, on Avalonia's Skia canvas. Effects are ported to SkSL |
| Textures | `Vanilla.tpack` only |
| Files | An in-memory file system, copied to IndexedDB after each save. Opening a file imports a copy |
| Saving | Writes to browser storage and downloads the `.wld`, plus the `.twld` of a modded world |
| Threads | One. The page does not respond while a world loads or saves, and undo data is written inline |
| Fonts | Inter, plus Noto Sans CJK fetched at startup for `zh`/`ja`/`ko`. Arabic (`ar`) stays hidden pending RTL (`FlowDirection=RightToLeft`) layout and additional locale resources |
| Removed | Scripting, MCP, the player editor, updates, map tile export, and settings for installed files |

The desktop and browser projects must use the same Avalonia version. Update both when one changes.

### Web fonts

- **Startup fetch and fallback**: `Program.Main` resolves the active language once (`BrowserFonts.ResolveLanguage`), fetches the matching static Noto CJK font from `fonts/` before `App` starts (with a 60s timeout in `tedit.js`), and falls back to `"en"` for the current session (without overwriting saved preferences) if the font fails to download or register in `FontManager`. English and European locales download 0 bytes of CJK fonts.
- **Language selector subset**: `Assets/Fonts/menu-cjk.otf` (`TEdit Menu CJK`) is embedded so native CJK language names in `File → Language` never render as boxes. It was generated from `NotoSansCJKsc-Regular.otf` (`Sans2.004`) with `fonttools`:

```powershell
pyftsubset NotoSansCJKsc-Regular.otf --text="中文 (简体)繁體日本語한국어" --output-file=menu-cjk.otf
python -c "from fontTools.ttLib import TTFont; f=TTFont('menu-cjk.otf'); fam,ps='TEdit Menu CJK','TEditMenuCJK-Regular'; [setattr(r,'string',fam if r.nameID in (1,16) else f'{fam} Regular' if r.nameID==4 else ps if r.nameID==6 else f'TEdit;{ps}' if r.nameID==3 else r.string) for r in f['name'].names]; f['CFF '].cff.fontNames=[ps]; td=f['CFF '].cff.topDictIndex[0]; td.FamilyName=fam; td.FullName=f'{fam} Regular'; f.save('menu-cjk.otf')"
```

- **Build-time download**: `TEdit5.Browser.csproj` downloads the 4 static Noto CJK fonts (~66 MB total in `wwwroot/fonts/`, gitignored) from immutable commit SHAs with SHA-256 verification. Local Debug builds can pass `-p:SkipWebFontDownload=true` to work offline; Release builds and `build-web.ps1` always require verified fonts.
