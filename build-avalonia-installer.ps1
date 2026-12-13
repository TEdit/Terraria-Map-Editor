#requires -Version 7.3
<#
.SYNOPSIS
Package a verified Windows x64 Avalonia portable ZIP for installation and updates.
.DESCRIPTION
Requires Windows and vpk 1.2.161 on PATH (same version as TEdit5.csproj).
Use a new output directory for each build. Generates unsigned Setup, a full
update package and Velopack indexes. No network deployment or installer launch.
The ZIP stays portable. Installed clients look for releases.avalonia-win-x64-<channel>.json
and the referenced .nupkg together on a public TEdit GitHub release.
.EXAMPLE
./build-avalonia-installer.ps1 -ArchivePath release/TEditAvalonia-5.3-beta0-win-x64.zip -Channel beta
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $ArchivePath,
    [string] $ReleasePath = (Join-Path $PSScriptRoot 'release/installer'),
    [ValidateSet('beta','stable', IgnoreCase = $false)] [string] $Channel = 'beta'
)

Set-StrictMode -Version 3
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'Windows is required to package the Windows installer.' }
if ([string]::IsNullOrWhiteSpace($ReleasePath)) { throw 'ReleasePath cannot be empty.' }
$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ReleasePath)
if (Test-Path -LiteralPath $destination) { throw "Choose a new output directory. $destination already exists." }
$archive = Get-Item -LiteralPath $ArchivePath
$component = '(?:0|[1-9][0-9]{0,4})'
$number = '(?:0|[1-9][0-9]{0,8})'
$suffix = if ($Channel -eq 'beta') { "-beta\.$number(?:\.$number)?" } else { '' }
if ($Channel -eq 'beta' -and $archive.Name -cmatch "^TEditAvalonia-($component\.$component)-beta($number)-win-x64\.zip$") {
    $version = "$($Matches[1]).0-beta.$($Matches[2])"
} elseif ($archive.Name -cmatch "^TEditAvalonia-($component\.$component\.$component$suffix)-win-x64\.zip$") {
    $version = $Matches[1]
} else {
    throw "Expected a $Channel win-x64 ZIP from build-avalonia.ps1 (beta versions use X.Y-betaN, X.Y.Z-beta.N or X.Y.Z-beta.N.M)."
}
$id = 'TEditAvalonia.win-x64'
$feed = "avalonia-win-x64-$Channel"

function Expand-PortableApp([string] $Output) {
    # Only the published app and stock resources belong in an installer.
    $required = @('TEdit5.exe', 'av_libglesv2.dll', 'libHarfBuzzSharp.dll', 'libSkiaSharp.dll',
        'openal.dll', 'SDL2.dll', 'Content/Vanilla.tpack', 'MapColors.xml', 'THIRD-PARTY-NOTICES.txt',
        'schematics/Castle.json', 'schematics/Castle.TEditHGSch',
        'schematics/SampleHouse.json', 'schematics/SampleHouse.TEditHGSch')
    $zip = [IO.Compression.ZipFile]::OpenRead($archive.FullName)
    try {
        foreach ($name in $required) {
            if (!$zip.GetEntry($name)) { throw "Missing ZIP entry $name." }
        }
        foreach ($entry in $zip.Entries) {
            if (!$entry.Length -or ($entry.FullName -cnotin $required -and $entry.FullName -cne 'aspnetcorev2_inprocess.dll')) {
                throw "Empty or unexpected ZIP entry $($entry.FullName)."
            }
        }
        [IO.Compression.ZipFileExtensions]::ExtractToDirectory($zip, $Output)
    } finally { $zip.Dispose() }

    $app = Join-Path $Output 'TEdit5.exe'
    # .NET may append a Git revision as SemVer build metadata.
    if ([Diagnostics.FileVersionInfo]::GetVersionInfo($app).ProductVersion.Split('+')[0] -cne $version) {
        throw "TEdit5.exe does not match version $version."
    }
    $reader = [Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($app))
    try {
        if ($reader.PEHeaders.CoffHeader.Machine -ne [Reflection.PortableExecutable.Machine]::Amd64) {
            throw 'Expected an x64 apphost.'
        }
    } finally { $reader.Dispose() }
    $pack = [IO.BinaryReader]::new([IO.File]::OpenRead((Join-Path $Output 'Content/Vanilla.tpack')))
    try {
        $magic = $pack.ReadUInt32()
        $index = $pack.ReadInt32()
        if ($magic -ne 0x32504554 -or $index -le 8 -or $index -ge $pack.BaseStream.Length) {
            throw 'Invalid TEP2 texture pack.'
        }
    } finally { $pack.Dispose() }
}

