#requires -Version 7.3
<#
.SYNOPSIS
Build local, self-contained Avalonia ZIPs without touching the WPF release path.
.DESCRIPTION
Run with PowerShell 7.3+ and the .NET 11 SDK. Each runtime is built in a fresh
temporary folder. By default the script checks all listed runtimes and writes
ZIPs under release beside this script. Use -RuntimeIdentifier for a subset,
-ReleasePath for another directory and -Force to replace matching ZIPs.
A failed runtime stops the build without replacing its existing archive.
The default is TEdit 5.3-beta0. Set only -VersionPrefix for a stable build.

Normal builds require Content/Vanilla.tpack. The -Preflight switch permits
its absence and marks archives with -preflight. Debug texture packs are
always rejected. ZIPs are portable builds. They do not create an installer,
publish update feeds, sign packages or verify native runtime compatibility.
.EXAMPLE
./build-avalonia.ps1 -RuntimeIdentifier win-x64,linux-x64
.EXAMPLE
./build-avalonia.ps1 -RuntimeIdentifier osx-arm64 -ReleasePath ./local -Preflight
#>
[CmdletBinding()]
param(
    [string] $ReleasePath = (Join-Path $PSScriptRoot 'release'),
    [ValidatePattern('^\d+\.\d+\.\d+(\.\d+)?$')]
    [string] $VersionPrefix = '5.3.0',
    [ValidatePattern('^([A-Za-z0-9-]+(\.[A-Za-z0-9-]+)*)?$')]
    [string] $VersionSuffix = '',
    [Alias('Rid', 'Platforms')]
    [ValidateSet('linux-arm64', 'linux-musl-x64', 'linux-x64', 'linux-musl-arm64',
        'win-x64', 'win-arm64', 'osx-x64', 'osx-arm64', IgnoreCase = $false)]
    [string[]] $RuntimeIdentifier = @('linux-arm64', 'linux-musl-x64', 'linux-x64',
        'linux-musl-arm64', 'win-x64', 'win-arm64', 'osx-x64', 'osx-arm64'),
    # Check an intermediate app build before the pack is linked. Never give it a release filename.
    [switch] $Preflight,
    [switch] $Force
)

Set-StrictMode -Version 3
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'src/TEdit5/TEdit5.csproj'
if (!$PSBoundParameters.ContainsKey('VersionPrefix') -and !$PSBoundParameters.ContainsKey('VersionSuffix')) {
    $VersionSuffix = 'beta0'
}
# Keep explicit dotted versions intact. Short beta labels use a numeric SemVer identifier for updates.
$version = if ($VersionSuffix) { "$VersionPrefix-$VersionSuffix" } else { $VersionPrefix }
if ($version -cmatch '^([0-9]+\.[0-9]+)\.0-beta(0|[1-9][0-9]{0,8})$') {
    $version = "$($Matches[1])-beta$($Matches[2])"
    $VersionSuffix = "beta.$($Matches[2])"
}
$packageVersion = if ($VersionSuffix) { "$VersionPrefix-$VersionSuffix" } else { $VersionPrefix }
if ($Preflight) { $version += '-preflight' }
if ([string]::IsNullOrWhiteSpace($ReleasePath)) { throw 'ReleasePath cannot be empty.' }
$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ReleasePath)
[void][IO.Directory]::CreateDirectory($destination)

function Assert-EmbeddedResources([string] $AssemblyPath, [string[]] $Names) {
    $stream = [IO.File]::OpenRead($AssemblyPath)
    try {
        $reader = [Reflection.PortableExecutable.PEReader]::new($stream)
        try {
            $metadata = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($reader)
            $resources = foreach ($handle in $metadata.ManifestResources) {
                $metadata.GetString($metadata.GetManifestResource($handle).Name)
            }
            foreach ($name in $Names) {
                if ($resources -cnotcontains $name) { throw "Missing $name in $AssemblyPath" }
            }
        } finally { $reader.Dispose() }
    } finally { $stream.Dispose() }
}

