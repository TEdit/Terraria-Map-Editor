# Terraria Map Editor - BinaryConstruct

[![Build status](https://ci.appveyor.com/api/projects/status/xi3k3j54un10a0o4?svg=true)](https://ci.appveyor.com/project/BinaryConstruct/terraria-map-editor) [![GitHub Version](https://img.shields.io/github/tag/TEdit/Terraria-Map-Editor.svg?label=GitHub)](https://github.com/TEdit/Terraria-Map-Editor) [![CodeFactor](https://www.codefactor.io/repository/github/tedit/terraria-map-editor/badge)](https://www.codefactor.io/repository/github/tedit/terraria-map-editor)

![tedit](https://github.com/TEdit/Terraria-Map-Editor/blob/main/docs/images/te-logo.png)

TEdit - Terraria Map Editor is a stand alone, open source map editor for Terraria. It lets you edit maps just like (almost) paint!

## Important Links

- [TEdit Documentation](https://docs.tedit.dev/)
- [Join us on Discord](https://discord.gg/xHcHd7mfpn)
- [Dev Blog](http://binaryconstruct.com/)

## Download

Choose the [latest stable release](https://github.com/TEdit/Terraria-Map-Editor/releases/latest) or [browse all releases, including betas](https://github.com/TEdit/Terraria-Map-Editor/releases). For Linux, macOS or the new Windows editor, choose a release with **TEditAvalonia** downloads. TEdit 5.3 offers both Windows editors side by side.

## Install TEdit

Expand **Assets** on the release page. On Windows x64, you can install both editors. Each has its own installer and updates. Use separate folders for portable copies. The desktop packages include .NET. The `.nupkg` and `releases.*.json` files are for the updater. GitHub's **Source code** archives are for developers.

| System | Choose this download | First launch |
| --- | --- | --- |
| [Windows x64](#windows) | `TEdit-…-Setup.exe` for classic WPF or `TEditAvalonia.…-Setup.exe` for Avalonia | Double-click Setup |
| [Windows Arm64](#windows) | `TEdit-<version>-arm64.zip` for classic WPF, when available | Extract the ZIP and open `TEdit.exe` |
| [Linux x64](#linux) | `.AppImage` or `.flatpak` | Follow the commands below |
| [Mac with Apple silicon](#macos) | `osx-arm64` | Use the signed `.pkg` if listed, otherwise the ZIP |
| [Mac with Intel](#macos) | `osx-x64` | Use the signed `.pkg` if listed, otherwise the ZIP |

These examples use stable 5.3.0 filenames. For a beta or a later patch, use the exact filename from **Assets**. To update a portable ZIP installation, extract the new release into a fresh folder.

### Windows

**Portable ZIP.** Extract the entire ZIP into a folder you choose. Keep the extracted files together.

- **Classic WPF** — Extract `TEdit-<version>.zip` and open `TEdit.exe`.
- **Avalonia** — Extract `TEditAvalonia-<version>-win-x64.zip` and open `TEdit5.exe`.

**Setup with updates.** Double-clicking [Setup](https://docs.velopack.io/packaging/operating-systems/windows) installs for your account under `%LOCALAPPDATA%` without a folder prompt. To choose the location on first install, open PowerShell in your download folder and run **one** of the commands below. Replace the example path with an empty folder you can write to. Give each editor its own folder.

**Avalonia**

```powershell
.\TEditAvalonia.win-x64-avalonia-win-x64-stable-Setup.exe --installto "D:\Apps\TEditAvalonia"
```

**Classic WPF**

```powershell
.\TEdit-stable-Setup.exe --installto "D:\Apps\TEdit"
```

### Linux

**AppImage.** Save the [AppImage](https://docs.velopack.io/packaging/operating-systems/linux) in a writable folder where you want to keep it, such as `~/Applications`. Updates replace the file there. Open a terminal in that folder, make the file executable once, then launch it.

```sh
chmod +x TEditAvalonia.linux-x64-avalonia-linux-x64-stable.AppImage
./TEditAvalonia.linux-x64-avalonia-linux-x64-stable.AppImage
```

**Flatpak.** If AppImage reports a FUSE error, you can use the [Flatpak bundle](https://docs.flatpak.org/en/latest/single-file-bundles.html). With Flatpak installed, run these commands from the download folder. Accept the runtime installation if prompted. To update, install the newer bundle from the release page.

```sh
flatpak install --user ./TEditAvalonia-5.3.0-linux-x64.flatpak
flatpak run dev.tedit.TEdit
```

**Portable ZIP.** Extract `TEditAvalonia-<version>-linux-x64.zip` into its own folder. Open a terminal in that folder and run `chmod +x TEdit5`, then `./TEdit5`.

### macOS

Use **Apple menu → About This Mac** to check for an Apple chip (`osx-arm64`) or Intel processor (`osx-x64`).

**Signed installer.** If the release includes a matching [`-Setup.pkg`](https://docs.velopack.io/packaging/operating-systems/macos), open it and choose `~/Applications` for your account or `/Applications` for all users. Launch **TEdit** from that folder.

**Portable ZIP.** Extract the matching ZIP into its own folder. The ZIP contains a `TEdit5` executable. Open Terminal in the extracted folder and run the following commands.

```sh
chmod +x TEdit5
./TEdit5
```

If macOS blocks the downloaded app, check the release source and follow [Apple's guidance on opening downloaded apps](https://support.apple.com/en-us/102445).

## Build from source

Install the latest [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) and Git LFS. From the repository root, run `git lfs pull` to fetch textures and test worlds, then `dotnet run --project src/TEdit5` for Avalonia. On Windows, run `dotnet run --project src/TEdit` for WPF. See [desktop packaging](docs/architecture/avalonia-ui-migration.md#desktop-packaging) for self-contained ZIPs, the Windows installer and Linux Flatpak.

## Command line

Use [TEdit.Cli](docs/architecture/editor-systems.md#command-line) to inspect a world, validate it or run a local JavaScript or Lua script. For example, run `dotnet run --project src/TEdit.Cli -- info MyWorld.wld --json`.

## Run tests

Use the .NET 11 SDK from the repository root. [global.json](global.json) selects Microsoft.Testing.Platform for TUnit.

On Windows, run all four suites together, including WPF.

```sh
dotnet test --solution src/TEdit.slnx -c Release --minimum-expected-tests 1
```

On Linux or macOS, select the portable projects individually.

```sh
dotnet test --project src/TEdit.Terraria.Tests -c Release --minimum-expected-tests 1
dotnet test --project src/TEdit.TexturePacks.Tests -c Release --minimum-expected-tests 1
dotnet test --project src/TEdit5.Tests -c Release --minimum-expected-tests 1
```

For one class, run `dotnet test --project src/TEdit.TexturePacks.Tests -c Release --treenode-filter '/*/*/TextureCatalogTests/*' --minimum-expected-tests 1`. Optional tests skip when local fixtures are missing. Data regeneration and diagnostic tests stay disabled during normal runs.

Use `[Test]` for ordinary tests and `[Arguments(...)]` for each data row. For Avalonia tests that create controls or exercise layout, use `[Test, TestExecutor<HeadlessExecutor>]` to run on the UI thread with a fresh application for each case.

## Languages

Help update TEdit language support on crowdin https://crowdin.com/project/tedit/invite?h=9c3543b1a29200f5f240fc426a928b1b2694868

## Support

Do you enjoy TEdit, and would you like to show your support? Every donation is appreciated and helps keep development going, servers online and ad free. Thank you for considering becoming a patron. [Patreon](https://www.patreon.com/join/BinaryConstruct)