function Assert-UpdateArtifacts([string] $Output, [string] $AppDir) {
    $setup = Get-Item -LiteralPath (Join-Path $Output "$id-$feed-Setup.exe")
    $package = Get-Item -LiteralPath (Join-Path $Output "$id-$version-$feed-full.nupkg")
    $index = Get-Content -LiteralPath (Join-Path $Output "releases.$feed.json") -Raw | ConvertFrom-Json
    if ($setup.VersionInfo.ProductVersion -cne $version -or $setup.Length -le $package.Length) {
        throw 'Incorrect Setup version or missing embedded package.'
    }
    $asset = $index.Assets[0]
    if ($index.Assets.Count -ne 1 -or $asset.Type -cne 'Full' -or $asset.PackageId -cne $id -or
        $asset.Version -cne $version -or $asset.FileName -cne $package.Name -or
        $asset.Size -ne $package.Length -or $asset.SHA256 -ne (Get-FileHash -LiteralPath $package.FullName).Hash) {
        throw 'Update feed does not match the full package.'
    }

    $zip = [IO.Compression.ZipFile]::OpenRead($package.FullName)
    try {
        foreach ($name in "$id.nuspec", 'lib/app/sq.version') {
            $reader = [IO.StreamReader]::new($zip.GetEntry($name).Open())
            try { $metadata = ([xml]$reader.ReadToEnd()).package.metadata }
            finally { $reader.Dispose() }
            if ($metadata.id -cne $id -or $metadata.channel -cne $feed -or $metadata.version -cne $version -or
                $metadata.rid -cne 'win-x64' -or $metadata.mainExe -cne 'TEdit5.exe') {
                throw "Incorrect installer metadata in $name."
            }
        }
        if (!$zip.GetEntry('lib/app/Squirrel.exe').Length) { throw 'Missing Velopack updater.' }
        foreach ($file in Get-ChildItem -LiteralPath $AppDir -File -Recurse) {
            $name = [IO.Path]::GetRelativePath($AppDir, $file.FullName).Replace('\', '/')
            $stream = $zip.GetEntry("lib/app/$name").Open()
            try { $hash = (Get-FileHash -InputStream $stream).Hash }
            finally { $stream.Dispose() }
            if ($hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {
                throw "Packaged file differs from ZIP input: $name."
            }
        }
    } finally { $zip.Dispose() }
}

# Keep the installer output separate from any previous or WPF releases.
$parent = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination))
$stage = $parent.CreateSubdirectory("tedit-installer-$([guid]::NewGuid().ToString('N'))")
try {
    $appDir = Join-Path $stage.FullName 'app'
    $output = Join-Path $stage.FullName 'output'
    Expand-PortableApp $appDir
    $packArgs = @('--skip-updates', 'pack', '--runtime', 'win-x64', '--packId', $id, '--packVersion', $version,
        '--packDir', $appDir, '--outputDir', $output, '--channel', $feed, '--mainExe', 'TEdit5.exe',
        '--packTitle', 'TEdit Avalonia', '--packAuthors', 'TEdit', '--icon', (Join-Path $PSScriptRoot 'src/TEdit/Images/tedit.ico'),
        '--noPortable', '--delta', 'None')
    & vpk @packArgs
    if ($LASTEXITCODE -ne 0) { throw "Velopack failed with exit code $LASTEXITCODE." }
    Assert-UpdateArtifacts $output $appDir
    [IO.Directory]::Move($output, $destination)
    Write-Host "Verified $id $version installer and $feed update package in $destination"
} finally {
    if ($stage.Parent.FullName -ne $parent.FullName -or !$stage.Name.StartsWith('tedit-installer-')) {
        throw 'Unexpected temporary installer path.'
    }
    $stage.Delete($true)
}