function Assert-AvaloniaPayload([string] $Rid, [string] $Output, [string] $Artifacts) {
    $expected = @('MapColors.xml', 'THIRD-PARTY-NOTICES.txt')
    # Distribute only the two stock House Gen templates, never user-added schematics.
    foreach ($sample in 'Castle', 'SampleHouse') {
        $expected += "schematics/$sample.TEditHGSch", "schematics/$sample.json"
    }
    if ($Rid.StartsWith('win-')) {
        $expected += 'TEdit5.exe', 'SDL2.dll', 'openal.dll', 'libSkiaSharp.dll', 'libHarfBuzzSharp.dll', 'av_libglesv2.dll'
    } elseif ($Rid.StartsWith('linux-')) {
        $expected += 'TEdit5', 'libSDL2-2.0.so.0', 'libopenal.so', 'libSkiaSharp.so', 'libHarfBuzzSharp.so'
    } else {
        $expected += 'TEdit5', 'libSDL2-2.0.0.dylib', 'libopenal.dylib', 'libSkiaSharp.dylib',
            'libHarfBuzzSharp.dylib', 'libAvaloniaNative.dylib'
    }
    if (!$Preflight -or (Test-Path -LiteralPath (Join-Path $Output 'Content/Vanilla.tpack'))) {
        $expected += 'Content/Vanilla.tpack'
    } else { Write-Warning "$Rid preflight is missing Content/Vanilla.tpack." }
    foreach ($name in $expected) {
        $file = [IO.FileInfo]::new((Join-Path $Output $name))
        if (!$file.Exists -or !$file.Length) { throw "Missing or empty $Rid asset $name" }
    }
    $debugPacks = Get-ChildItem -LiteralPath $Output -File -Recurse -Filter '*.tpack' |
        Where-Object { $_.Name -match '^Vanilla\.(full|quarter)\.tpack$' }
    if ($debugPacks) { throw "Debug texture pack in $Rid release output." }
    $packPath = Join-Path $Output 'Content/Vanilla.tpack'
    if ([IO.File]::Exists($packPath)) {
        # A Git LFS pointer or truncated header must not pass as an offline fallback.
        $pack = [IO.BinaryReader]::new([IO.File]::OpenRead($packPath))
        try {
            $magic = $pack.ReadUInt32()
            $indexOffset = $pack.ReadInt32()
            if ($magic -ne 0x32504554 -or $indexOffset -le 8 -or $indexOffset -ge $pack.BaseStream.Length) {
                throw "Invalid TEP2 header in $Rid texture pack."
            }
        } finally { $pack.Dispose() }
    }

    # Managed assemblies and language satellites are bundled in the executable.
    $app = Get-ChildItem -LiteralPath (Join-Path $Artifacts 'bin/TEdit5') -Filter TEdit5.dll -File -Recurse |
        Select-Object -First 1
    Assert-EmbeddedResources $app.FullName @('!AvaloniaResources', 'TEdit.Properties.Language.resources',
        'DarkenEffect.mgfxo', 'InvertEffect.mgfxo', 'TEdit5.PRIVACY.md')
    $managed = @('Jint.dll', 'Lua.dll', 'ModelContextProtocol.AspNetCore.dll', 'Velopack.dll', 'MonoGame.Framework.dll')
    if (!$Preflight) { $managed += 'TEdit.TexturePacks.dll' }
    foreach ($name in $managed) {
        if (![IO.File]::Exists((Join-Path $app.DirectoryName $name))) { throw "Missing $Rid dependency $name." }
    }
    Assert-EmbeddedResources (Join-Path $app.DirectoryName 'TEdit.Terraria.dll') @('TEdit.Terraria.Data.tiles.json',
        'TEdit.Terraria.Data.walls.json', 'TEdit.Terraria.Data.items.json', 'TEdit.Terraria.Data.Localization.en-US.json')
    foreach ($resource in Get-ChildItem -LiteralPath "$PSScriptRoot/src/TEdit/Properties" -Filter 'Language.*.resx') {
        $culture = $resource.BaseName.Substring('Language.'.Length)
        if (!(Test-Path -LiteralPath (Join-Path $app.DirectoryName "$culture/TEdit5.resources.dll"))) {
            throw "Missing $Rid satellite for $culture."
        }
    }
}

