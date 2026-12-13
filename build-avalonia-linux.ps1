#requires -Version 7.4
# Build an updatable Linux x64 AppImage from a portable ZIP. Requires vpk 1.2.161 and squashfs-tools.
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $ArchivePath,
    [string] $ReleasePath = (Join-Path $PSScriptRoot 'release/installer'),
    [ValidateSet('beta','stable','alpha', IgnoreCase = $false)] [string] $Channel = 'beta',
    [switch] $Preflight
)

Set-StrictMode -Version 3
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/packaging/UnixPackaging.ps1"

$work = [IO.Directory]::CreateTempSubdirectory('tedit-appimage-')
try {
    $raw = Join-Path $work.FullName 'portable'
    $app = Expand-UnixApp $ArchivePath linux $Channel $raw
    if ($Preflight) { Write-Host "Verified $($app.Rid) $($app.Version) ZIP."; return }
    if (!$IsLinux -or [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64') {
        throw 'Use a Linux x64 host to build this AppImage.'
    }

    $destination = Get-NewPackageDirectory $ReleasePath
    $icon = Join-Path $PSScriptRoot 'docs/Icons/tedit.png'
    $output = Join-Path $work.FullName 'packages'
    $PSNativeCommandUseErrorActionPreference = $true
    & chmod +x "$raw/TEdit5"
    Invoke-UnixPack $app $raw $output $icon @('--categories','Graphics')
    $id = $app.Id
    $image = "$output/$id-$($app.Feed).AppImage"
    & chmod +x $image

    # Inspect the SquashFS payload immediately after the ELF64 section table. No FUSE or app launch.
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($image))
    try {
        $reader.BaseStream.Position = 40
        $offset = $reader.ReadInt64()
        $reader.BaseStream.Position = 58
        $offset += $reader.ReadUInt16() * $reader.ReadUInt16()
    } finally { $reader.Dispose() }
    $root = Join-Path $work.FullName 'image'
    & unsquashfs -no-progress -o $offset -d $root $image
    $bin = "$root/usr/bin"
    foreach ($path in "$root/AppRun", "$bin/UpdateNix", "$bin/TEdit5") {
        if (!([IO.File]::GetUnixFileMode($path) -band [IO.UnixFileMode]::UserExecute)) {
            throw "Missing execute permission for $path."
        }
    }
    if ((Get-FileHash -LiteralPath "$root/$id.png").Hash -ne (Get-FileHash -LiteralPath $icon).Hash -or
        !(Test-Path -LiteralPath "$root/$id.desktop")) { throw 'Missing AppImage icon or desktop entry.' }
    foreach ($file in $app.Binaries + $app.Resources) {
        if ((Get-FileHash -LiteralPath "$bin/$file").Hash -ne (Get-FileHash -LiteralPath "$raw/$file").Hash) {
            throw "Incorrect AppImage payload for $file."
        }
    }
    Assert-AppManifest $app ([IO.File]::ReadAllText("$bin/sq.version"))
    Assert-UnixFeed $app $output @{ "$id.AppImage" = $image }
    Move-Item -LiteralPath $output -Destination $destination
    Write-Host "Verified AppImage and update feed in $destination."
} finally { $work.Delete($true) }
