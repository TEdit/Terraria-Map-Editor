# Terraria Map Editor - BinaryConstruct

[![Build status](https://ci.appveyor.com/api/projects/status/xi3k3j54un10a0o4?svg=true)](https://ci.appveyor.com/project/BinaryConstruct/terraria-map-editor) [![GitHub Version](https://img.shields.io/github/tag/TEdit/Terraria-Map-Editor.svg?label=GitHub)](https://github.com/TEdit/Terraria-Map-Editor) [![CodeFactor](https://www.codefactor.io/repository/github/tedit/terraria-map-editor/badge)](https://www.codefactor.io/repository/github/tedit/terraria-map-editor)

![tedit](https://github.com/TEdit/Terraria-Map-Editor/blob/main/docs/images/te-logo.png)

TEdit - Terraria Map Editor is a stand alone, open source map editor for Terraria. It lets you edit maps just like (almost) paint!

## Important Links

- [TEdit Documentation](https://docs.tedit.dev/)
- [Join us on Discord](https://discord.gg/xHcHd7mfpn)
- [Dev Blog](http://binaryconstruct.com/)

## Download

- [Source](http://github.com/TEdit/Terraria-Map-Editor)
- [Download](https://github.com/TEdit/Terraria-Map-Editor/releases/latest)
- [GitHub Releases](https://github.com/TEdit/Terraria-Map-Editor/releases)
- [Change Log](http://github.com/TEdit/Terraria-Map-Editor/commits/master)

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