function New-AvaloniaArchive([string] $Output, [string] $Path, [bool] $Unix) {
    $archive = [IO.Compression.ZipFile]::Open($Path, [IO.Compression.ZipArchiveMode]::Create)
    try {
        # Put the Unix app first so its central directory entry can be identified unambiguously.
        $files = Get-ChildItem -LiteralPath $Output -File -Recurse -Force |
            Where-Object Extension -ne '.pdb' | Sort-Object { $_.Name -cne 'TEdit5' }, FullName
        foreach ($file in $files) {
            $name = [IO.Path]::GetRelativePath($Output, $file.FullName).Replace('\', '/')
            $entry = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $name)
            if ($Unix -and $name -ceq 'TEdit5') { $entry.ExternalAttributes = 0x81ed0000 } # regular file, 0755
        }
    } finally { $archive.Dispose() }

    if ($Unix -and $IsWindows) {
        # Windows ZipArchive marks entries as DOS. Unix extractors then ignore the executable bits.
        # This newly created archive has no comment, so EOCD occupies the final 22 bytes.
        $stream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite)
        try {
            $reader = [IO.BinaryReader]::new($stream)
            $stream.Position = $stream.Length - 22
            if ($reader.ReadUInt32() -ne 0x06054b50) { throw 'Invalid ZIP trailer.' }
            $stream.Position = $stream.Length - 6
            $central = $reader.ReadUInt32()
            $stream.Position = $central
            if ($reader.ReadUInt32() -ne 0x02014b50) { throw 'Invalid ZIP central directory.' }
            $stream.Position = $central + 46
            if ([Text.Encoding]::UTF8.GetString($reader.ReadBytes(6)) -cne 'TEdit5') { throw 'Unexpected ZIP entry.' }
            $stream.Position = $central + 5
            $stream.WriteByte(3) # ZIP "version made by" host system = Unix
        } finally { $stream.Dispose() }
    }
}

foreach ($rid in ($RuntimeIdentifier | Select-Object -Unique)) {
    $target = Join-Path $destination "TEditAvalonia-$version-$rid.zip"
    if (!$Force -and [IO.File]::Exists($target)) { throw "$target exists. Use -Force to replace it." }
    $stage = [IO.Directory]::CreateTempSubdirectory('tedit-avalonia-')
    $partial = Join-Path $destination ([IO.Path]::GetRandomFileName())
    try {
        $output = Join-Path $stage.FullName 'publish'
        $artifacts = Join-Path $stage.FullName 'artifacts'
        $buildArgs = @('publish', $project, '-c', 'Release', '-r', $rid, '--self-contained', 'true',
            '--disable-build-servers', '-m:1', '--artifacts-path', $artifacts, '-o', $output, '-p:PublishSingleFile=true',
            "-p:VersionPrefix=$VersionPrefix", "-p:VersionSuffix=$VersionSuffix", "-p:Version=$packageVersion")
        & dotnet @buildArgs
        if ($LASTEXITCODE -ne 0) { throw "Avalonia publish failed for $rid with exit code $LASTEXITCODE." }
        [void][IO.Directory]::CreateDirectory((Join-Path $output 'schematics'))
        foreach ($sample in 'Castle', 'SampleHouse') {
            foreach ($extension in 'TEditHGSch', 'json') {
                $relative = "schematics/$sample.$extension"
                [IO.File]::Copy((Join-Path $PSScriptRoot $relative), (Join-Path $output $relative))
            }
        }
        Assert-AvaloniaPayload $rid $output $artifacts
        New-AvaloniaArchive $output $partial (!$rid.StartsWith('win-'))
        [IO.File]::Move($partial, $target, $Force.IsPresent)
        Write-Host "Packaged $target"
    } finally {
        if ([IO.File]::Exists($partial)) { [IO.File]::Delete($partial) }
        if ($stage.Parent.FullName -ne [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar) -or
            !$stage.Name.StartsWith('tedit-avalonia-')) { throw 'Unexpected temporary build path.' }
        $stage.Delete($true)
    }
}
